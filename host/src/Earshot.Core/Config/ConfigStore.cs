using System.Text.Json;

namespace Earshot.Core.Config;

/// <summary>Loads and saves the config file. Every change goes through <see cref="Update"/>, which is thread-safe.</summary>
public sealed class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly Lock _lock = new();
    private readonly EarshotConfig _config;

    public ConfigStore(string path)
    {
        Path = path;
        _config = Load(path);
    }

    public string Path { get; }

    /// <summary>Raised after every saved change.</summary>
    public event Action? Changed;

    /// <summary>Reads something from the config under the lock.</summary>
    public T Read<T>(Func<EarshotConfig, T> read)
    {
        lock (_lock)
        {
            return read(_config);
        }
    }

    /// <summary>Changes the config and saves it.</summary>
    public void Update(Action<EarshotConfig> change)
    {
        lock (_lock)
        {
            change(_config);
            Save();
        }
        Changed?.Invoke();
    }

    private void Save()
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        // Write to a temporary file first, so a crash half way never leaves a broken config.
        var temporary = Path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(_config, JsonOptions));
        File.Move(temporary, Path, overwrite: true);
    }

    private static EarshotConfig Load(string path)
    {
        if (!File.Exists(path))
        {
            return new EarshotConfig();
        }
        try
        {
            return JsonSerializer.Deserialize<EarshotConfig>(File.ReadAllText(path), JsonOptions) ?? new EarshotConfig();
        }
        catch (JsonException)
        {
            // Keep the broken file for inspection and start with defaults.
            File.Move(path, path + ".bad", overwrite: true);
            return new EarshotConfig();
        }
    }
}
