using System.Globalization;
using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Helpers;
using PRISM_Utility.Models;

namespace PRISM_Utility.ViewModels;

public partial class ScanDebugViewModel
{
    private byte[]? _rawFinalRows;
    private byte[]? _rawStreamingRow;
    private readonly object _rawStreamingPublicationLock = new();
    private (int Session, Guid Capture, int Row, int Completed, byte[] Bytes)? _rawStreamingPublication;
    private int _rawPageEpoch;
    private int _rawCapturePageEpoch = -1;
    private bool _rawPageActive;
    private int _rawCompletedRows;
    private int _rawStreamingRowIndex = -1;
    private int _rawRevision;
    private int _rawRoiRevision;
    private ScanColumnRange? _rawLastColumns;
    private int _rawResultGeneration;
    private Guid _rawCaptureId;
    private Guid? _rawRenderedCaptureId;
    private int _rawPassIndex = -1;
    private string? _rawRole;
    private int _rawWorkerRunning;
    private RawSignalWork? _rawPending;
    private string _rawRowInput = string.Empty;
    private bool _rawRowIsAutomatic = true;
    private ScanRawSignalResult? _rawSignalResult;
    private RawSignalPresentationState _rawSignalPresentationState;
    private string _rawSignalStatusText = "ScanDebug_RawSignalUnavailable".GetLocalized();
    private string _rawSignalSourceText = string.Empty;
    private string _rawSignalStatisticsText = string.Empty;

    public ScanRawSignalResult? RawSignalResult
    {
        get => _rawSignalResult;
        private set
        {
            if (SetProperty(ref _rawSignalResult, value))
            {
                OnPropertyChanged(nameof(ObservationRawSignalResult));
                OnPropertyChanged(nameof(ObservationRawReadoutText));
                OnPropertyChanged(nameof(ObservationRawSampleCountText));
                OnPropertyChanged(nameof(ObservationRawContextText));
                OnPropertyChanged(nameof(RawSignalPresentationText));
            }
        }
    }

    public string RawSignalStatusText
    {
        get => _rawSignalStatusText;
        private set
        {
            if (SetProperty(ref _rawSignalStatusText, value))
            {
                OnPropertyChanged(nameof(ObservationRawStatusText));
                OnPropertyChanged(nameof(RawSignalPresentationText));
            }
        }
    }

    public string RawSignalSourceText
    {
        get => _rawSignalSourceText;
        private set
        {
            if (SetProperty(ref _rawSignalSourceText, value))
            {
                OnPropertyChanged(nameof(ObservationRawSourceText));
                OnPropertyChanged(nameof(ObservationRawSourceVisibility));
            }
        }
    }

    public string RawSignalStatisticsText
    {
        get => _rawSignalStatisticsText;
        private set
        {
            if (SetProperty(ref _rawSignalStatisticsText, value))
                OnPropertyChanged(nameof(ObservationRawStatisticsText));
        }
    }

    public string RawSignalRowInput
    {
        get => _rawRowInput;
        set
        {
            if (!SetProperty(ref _rawRowInput, value))
                return;
            _rawRowIsAutomatic = false;
            OnPropertyChanged(nameof(ObservationRawRowInput));
            NotifyRawSignalSelectionChanged();
            RefreshRawSignal();
        }
    }

