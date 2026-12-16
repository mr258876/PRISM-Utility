using System.Threading.Channels;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed class ScanFifoClearTests
{
    [Fact]
    public void ClearRequest_IsVendorOutOnDeviceWithNoPayload()
    {
        var setup = UsbBulkDuplexSession.BuildClearImageFifoRequest();
        Assert.Equal(0x40, setup.RequestType);
        Assert.Equal(0x35, setup.Request);
        Assert.Equal(0, setup.Value);
        Assert.Equal(0, setup.Index);
        Assert.Equal(0, setup.Length);
    }

    [Theory]
    [InlineData(ScanBulkInReadMode.SingleRequest)]
    [InlineData(ScanBulkInReadMode.MultiBuffered)]
    public async Task ClearsBeforeArmingAndPreservesFirstImageBytes(ScanBulkInReadMode mode)
    {
        var scanner = new Scanner();
        var result = await scanner.RunAsync(mode);
        Assert.True(result.Success, result.Message);
        Assert.Equal(new[] { "rows", "clear", "stale", "idle", mode.ToString(), "start" }, scanner.Events);
        Assert.Equal(1, result.ImageBytes![0]);
        Assert.Equal(ScanDebugConstants.BytesPerLine, result.ImageBytes.Length);
    }

    [Fact]
    public async Task SegmentedScan_ClearsEveryHardwareStartAndDrainsHostOnce()
    {
        var scanner = new Scanner();
        var result = await scanner.RunAsync(segments: 2);
        Assert.True(result.Success, result.Message);
        Assert.Equal(new[] {
            "rows", "clear", "stale", "idle", "SingleRequest", "start",
            "rows", "clear", "SingleRequest", "start" }, scanner.Events);
        Assert.Equal(1, result.ImageBytes![0]);
        Assert.Equal(2, result.ImageBytes[ScanDebugConstants.BytesPerLine]);
    }

    [Fact]
    public async Task BusyWriter_LeavesFifoUntouched()
    {
        var scanner = new Scanner { Busy = true };
        var result = await scanner.RunAsync();
        Assert.False(result.Success);
        Assert.Contains("BUSY", result.Message);
        Assert.Equal(new[] { "rows" }, scanner.Events);
    }

    [Fact]
    public async Task CancellationDuringClear_PreventsAnyImageReadOrStart()
    {
        var scanner = new Scanner { CancelOnClear = true };
        var result = await scanner.RunAsync();
        Assert.False(result.Success);
        Assert.Null(result.ImageBytes);
        Assert.Equal(new[] { "rows", "clear" }, scanner.Events);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task FailedClear_BlocksArmAndStartForThatSegment(int failedSegment)
    {
        var scanner = new Scanner { FailClearAt = failedSegment };
        var result = await scanner.RunAsync(segments: failedSegment);
        Assert.False(result.Success);
        Assert.Null(result.ImageBytes);
        Assert.Contains("EP2", result.Message);
        Assert.Equal(failedSegment - 1, scanner.Events.Count(e => e == "start"));
        Assert.Equal("clear", scanner.Events.Last());
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(2, false)]
    public async Task InterruptedImageRead_StopsOnlyStartedSegmentAndWaitsForStopAck(int segment, bool cancel)
    {
        var scanner = new Scanner { InterruptAt = segment, CancelRead = cancel };
        var diagnostics = new List<string>();

        var result = await scanner.RunAsync(segments: segment == 1 ? 1 : 3, onDiagnostic: diagnostics.Add);

        Assert.False(result.Success);
        Assert.Null(result.ImageBytes);
        Assert.Equal(cancel, result.IsCanceled);
        Assert.Contains(cancel ? "Scan stopped." : "image read failed", result.Message);
        Assert.Equal(segment, scanner.Events.Count(e => e == "start"));
        Assert.Single(scanner.Events, e => e == "stop");
        Assert.Equal("stop", scanner.Events.Last());
        Assert.True(scanner.StopTokenWasUsable);
        Assert.Contains(diagnostics, entry => entry.Contains("STOP_SCAN ACK received", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CancellationWaitingForDoneAck_StopsAndReturnsCancellation()
    {
        var scanner = new Scanner { CancelAfterImage = true };
        var diagnostics = new List<string>();

        var result = await scanner.RunAsync(onDiagnostic: diagnostics.Add);

        Assert.True(result.IsCanceled);
        Assert.Equal("stop", scanner.Events.Last());
        Assert.Contains(diagnostics, entry => entry.Contains("STOP_SCAN ACK received", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RejectedStopAck_IsReportedWithoutReplacingImageReadFailure()
    {
        var scanner = new Scanner { InterruptAt = 1, StopStatus = 0xEE };
        var diagnostics = new List<string>();

        var result = await scanner.RunAsync(ScanBulkInReadMode.MultiBuffered, onDiagnostic: diagnostics.Add);

        Assert.False(result.Success);
        Assert.False(result.IsCanceled);
        Assert.Contains("image read failed", result.Message);
        Assert.Contains(diagnostics, entry => entry.Contains("STOP_SCAN ACK status: USB_STATUS_HW_ERROR", StringComparison.Ordinal));
        Assert.DoesNotContain(diagnostics, entry => entry.Contains("STOP_SCAN ACK received", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MissingDoneAck_RetainsGraceCheckAndStopsOnce()
    {
        var scanner = new Scanner { StartStatus = 0xE5 };
        var diagnostics = new List<string>();

        var result = await scanner.RunAsync(onDiagnostic: diagnostics.Add);

        Assert.False(result.Success);
        Assert.False(result.IsCanceled);
        Assert.Contains("done ACK not received in time", result.Message);
        Assert.Contains(diagnostics, entry => entry.Contains("grace wait", StringComparison.Ordinal));
        Assert.Single(scanner.Events, e => e == "stop");
    }

    internal sealed class Scanner
    {
        public List<string> Events { get; } = [];
        public bool Busy { get; init; }
        public int FailClearAt { get; init; }
        public bool CancelOnClear { get; init; }
        public int InterruptAt { get; init; }
        public bool CancelRead { get; init; }
        public bool CancelAfterImage { get; init; }
        public byte StartStatus { get; init; }
        public byte StopStatus { get; init; }
        public bool StopTokenWasUsable { get; private set; }
        private CancellationTokenSource? _scan;
        private readonly Channel<byte[]> _acks = Channel.CreateUnbounded<byte[]>();
        private TaskCompletionSource<byte[]>? _read;
        private int _segment;
        private bool _stale = true;

        public async Task<ScanStartResult> RunAsync(ScanBulkInReadMode mode = ScanBulkInReadMode.SingleRequest, int segments = 1,
            IPrismLogger? logger = null, Action<string>? onDiagnostic = null)
        {
            var protocol = new ScanProtocolService();
            var channel = new ScanAckChannel(protocol);
            var runner = new ScanExecutionRunner(protocol, new SettingsService(mode), channel, logger);
            using var control = new Session(this, false);
            using var image = new Session(this, true);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            // The connection's ACK reader outlives cancellation of one scan.
            using var scan = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            _scan = scan;
            channel.Start(control, timeout.Token);
            void InterruptPendingRead(string status)
            {
                if (_segment != InterruptAt || !status.Contains("receiving image lines", StringComparison.Ordinal))
                    return;
                if (CancelRead)
                    scan.Cancel();
                else
                    _read!.SetException(new IOException("image read failed"));
            }
            void ReportDiagnostic(string message)
            {
                onDiagnostic?.Invoke(message);
                if (CancelAfterImage && message.Contains("619C image bytes:", StringComparison.Ordinal))
                    scan.Cancel();
            }
            try
            {
                Action<string>? status = InterruptAt > 0 ? InterruptPendingRead : null;
                Action<string>? diagnostic = CancelAfterImage ? ReportDiagnostic : onDiagnostic;
                return segments == 1
                    ? await runner.StartScanAsync(control, image, 1, scan.Token, status, diagnostic)
                    : await runner.StartSegmentedScanAsync(control, image, segments, 1, scan.Token, status, diagnostic);
            }
            finally
            {
                timeout.Cancel();
                await channel.StopAsync();
            }
        }

        private sealed class Session(Scanner scanner, bool image) : IUsbBulkDuplexSession
        {
            public async Task<(int transferred, byte[] data)> ReadBulkInOnceAsync(int bufferSize, int timeoutMs, CancellationToken ct)
            {
                if (!image)
                {
                    var ack = await scanner._acks.Reader.ReadAsync(ct);
                    return (ack.Length, ack);
                }

                if (scanner._stale)
                {
                    scanner._stale = false;
                    scanner.Events.Add("stale");
                    return (1, new byte[] { 0xFF });
                }

                scanner.Events.Add("idle");
                return (0, Array.Empty<byte>());
            }

            public Task<int> WriteBulkOutAsync(byte[] data, int timeoutMs, CancellationToken ct)
            {
                Assert.False(image);
                var opcode = data[1];
                byte status = 0;
                byte completed = 0;
                if (opcode == ScanDebugConstants.UsbCmdSetScanLines)
                {
                    scanner.Events.Add("rows");
                    scanner._segment++;
                    if (scanner.Busy)
                        status = 0xE6;
                }
                else if (opcode == ScanDebugConstants.UsbCmdStopScan)
                {
                    scanner.Events.Add("stop");
                    scanner.StopTokenWasUsable = ct.CanBeCanceled && !ct.IsCancellationRequested;
                    status = scanner.StopStatus;
                }
                else
                {
                    Assert.Equal(ScanDebugConstants.UsbCmdStartScan, opcode);
                    scanner.Events.Add("start");
                    status = scanner.StartStatus;
                    if (scanner.InterruptAt != scanner._segment)
                    {
                        var frame = new byte[ScanDebugConstants.BytesPerLine];
                        frame[0] = (byte)scanner._segment;
                        scanner._read!.SetResult(frame);
                        if (!scanner.CancelAfterImage)
                            completed = 1;
                    }
                }

                scanner._acks.Writer.TryWrite([0x5A, opcode, status, 8, 0, 1, 0, 0, 0, completed, 0, 0, 0]);
                return Task.FromResult(data.Length);
            }

            public Task ClearImageFifoAsync(CancellationToken ct)
            {
                Assert.True(image);
                scanner.Events.Add("clear");
                if (scanner.CancelOnClear)
                    scanner._scan!.Cancel();
                if (scanner.FailClearAt == scanner._segment)
                    throw new IOException("FX2 EP2 clear stalled.");
                return Task.CompletedTask;
            }

            private Task<byte[]> Arm(ScanBulkInReadMode mode, CancellationToken ct)
            {
                Assert.True(image);
                scanner.Events.Add(mode.ToString());
                scanner._read = new(TaskCreationOptions.RunContinuationsAsynchronously);
                return scanner._read.Task.WaitAsync(ct);
            }

            public Task<byte[]> ReadBulkInExactAsync(int expectedBytes, int timeoutMs, CancellationToken ct, Action<int, int>? onProgress = null, ScanRowsAvailableHandler? onRowsAvailable = null)
                => Arm(ScanBulkInReadMode.SingleRequest, ct);

            public Task<byte[]> ReadBulkInExactMultiBufferedAsync(int expectedBytes, int transferSize, int maxOutstandingTransfers, int timeoutMs, bool rawIoEnabled, CancellationToken ct, Action<int, int>? onProgress = null, ScanRowsAvailableHandler? onRowsAvailable = null)
                => Arm(ScanBulkInReadMode.MultiBuffered, ct);

            public int? GetBulkInMaxTransferSize() => null;
            public void Dispose() { }
        }
    }

    private sealed class SettingsService(ScanBulkInReadMode mode) : IScanTransferSettingsService
    {
        public event EventHandler? BulkInReadModeChanged { add { } remove { } }
        public ScanBulkInReadMode BulkInReadMode => mode;
        public ScanBulkInTransferOptions DefaultSettings => Settings;
        public ScanBulkInTransferOptions Settings { get; } = new(mode, 16384, 2, 5000, false);
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetBulkInReadModeAsync(ScanBulkInReadMode mode, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SetSettingsAsync(ScanBulkInTransferOptions settings, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
