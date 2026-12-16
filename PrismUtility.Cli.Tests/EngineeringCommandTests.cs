using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using PRISM_Utility.Cli;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;

namespace PrismUtility.Cli.Tests;

public sealed class EngineeringCommandTests
{
    [Theory]
    [InlineData("motor enable --motor 1", 8)]
    [InlineData("motor disable --motor 3", 8)]
    [InlineData("motor move --motor 2 --steps 1 --direction forward --interval-ns 750", 8)]
    [InlineData("led set --levels 1,2,3,4 --steady-mask 1", 8)]
    [InlineData("ccd write --adc1-offset -1", 8)]
    [InlineData("motor status --motor 0", 2)]
    [InlineData("motor disable --motor 4 --yes", 2)]
    [InlineData("motor move --motor 1 --steps 1 --direction forward --interval-ns 749 --yes", 2)]
    [InlineData("motor move --motor 1 --steps 0 --direction forward --interval-ns 750 --yes", 2)]
    [InlineData("motor move --motor 1 --steps 1 --direction backward --interval-ns 750 --yes", 2)]
    [InlineData("motor move --motor 1 --direction reverse --interval-ns 750 --yes", 2)]
    [InlineData("motor stop --motor 1 --steps 2", 2)]
    [InlineData("led set --levels 1,2,3,4 --steady-mask 16 --yes", 2)]
    [InlineData("led set --levels 65536,0,0,0 --steady-mask 1 --yes", 2)]
    [InlineData("led set --levels 1,2,3 --steady-mask 1 --yes", 2)]
    [InlineData("led set --levels 1,2,3,4 --steady-mask 1 --sync-mask 1 --pulse-clocks 2,2,2,2 --yes", 2)]
    [InlineData("led set --levels 1,2,3,4 --steady-mask 1 --sync-mask 2 --pulse-clocks 2,1,2,2 --yes", 2)]
    [InlineData("led set --levels 1,2,3,4 --steady-mask 1 --sync-mask 2 --yes", 2)]
    [InlineData("led status --clock-khz 40000", 2)]
    [InlineData("ccd read --yes", 2)]
    [InlineData("ccd write --yes", 2)]
    [InlineData("ccd write --exposure-ticks 65536 --yes", 2)]
    [InlineData("ccd write --clock-khz 29999 --yes", 2)]
    [InlineData("ccd write --clock-khz 200001 --yes", 2)]
    [InlineData("ccd write --adc2-offset -256 --yes", 2)]
    [InlineData("ccd write --adc1-offset 256 --yes", 2)]
    [InlineData("ccd write --adc2-gain 64 --yes", 2)]
    [InlineData("ccd write --adc1-gain 0 --levels 1,2,3,4 --yes", 2)]
    public void InvalidAndUnconfirmedCommandsFailDuringParsing(string line, int exitCode)
    {
        var failure = Assert.Throws<CliException>(() => CliOptions.Parse(line.Split(' ')));
        Assert.Equal(exitCode, failure.ExitCode);
    }

    [Fact]
    public async Task StatusQueriesPerformOnlyReadsAndReportUserMotorNumbers()
    {
        using var rig = new Rig();
        var status = await rig.RunAsync("motor status");
        Assert.Equal(3, status.GetProperty("motors")[0].GetProperty("motor").GetInt32());
        var selected = await rig.RunAsync("motor status --motor 3");
        Assert.Equal(2, selected.GetProperty("state").GetProperty("motorId").GetInt32());
        var adc = await rig.RunAsync("ccd read");
        Assert.Equal(rig.Ccd.SysClockKhz, adc.GetProperty("parameters").GetProperty("sysClockKhz").GetUInt32());
        var light = await rig.RunAsync("led status");
        Assert.Equal(3, light.GetProperty("illumination").GetProperty("steadyMask").GetInt32());
        Assert.Empty(rig.Writes);
    }

