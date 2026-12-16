using System.Security.Cryptography;
using System.Text;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;

namespace PRISM_Utility.Core.Services;

/// <summary>Durable unpackaged settings, with one serialized JSON string per key.</summary>
public sealed class JsonLocalSettingsService : ILocalSettingsService
{
    private readonly IFileService _files;
    private readonly IAtomicFileWriter _writer;
    private readonly string _path;
    private readonly string _mutexName;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public JsonLocalSettingsService(IFileService files, IAtomicFileWriter writer, LocalSettingsOptions options)
    {
        _files = files;
        _writer = writer;
        _path = Path.GetFullPath(ApplicationDataPathResolver.Resolve(
            options.ApplicationDataFolder, options.LocalSettingsFile).LocalSettingsPath);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(_path.ToUpperInvariant()));
        _mutexName = @"Global\PRISM.LocalSettings." + Convert.ToHexString(hash);
    }

    public async Task<T?> ReadSettingAsync<T>(string key)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() => LocalSettingsSnapshot.Load(_files, _path, required: false)
                .ReadValue<T>(key)).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveSettingAsync<T>(string key, T value)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(() => SaveUnderMutex(key, value)).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    // A named mutex is thread-affine. Acquire and release it on the same worker.
    private void SaveUnderMutex<T>(string key, T value)
    {
        using var mutex = new Mutex(false, _mutexName);
        try
        {
            if (!mutex.WaitOne(TimeSpan.FromSeconds(10)))
                throw new IOException($"Timed out waiting to update settings at '{_path}'.");
        }
        catch (AbandonedMutexException)
        {
            // This thread now owns the mutex. Reload the last atomically published document.
        }

        try
        {
            // Never publish speculative values to a cache. A failed write leaves readers
            // on the durable version and other processes' settings survive the merge.
            var latest = LocalSettingsSnapshot.Load(_files, _path, required: false);
            latest.SetValue(key, value);
            _writer.Write(Path.GetDirectoryName(_path)!, Path.GetFileName(_path), latest.Serialize());
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }
}
