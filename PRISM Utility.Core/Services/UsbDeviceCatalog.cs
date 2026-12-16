using LibUsbDotNet;
using LibUsbDotNet.Main;
using PRISM_Utility.Core.Contracts.Models;
using PRISM_Utility.Core.Contracts.Services;
using Windows.Devices.Enumeration;

internal sealed class UsbDeviceCatalog : IDisposable
{
    private readonly object _gate = new();
    private readonly object _refreshRequestGate = new();
    private readonly Func<UsbDeviceCatalogSnapshot> _readSnapshot;
    private readonly IPrismLogger? _logger;
    private DeviceWatcher? _watcher;
    private Dictionary<string, UsbRegistry> _byId = new();
    private List<UsbDeviceDto> _devices = new();
    private Action<Exception?>? _pendingRefreshCallbacks;
    private bool _refreshRunning;
    private int _disposed;

    public UsbDeviceCatalog(IPrismLogger? logger = null) : this(ReadUsbDeviceSnapshot, logger)
    {
    }

    internal UsbDeviceCatalog(Func<UsbDeviceCatalogSnapshot> readSnapshot, IPrismLogger? logger = null)
    {
        _readSnapshot = readSnapshot;
        _logger = logger;
    }

    public IReadOnlyList<UsbDeviceDto> GetDevices()
    {
        lock (_gate)
            return _devices.ToList();
    }

    internal async Task RefreshAsync(CancellationToken ct, bool throwOnFailure = false)
    {
        ct.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!QueueRefresh(error => completion.TrySetResult(error)))
            throw new ObjectDisposedException(nameof(UsbDeviceCatalog));

