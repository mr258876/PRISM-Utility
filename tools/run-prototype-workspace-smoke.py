"""Launch an isolated PRISM_VISUAL_QA build and capture the native prototype UI.

Each process opens the requested workspace with isolated offline data. Scan
and Results also visit Settings and return through the native history arrow.
Results captures its empty view and two retained sample captures. Screenshots
use RenderTargetBitmap. Python's standard library is sufficient.
"""

import argparse
import hashlib
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import time
import traceback
import uuid


def size_argument(value):
    try:
        width, height = (int(part) for part in value.lower().split("x"))
        if width < 400 or height < 300:
            raise ValueError()
        return width, height
    except ValueError as error:
        raise argparse.ArgumentTypeError("Use WIDTHxHEIGHT, at least 400x300 DIP.") from error


def read_json_when_complete(path):
    try:
        return json.loads(path.read_text(encoding="utf-8-sig"))
    except (FileNotFoundError, PermissionError, json.JSONDecodeError):
        return None


def inspect_png(path, expected_width, expected_height):
    data = path.read_bytes()
    if len(data) < 33 or data[:8] != b"\x89PNG\r\n\x1a\n" or data[12:16] != b"IHDR":
        raise RuntimeError(f"The native capture is not a PNG: {path}")
    width, height = struct.unpack(">II", data[16:24])
    if width <= 0 or height <= 0 or (width, height) != (expected_width, expected_height):
        raise RuntimeError(f"Capture dimensions disagree: PNG {width}x{height}, result {expected_width}x{expected_height}")
    return {"path": str(path), "pixelWidth": width, "pixelHeight": height,
            "bytes": len(data), "sha256": hashlib.sha256(data).hexdigest()}


