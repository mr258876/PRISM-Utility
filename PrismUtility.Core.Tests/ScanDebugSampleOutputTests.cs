using System.Reflection;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Helpers;
using PRISM_Utility.ViewModels;
using Windows.Storage;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed partial class ScanDebugCalibrationStatusTests
{
    [Fact]
    public async Task SampleOutput_NoCaptureUsesSourceLineAndKeepsBusyExplanation()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var vm = harness.ViewModel;
        Assert.False(vm.ExportDngCommand.CanExecute(null));
        Assert.Equal("ScanDebug_SampleOutputUnavailable".GetLocalizedOrFallback("No complete capture available."), vm.SampleOutputSourceText);
        Assert.Empty(vm.ExportDngDisabledReasonText);

        vm.IsRunning = true;
        Assert.Equal("ScanDebug_DisabledReasonScanRunning".GetLocalized(), vm.ExportDngDisabledReasonText);
        vm.IsRunning = false;
        Assert.Empty(vm.ExportDngDisabledReasonText);
    }

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, true)]
    public async Task SampleOutput_TrialCommandRefreshesBoundSourceAndExportsEachCompletedCapture(
        bool previewEnabled, bool secondRenderSucceeds, bool skipIllumination)
    {
        var first = SampleRow(3);
        var second = SampleRow(19);
        var frames = new Queue<byte[]>([first, second]);
        var passes = new List<ScanPassCapture>();
        var workflow = new StatusWorkflow((request, _, _) =>
        {
            var parameters = request.PassParameterProfiles[0];
            var now = DateTimeOffset.UtcNow;
            var pass = new ScanPassCapture(1, 0, true, request.Rows, 0, frames.Dequeue())
            {
                Provenance = new(Guid.NewGuid(), request.PassChannelRoles[0],
                    request.EnableLedAutoControl ? (byte)0 : null, request.EnableLedAutoControl ? request.LedLevels[0] : null,
                    parameters, request.Rows, request.Rows, now, now, passes.Count + 1)
                    { IlluminationUncontrolled = !request.EnableLedAutoControl }
            };
            passes.Add(pass);
            return Task.FromResult(new ScanWorkflowResult(request.Rows, [pass], 0, 0, parameters.ExposureTicks, parameters.SysClockKhz));
        });
        var images = new StatusChannelImages();
        // The next trial validates the calibration ROIs against the previous preview's width.
        var preview = new StatusPreviewPresenter(succeed: true) { PreviewWidth = ScanDebugConstants.DecodedPixelsPerLine };
        var harness = await CreatePrototypeTrialHarnessAsync(workflow, images, preview);
        var vm = harness.ViewModel;
        if (skipIllumination)
        {
            await harness.SelectChannelAsync("Green");
            await SetValidParameterInputsAsync(harness, "48");
            InvokeSetDeviceTimingState(vm, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));
            vm.TrialSkipIllumination = true;
        }
        vm.IsPreviewEnabled = previewEnabled;
        vm.TrialRows = "1";
        var sources = ObserveSampleOutputSources(vm);
        Assert.False(vm.ExportDngCommand.CanExecute(null));

        await RunTrialSampleAsync(harness);
        var firstCapture = Assert.Single(passes).Provenance!;
        Assert.Equal(previewEnabled, vm.HasObservationSample);
        if (previewEnabled)
            Assert.Same(first, preview.RenderedBuffers.Last());
        Assert.Contains(firstCapture.CaptureId.ToString("N")[..8], vm.SampleOutputSourceText);
        Assert.Contains(vm.SampleOutputSourceText, sources);
        await ExportSampleAsync(vm, images);
        Assert.Same(first, images.ExportedSample!.Value.Bytes);
        Assert.Equal(firstCapture.SubmittedParameters.ExposureTicks, images.ExportedSample.Value.Exposure);

        sources.Clear();
        vm.ExposureMicroseconds = "1200";
        var secondGeometry = new ScanDngGeometrySettings(new(400, 950), [new(150, 185)]);
        images.DngGeometry = secondGeometry;
        await harness.FlushAsync();
        preview.Succeed = secondRenderSucceeds;
        await RunTrialSampleAsync(harness);
        Assert.Equal(2, passes.Count);
        Assert.Equal(previewEnabled && secondRenderSucceeds, vm.HasObservationSample);
        if (previewEnabled)
            Assert.Same(second, preview.RenderedBuffers.Last());
        var secondCapture = passes[1].Provenance!;
        Assert.NotEqual(firstCapture.SubmittedParameters.ExposureTicks, secondCapture.SubmittedParameters.ExposureTicks);
        Assert.Contains(secondCapture.CaptureId.ToString("N")[..8], vm.SampleOutputSourceText);
        Assert.Contains(vm.SampleOutputSourceText, sources);

        // Edits after acquisition must not replace the parameters captured with the second frame.
        vm.ExposureMicroseconds = "1300";
        images.DngGeometry = ScanDngGeometrySettings.CreateDefault();
        await harness.FlushAsync();
        await ExportSampleAsync(vm, images);
        var exported = images.ExportedSample!.Value;
        Assert.Same(second, exported.Bytes);
        Assert.Equal(19, exported.Bytes[SamplePixelByteOffset]);
        Assert.Equal(skipIllumination ? "Green" : "Red", exported.Role);
        Assert.Equal(secondCapture.SubmittedParameters.ExposureTicks, exported.Exposure);
        if (skipIllumination)
            Assert.Null(exported.Profile);
        else
            Assert.Equal(secondCapture.SubmittedParameters, exported.Profile!.Parameters);
        Assert.Equal(skipIllumination, images.ExportedMetadata!.IlluminationUncontrolled);
        Assert.Equal(secondCapture.RequestedAtUtc, images.ExportedMetadata!.CaptureTime);
        Assert.Equal(secondGeometry.ActiveRange, images.ExportedMetadata.Geometry.ActiveRange);
        Assert.Equal(secondGeometry.MaskedBlackRanges, images.ExportedMetadata.Geometry.MaskedBlackRanges);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SampleOutput_ExportKeepsBaselineOrFreezeUntilFolderPickerCompletesThenFollowsLatest(bool showBaseline)
    {
        var bytesA = SampleRow(3);
        var bytesB = SampleRow(19);
        var frames = new Queue<byte[]>([bytesA, bytesB]);
        var session = new StatusSession(isConnected: true, startScan: (_, _, _) =>
            Task.FromResult(new ScanStartResult(true, "sampled", frames.Dequeue())));
        var images = new StatusChannelImages();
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
        Assert.Equal(sourceA, vm.SampleOutputSourceText);
        var sources = ObserveSampleOutputSources(vm);
        await ExportSampleAsync(vm, images, whileChoosingFolder: () =>
        {
            if (showBaseline) vm.ToggleObservationBaselineCommand.Execute(null);
            else vm.ToggleObservationFreezeCommand.Execute(null);
            Assert.True(vm.IsObservationLive);
            Assert.Equal(sourceA, vm.SampleOutputSourceText);
            sources.Clear();
        });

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
        Assert.NotEqual(sourceA, vm.SampleOutputSourceText);
        Assert.Contains(vm.SampleOutputSourceText, sources);
        await ExportSampleAsync(vm, images);
        Assert.Same(bytesB, images.ExportedSample!.Value.Bytes);
        Assert.Equal("Red", images.ExportedSample.Value.Role);
        Assert.Equal(images.DngGeometry.ActiveRange, images.ExportedMetadata!.Geometry.ActiveRange);
    }

    [Fact]
    public async Task SampleOutput_ContinuousBaselineAndLatestReuseTheirOwnCompletedRawBuffers()
    {
        var first = SampleRow(5);
        var second = SampleRow(12);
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
        var images = new StatusChannelImages();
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
        await ExportSampleAsync(vm, images);
        Assert.Same(second, images.ExportedSample!.Value.Bytes);
        vm.ToggleObservationBaselineCommand.Execute(null);
        await ExportSampleAsync(vm, images);
        Assert.Same(first, images.ExportedSample!.Value.Bytes);
        Assert.Equal(5, first[SamplePixelByteOffset]);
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
        var images = new StatusChannelImages();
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

        await harness.SelectChannelAsync("Red");
        await ExportSampleAsync(vm, images);
        Assert.True(images.ExportedMetadata!.IlluminationUncontrolled);
        Assert.Null(images.ExportedMetadata.WhiteLightSource);
        var sample = images.ExportedSample!.Value;
        Assert.Equal("White", sample.Role);
        Assert.Equal(parameters.ExposureTicks, sample.Exposure);
        Assert.Same(pixels, sample.Bytes);
        Assert.Null(sample.Profile);
    }

    [Fact]
    public async Task SampleOutput_ReplacesAllWorkflowPassesAndMetadataOnNextCapture()
    {
        var frames = new Queue<(byte[] Red, byte[] Blue)>([(SampleRow(3), SampleRow(7)), (SampleRow(9), SampleRow(11))]);
        var workflow = new StatusWorkflow((request, _, _) =>
        {
            var (red, blue) = frames.Dequeue();
            return Task.FromResult(new ScanWorkflowResult(request.Rows,
                [new ScanPassCapture(1, 0, true, request.Rows, 0, red), new ScanPassCapture(2, 2, true, request.Rows, 0, blue)],
                0, 0, request.ExposureTicks, request.SysClockKhz));
        });
        var images = new StatusChannelImages(succeed: true) { PreviewWidth = ScanDebugConstants.DecodedPixelsPerLine };
        var harness = await CreatePrototypeTrialHarnessAsync(workflow, images);
        var vm = harness.ViewModel;
        vm.IsPreviewEnabled = true;
        vm.TrialRows = "1";
        vm.TrialTargetModeIndex = 1;
        foreach (var channel in vm.TrialChannels)
            channel.IsSelected = channel.Role is "Red" or "Blue";

        await RunTrialSampleAsync(harness);
        await ExportSampleAsync(vm, images);
        Assert.Collection(images.ExportedWorkflow!.Passes,
            pass => Assert.Equal(3, pass.ImageBytes[SamplePixelByteOffset]),
            pass => Assert.Equal(7, pass.ImageBytes[SamplePixelByteOffset]));

        images.DngGeometry = new(new(400, 950), [new(150, 185)]);
        await RunTrialSampleAsync(harness);
        Assert.Equal(2, workflow.ExecuteCount);
        await ExportSampleAsync(vm, images);
        Assert.Collection(images.ExportedWorkflow!.Passes,
            pass => Assert.Equal(9, pass.ImageBytes[SamplePixelByteOffset]),
            pass => Assert.Equal(11, pass.ImageBytes[SamplePixelByteOffset]));
        Assert.Equal(images.DngGeometry.ActiveRange, images.ExportedMetadata!.Geometry.ActiveRange);
        Assert.Equal(images.DngGeometry.MaskedBlackRanges, images.ExportedMetadata.Geometry.MaskedBlackRanges);
    }

    // The high byte of even column 512 lies inside every active area used by these tests.
    private const int SamplePixelByteOffset = ScanDebugConstants.LineBufferMarginLeft
        + (512 / ScanDebugConstants.PackedGroupPixels) * ScanDebugConstants.PackedGroupBytes + 1;

    private static byte[] SampleRow(byte value)
    {
        var pixels = new byte[ScanDebugConstants.BytesPerLine];
        pixels[SamplePixelByteOffset] = value;
        return pixels;
    }

    private static async Task RunTrialSampleAsync(StatusHarness harness)
    {
        var vm = harness.ViewModel;
        Assert.True(vm.StartTrialSampleCommand.CanExecute(null), vm.TrialSamplingValidationText);
        await vm.StartTrialSampleCommand.ExecuteAsync(null);
        await harness.FlushAsync();
    }

    private static List<string> ObserveSampleOutputSources(ScanDebugViewModel vm)
    {
        var sources = new List<string>();
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(vm.SampleOutputSourceText))
                sources.Add(vm.SampleOutputSourceText);
        };
        return sources;
    }

    private static async Task ExportSampleAsync(ScanDebugViewModel vm, StatusChannelImages images, Action? whileChoosingFolder = null)
    {
        Assert.True(vm.ExportDngCommand.CanExecute(null), vm.ExportDngDisabledReasonText);
        Assert.Empty(vm.ExportDngDisabledReasonText);
        var picker = new TaskCompletionSource<StorageFolder?>(TaskCreationOptions.RunContinuationsAsynchronously);
        images.PickSampleOutputFolder = () => picker.Task;
        var export = vm.ExportDngCommand.ExecuteAsync(null);
        try
        {
            Assert.False(export.IsCompleted);
            Assert.Equal("ScanDebug_DisabledReasonOutputRunning".GetLocalized(), vm.ExportDngDisabledReasonText);
            whileChoosingFolder?.Invoke();
            if (OperatingSystem.IsWindows())
            {
                picker.SetResult(await StorageFolder.GetFolderFromPathAsync(Path.TrimEndingDirectorySeparator(Path.GetTempPath())));
            }
            else
            {
                // WinRT cannot supply a folder on this host. Dispatch to the recording writer with
                // the in-flight source, then close the real command's picker as canceled.
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var type = typeof(ScanDebugViewModel);
                var source = type.GetProperty("SelectedSampleOutput", flags)!.GetValue(vm);
                var write = type.GetMethod("WriteSampleDngAsync", flags)!;
                await (Task)write.Invoke(vm, [null, source, vm.SelectedDebugDngExportMode, CancellationToken.None])!;
            }
        }
        finally
        {
            picker.TrySetResult(null);
            await export;
        }
    }
}