        var failure = await completion.Task.WaitAsync(ct).ConfigureAwait(false);
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (throwOnFailure && failure is not null)
            throw new IOException($"USB device enumeration failed: {failure.Message}", failure);
    }

    internal bool RequestRefresh(Action? onRefreshed = null)
        => QueueRefresh(_ =>
        {
            if (!IsDisposed)
                onRefreshed?.Invoke();
        });

    private bool QueueRefresh(Action<Exception?> onRefreshed)
    {
        lock (_refreshRequestGate)
        {
            if (IsDisposed)
                return false;
            _pendingRefreshCallbacks += onRefreshed;

            if (_refreshRunning)
                return true;

            _refreshRunning = true;
        }

        _ = Task.Run(RunRefreshLoop);
        return true;
    }

    private void RunRefreshLoop()
    {
        while (true)
        {
            Action<Exception?> callbacks;
            lock (_refreshRequestGate)
            {
                if (_pendingRefreshCallbacks is null)
                {
                    _refreshRunning = false;
                    return;
                }
                callbacks = _pendingRefreshCallbacks;
                _pendingRefreshCallbacks = null;
            }

            Exception? failure = null;
            try
            {
                ObjectDisposedException.ThrowIf(IsDisposed, this);
                var snapshot = _readSnapshot();
                lock (_gate)
                {
                    _byId = snapshot.Registries.ToDictionary(pair => pair.Key, pair => pair.Value);
                    _devices = snapshot.Devices.ToList();
                }
            }
            catch (Exception ex)
            {
                failure = ex;
                if (!IsDisposed)
                    _logger.TryLog(PrismLogLevel.Error, nameof(UsbDeviceCatalog), "Device refresh failed.", ex);
            }

            // A watch notification and an explicit refresh can share an enumeration.
            // Deliver its own failure to each waiter, independent of subsequent refreshes.
            foreach (Action<Exception?> callback in callbacks.GetInvocationList())
            {
                try
                {
                    callback(failure);
                }
                catch (Exception ex)
                {
                    _logger.TryLog(PrismLogLevel.Error, nameof(UsbDeviceCatalog), "Device refresh callback failed.", ex);
                }
            }
        }
    }

    public IReadOnlyList<UsbConfigDto> GetConfigs(string deviceId)
    {
        using var dev = OpenDevice(deviceId);
        return dev.Configs
            .Select(cfg => new UsbConfigDto(cfg.Descriptor.ConfigID, cfg.Descriptor.InterfaceCount, $"Config {cfg.Descriptor.ConfigID} (Interfaces: {cfg.Descriptor.InterfaceCount})"))
            .ToList();
    }

    public IReadOnlyList<UsbInterfaceDto> GetInterfaces(string deviceId, byte configId)
    {
        using var dev = OpenDevice(deviceId);
        var cfg = dev.Configs.FirstOrDefault(c => c.Descriptor.ConfigID == configId)
            ?? throw new InvalidOperationException("Config not found.");

        return cfg.InterfaceInfoList
            .Select(itf => new UsbInterfaceDto(itf.Descriptor.InterfaceID, itf.Descriptor.AlternateID, itf.Descriptor.EndpointCount, $"IF {itf.Descriptor.InterfaceID}, Alt {itf.Descriptor.AlternateID}, EPs {itf.Descriptor.EndpointCount}"))
            .ToList();
    }

    public IReadOnlyList<UsbEndpointDto> GetBulkInEndpoints(string deviceId, byte configId, byte interfaceId, byte altId)
        => GetEndpoints(deviceId, configId, interfaceId, altId, isIn: true);

    public IReadOnlyList<UsbEndpointDto> GetBulkOutEndpoints(string deviceId, byte configId, byte interfaceId, byte altId)
        => GetEndpoints(deviceId, configId, interfaceId, altId, isIn: false);

    public UsbRegistry GetRegistry(string deviceId)
    {
        lock (_gate)
        {
            if (_byId.TryGetValue(deviceId, out var reg))
                return reg;
        }

        throw new InvalidOperationException("Device not found (maybe removed).");
    }

    public void StartWatcher(Action onDeviceChanged)
    {
        if (_watcher != null)
            throw new InvalidOperationException("USB watcher is already running.");

        const string usbInterfaceGuid = "A5DCBF10-6530-11D2-901F-00C04FB951ED";
        var aqs = $"System.Devices.InterfaceClassGuid:=\"{{{usbInterfaceGuid}}}\"";

        _watcher = DeviceInformation.CreateWatcher(aqs, null, DeviceInformationKind.DeviceInterface);
        _watcher.Added += (_, __) => RequestRefresh(onDeviceChanged);
        _watcher.Removed += (_, __) => RequestRefresh(onDeviceChanged);
        _watcher.Updated += (_, __) => RequestRefresh(onDeviceChanged);
        _watcher.Start();
    }

    public void StopWatcher()
    {
        if (_watcher is null)
            return;

        try
        {
            _watcher.Stop();
        }
        catch (InvalidOperationException ex)
        {
            _logger.TryLog(PrismLogLevel.Warning, nameof(UsbDeviceCatalog), "Failed to stop USB watcher.", ex);
        }

        _watcher = null;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        StopWatcher();
    }

    private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    private static UsbDeviceCatalogSnapshot ReadUsbDeviceSnapshot()
    {
        var newById = new Dictionary<string, UsbRegistry>();
        var newList = new List<UsbDeviceDto>();

        foreach (UsbRegistry reg in UsbDevice.AllDevices)
        {
            var id = !string.IsNullOrWhiteSpace(reg.SymbolicName)
                ? reg.SymbolicName
                : $"{reg.Vid:X4}:{reg.Pid:X4}:{reg.Rev:X4}:{reg.FullName}";

            var friendly = reg[DevicePropertyType.FriendlyName] as string;
            var display = $"{reg.Vid:X4}:{reg.Pid:X4}:{reg.Rev:X4} {friendly ?? reg.FullName}";

            newById[id] = reg;
            newList.Add(new UsbDeviceDto(id, (ushort)reg.Vid, (ushort)reg.Pid, (ushort)reg.Rev, display));
        }

        return new UsbDeviceCatalogSnapshot(newById, newList);
    }

    private UsbDevice OpenDevice(string deviceId)
    {
        var reg = GetRegistry(deviceId);
        if (!reg.Open(out UsbDevice dev) || dev is null)
            throw new InvalidOperationException("Open device failed (driver/permission/device removed).");

        return dev;
    }

    private IReadOnlyList<UsbEndpointDto> GetEndpoints(string deviceId, byte configId, byte interfaceId, byte altId, bool isIn)
    {
        using var dev = OpenDevice(deviceId);
        var cfg = dev.Configs.FirstOrDefault(c => c.Descriptor.ConfigID == configId)
            ?? throw new InvalidOperationException("Config not found.");
        var itf = cfg.InterfaceInfoList.FirstOrDefault(i => i.Descriptor.InterfaceID == interfaceId && i.Descriptor.AlternateID == altId)
            ?? throw new InvalidOperationException("Interface not found.");

        return itf.EndpointInfoList
            .Select(ep => new UsbEndpointDto(
                ep.Descriptor.EndpointID,
                (ep.Descriptor.EndpointID & 0x80) != 0,
                ((EndpointType)(ep.Descriptor.Attributes & 0x03)).ToString(),
                ep.Descriptor.MaxPacketSize,
                $"{(((ep.Descriptor.EndpointID & 0x80) != 0) ? "IN" : "OUT")} 0x{ep.Descriptor.EndpointID:X2} {(EndpointType)(ep.Descriptor.Attributes & 0x03)} MaxPkt={ep.Descriptor.MaxPacketSize}"))
            .Where(ep => ep.IsIn == isIn && ep.TransferType == EndpointType.Bulk.ToString())
            .ToList();
    }
}

internal sealed record UsbDeviceCatalogSnapshot(
    IReadOnlyDictionary<string, UsbRegistry> Registries,
    IReadOnlyList<UsbDeviceDto> Devices);
