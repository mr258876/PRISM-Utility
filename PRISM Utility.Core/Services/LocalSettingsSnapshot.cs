using Newtonsoft.Json;
using PRISM_Utility.Core.Contracts.Services;

namespace PRISM_Utility.Core.Services;

/// <summary>
/// A process-local copy of unpackaged PRISM settings. Migration writes stay in memory.
/// </summary>
public sealed class LocalSettingsSnapshot : ILocalSettingsService
{
    private readonly Dictionary<string, string> _values;

    public LocalSettingsSnapshot() : this(new Dictionary<string, string>()) { }

    private LocalSettingsSnapshot(Dictionary<string, string> values) => _values = values;

    public static async Task<LocalSettingsSnapshot> LoadAsync(string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var fullPath = Path.GetFullPath(path);
        var snapshot = await Task.Run(() => Load(new FileService(), fullPath, required: true), ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return snapshot;
    }

    internal static LocalSettingsSnapshot Load(IFileService files, string path, bool required)
    {
        var values = files.Read<Dictionary<string, string>>(Path.GetDirectoryName(path)!, Path.GetFileName(path));
        if (values is not null)
            return new LocalSettingsSnapshot(values);
        if (File.Exists(path))
            throw new InvalidDataException($"Expected a settings object in {path}.");
        if (required)
            throw new FileNotFoundException($"Settings file not found: {path}", path);
        return new LocalSettingsSnapshot();
    }

    public Task<T?> ReadSettingAsync<T>(string key)
        => Task.FromResult(ReadValue<T>(key));

    internal T? ReadValue<T>(string key)
    {
        lock (_values)
        {
            if (!_values.TryGetValue(key, out var json))
                return default;

            try
            {
                return JsonConvert.DeserializeObject<T>(json);
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException)
            {
                _readFailure ??= new InvalidDataException($"Invalid setting '{key}'.", ex);
                throw;
            }
        }
    }

    // Settings services can fall back to defaults after malformed input. Headless
    // callers can require a clean read before issuing commands to a physical device.
    private InvalidDataException? _readFailure;

    public void ThrowIfReadFailed()
    {
        lock (_values)
        {
            if (_readFailure is not null)
                throw _readFailure;
        }
    }

    public Task SaveSettingAsync<T>(string key, T value)
    {
        SetValue(key, value);
        return Task.CompletedTask;
    }

    internal void SetValue<T>(string key, T value)
    {
        lock (_values)
            _values[key] = JsonConvert.SerializeObject(value);
    }

    internal string Serialize()
    {
        lock (_values)
            return JsonConvert.SerializeObject(_values);
    }
}
