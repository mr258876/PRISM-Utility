using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using PRISM_Utility.Cli;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;

namespace PrismUtility.Cli.Tests;

public sealed class AdjustmentCommandsTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void CalibrationRequiresExplicitInteractiveConfirmation(bool confirmed, bool json)
    {
        var error = Assert.Throws<CliException>(() => AdjustmentCommands.CheckConfirmation(confirmed, json));
        Assert.Equal(8, error.ExitCode);
    }

    [Theory]
    [InlineData("calibrate black", "Black")]
    [InlineData("calibrate white", "White")]
    [InlineData("calibrate auto", "Black,White")]
    public async Task CalibrationWithoutProfile_UsesLiveSnapshotAndReturnsUnsavedCandidate(string command, string targets)
    {
        using var rig = new Rig();
        var result = await rig.RunAsync(command, "yes\ny\n");

        Assert.Equal(targets, string.Join(",", rig.Targets));
        Assert.Equal(rig.Live, rig.Working);
        Assert.Equal(ScanCalibrationRoiSettings.CreateDefault(), rig.Roi);
        Assert.Equal(rig.Live, Assert.Single(rig.Applied));
        Assert.Equal(rig.Light, rig.Restored);
        var output = JsonSerializer.SerializeToElement(result);
        Assert.False(output.GetProperty("saved").GetBoolean());
        Assert.Equal(17, output.GetProperty("candidate").GetProperty("Adc1Gain").GetInt32());
    }

    [Fact]
    public async Task AutoCalibration_DecliningSecondTargetRestoresSettingsWithoutWhiteCapture()
    {
        using var rig = new Rig();
        var error = await Assert.ThrowsAsync<CliException>(() => rig.RunAsync("calibrate auto", "yes\nn\n", rig.Profile));

        Assert.Equal(8, error.ExitCode);
        Assert.Contains("Black", rig.Prompts.ToString());
        Assert.Contains("White", rig.Prompts.ToString());
        Assert.Equal(["Black"], rig.Targets);
        Assert.Null(rig.AppliedLight);
        Assert.Equal(rig.Live, rig.Applied.Last());
        Assert.Equal(rig.Light, rig.Restored);
    }

    [Fact]
    public async Task FirstTargetNotConfirmed_DoesNotWriteToDevice()
    {
        using var rig = new Rig();
        var error = await Assert.ThrowsAsync<CliException>(() => rig.RunAsync("calibrate white", "", rig.Profile));

        Assert.Equal(8, error.ExitCode);
        Assert.Empty(rig.Applied);
        Assert.Null(rig.AppliedLight);
        Assert.Null(rig.Restored);
        Assert.Equal(0, rig.TurnOffCount);
    }

    [Fact]
    public async Task Focus_MapsProfileRedToDeviceSlotAndRestoresSensorAfterCancellation()
    {
        using var rig = new Rig();
        var profile = rig.Profile;
        await Assert.ThrowsAsync<OperationCanceledException>(() => rig.RunAsync("focus auto", "", profile));

        Assert.Equal(profile.ChannelProfiles["Red"].RoiSettings, rig.Focus!.RoiSettings);
        Assert.Equal(ScanAutofocusPresetCatalog.Get(ScanAutofocusPresetKind.Standard).SampleRows, rig.Focus.SampleRows);
        Assert.Equal(profile.ChannelProfiles["Red"].Parameters with { SysClockKhz = rig.Live.SysClockKhz }, rig.Applied.First());
        Assert.Equal((ushort)444, rig.AppliedLight!.Led3Level);
        Assert.Equal((byte)4, rig.AppliedLight.SyncMask);
        Assert.Equal(rig.Live, rig.Applied.Last());
        Assert.Equal(rig.Light, rig.Restored);
    }

    private sealed class Rig : IDisposable
    {
        private readonly ServiceProvider _services;
        public ScanFilmParameterProfileSet Profile { get; }
        public ScanParameterSnapshot Live { get; } = new(1400, 1, 12, 2, 13, 48_000);
        public ScanIlluminationState Light { get; } = new(31, 32, 33, 34, 1, 0, 0, 4, 4, 4, 4);
        public ScanParameterSnapshot? Working { get; private set; }
        public ScanCalibrationRoiSettings? Roi { get; private set; }
        public ScanAutofocusRequest? Focus { get; private set; }
        public List<ScanParameterSnapshot> Applied { get; } = [];
        public ScanIlluminationState? AppliedLight { get; private set; }
        public ScanIlluminationState? Restored { get; private set; }
        public int TurnOffCount { get; private set; }
        public List<string> Targets { get; } = [];
        public StringWriter Prompts { get; } = new();

        public Rig()
        {
            var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "full-v6.json"));
            var document = new ScanFilmProfileDocumentService().Parse(text).Document!;
            Profile = document with { SelectedCalibrationChannel = "Red" };
            _services = new ServiceCollection()
                .AddSingleton<IScanImageDecoder, ScanImageDecoder>()
                .AddSingleton(Fake<IScanDeviceSettingsService>())
                .AddSingleton(Fake<IScanIlluminationService>())
                .AddSingleton(Fake<IScanParameterService>())
                .AddSingleton(Fake<IScanAutoCalibrationService>())
                .AddSingleton(Fake<IScanAutoFocusService>())
                .BuildServiceProvider();
        }

        public Task<object> RunAsync(string command, string answers, ScanFilmParameterProfileSet? profile = null)
            => AdjustmentCommands.ExecuteAsync(command, _services, Fake<IScanSessionService>(), profile,
                new StringReader(answers), Prompts, CancellationToken.None);

        private T Fake<T>() where T : class
        {
            var service = DispatchProxy.Create<T, Stub>();
            ((Stub)(object)service).Handler = Invoke;
            return service;
        }

        private object Invoke(string name, object?[] args)
        {
            switch (name)
            {
                case "get_SingleTransferMaxRows": return 137;
                case "get_Settings": return ScanDeviceSettings.CreateDefault();
                case "LoadAsync": return Task.FromResult(Live);
                case "GetStateAsync": return Task.FromResult(Light);
                case "ApplyAsync": Applied.Add((ScanParameterSnapshot)args[1]!); return Task.CompletedTask;
                case "TurnOffAsync": TurnOffCount++; return Task.CompletedTask;
                case "ApplyStateWithSafeTransitionAsync": AppliedLight = (ScanIlluminationState)args[1]!; return Task.CompletedTask;
                case "RestoreStateAsync": Restored = (ScanIlluminationState)args[1]!; return Task.CompletedTask;
                case "AutoFocusAsync":
                    Focus = (ScanAutofocusRequest)args[1]!;
                    throw new OperationCanceledException();
                case "AutoBlackAdjustCandidateAsync": return CalibrateAsync(args, "Black");
                case "AutoWhiteAdjustCandidateAsync": return CalibrateAsync(args, "White");
                case "AutoCalibrateCandidateAsync": return CalibrateAsync(args, "Black", "White");
                default: throw new NotSupportedException(name);
            }
        }

        private async Task<ScanAutoCalibrationCandidateResult> CalibrateAsync(object?[] args, params string[] targets)
        {
            Working = (ScanParameterSnapshot)args[1]!;
            Roi = (ScanCalibrationRoiSettings)args[2]!;
            var prompt = (Func<ScanCalibrationPrompt, Task<bool>>)args[3]!;
            foreach (var target in targets)
                if (await prompt(new ScanCalibrationPrompt(target, "Prepare target", "Start", "Cancel")))
                    Targets.Add(target);
            var metrics = new ScanCalibrationMetrics(1, 2, 3, 4);
            return new(Working, Working with { Adc1Gain = 17 }, metrics, metrics, ScanCalibrationCandidateValidation.Valid);
        }

        public void Dispose()
        {
            _services.Dispose();
            Prompts.Dispose();
        }
    }

    public class Stub : DispatchProxy
    {
        public Func<string, object?[], object> Handler { get; set; } = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => Handler(method!.Name, args!);
    }
}
