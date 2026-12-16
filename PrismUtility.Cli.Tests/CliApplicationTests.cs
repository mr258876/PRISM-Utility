using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using PRISM_Utility.Cli;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Services;

namespace PrismUtility.Cli.Tests;

public sealed class CliApplicationTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("prism-cli-").FullName;
    private string Settings => Path.Combine(_root, "LocalSettings.json");
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".json");

    public CliApplicationTests() => File.WriteAllText(Settings, "{}");

    private static async Task<(int Code, JObject Json, string Diagnostics)> RunAsync(params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var code = await CliApplication.RunAsync([.. args, "--json"], stdout, stderr,
            configure: services => services.AddSingleton<IUsbService>(_ =>
                throw new InvalidOperationException("An offline command attempted to access USB.")));
        var result = JObject.Parse(stdout.ToString());
        Assert.Equal(code, (int)result["exitCode"]!);
        Assert.Equal(code == 0, (bool)result["ok"]!);
        return (code, result, stderr.ToString());
    }

    [Theory]
    [InlineData("profile validate")]
    [InlineData("scan --profile")]
    [InlineData("scan --profile test.json")]
    [InlineData("scan --dry-run --profile test.json --format xyz")]
    [InlineData("scan --dry-run --profile test.json --rows 0")]
    [InlineData("scan --dry-run --profile test.json --channels Red,RED")]
    [InlineData("scan --dry-run --profile test.json --channels Purple")]
    [InlineData("profile info a.json --profile b.json")]
    [InlineData("device info --format raw")]
    [InlineData("device status --yes")]
    [InlineData("device status --timeout 0")]
    [InlineData("device list --log-level 1")]
    [InlineData("focus auto --quiet --quiet")]
    [InlineData("calibrate blue")]
    [InlineData("calibrate black --yes --save-profile new.json")]
    [InlineData("profile info test.json --save-profile new.json")]
    [InlineData("scan --ignore")]
    public async Task InvalidOptionFailsBeforeDeviceAccess(string command)
        => Assert.Equal(2, (await RunAsync(command.Split(' '))).Code);

    [Theory]
    [InlineData("malformed-v5")]
    [InlineData("future-v8")]
    [InlineData("invalid-v6-acquisition")]
    [InlineData("invalid-profiles-v5")]
    public async Task InvalidProfileReturnsValidationDetails(string name)
    {
        var result = await RunAsync("profile", "validate", Fixture(name), "--quiet");
        Assert.Equal(5, result.Code);
        Assert.NotEmpty(result.Json["details"]!);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public async Task OversizedOrUnfinishedProfileIsNeverExecutable()
    {
        var path = Path.Combine(_root, "draft.json");
        var source = File.ReadAllText(Fixture("5207-v5"));
        File.WriteAllText(path, source.PadRight(ScanFilmProfileEditStateService.MaximumFileBytes + 1));
        Assert.Equal(5, (await RunAsync("profile", "validate", path)).Code);
        var draft = JObject.Parse(source);
        draft["RawFields"] = new JObject();
        File.WriteAllText(path, draft.ToString());
        Assert.Equal(5, (await RunAsync("scan", "--profile", path, "--channels", "Blue", "--settings", Settings, "--dry-run")).Code);
    }

    [Fact]
    public async Task ProfileInfoMigratesTheDocumentWithoutChangingSource()
    {
        var source = Path.Combine(_root, "test film.json");
        File.Copy(Fixture("5207-v5"), source);
        var original = File.ReadAllText(source);
        var result = await RunAsync("profile", "info", "--profile", source);
        Assert.Equal(0, result.Code);
        Assert.Equal("5207", (string?)result.Json.SelectToken("result.profileName"));
        Assert.Equal(ScanFilmProfileDocumentService.CurrentSchemaVersionValue, (int)result.Json.SelectToken("result.profile.schemaVersion")!);
        Assert.Equal(original, File.ReadAllText(source));
    }

    [Fact]
    public async Task DryRunUsesSettingsSnapshotAndNeverTouchesUsbOrOutput()
    {
        var output = Path.Combine(_root, "new folder");
        var original = """{"ScanBulkInReadMode":"1"}""";
        File.WriteAllText(Settings, original);
        var result = await RunAsync("scan", "--profile", Fixture("5207-v5"), "--output", output, "--settings", Settings,
            "--dry-run", "--rows", "16", "--channels", "blue");
        Assert.Equal(0, result.Code);
        Assert.True((bool)result.Json.SelectToken("result.requiresLiveClockVerification")!);
        Assert.Equal("Blue", (string?)result.Json.SelectToken("result.channels[0]"));
        Assert.Equal(16, (int)result.Json.SelectToken("result.rows")!);
        Assert.Contains("[Info]", result.Diagnostics);
        Assert.False(Directory.Exists(output));
        Assert.Equal(original, File.ReadAllText(Settings));
    }

    [Fact]
    public async Task MissingCalibrationIsNotSilentlyIgnored()
    {
        var result = await RunAsync("scan", "--profile", Fixture("5207-v5"), "--settings", Settings, "--dry-run");
        Assert.Equal(5, result.Code);
        Assert.Contains("White", (string?)result.Json["error"]);
    }

    [Fact]
    public async Task MissingRgbIsRejectedBeforeConnectingOrWriting()
    {
        var result = await RunAsync("scan", "--profile", Fixture("5207-v5"), "--settings", Settings,
            "--channels", "Blue", "--format", "png", "--output", _root);
        Assert.Equal(5, result.Code);
        Assert.Empty(Directory.GetDirectories(_root));
    }

    [Theory]
    [InlineData("bad settings")]
    [InlineData("""{"ScanDeviceSettings":"bad json"}""")]
    public async Task CorruptSettingsFailClosed(string content)
    {
        File.WriteAllText(Settings, content);
        var result = await RunAsync("scan", "--profile", Fixture("5207-v5"), "--settings", Settings, "--channels", "Blue", "--dry-run");
        Assert.Equal(5, result.Code);
        Assert.Equal(content, File.ReadAllText(Settings));
    }

    [Fact]
    public async Task QuietOnlySuppressesConsoleDiagnosticsAndFlushesTheLog()
    {
        var path = Path.Combine(_root, "logs", "test.log");
        var result = await RunAsync("profile", "validate", Fixture("future-v8"), "--log-file", path, "--quiet", "--log-level", "warning");
        Assert.Equal(5, result.Code);
        Assert.Empty(result.Diagnostics);
        var log = File.ReadAllText(path);
        Assert.Contains("[Error]", log);
        Assert.DoesNotContain("[Info]", log);
    }

    [Fact]
    public async Task CannotAppendLogToProfile()
    {
        var path = Path.Combine(_root, "input.json");
        File.Copy(Fixture("5207-v5"), path);
        var result = await RunAsync("profile", "validate", path, "--log-file", path);
        Assert.Equal(2, result.Code);
        Assert.Equal(File.ReadAllText(Fixture("5207-v5")), File.ReadAllText(path));
    }

    [Fact]
    public async Task PreCancelledOperationReturns130AndNoOutput()
    {
        using var stdout = new StringWriter();
        var code = await CliApplication.RunAsync(["device", "list", "--json"], stdout, TextWriter.Null, new CancellationToken(true));
        Assert.Equal(130, code);
        Assert.False((bool)JObject.Parse(stdout.ToString())["ok"]!);
    }

    [Fact]
    public async Task BlockedOutputFailsBeforeDeviceAccess()
    {
        var result = await RunAsync("scan", "--profile", Fixture("5207-v5"), "--settings", Settings, "--channels", "Blue", "--output", Settings);
        Assert.Equal(7, result.Code);
        Assert.Equal("{}", File.ReadAllText(Settings));
    }

    [Fact]
    public async Task CalibrationNeverOverwritesAnExistingFileOrUsesTheOutputAsALog()
    {
        var source = Fixture("5207-v5");
        var path = Path.Combine(_root, "copy.json");
        File.WriteAllText(path, "original");
        var blocked = await RunAsync("calibrate", "white", "--yes", "--profile", source, "--settings", Settings, "--save-profile", path);
        Assert.Equal(7, blocked.Code);
        var collision = await RunAsync("calibrate", "black", "--yes", "--profile", source, "--log-file", path, "--save-profile", path);
        Assert.Equal(2, collision.Code);
        Assert.Equal("original", File.ReadAllText(path));
    }

    [Fact]
    public async Task CalibrationInJsonModeRequiresAnInteractiveTerminal()
        => Assert.Equal(8, (await RunAsync("calibrate", "auto", "--yes", "--settings", Settings)).Code);

    [Fact]
    public async Task HeadlessRegistrationResolvesAllScannerDependencies()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILocalSettingsService>(new LocalSettingsSnapshot());
        services.AddSingleton<IPrismLogger>(new PrismLogService(new PrismLogSettingsService(new LocalSettingsSnapshot())));
        services.AddPrismScanner(watchDevices: false);
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        Assert.IsType<ScanImageOutputService>(provider.GetRequiredService<IScanImageOutputService>());
        Assert.IsType<ScanWorkflowService>(provider.GetRequiredService<IScanWorkflowService>());
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
