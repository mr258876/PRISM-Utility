using System.Reflection;
using PRISM_Utility.Core.Contracts.Models;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed class ScannerProcessLockTests
{
    private readonly string _name = $@"Global\PRISM.Tests.{Guid.NewGuid():N}";

    private UsbUsageCoordinator CreateCoordinator() => new(new ScannerProcessLock(_name));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IndependentHosts_RejectCompetingConnectionUntilDisconnectOrShutdown(bool shutdown)
    {
        var first = CreateCoordinator();
        var second = CreateCoordinator();
        await using var gui = new ScannerDeviceSessionManager(new ScanWorkflowSessionCoordinatorTests.FakeScanSessionServiceFactory(), first);
        await using var cli = new ScannerDeviceSessionManager(new ScanWorkflowSessionCoordinatorTests.FakeScanSessionServiceFactory(), second);
        var debug = new ScanDebugSessionCoordinator(first, gui);
        var workflow = new ScanWorkflowSessionCoordinator(second, cli);

        Assert.True((await debug.ConnectAsync(CancellationToken.None)).Success);
        var blocked = await workflow.ConnectAsync(CancellationToken.None);

        Assert.False(blocked.Success);
        Assert.Equal(ScannerProcessLock.BusyMessage, blocked.Message);
        Assert.Null(second.ActiveLease);
        Assert.False(workflow.HasConnectedSession);
        var released = await Task.Run(() => shutdown
            ? gui.ShutdownAsync(CancellationToken.None)
            : debug.DisconnectAsync(CancellationToken.None));
        Assert.True(released.Success);
        Assert.True((await workflow.ConnectAsync(CancellationToken.None)).Success);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedConnect_ReleasesOwnershipBeforeReturning(bool throwDuringRefresh)
    {
        var usb = DispatchProxy.Create<IUsbService, EmptyUsb>();
        ((EmptyUsb)usb).ThrowDuringRefresh = throwDuringRefresh;
        var factory = new ScanSessionServiceFactory(usb, new ScanTransferSettingsService(new Set003RecordingLocalSettings()));
        var first = CreateCoordinator();
        await using var manager = new ScannerDeviceSessionManager(factory, first);
        var workflow = new ScanWorkflowSessionCoordinator(first, manager);

        var result = await workflow.ConnectAsync(CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains(throwDuringRefresh ? "Enumeration failed" : "not detected", result.Message);
        Assert.Null(first.ActiveLease);
        var retry = await CreateCoordinator().TryAcquireLeaseAsync("cli", UsbUsageOwnerType.Scanner, "Connect");
        await using var lease = retry.Lease;
        Assert.True(retry.Success);
    }

    [Fact]
    public async Task RawUsbLease_HoldsNamedHandleAcrossObserverFailureAndRejectsStaleRelease()
    {
        var first = CreateCoordinator();
        first.ActiveLeaseChanged += (_, _) => throw new InvalidOperationException("Observer failed");
        var result = await first.TryAcquireLeaseAsync("raw", UsbUsageOwnerType.RawUsb, "Bulk IN");
        await using var lease = result.Lease;
        Assert.True(result.Success);

        Assert.False(await first.ReleaseAsync(Guid.NewGuid()));
        var blocked = await CreateCoordinator().TryAcquireLeaseAsync("scan", UsbUsageOwnerType.Scanner, "Connect");
        Assert.Equal(ScannerProcessLock.BusyMessage, blocked.Message);
        Assert.True(await first.ForceReleaseAsync("raw", UsbUsageOwnerType.RawUsb));

        var retry = await CreateCoordinator().TryAcquireLeaseAsync("scan", UsbUsageOwnerType.Scanner, "Connect");
        await using var acquired = retry.Lease;
        Assert.True(retry.Success);
    }

    public class EmptyUsb : DispatchProxy
    {
        public bool ThrowDuringRefresh { get; set; }

        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "add_DevicesChanged" or "remove_DevicesChanged" => null,
            nameof(IUsbService.GetDevices) => Array.Empty<UsbDeviceDto>(),
            nameof(IUsbService.RefreshDevicesAsync) when ThrowDuringRefresh => throw new InvalidOperationException("Enumeration failed"),
            nameof(IUsbService.RefreshDevicesAsync) => Task.CompletedTask,
            _ => throw new NotSupportedException(method?.Name)
        };
    }
}
