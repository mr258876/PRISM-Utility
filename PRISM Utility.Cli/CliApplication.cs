using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Services;

namespace PRISM_Utility.Cli;

internal static class CliApplication
{
    private static readonly JsonSerializerSettings JsonSettings = new()
    {
        ContractResolver = new CamelCasePropertyNamesContractResolver(),
        Converters = { new StringEnumConverter() },
        NullValueHandling = NullValueHandling.Ignore
    };

    internal static string Serialize(object value, bool readable = false)
        => JsonConvert.SerializeObject(value, readable ? Formatting.Indented : Formatting.None, JsonSettings);

    public static async Task<int> RunAsync(string[] args, TextWriter stdout, TextWriter stderr,
        CancellationToken cancellationToken = default, Action<IServiceCollection>? configure = null)
    {
        var json = args.Contains("--json");
        var command = string.Empty;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var run = PrismLogContext.BeginRun();
        IPrismLogService? log = null;
        var echoErrors = false;
        try
        {
            var options = CliOptions.Parse(args);
            command = options.Command;
            if (options.Timeout.HasValue)
                lifetime.CancelAfter(options.Timeout.Value);

            object result;
            if (command == "help")
                result = CliOptions.Help;
            else if (command == "version")
                result = typeof(CliApplication).Assembly.GetName().Version!.ToString();
            else
            {
                var ct = lifetime.Token;
                ct.ThrowIfCancellationRequested();
                var settingsPath = options.Settings ?? ApplicationDataPathResolver.Resolve(null).LocalSettingsPath;
                if (options.SaveProfile is { } saveProfile && string.Equals(Path.GetFullPath(saveProfile),
                    Path.GetFullPath(settingsPath), StringComparison.OrdinalIgnoreCase))
                    throw new CliException(2, "--save-profile cannot target the settings file.");
                var batch = options.BatchFile == null ? null : await ScanBatch.LoadAsync(options.BatchFile, ct);
                log = await CreateLogAsync(options, settingsPath, batch, stderr, ct);
                echoErrors = !options.Quiet && options.LogLevel <= PrismLogLevel.Error;
                log.Log(PrismLogLevel.Info, "CLI", command);
                var settings = await LoadSettingsAsync(options, settingsPath, ct);
                var services = new ServiceCollection();
                services.AddSingleton<ILocalSettingsService>(settings);
                services.AddSingleton<IPrismLogService>(log);
                services.AddSingleton<IPrismLogger>(log);
                services.AddPrismScanner(watchDevices: false);
                configure?.Invoke(services);
                await using var provider = services.BuildServiceProvider();
                result = await new ScannerCommands(provider, log).ExecuteAsync(options, settings, ct, batch);
                log.Log(PrismLogLevel.Info, "CLI", $"{command} completed.");
            }

            stdout.WriteLine(json ? Serialize(new { ok = true, command, exitCode = 0, result })
                : result as string ?? Serialize(result, readable: true));
            return 0;
        }
        catch (Exception ex)
        {
            var error = ex switch
            {
                CliException known => known,
                ScanPreparationException => new CliException(5, ex.Message),
                OperationCanceledException => new CliException(130, lifetime.IsCancellationRequested && !cancellationToken.IsCancellationRequested
                    ? "Operation timed out." : "Operation cancelled."),
                _ => new CliException(1, ex.Message)
            };
            log.TryLog(PrismLogLevel.Error, "CLI", error.Message, ex is CliException ? ex.InnerException : ex);
            if (json)
                stdout.WriteLine(Serialize(new { ok = false, command, exitCode = error.ExitCode, error = error.Message, error.Details }));
            else if (!echoErrors)
                stderr.WriteLine(error.Message);
            return error.ExitCode;
        }
        finally
        {
            if (log != null)
                await log.ShutdownAsync();
        }
    }

    private static async Task<LocalSettingsSnapshot> LoadSettingsAsync(CliOptions options, string path, CancellationToken ct)
    {
        if (options.Command is "profile validate" or "profile info" or "device list")
            return new();
        try
        {
            return await LocalSettingsSnapshot.LoadAsync(path, ct);
        }
        catch (Exception ex) when (options.Settings is null && ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new CliException(5, $"Failed to read settings '{path}': {ex.Message}", inner: ex);
        }
    }

    private static async Task<PrismLogService> CreateLogAsync(CliOptions options, string settingsPath, ScanBatch? batch,
        TextWriter stderr, CancellationToken ct)
    {
        var preferences = new PrismLogSettingsService(new LocalSettingsSnapshot());
        if (options.LogFile != null)
        {
            var path = Path.GetFullPath(options.LogFile);
            var protectedFiles = new[] { options.Profile, options.SaveProfile, options.BatchFile, settingsPath }
                .Concat(batch?.Jobs.Select(job => job.Profile) ?? [])
                .Where(input => input != null).Select(input => Path.GetFullPath(input!))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (protectedFiles.Contains(path) || Enumerable.Range(1, PrismLogService.BackupCount)
                .Any(i => protectedFiles.Contains($"{path}.{i}")))
                throw new CliException(2, "The log file and backups must be separate from profile, batch and settings files.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (File.Open(path, FileMode.Append, FileAccess.Write, FileShare.Read))
                await preferences.SetFileLogEnabledAsync(true, ct);
        }

        var logger = new PrismLogService(preferences, logFilePath: options.LogFile,
            minimumLevel: options.LogLevel, diagnosticSink: stderr.WriteLine);
        if (!options.Quiet)
            logger.EntryMirrored += (_, entry) => stderr.WriteLine(options.LogLevel == PrismLogLevel.Debug
                ? entry.Display : (entry with { ExceptionText = null }).Display);
        return logger;
    }
}
