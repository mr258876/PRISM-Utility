using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Helpers;
using Windows.Storage;

namespace PRISM_Utility.Services;

internal sealed class MsixLocalSettingsService : ILocalSettingsService
{
    public async Task<T?> ReadSettingAsync<T>(string key)
        => ApplicationData.Current.LocalSettings.Values.TryGetValue(key, out var value)
            ? await Json.ToObjectAsync<T>((string)value)
            : default;

    public async Task SaveSettingAsync<T>(string key, T value)
        => ApplicationData.Current.LocalSettings.Values[key] = await Json.StringifyAsync(value);
}
