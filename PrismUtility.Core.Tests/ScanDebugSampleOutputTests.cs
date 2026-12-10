using PRISM_Utility.Core.Models;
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
        var draft = WhiteTestDraft(includeComposite: true).SwitchWhiteLightSource(WhiteLightSource.RgbComposite);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, draft, attachRuntimeBindings: true, connected: true,
            scanSession: session, sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true),
            illumination: new WhiteCaptureIllumination(), channelImages: images, previewPresenter: new StatusPreviewPresenter(succeed: true));
        var vm = harness.ViewModel;
        vm.IsPreviewEnabled = true;
        await harness.SelectChannelAsync("White");
        foreach (var channel in vm.AcquisitionChannels)
            channel.IsSelected = channel.Role == "White";
        await InvokeRunSingleScanAsync(vm, 1, CancellationToken.None);
        await harness.FlushAsync();
        var sourceA = vm.SampleOutputSourceText;
        if (showBaseline) vm.SetObservationBaselineCommand.Execute(null);
        else vm.ToggleObservationFreezeCommand.Execute(null);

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

        await vm.ExportDngCommand.ExecuteAsync(null);
        var sample = images.ExportedSample!.Value;
        Assert.Same(bytesA, sample.Bytes);
        Assert.Equal("White", sample.Role);
        Assert.Equal((ushort)60, sample.Exposure);
        Assert.Equal((ushort)200, sample.Profile!.BlackLevel);
        vm.CloseSampleOutput(owner);
        Assert.NotEqual(sourceA, vm.SampleOutputSourceText);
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
        await InvokeRunWorkflowScanAsync(vm, request);
        await harness.FlushAsync();
        await vm.ExportDngCommand.ExecuteAsync(null);
        Assert.Same(first, images.ExportedWorkflow);
        vm.CloseSampleOutput(owner);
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
