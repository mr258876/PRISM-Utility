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
        var json = await File.ReadAllTextAsync(path, ct);
        var values = JsonConvert.DeserializeObject<Dictionary<string, string>>(json)
            ?? throw new InvalidDataException($"Expected a settings object in {path}.");
        return new LocalSettingsSnapshot(values);
    }

    public Task<T?> ReadSettingAsync<T>(string key)
    {
        lock (_values)
        {
            if (!_values.TryGetValue(key, out var json))
                return Task.FromResult<T?>(default);

            try
            {
                return Task.FromResult(JsonConvert.DeserializeObject<T>(json));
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
        lock (_values)
            _values[key] = JsonConvert.SerializeObject(value);
        return Task.CompletedTask;
    }
}
