using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Earshot.Core.Config;
using Earshot.Core.Update;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Setup;

public enum UpdateState
{
    /// <summary>Only the installed copy updates itself: not a build from source, and not in safe mode.</summary>
    Off,
    Idle,
    Checking,
    UpToDate,
    Downloading,

    /// <summary>Downloaded and checked. It is installed as soon as nobody is listening.</summary>
    Ready,
    Installing,
    Failed,
}

public sealed record UpdateStatus(string Current, string? Latest, UpdateState State, string? Error, DateTimeOffset? LastCheck, bool Automatic);

/// <param name="Exe">The installed Earshot.exe, the file that is replaced.</param>
/// <param name="CanInstall">This process runs that file.</param>
/// <param name="Api">Where the GitHub API is.</param>
/// <param name="VersionOf">Reads the version written inside an exe.</param>
/// <param name="StartNew">Starts the new exe so that it takes over when this process ends. False if it could not.</param>
public sealed record UpdaterSetup(
    string Exe, bool CanInstall, Version Current, Uri Api, IReadOnlyList<string> Keys, Func<string, Version?> VersionOf, Func<string, bool> StartNew)
{
    public static readonly Uri GitHubApi = new("https://api.github.com/");

    public static Version? FileVersion(string path) =>
        Version.TryParse(FileVersionInfo.GetVersionInfo(path).FileVersion, out var version) ? version : null;

    /// <summary>The new process waits for this one to end before it starts its servers.</summary>
    public static bool Start(string exe)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(exe, ["--after-update", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)])
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(exe),
            });
            return process is not null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException)
        {
            return false;
        }
    }
}

/// <summary>
/// Keeps the installed copy up to date by itself. Every few hours it asks GitHub for the latest published version. If it is
/// newer, it downloads it next to the program and checks its signature and the version inside it. When nobody is listening
/// and the remote view is closed, it puts the new exe in place of this one, starts it and asks this process to end.
/// </summary>
public sealed class Updater : IAsyncDisposable
{
    public const string ExeAsset = "Earshot.exe";
    public const string SignatureAsset = "Earshot.exe.sig";

    private static readonly TimeSpan FirstCheck = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan CheckEvery = TimeSpan.FromHours(6);
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(30);
    private const long MaxDownloadBytes = 300L * 1024 * 1024;

    private readonly UpdaterSetup _setup;
    private readonly ConfigStore _config;
    private readonly Func<bool> _isIdle;
    private readonly TimeProvider _clock;
    private readonly ILogger _logger;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _busy = new(1);
    private readonly Lock _lock = new();
    private ITimer? _timer;
    private DateTimeOffset _nextCheck;
    private Version? _latest;
    private Version? _downloaded;
    private UpdateState _state;
    private string? _error;
    private DateTimeOffset? _lastCheck;

    /// <summary>The user asked for it, so it is installed even with automatic updates off.</summary>
    private bool _requested;