def check_history_row(record, texts):
    displayed = " ".join(texts)
    if not all(record[key] and record[key] in displayed for key in ("name", "caption", "channels")):
        raise RuntimeError(f"History row missing visible metadata: {record}, rendered {texts}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--executable", required=True, help="Native executable built with -p:PrismVisualQa=true")
    parser.add_argument("--output-directory", required=True, help="Directory for PNGs, request results, and isolated settings")
    parser.add_argument("--page", choices=["ScanDebug", "Scan", "Results", "Settings"], default="ScanDebug",
                        help="Workspace to construct in this isolated process (default ScanDebug)")
    parser.add_argument("--cold-navigation", choices=["wide", "compact"],
                        help="Check only the first visible navigation pane in a new window of this size")
    parser.add_argument("--language", choices=["zh-CN", "en-US"], default="zh-CN")
    parser.add_argument("--theme", choices=["Dark", "Light"], default="Dark")
    parser.add_argument("--wide-size", type=size_argument, help="Wide viewport, default 977x640 for tuning or 1120x640 for Results")
    parser.add_argument("--narrow-size", type=size_argument, default=(800, 640), help="Narrow tuning or Results viewport, default 800x640 DIP")
    parser.add_argument("--timeout-seconds", type=float, default=45, help="Startup and per-request timeout")
    args = parser.parse_args()
    if os.name != "nt":
        parser.error("This smoke test launches a native WinUI application and must run on Windows.")
    args.wide_size = args.wide_size or ((1120, 640) if args.page == "Results" else (977, 640))
    if args.page == "Results" and not args.narrow_size[0] < 1100 <= args.wide_size[0]:
        parser.error("The Results viewports must be on opposite sides of the 1100-DIP history breakpoint.")
    executable = Path(args.executable).expanduser().resolve()
    if not executable.is_file():
        parser.error(f"Executable not found: {executable}")
    if args.timeout_seconds <= 0:
        parser.error("--timeout-seconds must be positive.")

    output = Path(args.output_directory).expanduser().resolve()
    output.mkdir(parents=True, exist_ok=True)
    run_id = uuid.uuid4().hex
    requests = output / "requests" / run_id
    settings = output / "application-data" / run_id
    requests.mkdir(parents=True)
    settings.mkdir(parents=True)
    environment = {key: value for key, value in os.environ.items() if not key.startswith("PRISM_VISUAL_QA_")}
    environment.update({
        "PRISM_VISUAL_QA_REQUEST_DIRECTORY": str(requests),
        "PRISM_VISUAL_QA_LANGUAGE": args.language,
        "PRISM_VISUAL_QA_EMPTY_STATE": "1",
        "PRISM_VISUAL_QA_PAGE": args.page,
        "LocalSettingsOptions__ApplicationDataFolder": str(settings),
    })
    report = {"status": "RUNNING", "runId": run_id, "executable": str(executable),
              "page": args.page, "language": args.language, "theme": args.theme, "requestDirectory": str(requests),
              "settingsDirectory": str(settings), "states": [], "captures": [],
              "scope": "Offline native construction and rendering; no hardware or scheme-save commands."}
    if args.cold_navigation:
        environment["PRISM_VISUAL_QA_COLD_NAVIGATION"] = args.cold_navigation
        report.update(coldNavigation=args.cold_navigation, theme="Application default")
    process = None
    success = False

    def ensure_alive():
        if process is None or process.poll() is not None:
            code = None if process is None else process.returncode
            raise RuntimeError(f"Native PRISM process exited before validation completed (exit code {code}).")

    def wait_for_json(path):
        deadline = time.monotonic() + args.timeout_seconds
        while time.monotonic() < deadline:
            ensure_alive()
            value = read_json_when_complete(path)
            if value is not None:
                return value
            time.sleep(0.1)
        raise TimeoutError(f"Native QA response timed out: {path}")

    def request(**data):
        ensure_alive()
        identifier = uuid.uuid4().hex
        path = requests / f"{identifier}.request.json"
        temporary = path.with_suffix(".tmp")
        payload = {"id": identifier, "targetAutomationId": "ApplicationShell", "outputPath": "", **data}
        temporary.write_text(json.dumps(payload), encoding="utf-8")
        temporary.replace(path)
        response = wait_for_json(path.with_suffix(".result.json"))
        if response.get("id") != identifier or response.get("success") is not True:
            raise RuntimeError(json.dumps({"request": payload, "response": response}, ensure_ascii=False))
        return response

    def check_dimensions(state, include_shell=True):
        dimensions = ["rootWidth", "rootHeight"]
        if include_shell:
            dimensions.extend(["windowRootWidth", "windowRootHeight"])
        for dimension in dimensions:
            if not isinstance(state.get(dimension), (float, int)) or state[dimension] <= 0:
                raise RuntimeError(f"Native {dimension} is empty: {state.get(dimension)}")

    def scenario(name, viewport=None):
        dimensions = {} if viewport is None else {"rootWidth": viewport[0], "rootHeight": viewport[1]}
        kind = "workbench" if args.page == "ScanDebug" else "scan"
        state = request(kind=kind, scenario=name, theme=args.theme, **dimensions)["state"]
        check_dimensions(state, include_shell=args.page == "ScanDebug")
        can_start_key = "canStartSampling" if args.page == "ScanDebug" else "canStart"
        if state.get("isConnected") is not False or state.get(can_start_key) is not False:
            raise RuntimeError("This native smoke test requires an offline, non-runnable scanner session.")
        if args.page == "ScanDebug" and (state.get("trialRows") != "128"
                or state.get("trialRowsEditorMatches") is not True):
            raise RuntimeError(f"Trial rows must show the actual default 128 consistently: "
                               f"{state.get('trialRows')}, {state.get('trialRowsEditorText')!r}, "
                               f"{state.get('trialRowsEditorSelection')!r}")
        if args.page == "Scan" and (state.get("actualSessionConnected") is not False or state.get("isRunning") is not False):
            raise RuntimeError("The Scan workspace must remain disconnected and idle.")
        report["states"].append({"scenario": name, "requestedViewport": viewport, "state": state})
        return state

    def offline_page_state(section=None, destination=None, *, window_width=None, field=None):
        deadline = time.monotonic() + args.timeout_seconds
        while True:
            state = request(kind="state", theme=args.theme, scenario=section, rootWidth=window_width,
                            targetAutomationId=field or "ApplicationShell")["state"]
            if args.page != "Settings" or state.get("isDeviceSettingsLoaded") is True:
                break
            if time.monotonic() >= deadline:
                raise TimeoutError("The isolated default device settings did not finish loading.")
            time.sleep(0.1)
        check_dimensions(state)
        if state.get("page") != f"{args.page}Page" or state.get("isLoaded") is not True:
            raise RuntimeError(f"The requested native page is not loaded: {state}")
        if state.get("actualSessionConnected") is not False:
            raise RuntimeError("The native page must remain disconnected.")
        if args.page == "Results" and state.get("capturedResultCount") != 0:
            raise RuntimeError("The Results capture must use the real empty state, without seeded captures.")
        if args.page == "Settings" and state.get("hasDeviceSettingsChanges") is not False:
            raise RuntimeError("The Settings capture must use untouched default settings.")
        if args.page == "Settings":
            expected = destination or section or "Connection"
            if (not state.get("settingsMenuLabel") or state.get("settingsSelectedTab") != expected
                    or state.get("settingsSection") != expected):
                raise RuntimeError(f"Settings did not select the requested tab {expected}: {state}")
            tabs, pane = state["settingsTabBounds"], state["settingsPaneBounds"]
            if (not tabs or not pane or not tabs["isVisible"] or not pane["isVisible"]
                    or min(tabs["width"], tabs["height"], pane["width"], pane["height"]) <= 0
                    or tabs["x"] < -1 or tabs["x"] + tabs["width"] > pane["x"] + 1
                    or pane["x"] + pane["width"] > state["rootWidth"] + 1
                    or tabs["y"] >= pane["y"] + pane["height"] or pane["y"] >= tabs["y"] + tabs["height"]):
                raise RuntimeError(f"Settings tabs must remain to the left of the editor: {tabs}, {pane}")
            # Check shortcut positioning before capture can scroll the target into view.
            if field:
                bounds = state["targetGeometry"]
                if (not bounds or not bounds["isVisible"] or min(bounds["width"], bounds["height"]) <= 0
                        or bounds["y"] < pane["y"] - 1
                        or bounds["y"] + bounds["height"] > pane["y"] + pane["height"] + 1):
                    raise RuntimeError(f"Settings shortcut {section} did not reveal {field}: {bounds}, {pane}")
        report["states"].append({"scenario": section or "initial", "state": state})
        return state

    def capture(label, target, scroll_target=None, *, kind="capture", **options):
        path = output / f"{label}.png"
        response = request(kind=kind, targetAutomationId=target, outputPath=str(path),
                           scrollAutomationId=scroll_target, **options)
        image = inspect_png(path, response["pixelWidth"], response["pixelHeight"])
        geometry = None
        if scroll_target is not None:
            geometry = request(kind="state", targetAutomationId=scroll_target)["state"].get("targetGeometry")
            if (not isinstance(geometry, dict) or geometry.get("isVisible") is not True
                    or geometry.get("width", 0) <= 0 or geometry.get("height", 0) <= 0
                    or geometry["x"] >= geometry["rootActualWidth"]
                    or geometry["y"] >= geometry["rootActualHeight"]
                    or geometry["x"] + geometry["width"] <= 0
                    or geometry["y"] + geometry["height"] <= 0):
                raise RuntimeError(f"The requested scroll target is not in the native page viewport: {scroll_target}, {geometry}")
        report["captures"].append({"name": label, "target": target, "scrollTarget": scroll_target,
                                   "scrollTargetGeometry": geometry, **image})
        print(f"Captured {label}: {image['pixelWidth']}x{image['pixelHeight']}", flush=True)
        return geometry

    def capture_pair(label, scroll_target=None):
        page_target = "ScanDebugRootGrid" if args.page == "ScanDebug" else "ContentArea"
        for suffix, target in [("page", page_target), ("shell", "ApplicationShell")]:
            capture(f"{label}-{suffix}", target, scroll_target)

    def visible_bounds(name):
        bounds = request(kind="controlBounds", targetAutomationId=name)["state"]["bounds"]
        if not bounds or not bounds["isVisible"] or min(bounds["width"], bounds["height"]) <= 0:
            raise RuntimeError(f"Missing visible control {name}: {bounds}")
        return bounds

    def check_preview_buttons(label, text_buttons, icon_buttons=(), *, allow_wrap=False):
        bounds = {name: visible_bounds(name) for name in (*text_buttons, *icon_buttons)}
        top = bounds[text_buttons[0]]["y"]
        for name, button in bounds.items():
            if ((not allow_wrap and abs(button["y"] - top) > 1) or abs(button["height"] - 32) > 0.5
                    or (name in icon_buttons and abs(button["width"] - 32) > 0.5)):
                raise RuntimeError(f"Unexpected preview toolbar geometry: {bounds}")
        report.setdefault("previewButtonBounds", {})[label] = bounds

    def check_results_panels(layout):
        area = visible_bounds("ResultsLayout")
        preview = visible_bounds("ResultDetailScroller")
        output_panel = visible_bounds("OutputPanel")
        left = area["x"]
        if layout == "wide":
            history = visible_bounds("HistoryPanel")
            if abs(history["x"] - left) > 1:
                raise RuntimeError(f"Unexpected left inset on the Results history: {history}, {area}")
            left = history["x"] + history["width"] + 12
        right = area["x"] + area["width"]
        expected_right = right if layout == "stacked" else output_panel["x"] - 12
        if (abs(preview["x"] - left) > 1 or abs(preview["x"] + preview["width"] - expected_right) > 1
                or abs(output_panel["x"] + output_panel["width"] - right) > 1):
            raise RuntimeError(f"Unexpected {layout} Results panel widths or gaps: {area}, {preview}, {output_panel}")
        if layout == "stacked" and (abs(output_panel["x"] - left) > 1
                                    or abs(output_panel["y"] - preview["y"] - preview["height"] - 12) > 1):
            raise RuntimeError(f"Unexpected stacked Results panel alignment: {preview}, {output_panel}")
        report.setdefault("resultPanelBounds", {})[layout] = {"area": area, "preview": preview, "output": output_panel}

    def check_led_layout(columns):
        grid = visible_bounds("LedMappingGrid")
        fields = [visible_bounds(f"FieldDeviceChannel{channel}Role") for channel in range(1, 5)]
        width = (grid["width"] - 16 * (columns - 1)) / columns
        for index, field in enumerate(fields):
            row, column = divmod(index, columns)
            expected_y = fields[0]["y"] + row * (fields[0]["height"] + 16)
            if (abs(field["width"] - width) > 1 or abs(field["x"] - grid["x"] - column * (width + 16)) > 1
                    or abs(field["y"] - expected_y) > 1):
                raise RuntimeError(f"Expected {columns} even LED mapping columns: {grid}, {fields}")
        report.setdefault("ledMappingBounds", {})[str(columns)] = fields

    def results_scenario(name, viewport=None):
        dimensions = {} if viewport is None else {"rootWidth": viewport[0], "rootHeight": viewport[1]}
        state = request(kind="results", scenario=name, theme=args.theme, **dimensions)["state"]
        report["states"].append({"scenario": name, "requestedViewport": viewport, "state": state})
        check_dimensions(state, include_shell=False)
        if (state.get("page") != "ResultsPage" or state.get("isLoaded") is not True
                or state.get("actualSessionConnected") is not False or state.get("capturedResultCount") != 2):
            raise RuntimeError(f"The offline Results history fixture did not load: {state}")
        if viewport is not None and any(abs(state[key] - size) > 1
                                        for key, size in zip(("rootWidth", "rootHeight"), viewport)):
            raise RuntimeError(f"Results did not reach the requested {viewport} viewport.")
        return state

    def check_results_workspace():
        results_scenario("seedHistory")
        notice = None
        for layout, viewport in [("wide", args.wide_size), ("compact", args.narrow_size)]:
            state = results_scenario("showHistory", viewport)
            if state["historyLayout"] != layout or state["compactPickerOpen"] != (layout == "compact"):
                raise RuntimeError(f"The {layout} history selector did not open in the requested layout.")
            records = state["expectedRecords"]
            rendered = state["renderedRecords"]
            if len(records) != 2 or len(rendered) != 2:
                raise RuntimeError(f"Expected two rendered history choices in {layout} layout.")
            for record, texts, (sequence, time, rows, channels) in zip(records, rendered, [
                    ("003", "10:04:06", 12, "R / G"), ("001", "10:02:04", 8, "B")]):
                if (not record["name"].endswith(sequence) or record["time"] != time or record["rows"] != rows
                        or time not in record["caption"] or str(rows) not in record["caption"]
                        or record["channels"] != channels):
                    raise RuntimeError(f"Unexpected Results fixture or caption: {record}")
                check_history_row(record, texts)
            if layout == "compact":
                capture("compact-results-history-menu", "ResultsHistoryPopup")
            for index, name in enumerate(("selectFirst", "selectSecond")):
                selected = results_scenario(name)
                if selected["selectedIndex"] != index or selected["selectorIndex"] != index:
                    raise RuntimeError(f"The {layout} history control did not select record {index}.")
                if index == 0:
                    check_results_panels("stacked" if viewport[0] < 760 else layout)
                if layout == "wide" and index == 0:
                    check_preview_buttons("zoom", ("PreviewFitButton", "PreviewActualSizeButton"),
                                          ("PreviewZoomOutButton", "PreviewZoomInButton"))
                if layout == "compact":
                    if selected["compactPickerOpen"]:
                        raise RuntimeError("The compact result picker stayed open after choosing a result.")
                    check_history_row(records[index], selected["compactSelectionTexts"])
                message = selected["notice"]
                if not message["inViewport"] or not message["text"] or (notice is not None and message["text"] != notice):
                    raise RuntimeError(f"The history release message is missing or clipped in {layout} layout: {message}")
                notice = message["text"]
                capture_pair(f"{layout}-history-{index + 1}")
        if args.narrow_size[0] >= 760:
            results_scenario("selectFirst", (752, args.narrow_size[1]))
            check_results_panels("stacked")
            capture("stacked-results-shell", "ApplicationShell")

    def check_workspace():
        if args.cold_navigation:
            capture(f"cold-navigation-{args.cold_navigation}", "ApplicationShell",
                    kind="coldNavigation", scenario=args.cold_navigation)
        else:
            for theme in ("Light", "Dark"):
                capture(f"canvas-{theme.lower()}", "ApplicationShell", kind="workspaceCanvas", theme=theme)

            # The page is still in its empty startup state, without a seeded scan or scheme.
            if args.page == "ScanDebug":
                def check_exposure_panel(state, expected):
                    if (state["referenceExpanded"] != (expected == "references")
                            or state["channelPresetExpanded"] != (expected == "presets")):
                        raise RuntimeError(f"Expected exposure panel {expected}, got references="
                                           f"{state['referenceExpanded']}, presets={state['channelPresetExpanded']}.")
                    for key in ("activeSection", "selectedChannel", "profileDraftSha256"):
                        if state[key] != initial[key]:
                            raise RuntimeError(f"Opening {expected} changed {key}.")

                initial = scenario("fluentSampling")
                if initial["footerVisibility"] != "Collapsed" or initial["visibleObservationLabel"] is not None:
                    raise RuntimeError("Empty tuning preview shows a sample label.")
                scenario("trialHardwareOverrides")
                check_preview_buttons("header", ("PreviewToggleButton",))
                capture_pair("initial-exposure")
                sections = {"fluentSampling": initial.get("activeSection")}
                def visible_element(state, name):
                    return any(item["name"] == name and item["visible"] and item["width"] > 0 and item["height"] > 0
                               for item in state["elements"])

                def check_preview_popups(sample):
                    if visible_element(sample, "OperationFeedbackButton"):
                        raise RuntimeError("An empty pending notice queue must not take toolbar space.")
                    tabs = {"previewTools": "PreviewDisplayToolsContent", "overlays": "OverlayToolsContent",
                            "range": "ObservationSelectionContent", "compare": "ObservationCompareContent"}
                    for name, panel in tabs.items():
                        state = scenario(name)
                        if (not state["previewToolsOpen"] or state["exportToolsOpen"]
                                or [p for p in tabs.values() if visible_element(state, p)] != [panel]
                                or not visible_element(state, "FreezeObservationButton")):
                            raise RuntimeError(f"Expected one active tools panel, {panel}.")
                        capture(f"tools-{name}", "PreviewToolsPopup")
                    baseline = scenario("baseline")
                    if not baseline["hasObservationBaseline"]:
                        raise RuntimeError("Could not take an observation baseline.")
                    scenario("compare")
                    capture("tools-baseline", "PreviewToolsPopup")
                    scenario("clearBaseline")
                    export = scenario("exportTools")
                    if not export["exportToolsOpen"] or export["previewToolsOpen"]:
                        raise RuntimeError("DNG export must open in its own flyout.")
                    for key in ("activeSection", "previewVisible", "previewPanelWidth", "editorPanelWidth", "profileDraftSha256"):
                        if export[key] != sample[key]:
                            raise RuntimeError(f"Opening DNG export changed {key}.")
                    capture("export-dng", "DataExportPopup")
                    hidden = scenario("previewHidden")
                    if hidden["exportToolsOpen"] or hidden["previewVisible"]:
                        raise RuntimeError("Collapsing preview left the export tools open.")
                    notice = scenario("toolbarNotice")
                    if notice["operationNoticeCount"] != 1 or not visible_element(notice, "OperationFeedbackButton"):
                        raise RuntimeError("A pending notice must be reachable without the preview.")
                    capture("pending-notice", "ApplicationShell")
                    if not scenario("toolbarFeedback")["feedbackOpen"]:
                        raise RuntimeError("Could not inspect pending notices.")
                    capture("notice-list", "PendingNoticesPopup")
                    done = scenario("toolbarAcknowledge")
                    if (done["operationNoticeCount"] or done["feedbackOpen"]
                            or done["focusedControl"] != "PreviewToggleButton" or visible_element(done, "OperationFeedbackButton")):
                        raise RuntimeError("Acknowledging the last notice must close and hide its entry.")
                    scenario("fluentPreview")

                def check_editor_header(state, motion):
                    if (visible_element(state, "MotorAxisSelectorBar") != motion
                            or visible_element(state, "PrototypeChannelHeaderHost") == motion):
                        raise RuntimeError("The editor must show either the optical channel or the motor axis.")
                    if motion:
                        axis = state["selectedMotorAxis"]
                        if (state["motorSelector"] != str(axis)
                                or state["selectedMotorControls"] != [axis == n for n in (1, 2, 3)]):
                            raise RuntimeError("Motor selector and visible editor disagree.")

                def check_roi_row(state, target):
                    controls = {item["name"]: item for item in state["elements"]}
                    box, toggle = (controls[target + "Roi" + suffix] for suffix in ("TargetComboBox", "EditToggleButton"))
                    if (not box["visible"] or not toggle["visible"] or min(box["width"], toggle["width"]) <= 0
                            or abs(box["y"] - toggle["y"]) > 1 or abs(box["height"] - toggle["height"]) > 1
                            or abs(toggle["x"] - box["x"] - box["width"] - 8) > 1):
                        raise RuntimeError(f"ROI target and image selection must share one row: {box}, {toggle}")

                views = [
                    ("exposure", "fluentSampling", "ExposureMicrosecondsTextBox", "ManualReferenceLevelsCard"),
                    ("black-white", "fluentBlackWhite", "CalibrationModeComboBox", "AutoCalibrationActions"),
                    ("focus", "fluentFocus", None, None),
                    ("motion", "fluentMotion", "Motor1DetailsExpander", "PrototypeAxisStatusPanel"),
                ]
                for size_name, viewport in [("wide", args.wide_size), ("narrow", args.narrow_size)]:
                    for index, (label, name, top_target, lower_target) in enumerate(views):
                        state = scenario(name, viewport if index == 0 else None)
                        section = state.get("activeSection")
                        if not isinstance(section, int) or any(
                                value == section for other, value in sections.items() if other != name):
                            raise RuntimeError(f"The {name} request did not select its own workbench section: {section}")
                        if name in sections and sections[name] != section:
                            raise RuntimeError(f"The {name} section changed between window sizes.")
                        sections[name] = section
                        check_editor_header(state, name == "fluentMotion")
                        if name == "fluentBlackWhite":
                            check_roi_row(state, "Adc")
                            if visible_element(state, "ChannelCalibrationPrimaryActions"):
                                raise RuntimeError("Black / white repeats the offline status.")
                        if name == "fluentFocus":
                            check_roi_row(state, "Focus")
                            if visible_element(state, "AutofocusSummaryText"):
                                raise RuntimeError("Focus repeats the offline status.")
                        capture_pair(f"{size_name}-{label}", top_target)
                        if name == "fluentSampling":
                            check_exposure_panel(state, "closed")
                            check_exposure_panel(scenario("fluentReferences"), "references")
                            capture(f"{size_name}-{label}-lower-shell", "ApplicationShell", lower_target)
                            black_white = scenario("fluentBlackWhite")
                            if black_white["activeSection"] == initial["activeSection"]:
                                raise RuntimeError("Could not leave Exposure for Black / white.")
                            exposure = scenario("returnToExposure")
                            check_exposure_panel(exposure, "references")
                            presets = scenario("manageChannelLibrary")
                            check_exposure_panel(presets, "presets")
                            if not presets["copySourceInView"]:
                                raise RuntimeError("Expanding channel presets did not reveal the source field.")
                            capture(f"{size_name}-exposure-presets-shell", "ApplicationShell", "ChannelCalibrationLibraryCard")
                            check_exposure_panel(scenario("fluentReferences"), "references")
                        elif lower_target is not None:
                            capture(f"{size_name}-{label}-lower-shell", "ApplicationShell", lower_target)
                # Use the actual unit selectors. The offline default M1 has 400 steps per mm.
                for axis in (2, 3, 1):
                    selected = scenario(f"alignmentMotion{axis}", args.wide_size)
                    check_editor_header(selected, True)
                    if selected["selectedMotorAxis"] != axis:
                        raise RuntimeError(f"Could not switch to motor M{axis}.")
                    for key in ("selectedChannel", "profileDraftSha256"):
                        if selected[key] != initial[key]:
                            raise RuntimeError(f"Selecting M{axis} changed {key}.")
                    if axis == 2:
                        capture("motion-axis-2", "ApplicationShell")
                steps = selected
                mm = scenario("motionMillimeters")
                if (mm["motorDistanceUnit"] != "mm" or mm["motorSpeedUnit"] != "mm"
                        or float(mm["motorDistance"]) != float(steps["motorDistance"]) / 400
                        or float(mm["motorSpeed"]) != float(steps["motorSpeed"]) / 400):
                    raise RuntimeError("M1 unit selection changed the physical move.")
                capture("motion-millimeters", "ApplicationShell")
                restored = scenario("motionSteps")
                if mm["profileDraftSha256"] != steps["profileDraftSha256"]:
                    raise RuntimeError("Changing units modified the profile draft.")
                for field in ("motorDistance", "motorSpeed", "motorDistanceUnit", "motorSpeedUnit",
                              "motorRequestPreview", "profileDraftSha256"):
                    if restored[field] != steps[field]:
                        raise RuntimeError(f"Changing units did not preserve {field}.")
                sample = scenario("sample", args.wide_size)
                check_preview_popups(sample)
                check_preview_buttons("zoom", ("FitPreviewButton", "ActualSizePreviewButton"),
                                      ("ZoomOutButton", "ZoomInButton"), allow_wrap=True)
                capture("preview-zoom-tools", "PreviewToolbar")
                # A synthetic frame keeps the preview visible while switching the editor's owner.
                focus = scenario("fluentFocus")
                if focus["roiTarget"] != focus["focusTarget"] or focus["roiEdit"]:
                    raise RuntimeError("The preview is still editing the previous task's area.")
                capture("focus-sample", "ApplicationShell")
                scenario("alignmentFocus")
                capture("focus-search", "ApplicationShell", "AutofocusMaxZIterationsTextBox")
                waiting = scenario("pending")
                if (waiting["roiTarget"] != waiting["adcTarget"] or waiting["roiEdit"]
                        or visible_element(waiting, "AutoCalibrationActions")
                        or not visible_element(waiting, "PendingCalibrationCandidateReviewEntry")):
                    raise RuntimeError("A pending calibration must replace the start action and use the ADC target.")
                capture("pending-approval", "ApplicationShell", "PendingCalibrationCandidateReviewEntry")
                candidate = scenario("candidate")
                if not candidate["candidateReviewOpen"] or any(not visible_element(candidate, name) for name in
                        ("PendingCalibrationAcceptDeviceOnlyButton", "PendingCalibrationAcceptAndSaveButton",
                         "PendingCalibrationCancelButton")):
                    raise RuntimeError("Calibration review did not expose all three actions.")
                capture("calibration-review", "ApplicationShell")
                scenario("return")
                scenario("sample")
                history = scenario("rawInteractive")
                expected_label = "历史样本" if args.language == "zh-CN" else "Historical sample"
                if history["footerVisibility"] != "Visible" or history["visibleObservationLabel"] != expected_label:
                    raise RuntimeError(f"Unexpected historical sample label: {history['visibleObservationLabel']!r}")
                if not history["rawReadout"] or not visible_element(history, "RawSignalReadout"):
                    raise RuntimeError("The collapsed line profile must show a numeric summary.")
                capture("line-profile", "ApplicationShell")
                details = scenario("rawDetails")
                if details["rawReadout"] != history["rawReadout"] or not visible_element(details, "RawSignalStatisticsText"):
                    raise RuntimeError("Opening the details changed or hid the displayed signal.")
                capture("line-profile-details", "ApplicationShell", "RawSignalStatisticsText")
                baseline = scenario("baseline")
                if "ADU" not in baseline["baselineReadout"] or "#" not in baseline["baselineReadout"]:
                    raise RuntimeError("The saved baseline is missing its RAW reading or capture identifier.")
                scenario("compare")
                capture("tools-baseline-raw", "PreviewToolsPopup")
                scenario("clearBaseline")
                export = scenario("exportTools")
                if (not export["exportToolsOpen"] or not export["sampleOutputSource"]
                        or export["sampleOutputSource"] != history["sampleOutputSource"]
                        or export["sampleOutputSource"] == sample["sampleOutputSource"]
                        or export["previewPanelWidth"] != history["previewPanelWidth"]):
                    raise RuntimeError("The export flyout must keep the displayed RAW source and preview width.")
                capture("export-dng-raw", "DataExportPopup")
            elif args.page == "Scan":
                def check_rows(state, expected):
                    if state["selectedRows"] != expected or state["displayedRows"] != expected:
                        raise RuntimeError(f"The scan plan displays {state['displayedRows']!r} for row count {expected}.")

                initial = scenario("offline")
                check_rows(initial, "128")
                preparation = next(item for item in initial["elements"] if item["name"] == "ScanPreparationSummary")
                if not preparation["inViewport"]:
                    raise RuntimeError("The initial Scan page must show the actions needed before scanning.")
                capture_pair("initial-scan")
                for name, field, focus in [("planChannels", "ScanPassList", "channels"),
                                          ("planRows", "ScanRowsComboBox", "rows"),
                                          ("planDistance", "ScanLineDistanceTextBox", "distance")]:
                    state = scenario(name)
                    check_rows(state, "128")
                    controls = {item["name"]: item for item in state["commonControls"]["controls"]}
                    if not state["planFocus"][focus]:
                        raise RuntimeError(f"The scan plan did not focus {field}.")
                    if focus == "channels":
                        passes = next(item for item in state["elements"] if item["name"] == field)
                        if not passes["visible"] or passes["height"] <= 0:
                            raise RuntimeError("The scan pass list is hidden.")
                    elif not controls[field]["bounds"]["inViewport"]:
                        raise RuntimeError(f"The focused field {field} is outside the scan viewport.")
                    if name == "planDistance":
                        distance = controls[field]["bounds"]
                        unit = controls["ScanLineDistanceUnitComboBox"]["bounds"]
                        if (not unit["inViewport"] or distance["x"] + distance["width"] > unit["x"] + 1
                                or abs(distance["y"] + distance["height"] - unit["y"] - unit["height"]) > 1):
                            raise RuntimeError("The scan line distance and its unit are not aligned.")
                    capture_pair(name)
                check_rows(scenario("planCustomRows"), "777")
                output = scenario("planOutput")
                if (not output["planFocus"]["output"] or not output["planFocus"]["outputVisible"]
                        or not output["processingSettings"]["isExpanded"]):
                    raise RuntimeError("Opening a color issue must expand the output editor and focus gamma.")
                capture_pair("planOutput")
                scenario("previewTools")
                check_preview_buttons("zoom", ("PreviewFitButton", "PreviewActualSizeButton"),
                                      ("PreviewZoomOutButton", "PreviewZoomInButton"), allow_wrap=True)
                capture("preview-zoom-tools", "PreviewZoomTools")
            else:
                offline_page_state()
                capture(f"initial-{args.page.lower()}-shell", "ApplicationShell")
                if args.page == "Results":
                    check_results_workspace()
                elif args.page == "Settings":
                    # Choose both sides of the LED layout breakpoint explicitly. The initial
                    # window may already be compact on a high-DPI display.
                    offline_page_state("engineeringEntry", "Engineering", window_width=1250)
                    capture("settings-engineering-entry", "ApplicationShell")
                    clock = offline_page_state("clock", "Connection", field="SettingsSystemClockTextBox")
                    if clock.get("focusedControl") != "SettingsSystemClockTextBox":
                        raise RuntimeError("The device clock link did not focus the clock input.")
                    capture("settings-clock-shell", "ApplicationShell", "SettingsSystemClockTextBox")
                    field = request(kind="state", targetAutomationId="SettingsSystemClockTextBox")["state"]["targetGeometry"]
                    button = request(kind="state", targetAutomationId="SettingsApplyClockButton")["state"]["targetGeometry"]
                    if not button["isVisible"] or not (
                        button["y"] >= field["y"] + field["height"] - 1
                        or (button["x"] >= field["x"] + field["width"] - 1
                            and abs(button["y"] + button["height"] - field["y"] - field["height"]) <= 1)
                    ):
                        raise RuntimeError("The clock input and Apply action overlap or are misaligned.")
                    for section in ["Motors", "Channels", "Application", "Engineering", "Connection"]:
                        state = offline_page_state(section)
                        capture(f"settings-{section.lower()}-shell", "ApplicationShell")
                        if section == "Engineering":
                            offline_page_state(section, window_width=900)
                            capture("settings-engineering-compact", "ApplicationShell")
                            offline_page_state("engineeringRaw", "Engineering")
                            capture("settings-engineering-raw", "ApplicationShell", "RawLed4Mode")
                            offline_page_state(section, window_width=state["windowRootWidth"])
                        if section == "Channels":
                            check_led_layout(4)
                            offline_page_state(section, window_width=900)
                            check_led_layout(2)
                            fields = [visible_bounds(name) for name in
                                      ("FieldDngActiveStart", "FieldDngActiveEndInclusive", "FieldDngMaskedRanges")]
                            if any(abs(field["y"] - fields[0]["y"]) > 1
                                   or abs(field["width"] - fields[0]["width"]) > 1 for field in fields[1:]):
                                raise RuntimeError(f"Expected three aligned sensor fields in a narrow window: {fields}")
                            capture("settings-lights-two-columns", "ApplicationShell")
                            offline_page_state(section, window_width=state["windowRootWidth"])
                        if section in ("Connection", "Application"):
                            offline_page_state(section, window_width=900)
                            capture(f"settings-{section.lower()}-compact", "ApplicationShell")
                            offline_page_state(section, window_width=state["windowRootWidth"])
                        if section == "Motors":
                            for field, label in [("FieldDeviceDefaultScanMotor", "TransportMotorLabel"),
                                                 ("FieldDeviceLeftFocusMotor", "LeftFocusMotorLabel"),
                                                 ("FieldDeviceRightFocusMotor", "RightFocusMotorLabel"),
                                                 ("FieldDeviceZPositiveDirection", "ZPositiveDirectionLabel"),
                                                 ("FieldDeviceTiltPositiveDirection", "TiltPositiveDirectionLabel")]:
                                field_bounds = capture(f"settings-motors-{field}", "ApplicationShell", field)
                                heading = request(kind="state", targetAutomationId=label)["state"]["targetGeometry"]
                                if (not heading["isVisible"] or abs(heading["x"] - field_bounds["x"]) > 1
                                        or not 0 <= field_bounds["y"] - heading["y"] - heading["height"] <= 12):
                                    raise RuntimeError(f"The label {label} is not aligned with {field}.")
                    for shortcut, tab, field in [("Lights", "Channels", "FieldDeviceChannel1Role"),
                                                 ("Transfer", "Connection", "MultiBufferLabel"),
                                                 ("Output", "Application", "SpectralMappingLabel"),
                                                 ("About", "Application", "AboutSettingsSection"),
                                                 ("Geometry", "Channels", "FieldDngActiveStart")]:
                        offline_page_state(shortcut, tab, field=field)
                        capture(f"settings-{shortcut.lower()}-shell", "ApplicationShell")
                    draft = offline_page_state("clockDraft", "Connection")
                    if (draft.get("clockDraftText") != "100" or not draft.get("clockStatus")
                            or draft.get("deviceClock") != clock.get("deviceClock")):
                        raise RuntimeError("Editing the isolated clock draft did not preserve the device clock and show draft status.")
            if args.page in ("Scan", "Results"):
                # Navigating unloads this page's QA request listener, so exercise real history last.
                capture("settings-with-back", "ApplicationShell", kind="navigationHistory",
                        rootWidth=1180 if args.page == "Scan" else 960)

    try:
        with (output / "native-stdout.log").open("wb") as stdout, (output / "native-stderr.log").open("wb") as stderr:
            process = subprocess.Popen([str(executable)], cwd=executable.parent, env=environment,
                                       stdin=subprocess.DEVNULL, stdout=stdout, stderr=stderr)
            report["processId"] = process.pid
            print(f"Started isolated native PRISM process {process.pid}", flush=True)
            ready = wait_for_json(requests / "ready.json")
            report["ready"] = ready
            if (ready.get("ready") is not True or ready.get("page") != f"{args.page}Page"
                    or ready.get("marker") != "PRISM_VISUAL_QA_PENDING_CALIBRATION_HOOK"):
                raise RuntimeError(f"The executable did not expose the expected QA-only page: {ready}")

            check_workspace()
            ensure_alive()
            success = True
            report["status"] = "PASS_OFFLINE_NATIVE_SMOKE"
    except Exception as error:
        report["status"] = "FAIL_OFFLINE_NATIVE_SMOKE"
        report["error"] = str(error)
        report["traceback"] = traceback.format_exc()
        print(f"FAIL_OFFLINE_NATIVE_SMOKE: {error}", file=sys.stderr, flush=True)
    finally:
        # Only the Popen process handle belongs to this run. Never kill by image name.
        try:
            if process is not None and process.poll() is None:
                try:
                    process.terminate()
                    process.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait(timeout=10)
        except (OSError, subprocess.TimeoutExpired) as error:
            report["cleanupError"] = str(error)
            report["status"] = "FAIL_OFFLINE_NATIVE_SMOKE"
            success = False
        if process is not None:
            report["processExitAfterCleanup"] = process.returncode
        (output / "smoke-results.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")

    if success:
        print(f"PASS_OFFLINE_NATIVE_SMOKE: {len(report['captures'])} native captures; {output}", flush=True)
    return 0 if success else 1


if __name__ == "__main__":
    raise SystemExit(main())
