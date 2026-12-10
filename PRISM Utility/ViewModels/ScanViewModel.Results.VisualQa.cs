#if PRISM_VISUAL_QA
using PRISM_Utility.Core.Models;

namespace PRISM_Utility.ViewModels;

public partial class ScanViewModel
{
    internal void SeedVisualQaHistory()
    {
        if (IsConnected || IsRunning || IsOutputOperationRunning || CapturedResults.Count != 0)
            throw new InvalidOperationException("Results history QA requires an empty, idle, offline session.");

        var assignment = new ScanChannelAssignment("Red", "Green", "Blue", "White", false, false, false, false);
        var firstTime = new DateTimeOffset(new DateTime(2024, 1, 15, 10, 2, 4, DateTimeKind.Local));
        // The selected first and newest captures fit together exactly. Publishing the
        // third releases the unselected middle capture through normal memory retention.
        const long retainedBytes = (8 + 12 * 2) * (long)ScanDebugConstants.BytesPerLine;
        Publish(8, firstTime, 2);
        Publish(6, firstTime.AddSeconds(61), 3);
        Publish(12, firstTime.AddSeconds(122), 0, 1);

        void Publish(int rows, DateTimeOffset capturedAt, params byte[] slots)
        {
            var passes = new List<ScanPassCapture>();
            foreach (var slot in slots)
            {
                var pixels = new byte[rows * ScanDebugConstants.BytesPerLine];
                new Random(rows).NextBytes(pixels);
                passes.Add(new ScanPassCapture(passes.Count + 1, slot, true, rows, 0, pixels));
            }
            var result = new ScanWorkflowResult(rows, passes, 0, 0, 1200, 52000);
            RememberCompletedCapture(result, assignment, WhiteLightSource.DedicatedLed,
                new Dictionary<string, ScanChannelCalibrationProfile>(), "Offline QA", capturedAt,
                ScanColorManagementOptions.CreateDefault(), ScanChannelAlignmentMode.Ecc, ScanDngExportMode.LinearRaw4,
                retainedBytes);
        }
    }
}
#endif
