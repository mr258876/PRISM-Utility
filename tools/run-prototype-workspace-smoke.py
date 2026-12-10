"""Launch an isolated PRISM_VISUAL_QA build and capture the native prototype UI.

Uses offline page construction and native RenderTargetBitmap captures. Each
process opens one workspace; it never connects, starts a scan, seeds results,
exports a scheme, or reuses the user's settings. Python's standard library is
sufficient.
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


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--executable", required=True, help="Native executable built with -p:PrismVisualQa=true")
    parser.add_argument("--output-directory", required=True, help="Directory for PNGs, request results, and isolated settings")
    parser.add_argument("--page", choices=["ScanDebug", "Scan", "Results", "Settings"], default="ScanDebug",
                        help="Workspace to construct in this isolated process (default ScanDebug)")
    parser.add_argument("--language", choices=["zh-CN", "en-US"], default="zh-CN")
    parser.add_argument("--theme", choices=["Dark", "Light"], default="Dark")
    parser.add_argument("--wide-size", type=size_argument, default=(977, 640), help="Tune wide viewport, default 977x640 DIP")
    parser.add_argument("--narrow-size", type=size_argument, default=(800, 640), help="Tune narrow viewport, default 800x640 DIP (within the native window minimum)")
    parser.add_argument("--timeout-seconds", type=float, default=45, help="Startup and per-request timeout")
    args = parser.parse_args()
    if os.name != "nt":
        parser.error("This smoke test launches a native WinUI application and must run on Windows.")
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

    def offline_page_state(section=None, destination=None):
        deadline = time.monotonic() + args.timeout_seconds
        while True:
            state = request(kind="state", theme=args.theme, scenario=section)["state"]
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
        if section is not None and state.get("settingsSection") != (destination or section):
            raise RuntimeError(f"Settings did not select the requested category {section}: {state}")
        report["states"].append({"scenario": section or "initial", "state": state})
        return state

    def capture(label, target, scroll_target=None):
        path = output / f"{label}.png"
        response = request(kind="capture", targetAutomationId=target, outputPath=str(path),
                           scrollAutomationId=scroll_target)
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

    def capture_pair(label, scroll_target=None):
        page_target = "ScanDebugRootGrid" if args.page == "ScanDebug" else "ContentArea"
        for suffix, target in [("page", page_target), ("shell", "ApplicationShell")]:
            capture(f"{label}-{suffix}", target, scroll_target)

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

            # First capture is the actual empty startup page, without a seeded scan or scheme.
            if args.page == "ScanDebug":
                initial = scenario("fluentSampling")
                capture_pair("initial-exposure")
                sections = {"fluentSampling": initial.get("activeSection")}
                views = [
                    ("exposure", "fluentSampling", "ExposureMicrosecondsTextBox", "ManualReferenceLevelsCard"),
                    ("black-white", "fluentBlackWhite", "BlackWhiteExposureContext", "AutoCalibrationActions"),
                    ("focus", "fluentFocus", None, None),
                    ("motion", "fluentMotion", "SelectedMotorLabel", "PrototypeAxisStatusPanel"),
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
                        capture_pair(f"{size_name}-{label}", top_target)
                        if lower_target is not None:
                            if name == "fluentSampling":
                                scenario("fluentReferences")
                            capture(f"{size_name}-{label}-lower-shell", "ApplicationShell", lower_target)
            elif args.page == "Scan":
                scenario("offline")
                capture_pair("initial-scan")
                for name, field, focus in [("planRows", "ScanRowsComboBox", "rows"),
                                          ("planDistance", "ScanLineDistanceTextBox", "distance")]:
                    state = scenario(name)
                    controls = {item["name"]: item for item in state["commonControls"]["controls"]}
                    if not state["planFocus"][focus] or not controls[field]["bounds"]["inViewport"]:
                        raise RuntimeError(f"The scan plan did not focus and reveal {field}.")
                    capture_pair(name)
            else:
                offline_page_state()
                capture(f"initial-{args.page.lower()}-shell", "ApplicationShell")
                if args.page == "Settings":
                    clock = offline_page_state("clock", "Connection")
                    if clock.get("focusedControl") != "SettingsSystemClockTextBox":
                        raise RuntimeError("The device clock link did not focus the clock input.")
                    capture("settings-clock-shell", "ApplicationShell", "SettingsSystemClockTextBox")
                    for section in ["Motors", "Lights", "Geometry", "Transfer", "Output", "Application", "About"]:
                        offline_page_state(section)
                        capture(f"settings-{section.lower()}-shell", "ApplicationShell")
                        if section == "Motors":
                            for field in ["FieldDeviceDefaultScanMotor", "FieldDeviceLeftFocusMotor", "FieldDeviceRightFocusMotor",
                                          "FieldDeviceZPositiveDirection", "FieldDeviceTiltPositiveDirection"]:
                                capture(f"settings-motors-{field}", "ApplicationShell", field)
                    draft = offline_page_state("clockDraft", "Connection")
                    if draft.get("clockDraftText") != "100" or not draft.get("clockStatus") or draft.get("deviceClock") != clock.get("deviceClock"):
                        raise RuntimeError("Editing the isolated clock draft did not preserve the device clock and show draft status.")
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
