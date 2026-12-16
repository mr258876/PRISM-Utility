using System.Globalization;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;

namespace PRISM_Utility.Cli;

internal sealed class CliException(int exitCode, string message, object? details = null, Exception? inner = null)
    : Exception(message, inner)
{
    public int ExitCode { get; } = exitCode;
    public object? Details { get; } = details;
}

internal sealed record CliOptions(
    string Command, string? Profile, string? Settings, string? Output, string Format,
    bool DryRun, bool Confirmed, bool Json, bool Quiet, PrismLogLevel LogLevel,
    string? LogFile, TimeSpan? Timeout, int? Rows, string[]? Channels, string? SaveProfile = null)
{
    public string? BatchFile { get; init; }
    public int? Count { get; init; }
    public EngineeringCommand? Engineering { get; init; }
    public bool IsTrial => Command == "capture trial";

    public static string Help => """
        PRISM film scanner for Windows x64

        prism device list | info | status
        prism profile validate | info <file.json>
        prism scan --profile <file.json> [--dry-run] [--output <directory>] [--format raw|png|dng]
                   [--channels Blue,Green,...] [--rows <count>]
        prism capture trial --profile <file.json> [scan options]   (no motor movement)
        prism capture single --rows <n> --output <directory> [--format raw|dng]
        prism capture continuous --rows <n> --count <frames> --output <directory> [--format raw|dng]
        prism batch --file <jobs.json> [--dry-run] [--output <directory>]
        prism focus auto --profile <file.json>
        prism calibrate black | white | auto --yes [--profile <file.json> [--save-profile <new.json>]]

        Use --output for a real scan. A new capture folder is created there. Default format is raw.
        --dry-run checks settings and prepares a scan offline. It does not access USB or create images.
        Calibration requires an interactive terminal and confirmation at each prompt.

        --settings <LocalSettings.json>    Use a read-only snapshot of unpackaged PRISM settings
        --json                             Write one JSON result to stdout
        --quiet                            Suppress diagnostic messages on stderr
        --log-level <level>                Debug, Info (default), Warning, Error or Critical
        --log-file <file>                  Append a rolling log
        --timeout <seconds>                Cancel the operation on timeout
        --help, -h                         Show this help
        --version                          Show the CLI version
        """ + Environment.NewLine + Environment.NewLine + EngineeringCommand.Help;

    public static CliOptions Parse(string[] args)
    {
        var words = new List<string>();
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (!token.StartsWith('-'))
            {
                words.Add(token);
                continue;
            }

            var key = token == "-h" ? "--help" : token;
            var value = "true";
            switch (key)
            {
                case "--json" or "--quiet" or "--dry-run" or "--yes" or "--help" or "--version":
                    break;
                case "--motor" or "--steps" or "--direction" or "--interval-ns":
                case "--levels" or "--steady-mask" or "--sync-mask" or "--pulse-clocks":
                case "--exposure-ticks" or "--adc1-offset" or "--adc2-offset" or "--adc1-gain" or "--adc2-gain" or "--clock-khz":
                case "--file" or "--count" or "--save-profile" or "--channels" or "--rows" or "--profile" or "--output" or "--format" or "--settings" or "--log-file" or "--log-level" or "--timeout":
                    if (++i == args.Length || string.IsNullOrWhiteSpace(args[i]) ||
                        (args[i].StartsWith('-') && !(key is "--adc1-offset" or "--adc2-offset"
                            && int.TryParse(args[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))))
                        throw new CliException(2, $"Missing value for {key}.");
                    value = args[i];
                    break;
                default:
                    throw new CliException(2, $"Unknown option {key}. See prism --help.");
            }
            if (!values.TryAdd(key, value))
                throw new CliException(2, $"Duplicate option {key}.");
        }

        if (words.Count == 3 && words[0] == "profile")
        {
            if (!values.TryAdd("--profile", words[2]))
                throw new CliException(2, "Specify the profile only once.");
            words.RemoveAt(2);
        }

        var command = string.Join(' ', words);
        if (values.ContainsKey("--help") || args.Length == 0)
            command = "help";
        else if (values.ContainsKey("--version") && words.Count == 0)
            command = "version";
        else if (values.ContainsKey("--version"))
            throw new CliException(2, "--version cannot be combined with a command.");

        var profile = values.GetValueOrDefault("--profile");
        var output = values.GetValueOrDefault("--output");
        var dryRun = values.ContainsKey("--dry-run");
        var confirmed = values.ContainsKey("--yes");
        var saveProfile = values.GetValueOrDefault("--save-profile");
        var file = values.GetValueOrDefault("--file");

        var local = values.Where(pair => pair.Key is not ("--json" or "--quiet" or "--timeout" or "--log-file"
            or "--log-level" or "--help" or "--version" or "--settings")).ToDictionary();
        void Allow(params string[] keys)
        {
            foreach (var key in local.Keys)
                if (!keys.Contains(key))
                    throw new CliException(2, $"Option {key} is not valid with {command}.");
        }
        EngineeringCommand? engineering = null;
        switch (command)
        {
            case "help" or "version":
                break;
            case "device list" or "device info" or "device status":
                Allow();
                break;
            case "profile validate" or "profile info" or "focus auto":
                Allow("--profile");
                break;
            case "scan" or "capture trial":
                Allow("--profile", "--channels", "--rows", "--format", "--dry-run", "--output");
                break;
            case "capture single" or "capture continuous":
                if (command == "capture continuous")
                {
                    Allow("--rows", "--format", "--output", "--count");
                    if (!values.ContainsKey("--count"))
                        throw new CliException(2, "capture continuous requires --count <frames>.");
                }
                else
                    Allow("--rows", "--format", "--output");
                if (!values.ContainsKey("--rows"))
                    throw new CliException(2, "Capture requires --rows.");
                break;
            case "batch":
                Allow("--file", "--output", "--dry-run");
                if (file == null)
                    throw new CliException(2, "Batch requires --file <jobs.json>.");
                break;
            case "calibrate black" or "calibrate white" or "calibrate auto":
                Allow("--profile", "--save-profile", "--yes");
                if (saveProfile != null && profile == null)
                    throw new CliException(2, "--save-profile requires --profile.");
                break;
            default:
                if (!EngineeringCommand.Supports(command))
                    throw new CliException(2, $"Unknown command '{command}'. See prism --help.");
                engineering = EngineeringCommand.Parse(command, local);
                break;
        }

        if (command is "profile validate" or "profile info" or "scan" or "capture trial" or "focus auto"
            && string.IsNullOrWhiteSpace(profile))
            throw new CliException(2, "A profile file is required.");
        if (command is "scan" or "capture trial" or "capture single" or "capture continuous" or "batch" && !dryRun && output == null)
            throw new CliException(2, "Specify --output <directory> for capture.");
        if (command is "profile validate" or "profile info" or "device list" && values.ContainsKey("--settings"))
            throw new CliException(2, "This command does not use --settings.");

        var format = ParseFormat(values.GetValueOrDefault("--format", "raw"));
        if (command is "capture single" or "capture continuous" && format == "png")
            throw new CliException(2, "Single-channel capture supports raw and dng.");
        var level = values.GetValueOrDefault("--log-level", "Info");
        if (!Enum.GetNames<PrismLogLevel>().Contains(level, StringComparer.OrdinalIgnoreCase))
            throw new CliException(2, "Expected --log-level Debug, Info, Warning, Error or Critical.");

        TimeSpan? timeout = null;
        if (values.TryGetValue("--timeout", out var duration))
        {
            if (!uint.TryParse(duration, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                || seconds == 0 || seconds > (uint.MaxValue - 1) / 1000)
                throw new CliException(2, "Expected a positive timeout in seconds (maximum 4294967).");
            timeout = TimeSpan.FromSeconds(seconds);
        }

        int? frameCount = null;
        if (values.TryGetValue("--count", out var frameText))
        {
            if (!int.TryParse(frameText, NumberStyles.None, CultureInfo.InvariantCulture, out var frames) || frames <= 0)
                throw new CliException(2, "Expected a positive frame count.");
            frameCount = frames;
        }

        int? rows = null;
        if (values.TryGetValue("--rows", out var rowText))
        {
            if (!int.TryParse(rowText, NumberStyles.None, CultureInfo.InvariantCulture, out var count) || !ScanRowCountValidation.IsValidForHostBuffer(count))
                throw new CliException(2, $"Expected 1 to {ScanRowCountValidation.MaxHostRows} rows.");
            rows = count;
        }

        var channels = values.TryGetValue("--channels", out var selection)
            ? ParseChannels(selection.Split(',', StringSplitOptions.TrimEntries)) : null;

        return new(command, profile, values.GetValueOrDefault("--settings"), output, format,
            dryRun, confirmed, values.ContainsKey("--json"), values.ContainsKey("--quiet"),
            Enum.Parse<PrismLogLevel>(level, ignoreCase: true), values.GetValueOrDefault("--log-file"), timeout, rows, channels, saveProfile)
        {
            BatchFile = file,
            Count = frameCount,
            Engineering = engineering
        };
    }

    internal static string ParseFormat(string value)
    {
        var format = value.ToLowerInvariant();
        return format is "raw" or "png" or "dng" ? format
            : throw new CliException(2, "Expected format raw, png or dng.");
    }

    internal static string[] ParseChannels(string[] requested)
    {
        string[] allowed = ["Red", "Green", "Blue", "IR", "White"];
        var channels = allowed.Intersect(requested, StringComparer.OrdinalIgnoreCase).ToArray();
        if (channels.Length == 0 || channels.Length != requested.Length)
            throw new CliException(2, "Expected unique channels from Red, Green, Blue, IR and White.");
        return channels;
    }
}
