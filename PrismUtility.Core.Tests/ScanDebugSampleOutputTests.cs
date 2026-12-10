using System.Reflection;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Helpers;
using PRISM_Utility.ViewModels;
using Windows.Storage;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed partial class ScanDebugCalibrationStatusTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SampleOutput_KeepsDisplayedBaselineOrFreezeWhenLatestChannelChanges(bool showBaseline)
    {
        var bytesA = new byte[ScanDebugConstants.BytesPerLine];
        var bytesB = new byte[ScanDebugConstants.BytesPerLine];
        bytesA[0] = 3;
        bytesB[0] = 19;
        var frames = new Queue<byte[]>([bytesA, bytesB]);
        var session = new StatusSession(isConnected: true, startScan: (_, _, _) =>
            Task.FromResult(new ScanStartResult(true, "sampled", frames.Dequeue())));
        var images = new StatusChannelImages { PickSampleOutputFolder = async () =>
            await StorageFolder.GetFolderFromPathAsync(Path.TrimEndingDirectorySeparator(Path.GetTempPath())) };
        var originalGeometry = images.DngGeometry;
        var draft = WhiteTestDraft(includeComposite: true).SwitchWhiteLightSource(WhiteLightSource.RgbComposite);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, draft, attachRuntimeBindings: true, connected: true,
            scanSession: session, sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true),
            illumination: new WhiteCaptureIllumination(), channelImages: images, previewPresenter: new StatusPreviewPresenter(succeed: true));
        var vm = harness.ViewModel;
        vm.IsPreviewEnabled = true;
        await harness.SelectChannelAsync("White");
        foreach (var channel in vm.AcquisitionChannels)
            channel.IsSelected = channel.Role == "White";
        var beforeCapture = DateTimeOffset.UtcNow;
        await InvokeRunSingleScanAsync(vm, 1, CancellationToken.None);
        await harness.FlushAsync();
        var afterCapture = DateTimeOffset.UtcNow;
        var sourceA = vm.SampleOutputSourceText;
        if (showBaseline) vm.SetObservationBaselineCommand.Execute(null);
        else vm.ToggleObservationFreezeCommand.Execute(null);

        images.DngGeometry = new(new(350, 870), [new(200, 250)]);
        await harness.SelectChannelAsync("Red");
        foreach (var channel in vm.AcquisitionChannels)
            channel.IsSelected = channel.Role == "Red";
        await InvokeRunSingleScanAsync(vm, 1, CancellationToken.None);
        await harness.FlushAsync();
        if (showBaseline) vm.ToggleObservationBaselineCommand.Execute(null);
        var owner = new object();
        vm.OpenSampleOutput(owner);
        Assert.Equal(sourceA, vm.SampleOutputSourceText);
        if (showBaseline) vm.ToggleObservationBaselineCommand.Execute(null);
        else vm.ToggleObservationFreezeCommand.Execute(null);
        Assert.True(vm.ExportDngCommand.CanExecute(null));

        await ExportPinnedSampleAsync(vm);
        var sample = images.ExportedSample!.Value;
        Assert.Same(bytesA, sample.Bytes);
        Assert.Equal("White", sample.Role);
        Assert.Equal((ushort)60, sample.Exposure);
        Assert.Equal((ushort)200, sample.Profile!.BlackLevel);
        var metadata = images.ExportedMetadata!;
        Assert.Equal(WhiteLightSource.RgbComposite, metadata.WhiteLightSource);
        Assert.Equal(originalGeometry.ActiveRange, metadata.Geometry.ActiveRange);
        Assert.Equal(originalGeometry.MaskedBlackRanges, metadata.Geometry.MaskedBlackRanges);
        Assert.InRange(metadata.CaptureTime, beforeCapture, afterCapture);
        vm.CloseSampleOutput(owner);
        Assert.NotEqual(sourceA, vm.SampleOutputSourceText);
    }

    [Fact]
    public async Task SampleOutput_ContinuousBaselineAndLatestReuseTheirOwnCompletedRawBuffers()
    {
        var first = new byte[ScanDebugConstants.BytesPerLine];
        var second = new byte[first.Length];
        first[0] = 5;
        second[0] = 12;
        using var stop = new CancellationTokenSource();
        ScanDebugViewModel? vm = null;
        var count = 0;
        var session = new StatusSession(isConnected: true, startScan: (_, _, _) =>
        {
            if (++count == 1)
                return Task.FromResult(new ScanStartResult(true, "A", first));
            vm!.SetObservationBaselineCommand.Execute(null);
            stop.Cancel();
            return Task.FromResult(new ScanStartResult(true, "B", second));
        });
        var images = new StatusChannelImages { PickSampleOutputFolder = async () =>
            await StorageFolder.GetFolderFromPathAsync(Path.TrimEndingDirectorySeparator(Path.GetTempPath())) };
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: true, connected: true,
            scanSession: session, sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true),
            channelImages: images, previewPresenter: new StatusPreviewPresenter(succeed: true));
        vm = harness.ViewModel;
        vm.IsPreviewEnabled = true;
        var loop = typeof(ScanDebugViewModel).GetMethod("RunContinuousScanLoopAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)loop.Invoke(vm, [1, stop.Token])!;
        await harness.FlushAsync();

        Assert.Equal(2, count);
        Assert.True(vm.HasObservationBaseline);
        var owner = new object();
        vm.OpenSampleOutput(owner);
        await ExportPinnedSampleAsync(vm);
        Assert.Same(second, images.ExportedSample!.Value.Bytes);
        vm.CloseSampleOutput(owner);
        vm.ToggleObservationBaselineCommand.Execute(null);
        vm.OpenSampleOutput(owner);
        await ExportPinnedSampleAsync(vm);
        Assert.Same(first, images.ExportedSample!.Value.Bytes);
        Assert.Equal(5, first[0]);
        vm.CloseSampleOutput(owner);
    }

    [Fact]
    public async Task SampleOutput_UncontrolledWhiteTrialKeepsItsSourceAndRawLevelsWhenExported()
    {
        var parameters = WhiteTestProfile(55, 100, 3000).Parameters;
        var pixels = new byte[ScanDebugConstants.BytesPerLine];
        var request = new ScanWorkflowRequest(1, false, [0, 0, 0, 0], ["White", "Unused", "Unused", "Unused"],
            [parameters, parameters, parameters, parameters], 0, 0, true, false, parameters.ExposureTicks, parameters.SysClockKhz,
            EnableMotorTransport: false, EnableLedAutoControl: false);
        var now = DateTimeOffset.UtcNow;
        var pass = new ScanPassCapture(1, 0, true, 1, 0, pixels)
        {
            Provenance = new(Guid.NewGuid(), "White", null, null, parameters, 1, 1, now, now, 1) { IlluminationUncontrolled = true }
        };
        var result = new ScanWorkflowResult(1, [pass], 0, 0, parameters.ExposureTicks, parameters.SysClockKhz);
        var images = new StatusChannelImages { PickSampleOutputFolder = async () =>
            await StorageFolder.GetFolderFromPathAsync(Path.TrimEndingDirectorySeparator(Path.GetTempPath())) };
        var draft = WhiteTestDraft(includeComposite: true).SwitchWhiteLightSource(WhiteLightSource.RgbComposite);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, draft, connected: true,
            workflow: new StatusWorkflow((_, _, _) => Task.FromResult(result)), channelImages: images,
            previewPresenter: new StatusPreviewPresenter(succeed: true));
        var vm = harness.ViewModel;
        vm.IsPreviewEnabled = true;
        await harness.SelectChannelAsync("White");
        await InvokeRunWorkflowScanAsync(vm, request);
        await harness.FlushAsync();
        var source = "Prototype_TrialUncontrolledIllumination".GetLocalizedOrFallback("Uncontrolled lighting");
        Assert.Contains(source, vm.ObservationFullSourceText);
        Assert.Contains(source, vm.SampleOutputSourceText);

        var owner = new object();
        vm.OpenSampleOutput(owner);
        await harness.SelectChannelAsync("Red");
        await ExportPinnedSampleAsync(vm);
        Assert.True(images.ExportedMetadata!.IlluminationUncontrolled);
        Assert.Null(images.ExportedMetadata.WhiteLightSource);
        var sample = images.ExportedSample!.Value;
        Assert.Equal("White", sample.Role);
        Assert.Equal(parameters.ExposureTicks, sample.Exposure);
        Assert.Same(pixels, sample.Bytes);
        Assert.Null(sample.Profile);
        vm.CloseSampleOutput(owner);
    }

    [Fact]
    public async Task SampleOutput_KeepsAllWorkflowPassesWhilePanelRemainsOpen()
    {
        var profile = WhiteTestProfile(55, 100, 3000).Parameters;
        var request = new ScanWorkflowRequest(1, false, [0, 1, 2, 3], ["Red", "Green", "Unused", "Unused"],
            [profile, profile, profile, profile], 0, 0, true, false, profile.ExposureTicks, profile.SysClockKhz);
        var first = new ScanWorkflowResult(1,
            [new ScanPassCapture(1, 0, true, 1, 0, [3]), new ScanPassCapture(2, 1, true, 1, 0, [7])],
            0, 0, profile.ExposureTicks, profile.SysClockKhz);
        var second = first with { Passes = [first.Passes[0] with { ImageBytes = [9] }, first.Passes[1] with { ImageBytes = [11] }] };
        var runs = new Queue<ScanWorkflowResult>([first, second]);
        var images = new StatusChannelImages(succeed: true) { PickSampleOutputFolder = async () =>
            await StorageFolder.GetFolderFromPathAsync(Path.TrimEndingDirectorySeparator(Path.GetTempPath())) };
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            workflow: new StatusWorkflow((_, _, _) => Task.FromResult(runs.Dequeue())), channelImages: images);
        var vm = harness.ViewModel;
        vm.IsPreviewEnabled = true;
        await InvokeRunWorkflowScanAsync(vm, request);
        await harness.FlushAsync();
        var owner = new object();
        vm.OpenSampleOutput(owner);
        var originalGeometry = images.DngGeometry;
        images.DngGeometry = new(new(400, 950), [new(150, 185)]);
        await InvokeRunWorkflowScanAsync(vm, request);
        await harness.FlushAsync();
        await ExportPinnedSampleAsync(vm);
        Assert.Same(first, images.ExportedWorkflow);
        Assert.Equal(originalGeometry.ActiveRange, images.ExportedMetadata!.Geometry.ActiveRange);
        Assert.Equal(originalGeometry.MaskedBlackRanges, images.ExportedMetadata.Geometry.MaskedBlackRanges);
        vm.CloseSampleOutput(owner);
    }

    private static async Task ExportPinnedSampleAsync(ScanDebugViewModel vm)
    {
        if (OperatingSystem.IsWindows())
        {
            await vm.ExportDngCommand.ExecuteAsync(null);
            return;
        }

        // The native folder picker is Windows-only. The recording writer accepts an unused folder
        // so the same pinned-source dispatch can run without WinRT on the managed test host.
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(ScanDebugViewModel);
        var source = type.GetProperty("SelectedSampleOutput", flags)!.GetValue(vm);
        var write = type.GetMethod("WriteSampleDngAsync", flags)!;
        await (Task)write.Invoke(vm, [null, source, vm.SelectedDebugDngExportMode, CancellationToken.None])!;
    }

    [Fact]
    public async Task SampleOutput_EmptyPanelDoesNotSilentlyAdoptNewCapture()
    {
        var session = new StatusSession(isConnected: true, startScan: (_, _, _) =>
            Task.FromResult(new ScanStartResult(true, "sampled", new byte[ScanDebugConstants.BytesPerLine])));
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: true, connected: true,
            scanSession: session, sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));
        var vm = harness.ViewModel;
        var owner = new object();
        vm.OpenSampleOutput(owner);
        await InvokeRunSingleScanAsync(vm, 1, CancellationToken.None);
        await harness.FlushAsync();
        Assert.False(vm.ExportDngCommand.CanExecute(null));
        vm.CloseSampleOutput(owner);
        vm.OpenSampleOutput(owner);
        Assert.True(vm.ExportDngCommand.CanExecute(null));
    }
}
