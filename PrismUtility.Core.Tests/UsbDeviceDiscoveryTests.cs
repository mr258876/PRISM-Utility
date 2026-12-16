using LibUsbDotNet.Main;
using PRISM_Utility.Core.Contracts.Models;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed class UsbDeviceDiscoveryTests
{
    [Fact]
    public async Task StrictRefresh_DistinguishesEnumerationFailureFromEmptySnapshotAndRecovers()
    {
        var failure = new InvalidOperationException("Driver unavailable");
        var attempts = 0;
        using var catalog = new UsbDeviceCatalog(() => (++attempts) switch
        {
            1 => Snapshot(new UsbDeviceDto("in", 0x1D50, 0x619C, 1, "Scanner IN")),
            2 or 3 => throw failure,
            _ => Snapshot()
        });

        await catalog.RefreshAsync(CancellationToken.None, throwOnFailure: true);
        await catalog.RefreshAsync(CancellationToken.None);
        Assert.Equal("in", Assert.Single(catalog.GetDevices()).Id);

        var error = await Assert.ThrowsAsync<IOException>(() => catalog.RefreshAsync(CancellationToken.None, throwOnFailure: true));
        Assert.Same(failure, error.InnerException);
        Assert.Equal("in", Assert.Single(catalog.GetDevices()).Id);

        await catalog.RefreshAsync(CancellationToken.None, throwOnFailure: true);
        Assert.Empty(catalog.GetDevices());
    }

    [Fact]
    public async Task CoalescedRefresh_ReportsFailureOnlyToStrictWaitersEvenWhenAnObserverThrows()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var unblock = new ManualResetEventSlim();
        var calls = 0;
        using var catalog = new UsbDeviceCatalog(() =>
        {
            if (Interlocked.Increment(ref calls) > 1)
                throw new IOException("Failed enumeration");
            started.SetResult();
            unblock.Wait(TimeSpan.FromSeconds(5));
            return Snapshot();
        });

        catalog.RequestRefresh();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        catalog.RequestRefresh(() => throw new InvalidOperationException("Observer failed"));
        var cli = catalog.RefreshAsync(CancellationToken.None, throwOnFailure: true);
        var gui = catalog.RefreshAsync(CancellationToken.None);
        unblock.Set();

        await gui.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAsync<IOException>(() => cli.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(2, calls);
    }

    private static UsbDeviceCatalogSnapshot Snapshot(params UsbDeviceDto[] devices)
        => new(new Dictionary<string, UsbRegistry>(), devices);
}