    [Fact]
    public async Task PartialCcdChangesPreserveLiveFieldsAndClockWritesAreSeparate()
    {
        using var rig = new Rig();
        var original = rig.Ccd;
        await rig.RunAsync("ccd write --adc1-offset -255 --adc2-gain 63 --yes");
        Assert.Equal(original with { Adc1Offset = -255, Adc2Gain = 63 }, rig.Ccd);
        await rig.RunAsync("ccd write --clock-khz 200000 --yes");
        Assert.Equal(original with { Adc1Offset = -255, Adc2Gain = 63, SysClockKhz = 200000 }, rig.Ccd);
        Assert.Equal(["ApplyAsync", "ApplyGlobalClockAsync"], rig.Writes);
    }

    [Fact]
    public async Task PartialCcdFailureRestoresBothClockAndSensorParameters()
    {
        using var rig = new Rig { FailOnce = "ApplyAsync" };
        var original = rig.Ccd;
        var error = await Assert.ThrowsAsync<CliException>(() => rig.RunAsync("ccd write --clock-khz 30000 --exposure-ticks 0 --yes"));
        Assert.Equal(6, error.ExitCode);
        Assert.Equal(original, rig.Ccd);
        Assert.Equal(["ApplyGlobalClockAsync", "ApplyAsync", "ApplyGlobalClockAsync", "ApplyAsync"], rig.Writes);
    }

    [Fact]
    public async Task LightingUsesSafeTransitionsRetainsOmittedClocksAndOffNeedsNoConfirmation()
    {
        using var rig = new Rig();
        var original = rig.Light;
        await rig.RunAsync("led set --levels 1,2,3,4 --steady-mask 1 --yes");
        Assert.Equal(original.Led1PulseClock, rig.Light.Led1PulseClock);
        Assert.Equal("SetSteadyIlluminationAsync", rig.Writes.First());
        await rig.RunAsync("led set --levels 65535,1,2,3 --steady-mask 1 --sync-mask 2 --pulse-clocks 2,12,4,4 --yes");
        Assert.Equal(new ScanIlluminationState(65535, 1, 2, 3, 1, 2, 0, 2, 12, 4, 4), rig.Light);
        await rig.RunAsync("led off");
        Assert.Equal(0, rig.Light.SteadyMask);
        Assert.Equal(0, rig.Light.SyncMask);
    }

    [Fact]
    public async Task MidTransitionFailureRestoresTheCapturedIllumination()
    {
        using var rig = new Rig { FailOnce = "SetIlluminationLevelsAsync" };
        var original = rig.Light;
        var error = await Assert.ThrowsAsync<CliException>(() => rig.RunAsync("led set --levels 1,2,3,4 --steady-mask 7 --yes"));
        Assert.Equal(6, error.ExitCode);
        Assert.Equal(original, rig.Light);
    }