    // Row indices remain zero based in capture evidence and analysis. The precision control
    // is one based, matching the position shown to the person inspecting the image.
    public string RawSignalDisplayRowInput
    {
        get => int.TryParse(ObservationRawRowInput, NumberStyles.None, CultureInfo.InvariantCulture, out var row)
            ? ((long)row + 1).ToString(CultureInfo.InvariantCulture) : ObservationRawRowInput;
        set
        {
            // Two-way binding may echo a freshly published position. That is not
            // a request to stop following the latest completed row.
            if (!CanSelectRawSignalRow || string.Equals(value, RawSignalDisplayRowInput, StringComparison.Ordinal))
                return;
            if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var displayedRow) && displayedRow > 0)
                SelectRawSignalRow(displayedRow - 1);
            else
                RawSignalRowInput = string.Empty;
        }
    }

    public bool CanSelectRawSignalRow => IsObservationLive && _rawCaptureId != Guid.Empty
        && _rawRole is not null && _rawCompletedRows > 0;

    public bool CanSelectRawSignalRowFromPreview => CanSelectRawSignalRow && ObservationFrame is not null
        && !(IsWaterfallEnabled && IsWaterfallCompressedEnabled)
        && (_lastWorkflowResult is null || GetSingleActiveRoleIndex(_lastWorkflowChannelAssignment
            ?? BuildCapturedWorkflowChannelAssignment(_lastWorkflowResult)) >= 0);

    public bool IsRawSignalFollowingLatest
    {
        get => _rawRowIsAutomatic;
        set
        {
            if (!CanSelectRawSignalRow || _rawRowIsAutomatic == value)
                return;
            _rawRowIsAutomatic = value;
            if (value)
                SetRawRowInput(_rawCompletedRows - 1);
            NotifyRawSignalSelectionChanged();
            RefreshRawSignal();
        }
    }

    public string RawSignalPositionText
    {
        get
        {
            var completed = IsObservationLive ? _rawCompletedRows : VisibleObservationEvidence?.CompletedRows ?? 0;
            return int.TryParse(ObservationRawRowInput, NumberStyles.None, CultureInfo.InvariantCulture, out var row)
                && completed > 0 && row >= 0 && row < completed
                ? "ScanDebug_RawSignalPosition".GetLocalizedFormatOrFallback("Row {0} of {1}", row + 1, completed)
                : string.Empty;
        }
    }

    public string RawSignalSelectionHintText => !CanSelectRawSignalRow
        ? (IsObservationLive ? "ScanDebug_RawSignalSelectEmpty" : "ScanDebug_RawSignalSelectSnapshot").GetLocalized()
        : IsWaterfallEnabled && IsWaterfallCompressedEnabled
        ? "ScanDebug_RawSignalSelectAveragedWaterfall".GetLocalized()
        : !CanSelectRawSignalRowFromPreview ? "ScanDebug_RawSignalSelectComposite".GetLocalized()
        : IsWaterfallEnabled ? "ScanDebug_RawSignalSelectWaterfall".GetLocalized()
        : "ScanDebug_RawSignalSelectImage".GetLocalized();

    public string RawSignalPresentationText => !IsObservationLive
        || _rawSignalPresentationState is RawSignalPresentationState.Empty or RawSignalPresentationState.Ready
        ? RawSignalSelectionHintText : ObservationRawStatusText;

    private enum RawSignalPresentationState { Empty, Calculating, Ready, Error }

    private void SetRawSignalStatus(string resourceKey)
    {
        _rawSignalPresentationState = resourceKey switch
        {
            "ScanDebug_RawSignalUnavailable" or "ScanDebug_RawSignalUnavailableSource" => RawSignalPresentationState.Empty,
            "ScanDebug_RawSignalCalculating" => RawSignalPresentationState.Calculating,
            "ScanDebug_RawSignalReady" => RawSignalPresentationState.Ready,
            _ => RawSignalPresentationState.Error
        };
        RawSignalStatusText = resourceKey.GetLocalized();
        OnPropertyChanged(nameof(RawSignalPresentationText));
    }

    internal Guid RawSignalCaptureIdentity => _rawCaptureId;

    public void NotifyRawSignalSelectionChanged()
    {
        OnPropertyChanged(nameof(CanSelectRawSignalRow));
        OnPropertyChanged(nameof(CanSelectRawSignalRowFromPreview));
        OnPropertyChanged(nameof(IsRawSignalFollowingLatest));
        OnPropertyChanged(nameof(RawSignalDisplayRowInput));
        OnPropertyChanged(nameof(RawSignalPositionText));
        OnPropertyChanged(nameof(RawSignalSelectionHintText));
        OnPropertyChanged(nameof(RawSignalPresentationText));
    }

    public bool SelectRawSignalPreviewRow(int previewRow)
    {
        if (!CanSelectRawSignalRowFromPreview || ObservationFrame is not { } frame
            || !ScanRawPreviewRowMapping.TryMapPreviewToRaw(previewRow, frame.Height, _rawCompletedRows,
                IsWaterfallEnabled, IsWaterfallCompressedEnabled, out var rawRow))
            return false;
        SelectRawSignalRow(rawRow);
        return true;
    }

    public bool MoveRawSignalRow(int delta)
    {
        if (!CanSelectRawSignalRow)
            return false;
        var current = int.TryParse(_rawRowInput, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            ? parsed : _rawCompletedRows - 1;
        SelectRawSignalRow((int)Math.Clamp((long)current + delta, 0, _rawCompletedRows - 1L));
        return true;
    }

    public bool TryGetRawSignalPreviewRow(out int previewRow)
    {
        previewRow = -1;
        return CanSelectRawSignalRowFromPreview && ObservationFrame is { } frame
            && int.TryParse(_rawRowInput, NumberStyles.None, CultureInfo.InvariantCulture, out var row)
            && ScanRawPreviewRowMapping.TryMapRawToPreview(row, frame.Height, _rawCompletedRows,
                IsWaterfallEnabled, IsWaterfallCompressedEnabled, out previewRow);
    }

    private void SelectRawSignalRow(int row)
    {
        if (!_rawRowIsAutomatic && int.TryParse(_rawRowInput, NumberStyles.None, CultureInfo.InvariantCulture, out var current)
            && current == row)
            return;
        _rawRowIsAutomatic = false;
        SetRawRowInput(row);
        RefreshRawSignal();
    }

    private sealed record RawSignalWork(
        int Revision, int PageEpoch, Guid CaptureId, int PassIndex, string Role, int ResultGeneration,
        int Row, int RoiRevision, ScanColumnRange Columns, byte[] PackedRow);

    private void ActivateRawPage()
    {
        _rawPageEpoch++;
        _rawPageActive = true;
    }

    private void DeactivateRawPage()
    {
        _rawPageActive = false;
        _rawPageEpoch++;
        ClearRawSignal("ScanDebug_RawSignalUnavailable");
    }

    private bool IsRawPageCaptureCurrent()
        => (_rawPageActive || _rawPageEpoch == 0)
            && (_rawCapturePageEpoch < 0 || _rawCapturePageEpoch == _rawPageEpoch);

    private void ClearRawSignal(string reason)
    {
        _rawRevision++;
        _rawPending = null;
        _rawFinalRows = null;
        _rawStreamingRow = null;
        lock (_rawStreamingPublicationLock)
            _rawStreamingPublication = null;
        _rawCompletedRows = 0;
        _rawStreamingRowIndex = -1;
        _rawCaptureId = Guid.Empty;
        _rawPassIndex = -1;
        _rawRole = null;
        RawSignalResult = null;
        RawSignalStatisticsText = string.Empty;
        RawSignalSourceText = string.Empty;
        SetRawSignalStatus(reason);
        NotifyRawSignalSelectionChanged();
    }

    private void BeginRawCapture()
    {
        ClearRawSignal("ScanDebug_RawSignalCalculating");
        _rawRenderedCaptureId = null;
        _rawCapturePageEpoch = _rawPageActive ? _rawPageEpoch : -1;
        _rawRowIsAutomatic = true;
        NotifyRawSignalSelectionChanged();
    }

    private void PublishRawFinal(byte[] imageBytes, int rows, Guid? captureId)
    {
        ClearRawSignal("ScanDebug_RawSignalUnavailableSource");
        if (!_rawPageActive || _rawCapturePageEpoch != _rawPageEpoch
            || captureId is null || captureId == Guid.Empty || _rawRenderedCaptureId != captureId
            || _displayedCaptureEvidence?.Id != captureId
            || rows <= 0)
            return;

        var passIndex = -1;
        var role = _displayedCaptureEvidence.Role;
        var resultGeneration = 0;
        if (_lastWorkflowResult is { } workflow)
        {
            var matches = workflow.Passes.Where(candidate => candidate.Provenance is { } provenance
                && provenance.CaptureId == captureId && candidate.Rows > 0
                && candidate.ImageBytes.Length == (long)candidate.Rows * ScanDebugConstants.BytesPerLine
                && string.Equals(provenance.ChannelRole, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length != 1)
            {
                SetRawSignalStatus("ScanDebug_RawSignalUnavailableComposite");
                return;
            }
            var pass = matches[0];
            passIndex = pass.PassIndex;
            role = pass.Provenance!.ChannelRole;
            resultGeneration = pass.Provenance.CompletedResultVersion;
            imageBytes = pass.ImageBytes;
            rows = pass.Rows;
        }
        else if (role is null || !string.Equals(role, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase)
            || !ScanChannelRoleHelper.IsActiveRole(role)
            || imageBytes.Length != (long)rows * ScanDebugConstants.BytesPerLine)
            return;

        // Completed scan results own their buffers until the next scan replaces them; only the selected row is copied for the worker.
        _rawFinalRows = imageBytes;
        _rawCompletedRows = rows;
        _rawCaptureId = captureId.Value;
        _rawPassIndex = passIndex;
        _rawRole = role;
        _rawResultGeneration = resultGeneration;
        if (_rawRowIsAutomatic)
            SetRawRowInput(rows - 1);
        NotifyRawSignalSelectionChanged();
        RefreshRawSignal();
    }

    private void CopyRawStreamingRow(int sessionVersion, Guid captureId, byte[] imageBytes, int completedRows)
    {
        if (!_rawPageActive || _rawCapturePageEpoch != _rawPageEpoch || completedRows <= 0
            || imageBytes.Length < (long)completedRows * ScanDebugConstants.BytesPerLine)
            return;
        var requestedRow = _rawRowIsAutomatic ? completedRows - 1 :
            int.TryParse(_rawRowInput, NumberStyles.None, CultureInfo.InvariantCulture, out var selected) ? selected : -1;
        if (requestedRow < 0 || requestedRow >= completedRows)
            requestedRow = completedRows - 1;
        var row = new byte[ScanDebugConstants.BytesPerLine];
        Buffer.BlockCopy(imageBytes, requestedRow * row.Length, row, 0, row.Length);
        lock (_rawStreamingPublicationLock)
        {
            _rawStreamingPublication = (sessionVersion, captureId, requestedRow, completedRows, row);
        }
    }

    private void ApplyRawStreamingPublication(int sessionVersion, int renderedRows)
    {
        (int Session, Guid Capture, int Row, int Completed, byte[] Bytes)? publication;
        lock (_rawStreamingPublicationLock)
        {
            publication = _rawStreamingPublication;
            if (publication is { } candidate && candidate.Session == sessionVersion && candidate.Completed == renderedRows)
                _rawStreamingPublication = null;
        }
        if (publication is not { } snapshot || snapshot.Session != sessionVersion || snapshot.Completed != renderedRows
            || !_rawPageActive || _rawCapturePageEpoch != _rawPageEpoch || !_isStreamingPreviewActive
            || _streamingPreviewSessionVersion != snapshot.Session
            || _pendingCaptureEvidence?.Id != snapshot.Capture || _rawFinalRows is not null)
            return;
        if (!string.Equals(_pendingCaptureEvidence.Role, GetSingleSelectedAcquisitionChannelRole(), StringComparison.OrdinalIgnoreCase))
            return;
        _rawStreamingRow = snapshot.Bytes;
        _rawStreamingRowIndex = snapshot.Row;
        _rawCompletedRows = snapshot.Completed;
        _rawCaptureId = snapshot.Capture;
        _rawPassIndex = -1;
        _rawRole = _pendingCaptureEvidence.Role;
        _rawResultGeneration = 0;
        if (_rawRowIsAutomatic)
            SetRawRowInput(snapshot.Row);
        NotifyRawSignalSelectionChanged();
        RefreshRawSignal();
    }

    private void SetRawRowInput(int row)
    {
        var text = row.ToString(CultureInfo.InvariantCulture);
        SetProperty(ref _rawRowInput, text, nameof(RawSignalRowInput));
        OnPropertyChanged(nameof(ObservationRawRowInput));
        NotifyRawSignalSelectionChanged();
    }

    private void RefreshRawRoiIfChanged()
    {
        var width = _imageDecoder.GetDecodedPixelsPerLine();
        var columns = TryGetObservationRange(width, out var selected) ? selected.Clamp(width) : null;
        if (Equals(columns, _rawLastColumns))
            return;
        _rawLastColumns = columns;
        _rawRoiRevision++;
        if (_rawCompletedRows > 0)
            RefreshRawSignal();
    }

    private void RefreshRawSignal()
    {
        _rawRevision++;
        _rawPending = null;
        RawSignalResult = null;
        RawSignalStatisticsText = string.Empty;
        RawSignalSourceText = string.Empty;
        if (_rawCaptureId == Guid.Empty || _rawRole is null || _rawCompletedRows == 0)
        {
            SetRawSignalStatus("ScanDebug_RawSignalUnavailableSource");
            return;
        }
        if (!int.TryParse(_rawRowInput, NumberStyles.None, CultureInfo.InvariantCulture, out var row)
            || row < 0 || row >= _rawCompletedRows)
        {
            SetRawSignalStatus("ScanDebug_RawSignalInvalidRow");
            return;
        }
        if (!TryGetObservationRange(_imageDecoder.GetDecodedPixelsPerLine(), out var selectedRange))
        {
            SetRawSignalStatus("ScanDebug_RawSignalInvalidRoi");
            return;
        }
        var columns = selectedRange.Clamp(_imageDecoder.GetDecodedPixelsPerLine());
        if (columns.Width == 0)
        {
            SetRawSignalStatus("ScanDebug_RawSignalInvalidRoi");
            return;
        }

        byte[] packedRow;
        if (_rawFinalRows is not null)
        {
            packedRow = new byte[ScanDebugConstants.BytesPerLine];
            Buffer.BlockCopy(_rawFinalRows, row * packedRow.Length, packedRow, 0, packedRow.Length);
        }
        else if (_rawStreamingRowIndex == row && _rawStreamingRow is not null)
            packedRow = _rawStreamingRow;
        else if (TryCopyCompletedStreamingRawRow(row, out var streamingRow))
            packedRow = streamingRow;
        else
        {
            SetRawSignalStatus("ScanDebug_RawSignalCalculating");
            return;
        }

        SetRawSignalStatus("ScanDebug_RawSignalCalculating");
        _rawPending = new RawSignalWork(_rawRevision, _rawPageEpoch, _rawCaptureId, _rawPassIndex, _rawRole,
            _rawResultGeneration, row, _rawRoiRevision, columns, packedRow);
        StartRawWorker();
    }

    private bool TryCopyCompletedStreamingRawRow(int row, out byte[] packedRow)
    {
        packedRow = Array.Empty<byte>();
        lock (_streamingPreviewLock)
        {
            if (!_isStreamingPreviewActive || _pendingCaptureEvidence?.Id != _rawCaptureId
                || _streamingWorkflowPreviewResult is not null || row < 0 || row >= _rawCompletedRows
                || _lineBuffer.Length < (long)_rawCompletedRows * ScanDebugConstants.BytesPerLine)
                return false;
            // The acquisition appends rows. Only bytes already admitted by a successfully
            // rendered preview are copied, so changing a fixed row does not wait for another frame.
            packedRow = new byte[ScanDebugConstants.BytesPerLine];
            Buffer.BlockCopy(_lineBuffer, row * packedRow.Length, packedRow, 0, packedRow.Length);
            return true;
        }
    }

}
