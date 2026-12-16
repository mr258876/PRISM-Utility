using LibUsbDotNet;
using PRISM_Utility.Core.Contracts.Models;
using PRISM_Utility.Core.Contracts.Services;

public class UsbService : IUsbService
{
    public event EventHandler? DevicesChanged;
    public event EventHandler<BulkInStateChangedEventArgs>? BulkInStateChanged;
    private readonly UsbDeviceCatalog _catalog;
    private readonly bool _watchDevices;

    public UsbService(IPrismLogger? logger = null, bool watchDevices = true)
    {
        _catalog = new UsbDeviceCatalog(logger);
        _watchDevices = watchDevices;
        if (watchDevices)
        {
            _catalog.StartWatcher(RaiseDevicesChanged);
            _catalog.RequestRefresh(RaiseDevicesChanged);
        }
    }

    public IReadOnlyList<UsbDeviceDto> GetDevices()
        => _catalog.GetDevices();

    public Task RefreshDevicesAsync(CancellationToken ct)
        // A one-shot host has no watcher to refresh a stale snapshot later.
        => _catalog.RefreshAsync(ct, throwOnFailure: !_watchDevices);

    public Task RefreshDevicesOrThrowAsync(CancellationToken ct)
        => _catalog.RefreshAsync(ct, throwOnFailure: true);

    public IReadOnlyList<UsbConfigDto> GetConfigs(string deviceId)
        => _catalog.GetConfigs(deviceId);

    public IReadOnlyList<UsbInterfaceDto> GetInterfaces(string deviceId, byte configId)
        => _catalog.GetInterfaces(deviceId, configId);

    public IReadOnlyList<UsbEndpointDto> GetBulkInEndpoints(string deviceId, byte configId, byte interfaceId, byte altId)
        => _catalog.GetBulkInEndpoints(deviceId, configId, interfaceId, altId);

    public IReadOnlyList<UsbEndpointDto> GetBulkOutEndpoints(string deviceId, byte configId, byte interfaceId, byte altId)
        => _catalog.GetBulkOutEndpoints(deviceId, configId, interfaceId, altId);

    public int? GetBulkInMaxTransferSize(string deviceId, byte configId, byte interfaceId, byte altId, byte endpointAddress)
    {
        using var session = new UsbBulkDuplexSession(_catalog.GetRegistry(deviceId), configId, interfaceId, altId, endpointAddress, null);
        return session.GetBulkInMaxTransferSize();
    }

    public async Task StartBulkInAsync(string deviceId, byte configId, byte interfaceId, byte altId, byte endpointAddress, int bufferSize, IProgress<(int transferred, byte[] data)> progress, CancellationToken ct)
    {
        using var session = OpenBulkDuplexSession(deviceId, configId, interfaceId, altId, endpointAddress, null);
        await RunBulkInLoopAsync(session, bufferSize, progress, state => RaiseBulkInStatus(state), ct);
    }

    internal static async Task RunBulkInLoopAsync(
        IUsbBulkDuplexSession session,
        int bufferSize,
        IProgress<(int transferred, byte[] data)> progress,
        Action<BulkInState> onStateChanged,
        CancellationToken ct)
    {
        onStateChanged(BulkInState.Starting);

        try
        {
            await Task.Run(() =>
            {
                onStateChanged(BulkInState.Running);

                while (!ct.IsCancellationRequested)
                {
                    var chunk = session.ReadBulkInOnceAsync(bufferSize, 2000, ct).GetAwaiter().GetResult();
                    if (chunk.transferred > 0)
                        progress.Report(chunk);
                }

                onStateChanged(BulkInState.Stopping);
            }, ct);
        }
        catch (OperationCanceledException)
        {
            onStateChanged(BulkInState.Stopping);
        }
        finally
        {
            onStateChanged(BulkInState.Stopped);
        }
    }

    public async Task<int> SendBulkOutAsync(string deviceId, byte configId, byte interfaceId, byte altId, byte endpointAddress, byte[] data, CancellationToken ct)
    {
        if (data.Length == 0)
            return 0;

        using var session = OpenBulkDuplexSession(deviceId, configId, interfaceId, altId, null, endpointAddress);
        return await session.WriteBulkOutAsync(data, 3000, ct);
    }

    public async Task<byte[]> ReadBulkInExactAsync(string deviceId, byte configId, byte interfaceId, byte altId, byte endpointAddress, int expectedBytes, int timeoutMs, CancellationToken ct)
    {
        using var session = OpenBulkDuplexSession(deviceId, configId, interfaceId, altId, endpointAddress, null);
        return await session.ReadBulkInExactAsync(expectedBytes, timeoutMs, ct);
    }

    public IUsbBulkDuplexSession OpenBulkDuplexSession(string deviceId, byte configId, byte interfaceId, byte altId, byte? inEndpointAddress, byte? outEndpointAddress)
    {
        if (inEndpointAddress is null && outEndpointAddress is null)
            throw new ArgumentException("At least one endpoint must be provided.");

        return new UsbBulkDuplexSession(_catalog.GetRegistry(deviceId), configId, interfaceId, altId, inEndpointAddress, outEndpointAddress);
    }

    private void RaiseBulkInStatus(BulkInState state, string? err = null)
        => BulkInStateChanged?.Invoke(this, new BulkInStateChangedEventArgs(state, err));

    private void RaiseDevicesChanged()
        => DevicesChanged?.Invoke(this, EventArgs.Empty);

    public void StartUsbWatcher(Action onDeviceChanged)
        => _catalog.StartWatcher(onDeviceChanged);

    public void StopUsbWatcher()
        => _catalog.StopWatcher();
    public void Dispose()
    {
        _catalog.Dispose();
    }
}
