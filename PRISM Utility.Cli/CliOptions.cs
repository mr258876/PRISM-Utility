using System.Globalization;
using PRISM_Utility.Core.Contracts.Services;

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
    string? LogFile, TimeSpan? Timeout, int? Rows, string[]? Channels)
{
    public const string Help = """
        PRISM film scanner for Windows x64

        prism device list | info | status
        prism profile validate | info <file.json>
        prism scan --profile <file.json> [--dry-run] [--output <directory>] [--format raw|png|dng]
                   [--channels Blue,Green,...] [--rows <count>]
        prism focus auto --profile <file.json>
        prism calibrate black | white | auto --yes [--profile <file.json>]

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
        """;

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
                case "--channels" or "--rows" or "--profile" or "--output" or "--format" or "--settings" or "--log-file" or "--log-level" or "--timeout":
                    if (++i == args.Length || args[i].StartsWith('-') || string.IsNullOrWhiteSpace(args[i]))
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
        else if (values.ContainsKey("--version") || command is not ("device list" or "device info" or "device status"
            or "profile validate" or "profile info" or "scan" or "focus auto"
            or "calibrate black" or "calibrate white" or "calibrate auto"))
            throw new CliException(2, $"Unknown command '{command}'. See prism --help.");

        var profile = values.GetValueOrDefault("--profile");
        var output = values.GetValueOrDefault("--output");
        var dryRun = values.ContainsKey("--dry-run");
        var confirmed = values.ContainsKey("--yes");
        if (command is not ("help" or "version"))
        {
            if (command != "scan" && (dryRun || output != null || values.ContainsKey("--format")
                || values.ContainsKey("--rows") || values.ContainsKey("--channels")))
                throw new CliException(2, "--dry-run, --output, --format, --channels and --rows are only valid with scan.");
            if (confirmed && !command.StartsWith("calibrate ", StringComparison.Ordinal))
                throw new CliException(2, "--yes is only valid with calibrate.");
            if (command.StartsWith("device ", StringComparison.Ordinal) && profile != null)
                throw new CliException(2, "Device commands do not accept --profile.");
            if (command is "profile validate" or "profile info" or "scan" or "focus auto" && string.IsNullOrWhiteSpace(profile))
                throw new CliException(2, "A profile file is required.");
            if (command == "scan" && !dryRun && output == null)
                throw new CliException(2, "Specify --output <directory> or use --dry-run.");
            if (command is "profile validate" or "profile info" or "device list" && values.ContainsKey("--settings"))
                throw new CliException(2, "This command does not use --settings.");
        }

        var format = values.GetValueOrDefault("--format", "raw").ToLowerInvariant();
        if (format is not ("raw" or "png" or "dng"))
            throw new CliException(2, "Expected --format raw, png or dng.");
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

        int? rows = null;
        if (values.TryGetValue("--rows", out var rowText))
        {
            if (!int.TryParse(rowText, NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count <= 0)
                throw new CliException(2, "Expected a positive number of rows.");
            rows = count;
        }

        string[]? channels = null;
        if (values.TryGetValue("--channels", out var selection))
        {
            string[] allowed = ["Red", "Green", "Blue", "IR", "White"];
            var requested = selection.Split(',', StringSplitOptions.TrimEntries);
            channels = allowed.Intersect(requested, StringComparer.OrdinalIgnoreCase).ToArray();
            if (channels.Length != requested.Length)
                throw new CliException(2, "Expected unique comma-separated channels from Red, Green, Blue, IR and White.");
        }

        return new(command, profile, values.GetValueOrDefault("--settings"), output, format,
            dryRun, confirmed, values.ContainsKey("--json"), values.ContainsKey("--quiet"),
            Enum.Parse<PrismLogLevel>(level, ignoreCase: true), values.GetValueOrDefault("--log-file"), timeout, rows, channels);
    }
}
