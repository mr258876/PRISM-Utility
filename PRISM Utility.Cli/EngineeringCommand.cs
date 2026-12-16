using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;

namespace PRISM_Utility.Cli;

internal sealed class EngineeringCommand
{
    public const string Help = """
        Engineering commands (live scanner, changes persist on the device)
        prism motor status [--motor 1|2|3]
        prism motor enable | disable --motor <n> --yes
        prism motor move --motor <n> --steps <n> --direction forward|reverse --interval-ns <n> --yes
        prism motor stop --motor <n>
        prism led status | off
        prism led set --levels a,b,c,d --steady-mask <0..15> [--sync-mask <0..15> --pulse-clocks a,b,c,d] --yes
        prism ccd read
        prism ccd write --yes [--exposure-ticks <n>] [--clock-khz <n>]
             [--adc1-offset <n>] [--adc2-offset <n>] [--adc1-gain <n>] [--adc2-gain <n>]

        Enable the motor before moving. Forward = Dir1. Minimum interval is 750 ns.
        LED levels are 0..65535. Steady and sync masks cannot overlap.
        Synchronized LEDs require pulse clocks of at least 2. Other pulse clocks may be zero.
        CCD writes require at least one value. Exposure 0..65535 ticks, clock 30000..200000 kHz,
        offsets -255..255, gains 0..63. Unspecified CCD values are retained.
        """;

    private delegate Task<object> Operation(ScanEngineeringService device, IScanSessionService session, CancellationToken ct);
    private readonly Operation _operation;

    private EngineeringCommand(Operation operation) => _operation = operation;

    public static bool Supports(string command)
        => command is "motor status" or "motor enable" or "motor disable" or "motor move" or "motor stop"
            or "led status" or "led set" or "led off" or "ccd read" or "ccd write";

    public static EngineeringCommand Parse(string command, IReadOnlyDictionary<string, string> options)
    {
        var args = new Dictionary<string, string>(options, StringComparer.Ordinal);
        var requiresConfirmation = command is "motor enable" or "motor disable" or "motor move" or "led set" or "ccd write";
        var confirmed = requiresConfirmation && args.Remove("--yes", out var yes) && yes == "true";
        Operation operation;
        switch (command)
        {
            case "motor status" when !args.ContainsKey("--motor"):
                operation = async (_, session, ct) => new
                {
                    motors = (await session.GetMotionStateAsync(ct)).Select(MotorResult).ToArray()
                };
                break;
            case "motor status" or "motor stop" or "motor enable" or "motor disable" or "motor move":
                var id = (byte)(Unsigned(Required(args, "--motor"), "--motor", 1, ScanDebugConstants.MotionMotorCount) - 1);
                operation = command switch
                {
                    "motor status" => async (device, session, ct) => MotorResult(await device.ReadMotorAsync(session, id, ct)),
                    "motor stop" => async (device, session, ct) => MotorResult(await device.StopMotorAsync(session, id, ct)),
                    "motor move" => ParseMove(id, args),
                    _ => async (device, session, ct) =>
                        MotorResult(await device.SetMotorEnabledAsync(session, id, command == "motor enable", ct))
                };
                break;
            case "led status":
                operation = async (device, session, ct) => new { illumination = await device.ReadLightingAsync(session, ct) };
                break;
            case "led off":
                operation = async (device, session, ct) => new { illumination = await device.TurnLightsOffAsync(session, ct) };
                break;
            case "led set":
                operation = ParseLighting(args);
                break;
            case "ccd read":
                operation = async (device, session, ct) => new { parameters = await device.ReadCcdAsync(session, ct) };
                break;
            case "ccd write":
                operation = ParseCcd(args);
                break;
            default:
                throw new CliException(2, $"Unknown engineering command '{command}'.");
        }
        if (args.Count != 0)
            throw new CliException(2, $"Unexpected option {args.Keys.First()} for {command}.");
        if (requiresConfirmation && !confirmed)
            throw new CliException(8, $"{command} changes the live scanner. Specify --yes to confirm.");
        return new EngineeringCommand(operation);
    }

