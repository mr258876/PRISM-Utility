using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using PRISM_Utility.Cli;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;

namespace PrismUtility.Cli.Tests;

// Exercise the command parser, settings, workflow/session coordinators, cleanup and publishing
// together. Only simulate the scanner boundary and keep USB ownership local to each test.
public sealed class ConnectedCommandTests : IDisposable, IScanSessionServiceFactory, IScanWorkflowService
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("PrismConnected-");
    private readonly CancellationTokenSource _stop = new();
    private readonly UsbUsageCoordinator _usage = new();
    private readonly byte[] _image = new byte[16 * ScanDebugConstants.BytesPerLine];
    private string Output => Path.Combine(_root.FullName, "output");
    private string Settings => Path.Combine(_root.FullName, "LocalSettings.json");
    private bool _connected;
    private bool _absent;
    private bool _busy;
    private bool _clockChanged;
    private bool _cancelDuringScan;
    private int _connects;
    private int _disconnects;
    private int _disposals;
    private int _reads;
    private int _restores;
    private int _workflowCalls;
    private int _failAt;
    private int _frames;
    private bool _cancelSecondFrame;
    private bool _restoreFailure;
    private string _settingsJson = "{}";
    private bool _segmented;
    private ScanMotorState[] _motors =
    [
        new(2, true, false, true, 0, 500_000, 0),
        new(0, false, false, true, 0, 500_000, 0),
        new(1, false, false, true, 0, 500_000, 0)
    ];
    private ScanWorkflowRequest? _request;

    [Fact]
    public async Task DeviceInfo_ReportsLiveParameters()
    {
        var response = await RunAsync(0, "device", "info");
        var result = response.GetProperty("result");
        Assert.Equal("mock-in", result.GetProperty("targets").GetProperty("bulkInDeviceId").GetString());
        Assert.Equal(137, result.GetProperty("singleTransferMaxRows").GetInt32());
        Assert.Equal(52_000, result.GetProperty("parameters").GetProperty("sysClockKhz").GetInt32());
    }

    [Fact]
    public async Task DeviceStatus_ReportsConnectedSnapshotBeforeClosing()
    {
        var response = await RunAsync(0, "device", "status");
        var result = response.GetProperty("result");
        Assert.True(result.GetProperty("isConnected").GetBoolean());
        Assert.Equal(71, result.GetProperty("illumination").GetProperty("led1Level").GetInt32());
        Assert.Equal(2, result.GetProperty("motors")[0].GetProperty("motorId").GetInt32());
        Assert.Equal(0, _reads);
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 4)]
    public async Task ConnectionError_DistinguishesAbsentHardwareAndOtherProcess(bool busy, int exitCode)
    {
        _busy = busy;
        _absent = !busy;
        var response = await RunAsync(exitCode, "device", "info");
        Assert.Equal(busy ? ScannerProcessLock.BusyMessage : "619C/619D not detected.", response.GetProperty("error").GetString());
        Assert.Equal(busy ? 0 : 1, _connects);
        Assert.Equal(0, _reads);
    }

    [Fact]
    public async Task RawScan_UsesLiveClockAndPublishesOneCompleteCapture()
    {
        _image[0] = 0xAD;
        _image[^1] = 0x47;
        var response = await ScanAsync(0);
        Assert.Equal(2, _reads);
        Assert.Equal(16, _request!.Rows);
        Assert.Equal((uint)52_000, _request.PassParameterProfiles[0].SysClockKhz);
        Assert.Equal("Blue", _request.PassChannelRoles[0]);
        Assert.All(_request.PassChannelRoles.Skip(1), role => Assert.Equal("Unused", role));

        var result = response.GetProperty("result");
        var directory = Assert.Single(Directory.GetFileSystemEntries(Output));
        Assert.Equal(directory, result.GetProperty("directory").GetString());
        var rawName = Assert.Single(result.GetProperty("files").EnumerateArray()).GetString()!;
        Assert.Equal(_image, await File.ReadAllBytesAsync(Path.Combine(directory, rawName)));
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(directory, "manifest.json")));
        var pass = Assert.Single(manifest.RootElement.GetProperty("passes").EnumerateArray());
        Assert.Equal("Blue", pass.GetProperty("role").GetString());
        Assert.Equal(rawName, pass.GetProperty("rawFile").GetString());
        Assert.Equal(_image.Length, pass.GetProperty("bytes").GetInt32());
    }

    [Fact]
    public async Task DngScan_WritesANativeSingleChannelImageOrFailsBeforeConnectingIfBridgeIsAbsent()
    {
        var native = File.Exists(Path.Combine(AppContext.BaseDirectory, "DngSdkWarpper.dll"));
        var response = await RunAsync(native ? 0 : 7, "scan", "--profile", Path.Combine(AppContext.BaseDirectory, "Fixtures", "5207-v5.json"),
            "--channels", "Blue", "--rows", "16", "--output", Output, "--format", "dng");
        if (!native)
        {
            Assert.Equal(0, _connects);
            Assert.False(Directory.Exists(Output));
            return;
        }

        var dir = response.GetProperty("result").GetProperty("directory").GetString()!;
        var dng = Assert.Single(Directory.GetFiles(dir, "*.dng"));
        var bytes = await File.ReadAllBytesAsync(dng);
        Assert.True(bytes.AsSpan().StartsWith("II*\0"u8) || bytes.AsSpan().StartsWith("MM\0*"u8));
        Assert.True(File.Exists(Path.Combine(dir, "manifest.json")));
    }

    [Fact]
    public async Task PngScan_ComposesRgbWhenTheSecondPhysicalSlotIsUnused()
    {
        var path = Path.Combine(_root.FullName, "rgb.json");
        var documents = new ScanFilmProfileDocumentService();
        var profile = documents.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "5207-v5.json"))).Document!;
        profile.ChannelProfiles["Red"] = profile.ChannelProfiles["Blue"];
        await File.WriteAllTextAsync(path, documents.Serialize(profile with
        {
            AcquisitionSettings = profile.AcquisitionSettings! with { TransportStrategy = ScanFilmTransportStrategy.ReturnToStart },
            ScanRecipeSettings = new ScanFilmScanRecipeSettings()
        }));

        new Random(27).NextBytes(_image);
        var response = await RunAsync(0, "scan", "--profile", path, "--channels", "Red,Green,Blue",
            "--rows", "16", "--output", Output, "--format", "png");
        var dir = response.GetProperty("result").GetProperty("directory").GetString()!;
        var bytes = await File.ReadAllBytesAsync(Path.Combine(dir, "rgb.png"));
        Assert.True(bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }));
        Assert.Equal(["Blue", "Unused", "Red", "Green"], _request!.PassChannelRoles);
    }

    [Fact]
    public async Task ClockChange_RejectsRequestBeforeAcquisitionAndDropsStagingDirectory()
    {
        _clockChanged = true;
        var response = await ScanAsync(5);
        Assert.Contains("clock", response.GetProperty("error").GetString()!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, _reads);
        Assert.Null(_request);
        Assert.Empty(Directory.GetFileSystemEntries(Output));
    }

    [Fact]
    public async Task CancellationDuringAcquisition_ReleasesSessionAndDropsStagingDirectory()
    {
        _cancelDuringScan = true;
        await ScanAsync(130);
        Assert.NotNull(_request);
        Assert.Empty(Directory.GetFileSystemEntries(Output));
    }

    [Theory]
    [InlineData("single", 1)]
    [InlineData("continuous", 3)]
    public async Task FrameCapture_WritesCompleteRawFramesWithoutTransport(string command, int count)
    {
        string[] counts = count == 1 ? [] : ["--count", count.ToString()];
        var result = await RunAsync(0, ["capture", command, "--rows", "16", "--output", Output, ..counts]);
        var directories = result.GetProperty("result").GetProperty("directories").EnumerateArray().ToArray();
        Assert.Equal(count, directories.Length);
        Assert.Equal(count, _frames);
        Assert.Equal(1, _connects);
        Assert.Null(_request);
        foreach (var directory in directories)
        {
            var path = directory.GetString()!;
            Assert.Equal(_image, await File.ReadAllBytesAsync(Path.Combine(path, "frame.raw")));
            Assert.True(File.Exists(Path.Combine(path, "manifest.json")));
        }
    }

    [Fact]
    public async Task SingleFrameDng_ExportsMonochromeImageAndManifest()
    {
        var native = File.Exists(Path.Combine(AppContext.BaseDirectory, "DngSdkWarpper.dll"));
        var response = await RunAsync(native ? 0 : 7, "capture", "single", "--rows", "16", "--output", Output, "--format", "dng");
        if (!native)
        {
            Assert.Equal(0, _connects);
            return;
        }
        var dir = response.GetProperty("result").GetProperty("directories")[0].GetString()!;
        var dng = Assert.Single(Directory.GetFiles(dir, "*.dng"));
        var bytes = await File.ReadAllBytesAsync(dng);
        Assert.True(bytes.AsSpan().StartsWith("II*\0"u8) || bytes.AsSpan().StartsWith("MM\0*"u8));
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(dir, "manifest.json")));
        Assert.Equal(Path.GetFileName(dng), manifest.RootElement.GetProperty("files")[0].GetString());
    }

    [Fact]
    public async Task CaptureOverTransferLimitWithoutRawIo_UsesSegmentedReads()
    {
        _settingsJson = """{"ScanBulkInRawIoEnabled":"false"}""";
        await RunAsync(0, "capture", "single", "--rows", "138", "--output", Output);
        Assert.True(_segmented);
        var file = Assert.Single(Directory.GetFiles(Output, "*.raw", SearchOption.AllDirectories));
        Assert.Equal(138 * ScanDebugConstants.BytesPerLine, new FileInfo(file).Length);
    }

    [Fact]
    public async Task ContinuousCapture_CancelledSecondFrameLeavesFirstAndNoPartialFiles()
    {
        _cancelSecondFrame = true;
        await RunAsync(130, "capture", "continuous", "--rows", "16", "--count", "3", "--output", Output);
        Assert.Equal(2, _frames);
        var path = Assert.Single(Directory.GetFileSystemEntries(Output));
        Assert.True(File.Exists(Path.Combine(path, "frame.raw")));
    }

    [Fact]
    public async Task TruncatedFrameIsRejectedBeforePublishing()
    {
        await RunAsync(6, "capture", "single", "--rows", "17", "--output", Output);
        Assert.Empty(Directory.GetFileSystemEntries(Output));
    }

    [Fact]
    public async Task TrialCapture_SkipsTransportAndRestoresTheCcd()
    {
        await RunAsync(0, "capture", "trial", "--profile", Path.Combine(AppContext.BaseDirectory, "Fixtures", "5207-v5.json"),
            "--channels", "Blue,Green", "--rows", "16", "--output", Output);
        Assert.False(_request!.EnableMotorTransport);
        Assert.Null(_request.LinePitchInput);
        Assert.Equal(1, _restores);
        Assert.Equal(2, Directory.GetFiles(Output, "*.raw", SearchOption.AllDirectories).Length);
    }

    [Theory]
    [InlineData("trial", "running")]
    [InlineData("trial", "armed")]
    [InlineData("single", "incomplete")]
    [InlineData("single", "duplicate")]
    [InlineData("continuous", "armed")]
    public async Task CaptureRequiresCompleteIdleMotorStatus(string mode, string fault)
    {
        switch (fault)
        {
            case "running": _motors[2] = _motors[2] with { Running = true }; break;
            case "armed": _motors[0] = _motors[0] with { RemainingSteps = 10 }; break;
            case "incomplete": _motors = _motors[..2]; break;
            case "duplicate": _motors[1] = _motors[0]; break;
        }
        string[] extra = mode switch
        {
            "trial" => ["--profile", Path.Combine(AppContext.BaseDirectory, "Fixtures", "5207-v5.json"), "--channels", "Blue"],
            "continuous" => ["--count", "2"],
            _ => []
        };
        var response = await RunAsync(6, ["capture", mode, "--rows", "16", "--output", Output, ..extra]);
        Assert.Contains("motor", response.GetProperty("error").GetString()!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, _frames + _workflowCalls + _restores);
        Assert.Empty(Directory.GetFileSystemEntries(Output));
    }

    [Theory]
    [InlineData(true, false, 130)]
    [InlineData(true, true, 6)]
    [InlineData(false, true, 6)]
    public async Task TrialRestorationFailureIsReportedEvenAfterCancellation(bool cancel, bool failRestore, int expectedExit)
    {
        _cancelDuringScan = cancel;
        _restoreFailure = failRestore;
        var response = await RunAsync(expectedExit, "capture", "trial", "--profile",
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "5207-v5.json"),
            "--channels", "Blue", "--rows", "16", "--output", Output);
        if (failRestore)
            Assert.Contains("restore CCD", response.GetProperty("error").GetString()!);
        Assert.Equal(1, _restores);
        Assert.Empty(Directory.GetFileSystemEntries(Output));
    }

    [Theory]
    [InlineData(0, 0, 3)]
    [InlineData(2, 6, 1)]
    public async Task Batch_RestoresAfterEachJobAndStopsAtTheFirstFailure(int failAt, int exit, int expected)
    {
        _failAt = failAt;
        var list = Path.Combine(_root.FullName, "batch.json");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "5207-v5.json"), Path.Combine(_root.FullName, "film.json"));
        await File.WriteAllTextAsync(list, """
            {"version":1,"jobs":[
              {"profile":"film.json","rows":16,"channels":["Blue"],"repeat":2},
              {"profile":"film.json","rows":16,"channels":["Green"],"trial":true}
            ]}
            """);
        var response = await RunAsync(exit, "batch", "--file", list, "--output", Output);
        var summary = response.GetProperty(exit == 0 ? "result" : "details");
        Assert.Equal(expected, summary.GetProperty("completed").GetArrayLength());
        Assert.Equal(3, summary.GetProperty("totalCaptures").GetInt32());
        Assert.Equal(expected, Directory.GetFileSystemEntries(Output).Length);
        Assert.Equal(1, _connects);
        Assert.Equal(failAt == 0 ? 3 : failAt, _workflowCalls);
        Assert.Equal(_workflowCalls, _restores);
    }

    [Fact]
    public async Task Batch_SecondJobOverLiveRowLimitRejectsAllBeforeFirstScan()
    {
        _settingsJson = """{"ScanBulkInRawIoEnabled":"false"}""";
        var list = Path.Combine(_root.FullName, "batch.json");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "5207-v5.json"), Path.Combine(_root.FullName, "film.json"));
        await File.WriteAllTextAsync(list, """
            {"version":1,"jobs":[
              {"profile":"film.json","rows":16,"channels":["Blue"]},
              {"profile":"film.json","rows":138,"channels":["Green"]}
            ]}
            """);
        var response = await RunAsync(5, "batch", "--file", list, "--output", Output);
        Assert.Contains("job 2", response.GetProperty("error").GetString());
        Assert.Equal(0, _workflowCalls + _restores);
        Assert.Empty(Directory.GetFileSystemEntries(Output));
    }

    [Fact]
    public async Task EngineeringQueriesUseTheSessionAndOneBasedMotorNumbers()
    {
        var response = await RunAsync(0, "motor", "status", "--motor", "3");
        Assert.Equal(3, response.GetProperty("result").GetProperty("motor").GetInt32());
    }

    private Task<JsonElement> ScanAsync(int expectedExit)
        => RunAsync(expectedExit, "scan", "--profile", Path.Combine(AppContext.BaseDirectory, "Fixtures", "5207-v5.json"),
            "--channels", "Blue", "--rows", "16", "--output", Output);

    private async Task<JsonElement> RunAsync(int expectedExit, params string[] args)
    {
        await File.WriteAllTextAsync(Settings, _settingsJson);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var code = await CliApplication.RunAsync([.. args, "--settings", Settings, "--json"], stdout, stderr, _stop.Token, services =>
        {
            services.AddSingleton<IUsbUsageCoordinator>(_busy ? Fake<IUsbUsageCoordinator>() : _usage);
            services.AddSingleton<IScanSessionServiceFactory>(this);
            services.AddSingleton(Fake<IScanParameterService>());
            services.AddSingleton<IScanWorkflowService>(this);
        });

        Assert.True(code == expectedExit, $"Expected {expectedExit}, got {code}. {stdout} {stderr}");
        using var json = JsonDocument.Parse(stdout.ToString());
        Assert.Equal(code, json.RootElement.GetProperty("exitCode").GetInt32());
        Assert.Equal(code == 0, json.RootElement.GetProperty("ok").GetBoolean());
        Assert.False(_connected);
        Assert.Null(_usage.ActiveLease);
        Assert.Equal(expectedExit == 7 ? 0 : 1, _disconnects);
        Assert.Equal(expectedExit == 7 ? 0 : 1, _disposals);
        Assert.Equal(_settingsJson, await File.ReadAllTextAsync(Settings));
        return json.RootElement.Clone();
    }

    IScanSessionService IScanSessionServiceFactory.CreateSession() => Fake<IScanSessionService>();

    Task<ScanWorkflowResult> IScanWorkflowService.ExecuteAsync(IScanSessionService session, ScanWorkflowRequest request,
        CancellationToken ct, Action<ScanWorkflowProgress>? onProgress, Action<string>? onStatus, Action<string>? onDiagnostic,
        Action<int, int>? onByteProgress, ScanWorkflowRowsAvailableHandler? onRowsAvailable)
    {
        _request = request;
        if (++_workflowCalls == _failAt)
            throw new IOException("Simulated read failure.");
        if (_cancelDuringScan)
            _stop.Cancel();
        ct.ThrowIfCancellationRequested();
        var passes = Enumerable.Range(0, request.PassChannelRoles.Length)
            .Where(index => request.PassChannelRoles[index] != "Unused")
            .Select((slot, pass) => new ScanPassCapture(pass + 1, (byte)slot, true, request.Rows, 1, _image))
            .ToArray();
        return Task.FromResult(new ScanWorkflowResult(request.Rows, passes, 1, request.MotorIntervalNs, request.ExposureTicks, request.SysClockKhz));
    }

    private T Fake<T>() where T : class
    {
        var proxy = DispatchProxy.Create<T, ScannerStub>();
        ((ScannerStub)(object)proxy).Handler = Invoke;
        return proxy;
    }

    private object? Invoke(string method)
    {
        switch (method)
        {
            case "get_IsUsbDebugInUse": return false;
            case "TryAcquireLeaseAsync": return ValueTask.FromResult(new UsbUsageLeaseAcquireResult(false, null, null, ScannerProcessLock.BusyMessage));
            case "add_TargetsChanged" or "remove_TargetsChanged": return null;
            case "get_Targets": return new ScanTargetState(!_absent, "mock-in", "mock-out");
            case "get_IsConnected": return _connected;
            case "get_ConnectionToken": return CancellationToken.None;
            case "get_SingleTransferMaxRows": return 137;
            case "ConnectAsync":
                _connects++;
                _connected = !_absent;
                return Task.FromResult(new ScanOperationResult(_connected, _absent ? "619C/619D not detected." : "Connected."));
            case "DisconnectAsync":
                _disconnects++;
                _connected = false;
                return Task.CompletedTask;
            case "DisposeAsync":
                _disposals++;
                return ValueTask.CompletedTask;
            case "GetIlluminationStateAsync":
                return Task.FromResult(new ScanIlluminationState(71, 0, 0, 0, 1, 0, 0, 4, 4, 4, 4));
            case "GetMotionStateAsync":
                return Task.FromResult<IReadOnlyList<ScanMotorState>>(_motors);
            case "ApplyAsync":
                ++_restores;
                if (_restoreFailure)
                    throw new IOException("Simulated CCD write failure.");
                return Task.CompletedTask;
            case "StartSegmentedScanAsync":
                _segmented = true;
                return Task.FromResult(new ScanStartResult(true, "OK", new byte[138 * ScanDebugConstants.BytesPerLine]));
            case "StartScanAsync":
                if (++_frames == 2 && _cancelSecondFrame)
                    _stop.Cancel();
                return Task.FromResult(new ScanStartResult(true, "OK", _image));
            case "LoadAsync":
                _reads++;
                return Task.FromResult(new ScanParameterSnapshot(1234, 1, 7, 2, 8, _clockChanged && _reads > 1 ? 53_000u : 52_000u));
            default: throw new NotSupportedException(method);
        }
    }

    public class ScannerStub : DispatchProxy
    {
        public Func<string, object?> Handler { get; set; } = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => Handler(method!.Name);
    }

    public void Dispose()
    {
        _stop.Dispose();
        _root.Delete(recursive: true);
    }
}