    [Fact]
    public async Task MotorOperationsConvertDisplayIdsAndWaitForCompletion()
    {
        using var rig = new Rig();
        await rig.RunAsync("motor disable --motor 3 --yes");
        Assert.False(rig.Motor.Enabled);
        var blocked = await Assert.ThrowsAsync<CliException>(() => rig.RunAsync(Rig.Move));
        Assert.Equal(6, blocked.ExitCode);
        Assert.DoesNotContain("MoveMotorStepsAndWaitForCompletionAsync", rig.Writes);
        await rig.RunAsync("motor enable --motor 3 --yes");
        await rig.RunAsync(Rig.Move);
        Assert.Equal(((byte)2, false, 35u, 750u), rig.MoveArguments);
        await rig.RunAsync("motor stop --motor 3");
        Assert.Equal("StopMotorAsync", rig.Writes.Last());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("MoveMotorStepsAndWaitForCompletionAsync")]
    public async Task CancellationDuringMotionStopsTheSameMotorEvenAfterCancellation(string? failure)
    {
        using var rig = new Rig { CancelMove = true, FailOnce = failure };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rig.RunAsync(Rig.Move));
        Assert.Equal(["MoveMotorStepsAndWaitForCompletionAsync", "StopMotorAsync"], rig.Writes);
    }

    [Fact]
    public async Task FailedEmergencyStopIsReportedEvenWhenTheMoveWasCancelled()
    {
        using var rig = new Rig { CancelMove = true, FailOnce = "StopMotorAsync" };
        var error = await Assert.ThrowsAsync<CliException>(() => rig.RunAsync(Rig.Move));
        Assert.Equal(6, error.ExitCode);
        Assert.Contains("recovery failed", error.Message);
    }

    private sealed class Rig : IDisposable
    {
        public const string Move = "motor move --motor 3 --direction reverse --steps 35 --interval-ns 750 --yes";
        public ScanMotorState Motor { get; private set; } = new(2, true, false, false, 0, 1000, 0);
        public ScanParameterSnapshot Ccd { get; private set; } = new(1024, 4, 5, 6, 7, 48000);
        public ScanIlluminationState Light { get; private set; } = new(10, 11, 12, 13, 3, 0, 0, 14, 15, 16, 17);
        public List<string> Writes { get; } = [];
        public (byte, bool, uint, uint) MoveArguments { get; private set; }
        public string? FailOnce { get; set; }
        public bool CancelMove { get; init; }
        private readonly CancellationTokenSource _cts = new();
        private readonly ServiceProvider _services;

        public Rig() => _services = new ServiceCollection()
            .AddSingleton(Fake<IScanParameterService>())
            .AddSingleton<IScanIlluminationService, ScanIlluminationService>()
            .AddTransient<ScanEngineeringService>()
            .BuildServiceProvider();

        public async Task<JsonElement> RunAsync(string line)
        {
            var command = CliOptions.Parse(line.Split(' ')).Engineering!;
            var result = await command.ExecuteAsync(_services, Fake<IScanSessionService>(), _cts.Token);
            return JsonSerializer.SerializeToElement(result, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }

        private T Fake<T>() where T : class
        {
            var proxy = DispatchProxy.Create<T, Stub>();
            ((Stub)(object)proxy).Handler = Invoke;
            return proxy;
        }

        private object Invoke(string method, object?[] args)
        {
            ((CancellationToken)args[^1]!).ThrowIfCancellationRequested();
            switch (method)
            {
                case "LoadAsync": return Task.FromResult(Ccd);
                case "GetIlluminationStateAsync": return Task.FromResult(Light);
                case "GetMotionStateAsync": return Task.FromResult<IReadOnlyList<ScanMotorState>>([Motor]);
            }

            Writes.Add(method);
            switch (method)
            {
                case "ApplyAsync": Ccd = (ScanParameterSnapshot)args[1]!; break;
                case "ApplyGlobalClockAsync": Ccd = Ccd with { SysClockKhz = (uint)args[1]! }; break;
                case "ConfigureExposureLightingAsync": Light = Light with { SyncMask = (byte)args[0]! }; break;
                case "SetSteadyIlluminationAsync": Light = Light with { SteadyMask = (byte)args[0]! }; break;
                case "SetIlluminationLevelsAsync":
                    Light = Light with { Led1Level = (ushort)args[0]!, Led2Level = (ushort)args[1]!,
                        Led3Level = (ushort)args[2]!, Led4Level = (ushort)args[3]! };
                    break;
                case "SetSyncPulseClocksAsync":
                    Light = Light with { Led1PulseClock = (uint)args[0]!, Led2PulseClock = (uint)args[1]!,
                        Led3PulseClock = (uint)args[2]!, Led4PulseClock = (uint)args[3]! };
                    break;
                case "SetMotorEnabledAsync":
                    Assert.Equal(Motor.MotorId, (byte)args[0]!);
                    Motor = Motor with { Enabled = (bool)args[1]! };
                    break;
                case "MoveMotorStepsAndWaitForCompletionAsync":
                    MoveArguments = ((byte)args[0]!, (bool)args[1]!, (uint)args[2]!, (uint)args[3]!);
                    if (CancelMove)
                        _cts.Cancel();
                    if (method == FailOnce)
                        break;
                    return Task.FromResult(Motor);
                case "StopMotorAsync": Assert.Equal(Motor.MotorId, (byte)args[0]!); break;
                default: throw new NotSupportedException(method);
            }
            if (method == FailOnce)
            {
                FailOnce = null;
                throw new IOException($"Injected {method} failure.");
            }
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            _services.Dispose();
            _cts.Dispose();
        }
    }

    public class Stub : DispatchProxy
    {
        public Func<string, object?[], object> Handler { get; set; } = null!;
        protected override object Invoke(MethodInfo? method, object?[]? args) => Handler(method!.Name, args!);
    }
}