    public async Task<object> ExecuteAsync(IServiceProvider services, IScanSessionService session, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var device = services.GetRequiredService<ScanEngineeringService>();
        try
        {
            return await _operation(device, session, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new CliException(6, $"Scanner operation failed: {ex.Message}", inner: ex);
        }
    }

    private static Operation ParseMove(byte id, Dictionary<string, string> args)
    {
        var steps = Unsigned(Required(args, "--steps"), "--steps", 1);
        var interval = Unsigned(Required(args, "--interval-ns"), "--interval-ns", ScanDebugConstants.MotionMinIntervalNs);
        var forward = Required(args, "--direction") switch
        {
            "forward" => true,
            "reverse" => false,
            _ => throw new CliException(2, "Expected --direction forward or reverse.")
        };
        return async (device, session, ct) =>
            MotorResult(await device.MoveMotorAsync(session, id, forward, steps, interval, ct));
    }

    private static Operation ParseLighting(Dictionary<string, string> args)
    {
        var levels = FourValues(Required(args, "--levels"), "--levels", ushort.MaxValue);
        var steady = (byte)Unsigned(Required(args, "--steady-mask"), "--steady-mask", 0, ScanDebugConstants.IlluminationValidMask);
        var sync = args.Remove("--sync-mask", out var mask)
            ? (byte)Unsigned(mask, "--sync-mask", 0, ScanDebugConstants.IlluminationValidMask) : (byte)0;
        var keepPulses = !args.Remove("--pulse-clocks", out var clocks);
        if (sync != 0 && keepPulses)
            throw new CliException(2, "A nonzero --sync-mask requires --pulse-clocks.");
        var pulses = keepPulses ? new uint[4] : FourValues(clocks!, "--pulse-clocks", uint.MaxValue);
        var requested = new ScanIlluminationState(
            (ushort)levels[0], (ushort)levels[1], (ushort)levels[2], (ushort)levels[3],
            steady, sync, 0, pulses[0], pulses[1], pulses[2], pulses[3]);
        var issues = ScanIlluminationValidator.ValidateState(requested, "illumination").Issues;
        if (issues.Count > 0)
            throw new CliException(2, $"Invalid {issues[0].FieldPath} ({issues[0].Code}).", issues);
        return async (device, session, ct) => new
        {
            illumination = await device.SetLightingAsync(session, requested, keepPulses, ct)
        };
    }

    private static Operation ParseCcd(Dictionary<string, string> args)
    {
        ushort? Number(string key, ushort min, ushort max)
            => args.Remove(key, out var text) ? (ushort)Unsigned(text, key, min, max) : null;

        int? Offset(string key)
        {
            if (!args.Remove(key, out var text))
                return null;
            if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
                || value is < -255 or > 255)
                throw new CliException(2, $"Expected {key} in [-255, 255].");
            return value;
        }

        var change = new ScanCcdUpdate(
            Number("--exposure-ticks", ScanDebugConstants.MinExposureTicks, ushort.MaxValue),
            Offset("--adc1-offset"), Number("--adc1-gain", 0, 63),
            Offset("--adc2-offset"), Number("--adc2-gain", 0, 63),
            args.Remove("--clock-khz", out var clock)
                ? Unsigned(clock, "--clock-khz", ScanDebugConstants.MinSysClockKhz, ScanDebugConstants.MaxSysClockKhz) : null);
        if (change == new ScanCcdUpdate())
            throw new CliException(2, "Specify at least one CCD value to write.");
        return async (device, session, ct) => new { parameters = await device.WriteCcdAsync(session, change, ct) };
    }

    private static object MotorResult(ScanMotorState state)
        => new { motor = state.MotorId + 1, state };

    private static string Required(Dictionary<string, string> args, string key)
        => args.Remove(key, out var value) ? value : throw new CliException(2, $"Missing {key}.");

    private static uint[] FourValues(string text, string key, uint max)
    {
        var tokens = text.Split(',', StringSplitOptions.TrimEntries);
        if (tokens.Length != ScanDebugConstants.IlluminationChannelCount)
            throw new CliException(2, $"{key} requires four comma-separated integers.");
        return tokens.Select(value => Unsigned(value, key, 0, max)).ToArray();
    }

    private static uint Unsigned(string text, string key, uint min, uint max = uint.MaxValue)
    {
        if (!uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value < min || value > max)
            throw new CliException(2, $"Expected {key} in [{min}, {max}].");
        return value;
    }
}
