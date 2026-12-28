using System.Net.Http.Json;
using System.Text.Json;
using Earshot.Core.Setup;
using Earshot.Core.Update;
using Earshot.Host.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Setup;

public enum ExtensionState
{
    Idle,
    Installing,
    Installed,
    Failed,
}

/// <param name="Available">Spicetify is on this PC, so the panel can install the extension.</param>
/// <param name="Installed">The config of Spicetify turns the extension on.</param>
/// <param name="Connected">The extension talks to the bridge right now: the player is open.</param>
public sealed record ExtensionStatus(bool Available, bool Installed, bool Connected, ExtensionState State, string? Error);

/// <param name="FindSpicetify">Finds spicetify.exe, or null.</param>
/// <param name="DataFolder">Where Spicetify keeps its config and the extensions of the user. Null in safe mode and in tests that do not set one.</param>
/// <param name="Api">Where the GitHub API is.</param>
/// <param name="Keys">The public keys a download must be signed with: the same ones as Earshot's own versions.</param>
/// <param name="IsConnected">A player with the library part of the bridge is connected.</param>
public sealed record ExtensionSetup(Func<string?> FindSpicetify, string? DataFolder, Uri Api, IReadOnlyList<string> Keys, Func<bool> IsConnected)
{
    public static string DefaultDataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "spicetify");

    /// <summary>spicetify.exe on the PATH, or where its own installer puts it.</summary>
    public static string? FindInUsualPlaces()
    {
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "spicetify"));
        foreach (var folder in folders)
        {
            try
            {
                var exe = Path.Combine(folder.Trim('"'), "spicetify.exe");
                if (Path.IsPathFullyQualified(exe) && File.Exists(exe))
                {
                    return exe;
                }
            }
            catch (ArgumentException)
            {
                // A broken entry of the PATH.
            }
        }
        return null;
    }
}

/// <summary>
/// Installs the Earshot extension in Spicetify when the user presses the button of the panel: it downloads the latest version from
/// its repository, checks that it is signed with Earshot's key, puts it in the extensions folder of Spicetify, turns off the stock
/// bridge extension (both would fight for the port), turns this one on and applies, which restarts the player.
/// </summary>
public sealed class PlayerExtensionInstaller : IDisposable
{
    public const string SignatureAsset = PlayerExtension.FileName + ".sig";

    private const long MaxBytes = 2 * 1024 * 1024;
    private static readonly TimeSpan ConfigTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ApplyTimeout = TimeSpan.FromMinutes(3);

    private readonly ExtensionSetup _setup;
    private readonly ICommandRunner _commands;
    private readonly ILogger _logger;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _busy = new(1);
    private readonly Lock _lock = new();
    private ExtensionState _state;
    private string? _error;
    private (DateTime Written, bool Enabled) _config;

    public PlayerExtensionInstaller(ExtensionSetup setup, ICommandRunner commands, ILogger logger)
    {
        _setup = setup;
        _commands = commands;
        _logger = logger;
        _http = new HttpClient { BaseAddress = setup.Api, Timeout = TimeSpan.FromMinutes(2) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Earshot");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    /// <summary>The state of an installation changed.</summary>
    public event Action? Changed;

    public ExtensionStatus Status
    {
        get
        {
            var available = _setup.DataFolder is not null && _setup.FindSpicetify() is not null;
            var enabled = IsEnabled();
            lock (_lock)
            {
                return new ExtensionStatus(available, enabled, _setup.IsConnected(), _state, _error);
            }
        }
    }

    /// <summary>Whether the phone still has to suggest the extension.</summary>
    public bool IsInstalledOrConnected => _setup.IsConnected() || IsEnabled();

    public async Task<ExtensionStatus> InstallAsync()
    {
        if (_setup.DataFolder is not { } data || _setup.FindSpicetify() is not { } spicetify)
        {
            Fail("Spicetify is not installed on this PC");
            return Status;
        }
        if (!await _busy.WaitAsync(0))
        {
            return Status;
        }
        try
        {
            Set(ExtensionState.Installing);
            var release = await _http.GetFromJsonAsync<JsonElement>($"repos/{PlayerExtension.Repository}/releases/latest");
            var signature = await _http.GetStringAsync(Updater.Asset(release, SignatureAsset));
            var script = await DownloadAsync(Updater.Asset(release, PlayerExtension.FileName));
            if (!ReleaseSignature.Verify(new MemoryStream(script), signature, _setup.Keys))
            {
                throw new InvalidDataException("The signature of the extension does not match: it was not installed");
            }

            var folder = Path.Combine(data, "Extensions");
            Directory.CreateDirectory(folder);
            var target = Path.Combine(folder, PlayerExtension.FileName);
            await File.WriteAllBytesAsync(target + ".part", script);
            File.Move(target + ".part", target, overwrite: true);

            var config = ReadConfig() ?? "";
            if (PlayerExtension.IsEnabled(config, PlayerExtension.StockBridge))
            {
                await RunAsync(spicetify, ["config", "extensions", PlayerExtension.StockBridge + "-"], ConfigTimeout);
            }
            if (!PlayerExtension.IsEnabled(config))
            {
                await RunAsync(spicetify, ["config", "extensions", PlayerExtension.FileName], ConfigTimeout);
            }
            await RunAsync(spicetify, ["apply"], ApplyTimeout);
            _logger.LogInformation("The player extension is installed");
            Set(ExtensionState.Installed);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or JsonException
            or UnauthorizedAccessException)
        {
            Fail(e.Message);
        }
        finally
        {
            _busy.Release();
        }
        return Status;
    }

    public void Dispose() => _http.Dispose();

    private async Task RunAsync(string spicetify, IReadOnlyList<string> arguments, TimeSpan timeout)
    {
        var result = await _commands.RunAsync(spicetify, arguments, timeout);
        if (!result.Ok)
        {
            throw new IOException($"spicetify {string.Join(' ', arguments)}: {PlayerExtension.LastLine(result.Output)}".TrimEnd(' ', ':'));
        }
    }

    private async Task<byte[]> DownloadAsync(Uri url)
    {
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync();
        using var copy = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(buffer)) > 0)
        {
            if (copy.Length + read > MaxBytes)
            {
                throw new InvalidDataException("The extension is too big");
            }
            copy.Write(buffer, 0, read);
        }
        return copy.ToArray();
    }

    private string? ConfigFile => _setup.DataFolder is { } data ? Path.Combine(data, "config-xpui.ini") : null;

    private string? ReadConfig()
    {
        try
        {
            return ConfigFile is { } file && File.Exists(file) ? File.ReadAllText(file) : null;
        }
        catch (IOException)
        {
            return null; // Spicetify is writing it
        }
    }

    /// <summary>Read again only when the file changed: the phone asks often.</summary>
    private bool IsEnabled()
    {
        if (ConfigFile is not { } file || !File.Exists(file))
        {
            return false;
        }
        var written = File.GetLastWriteTimeUtc(file);
        lock (_lock)
        {
            if (_config.Written == written)
            {
                return _config.Enabled;
            }
        }
        var enabled = ReadConfig() is { } text && PlayerExtension.IsEnabled(text);
        lock (_lock)
        {
            _config = (written, enabled);
        }
        return enabled;
    }

    private void Set(ExtensionState state)
    {
        lock (_lock)
        {
            _state = state;
            _error = null;
        }
        Changed?.Invoke();
    }

    private void Fail(string error)
    {
        _logger.LogWarning("The player extension was not installed: {Error}", error);
        lock (_lock)
        {
            _state = ExtensionState.Failed;
            _error = error;
        }
        Changed?.Invoke();
    }
}