    public Updater(UpdaterSetup setup, ConfigStore config, Func<bool> isIdle, TimeProvider clock, ILogger logger)
    {
        _setup = setup;
        _config = config;
        _isIdle = isIdle;
        _clock = clock;
        _logger = logger;
        _state = setup.CanInstall ? UpdateState.Idle : UpdateState.Off;
        _http = new HttpClient { BaseAddress = setup.Api, Timeout = TimeSpan.FromMinutes(10) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Earshot-updater");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    /// <summary>Raised when the new version is in place and running: this process has to end now.</summary>
    public event Action? RestartRequested;

    public bool IsRestartRequested { get; private set; }

    public UpdateStatus Status
    {
        get
        {
            lock (_lock)
            {
                return new UpdateStatus(
                    ReleaseVersion.Normalize(_setup.Current).ToString(), _latest?.ToString(), _state, _error, _lastCheck, Automatic);
            }
        }
    }

    private bool Automatic => _config.Read(c => c.Updates.Automatic);

    public void Start()
    {
        if (!_setup.CanInstall)
        {
            return;
        }
        _nextCheck = _clock.GetUtcNow() + FirstCheck;
        _timer = _clock.CreateTimer(_ => _ = OnTickAsync(), null, Tick, Tick);
    }

    /// <summary>The button of the panel: looks now, and installs what it finds as soon as nobody is listening.</summary>
    public async Task<UpdateStatus> CheckNowAsync()
    {
        if (!_setup.CanInstall)
        {
            return Status;
        }
        _requested = true;
        await CheckAsync();
        await TryInstallAsync();
        return Status;
    }

    public async ValueTask DisposeAsync()
    {
        if (_timer is not null)
        {
            await _timer.DisposeAsync();
        }
        _http.Dispose();
    }

    /// <summary>The new version calls this when it has started well: the old exe is not needed any more.</summary>
    public static void RemoveOld(string exe)
    {
        for (var attempt = 0; attempt < 10 && File.Exists(exe + ".old"); attempt++)
        {
            try
            {
                File.Delete(exe + ".old");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(500); // the old process may still be ending
            }
        }
    }

    /// <summary>The new version could not start: the old one goes back to its place and starts again.</summary>
    public static bool RollBack(string exe)
    {
        if (!File.Exists(exe + ".old"))
        {
            return false;
        }
        try
        {
            File.Move(exe, exe + ".failed", overwrite: true);
            File.Move(exe + ".old", exe);
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) })?.Dispose();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private async Task OnTickAsync()
    {
        try
        {
            if (Automatic && _clock.GetUtcNow() >= _nextCheck)
            {
                _nextCheck = _clock.GetUtcNow() + CheckEvery;
                await CheckAsync();
            }
            await TryInstallAsync();
        }
        catch (Exception e)
        {
            // An exception in a timer would end the program.
            _logger.LogWarning("Update: {Message}", e.Message);
        }
    }

    internal async Task CheckAsync()
    {
        if (!await _busy.WaitAsync(0))
        {
            return;
        }
        try
        {
            Set(UpdateState.Checking);
            var repository = _config.Read(c => c.Updates.Repository);
            var release = await _http.GetFromJsonAsync<JsonElement>($"repos/{repository}/releases/latest");
            var latest = ReleaseVersion.Parse(release.TryGetProperty("tag_name", out var tag) ? tag.GetString() : null)
                ?? throw new InvalidDataException("The latest version has no number");
            lock (_lock)
            {
                _latest = latest;
                _lastCheck = _clock.GetUtcNow();
            }
            if (!ReleaseVersion.IsNewer(latest, _setup.Current))
            {
                Set(UpdateState.UpToDate);
                return;
            }
            if (latest == _downloaded && File.Exists(NewExe))
            {
                Set(UpdateState.Ready);
                return;
            }
            Set(UpdateState.Downloading);
            _logger.LogInformation("Downloading version {Version}", latest);
            // Into a file of its own, which becomes the new version only once it is checked: a download cut halfway must never
            // be taken for the version that was checked before.
            _downloaded = null;
            var signature = await _http.GetStringAsync(Asset(release, SignatureAsset));
            var part = NewExe + ".part";
            await DownloadAsync(Asset(release, ExeAsset), part);
            Verify(part, signature, latest);
            File.Move(part, NewExe, overwrite: true);
            _downloaded = latest;
            Set(UpdateState.Ready);
            _logger.LogInformation("Version {Version} is ready. It is installed when nobody is listening", latest);
        }
        catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound && _latest is null)
        {
            // No version published yet (or the repository is not public): there is nothing newer.
            lock (_lock)
            {
                _lastCheck = _clock.GetUtcNow();
            }
            Set(UpdateState.UpToDate);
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
    }

    internal async Task TryInstallAsync()
    {
        if (Status.State != UpdateState.Ready || !(Automatic || _requested) || !_isIdle() || !await _busy.WaitAsync(0))
        {
            return;
        }
        try
        {
            Set(UpdateState.Installing);
            _logger.LogInformation("Installing version {Version}", _downloaded);
            var old = _setup.Exe + ".old";
            File.Delete(old);
            File.Move(_setup.Exe, old);
            File.Move(NewExe, _setup.Exe);
            if (!_setup.StartNew(_setup.Exe))
            {
                File.Move(_setup.Exe, NewExe);
                File.Move(old, _setup.Exe);
                Fail("The new version could not be started");
                return;
            }
            IsRestartRequested = true;
            RestartRequested?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Fail(e.Message);
        }
        finally
        {
            _busy.Release();
        }
    }

    private string NewExe => _setup.Exe + ".new";

    private void Verify(string file, string signature, Version expected)
    {
        bool signed;
        using (var data = File.OpenRead(file))
        {
            signed = ReleaseSignature.Verify(data, signature, _setup.Keys);
        }
        var inside = _setup.VersionOf(file);
        if (!signed || inside is null || ReleaseVersion.Normalize(inside) != expected)
        {
            File.Delete(file);
            throw new InvalidDataException(signed
                ? "The version inside the download is not the published one"
                : "The signature of the download does not match: it was not installed");
        }
    }

    private async Task DownloadAsync(Uri url, string target)
    {
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxDownloadBytes)
        {
            throw new InvalidDataException("The download is too big");
        }
        await using var source = await response.Content.ReadAsStreamAsync();
        await using (var file = File.Create(target))
        {
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer)) > 0)
            {
                total += read;
                if (total > MaxDownloadBytes)
                {
                    throw new InvalidDataException("The download is too big");
                }
                await file.WriteAsync(buffer.AsMemory(0, read));
            }
        }
    }

    internal static Uri Asset(JsonElement release, string name)
    {
        if (release.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                if (asset.TryGetProperty("name", out var assetName) && assetName.GetString() == name
                    && asset.TryGetProperty("browser_download_url", out var url) && Uri.TryCreate(url.GetString(), UriKind.Absolute, out var uri)
                    && (uri.Scheme == Uri.UriSchemeHttps || uri.IsLoopback))
                {
                    return uri;
                }
            }
        }
        throw new InvalidDataException($"The latest version has no {name}");
    }

    private void Set(UpdateState state)
    {
        lock (_lock)
        {
            _state = state;
            if (state != UpdateState.Failed)
            {
                _error = null;
            }
        }
    }

    private void Fail(string error)
    {
        _logger.LogWarning("Update failed: {Error}", error);
        lock (_lock)
        {
            _state = UpdateState.Failed;
            _error = error;
        }
    }
}
