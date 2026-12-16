using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using PRISM_Utility.Cli;
using PRISM_Utility.Core.Contracts.Services;

namespace PrismUtility.Cli.Tests;

public sealed class BatchCommandTests : IDisposable
{
    private const string BlueJob = """{"profile":"5207-v5.json","channels":["Blue"],"rows":16,"format":"raw","repeat":2,"trial":true}""";
    private readonly string _root = Directory.CreateTempSubdirectory("prism-batch-").FullName;
    private string Jobs => Path.Combine(_root, "batch jobs.json");
    private string Settings => Path.Combine(_root, "settings.json");
    private string Output => Path.Combine(_root, "captures");
    private string Profile => Path.Combine(_root, "5207-v5.json");

    public BatchCommandTests()
    {
        File.WriteAllText(Settings, "{}");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "5207-v5.json"), Profile);
    }

    private void WriteJobs(params string[] jobs)
        => File.WriteAllText(Jobs, $$"""{"version":1,"jobs":[{{string.Join(",", jobs)}}]}""");

    private async Task<JObject> RunAsync(int expectedCode, params string[] args)
    {
        var usbRequested = false;
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var code = await CliApplication.RunAsync(["batch", .. args, "--settings", Settings, "--json"], stdout, stderr,
            configure: services => services.AddSingleton<IUsbService>(_ =>
            {
                usbRequested = true;
                throw new InvalidOperationException("Batch validation attempted to access USB.");
            }));

        Assert.False(usbRequested);
        Assert.False(Path.Exists(Output));
        Assert.Equal("{}", File.ReadAllText(Settings));
        var json = JObject.Parse(stdout.ToString());
        Assert.Equal(expectedCode, code);
        Assert.Equal(code, (int)json["exitCode"]!);
        Assert.Equal(code == 0, (bool)json["ok"]!);
        return json;
    }

    [Fact]
    public async Task DryRunResolvesProfilesBesideBatchFileWithoutAnOutputDirectory()
    {
        WriteJobs(BlueJob);
        var batch = File.ReadAllText(Jobs);
        var profile = File.ReadAllText(Profile);

        var json = await RunAsync(0, "--file", Jobs, "--dry-run");

        Assert.True((bool)json.SelectToken("result.dryRun")!);
        Assert.Equal(2, (int)json.SelectToken("result.totalCaptures")!);
        var job = Assert.Single(Assert.IsType<JArray>(json.SelectToken("result.jobs")));
        Assert.Equal(2, (int)job["repeat"]!);
        Assert.Equal("5207", (string?)job["profileName"]);
        Assert.Equal("raw", (string?)job["format"]);
        Assert.Equal("Blue", (string?)job.SelectToken("channels[0]"));
        Assert.Equal(16, (int)job["rows"]!);
        Assert.True((bool)job["trial"]!);
        Assert.False((bool)job["enableMotorTransport"]!);
        Assert.True((bool)job["requiresLiveClockVerification"]!);
        Assert.Equal(batch, File.ReadAllText(Jobs));
        Assert.Equal(profile, File.ReadAllText(Profile));
    }

    [Fact]
    public async Task DryRunCountsRepeatsWithoutExpandingJobsOrCreatingOutput()
    {
        WriteJobs(BlueJob, """{"profile":"5207-v5.json","channels":["green"],"repeat":997}""",
            """{"profile":"5207-v5.json","channels":["blue"]}""");

        var json = await RunAsync(0, "--file", Jobs, "--output", Output, "--dry-run");

        Assert.Equal(1000, (int)json.SelectToken("result.totalCaptures")!);
        Assert.Equal(new[] { 2, 997, 1 }, json.SelectTokens("result.jobs[*].repeat").Select(value => (int)value));
        Assert.Equal("Green", (string?)json.SelectToken("result.jobs[1].channels[0]"));
        Assert.True((bool)json.SelectToken("result.jobs[1].enableMotorTransport")!);
    }

    [Fact]
    public async Task RequiresBatchFileAndRequiresOutputForRealRuns()
    {
        WriteJobs(BlueJob);
        await RunAsync(2, "--dry-run");
        await RunAsync(2, "--file", Jobs);
        await RunAsync(2, "--file", Jobs, "--dry-run", "--rows", "12");
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"version":1,"jobs":[]}""")]
    [InlineData("""{"version":1,"jobs":[null]}""")]
    [InlineData("""{"version":2,"jobs":[{"profile":"5207-v5.json","channels":["Blue"]}]}""")]
    [InlineData("""{"version":1,"version":1,"jobs":[{"profile":"5207-v5.json","channels":["Blue"]}]}""")]
    public async Task InvalidBatchDocumentReturnsValidationError(string json)
    {
        File.WriteAllText(Jobs, json);
        await RunAsync(5, "--file", Jobs, "--dry-run");
    }

    [Theory]
    [InlineData("""{"channels":["Blue"]}""")]
    [InlineData("""{"profile":"5207-v5.json","channels":[]}""")]
    [InlineData("""{"profile":"5207-v5.json","channels":["Blue","BLUE"]}""")]
    [InlineData("""{"profile":"5207-v5.json","channels":["Purple"]}""")]
    [InlineData("""{"profile":"5207-v5.json","channels":["Blue"],"format":"jpeg"}""")]
    [InlineData("""{"profile":"5207-v5.json","channels":["Blue"],"rows":0}""")]
    [InlineData("""{"profile":"5207-v5.json","channels":["Blue"],"repeat":0}""")]
    [InlineData("""{"profile":"5207-v5.json","channels":["Blue"],"repeat":999}""")]
    [InlineData("""{"profile":"5207-v5.json","channels":["Blue"],"repeat":1,"repeat":2}""")]
    [InlineData("""{"profile":"5207-v5.json","channels":["Blue"],"command":"device list"}""")]
    public async Task InvalidJobOrExcessiveTotalReturnsValidationError(string job)
    {
        WriteJobs(BlueJob, job);
        await RunAsync(5, "--file", Jobs, "--dry-run");
    }

    [Theory]
    [InlineData("""{"profile":"missing.json","channels":["Blue"]}""")]
    [InlineData("""{"profile":"broken.json","channels":["Blue"]}""")]
    [InlineData("""{"profile":"5207-v5.json","channels":["Red"]}""")]
    [InlineData("""{"profile":"5207-v5.json","channels":["Blue"],"format":"png"}""")]
    public async Task InvalidLaterProfileOrPlanRejectsEntireBatchBeforeConnectingOrWriting(string laterJob)
    {
        File.WriteAllText(Path.Combine(_root, "broken.json"), "{");
        WriteJobs(BlueJob, laterJob);

        var preview = await RunAsync(5, "--file", Jobs, "--dry-run");
        var real = await RunAsync(5, "--file", Jobs, "--output", Output);
        Assert.Contains("job 2", (string?)preview["error"], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("job 2", (string?)real["error"], StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("batch jobs.json")]
    [InlineData("later.json")]
    [InlineData("later.log")]
    public async Task LogAndRollingBackupsCannotOverwriteBatchOrLaterProfile(string logName)
    {
        var name = logName == "later.log" ? "later.log.1" : "later.json";
        var laterProfile = Path.Combine(_root, name);
        File.Copy(Profile, laterProfile);
        WriteJobs(BlueJob, $$"""{"profile":"./{{name}}","channels":["Blue"]}""");
        var original = File.ReadAllText(Jobs);

        await RunAsync(2, "--file", Jobs, "--dry-run", "--log-file", Path.Combine(_root, logName));

        Assert.Equal(original, File.ReadAllText(Jobs));
        Assert.Equal(File.ReadAllText(Profile), File.ReadAllText(laterProfile));
        Assert.False(File.Exists(Path.Combine(_root, "later.log")));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
