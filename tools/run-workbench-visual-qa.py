"""Exercise the PRISM_VISUAL_QA-only offline request interface and save native renders.

Build with -p:PrismVisualQa=true first. This runner never sends scanner commands.
Root PNGs render the native page; shell PNGs include the navigation frame and XAML title bar.
"""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import time
import uuid


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--language", choices=["zh-CN", "en-US"], default="zh-CN")
    parser.add_argument("--output-directory", default="artifacts/ui-panels-and-filenames")
    parser.add_argument("--issue-navigation-only", action="store_true")
    parser.add_argument("--alignment-only", action="store_true")
    parser.add_argument("--toolbar-only", action="store_true")
    parser.add_argument("--improvements-only", action="store_true")
    parser.add_argument("--fluent-review-only", action="store_true",
                        help="Check status scope, command layout, and offline guidance in both themes.")
    parser.add_argument("--executable", help="Optional isolated QA build executable")
    parser.add_argument("--geometry-only", action="store_true")
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    output = (root / args.output_directory / args.language).resolve()
    requests = output / "requests" / uuid.uuid4().hex
    requests.mkdir(parents=True, exist_ok=True)
    executable = root / (args.executable or "PRISM Utility/bin/x64/Debug/net8.0-windows10.0.19041.0/win-x64/PrismUtility.exe")
    env = {key: value for key, value in os.environ.items() if not key.startswith("PRISM_VISUAL_QA_")}
    env.update(PRISM_VISUAL_QA_REQUEST_DIRECTORY=str(requests), PRISM_VISUAL_QA_LANGUAGE=args.language,
               PRISM_VISUAL_QA_PAGE="ScanDebug",
               LocalSettingsOptions__ApplicationDataFolder=str(output / "application-data" / requests.name))
    if args.improvements_only or args.fluent_review_only:
        env["PRISM_VISUAL_QA_EMPTY_STATE"] = "1"
    def owner_workspace(page, theme):
        directory = output / f"{page.lower()}-{theme.lower()}"
        subprocess.run([sys.executable, str(root / "tools/run-prototype-workspace-smoke.py"),
                        "--executable", str(executable), "--page", page, "--theme", theme,
                        "--language", args.language, "--output-directory", str(directory)], check=True)
        report = json.loads((directory / "smoke-results.json").read_text(encoding="utf-8"))
        return {"page": page, "theme": theme, "report": str(directory / "smoke-results.json"),
                "status": report["status"]}

    if args.issue_navigation_only:
        owners = [owner_workspace(page, "Dark") for page in ["Settings", "Scan"]]
        (output / "issue-navigation-results.json").write_text(json.dumps(owners, ensure_ascii=False, indent=2),
                                                              encoding="utf-8")
        return

    process = subprocess.Popen([str(executable)], env=env)
    results = []
    popup_screen_geometry_failures = []

    def request(**data):
        identifier = uuid.uuid4().hex
        path = requests / f"{identifier}.request.json"
        temporary_path = path.with_suffix(".tmp")
        temporary_path.write_text(json.dumps({"id": identifier, "targetAutomationId": "ScanDebugRootGrid", "outputPath": "", **data}), encoding="utf-8")
        temporary_path.replace(path)
        result_path = path.with_suffix(".result.json")
        deadline = time.monotonic() + 20
        while time.monotonic() < deadline:
            if result_path.exists():
                try:
                    response = json.loads(result_path.read_text(encoding="utf-8"))
                except (json.JSONDecodeError, PermissionError):
                    time.sleep(0.1)
                    continue
                if not response["success"]:
                    raise RuntimeError({"request": data, "response": response})
                return response
            if process.poll() is not None:
                raise RuntimeError(f"PRISM exited: {process.returncode}")
            time.sleep(0.1)
        raise TimeoutError(str(path))

    def scenario(name, width=None, height=None, theme=None):
        return request(kind="workbench", scenario=name, rootWidth=width, rootHeight=height, theme=theme)["state"]

    def capture(name, target="ScanDebugRootGrid"):
        return request(kind="capture", targetAutomationId=target, outputPath=str(output / f"{name}.png"))

    def element(state, name):
        return next(item for item in state["elements"] if item["name"] == name)

    def bounded(state, name):
        item = element(state, name)
        assert item["visible"] and item["width"] > 0 and item["height"] > 0, (name, item)
        assert item["x"] >= -1 and item["y"] >= -1, (name, item)
        assert item["x"] + item["width"] <= state["rootWidth"] + 1, (name, item)
        assert item["y"] + item["height"] <= state["rootHeight"] + 1, (name, item)

    def bounded_popup(state, name):
        item = element(state, name)
        assert item["visible"] and item["width"] > 0 and item["height"] > 0, (name, item)
        left, top = item["x"] + state["rootOriginX"], item["y"] + state["rootOriginY"]
        assert left >= -1 and top >= -1, (name, item)
        assert left + item["width"] <= state["windowRootWidth"] + 1, (name, item)
        assert top + item["height"] <= state["windowRootHeight"] + 1, (name, item)

    def shell_control(state, name):
        return next(item for item in state["shellControls"] if item["name"] == name)

    def bounded_shell(state, name):
        item = shell_control(state, name)
        assert item["visible"] and item["width"] > 0 and item["height"] > 0, item
        assert item["x"] >= -1 and item["y"] >= -1, item
        assert item["x"] + item["width"] <= state["windowRootWidth"] + 1, item
        assert item["y"] + item["height"] <= state["windowRootHeight"] + 1, item
        return item

    def bounded_workflow_guide(state):
        # Scheme actions and connection status are shared by all workspaces.
        actions = [bounded_shell(state, name) for name in
                   ["ProfilePicker", "ProfileChangesButton", "ValidateProfileButton", "SaveProfileButton", "SaveProfileAsButton"]]
        bounded_shell(state, "ScannerConnectionButton")
        for previous, current in zip(actions, actions[1:]):
            same_row = current["x"] >= previous["x"] + previous["width"] - 1
            next_row = current["y"] >= previous["y"] + previous["height"] - 1
            assert same_row or next_row, (previous, current)
        assert not element(state, "FilmProfileLifecycleHeader")["visible"], state
        assert not element(state, "WorkbenchRunBar")["visible"], state

    def check_task_navigation(state):
        selectors = ["WorkbenchTaskSelectorBar", "WorkbenchTaskComboBox"]
        if state["auxiliaryPanelOpen"]:
            assert not any(element(state, name)["visible"] for name in selectors), state
            bounded(state, "ReturnToWorkbenchTaskButton")
        else:
            visible = [name for name in selectors if element(state, name)["visible"]]
            assert len(visible) == 1, state
            bounded(state, visible[0])

    def fluent_frame(state, width, height):
        assert abs(state["rootWidth"] - width) <= 1 and abs(state["rootHeight"] - height) <= 1, state
        assert not state["isConnected"] and not state["canStartSampling"], state
        assert state["offlineGuidanceVisible"], state
        for key in ["parameterStatusText", "parameterDetailText", "calibrationStatusText",
                    "calibrationDetailText", "deviceStatusText", "motorStatusText", "autofocusStatusText"]:
            assert state[key].strip(), (key, state)
        bounded_workflow_guide(state)
        check_task_navigation(state)
        bounded(state, "WorkbenchWorkspaceHeader")
        bounded(state, "PreviewToggleButton")
        assert state["configuredReferenceCount"] <= state["selectedChannelCount"], state

    def check_review(state):
        bounded_shell(state, "SidePanel")
        issues = shell_control(state, "IssuesContent")
        assert issues["visible"] and issues["width"] > 0 and issues["height"] > 0, issues

    try:
        if args.fluent_review_only:
            for theme in ["Dark", "Light"]:
                for width, height in [(977, 640), (760, 640)]:
                    prefix = f"{theme.lower()}-{width}x{height}"
                    state = scenario("fluentIncomplete", width, height, theme)
                    fluent_frame(state, width, height)
                    assert not state["canSaveProfile"] and state["validationIssueCount"] > 0, state
                    capture(prefix + "-incomplete")
                    results.append({"scenario": prefix + "-incomplete", "state": state})

                    state = scenario("fluentStatusFixture")
                    fluent_frame(state, width, height)
                    assert state["canSaveProfile"], state
                    assert state["selectedChannelCount"] == 4 and state["configuredReferenceCount"] == 1, state
                    assert "1/4" in state["calibrationStatusText"], state
                    bounded_shell(state, "SaveProfileButton")
                    fixture_hash = state["profileDraftSha256"]
                    results.append({"scenario": prefix + "-partial-references", "state": state})

                    for task, section in [("Sampling", 1), ("BlackWhite", 2), ("Focus", 3), ("Motion", 5)]:
                        state = scenario("fluent" + task)
                        fluent_frame(state, width, height)
                        assert state["activeSection"] == section, state
                        assert state["profileDraftSha256"] == fixture_hash, state
                        capture(prefix + "-" + task.lower())
                        results.append({"scenario": prefix + "-" + task.lower(), "state": state})

                    state = scenario("fluentConfigurationMenu")
                    fluent_frame(state, width, height)
                    items = state["configurationMenuItems"]
                    assert len(items) == 4 and all(item["text"].strip() and item["visible"] for item in items), items
                    assert len({item["text"] for item in items}) == len(items), items
                    for item in items:
                        assert item["localWidth"] > 0 and item["localHeight"] > 0, item
                        assert item["localX"] >= -1 and item["localY"] >= -1, item
                        assert item["localX"] + item["localWidth"] <= state["configurationMenuWidth"] + 1, item
                        assert item["localY"] + item["localHeight"] <= state["configurationMenuHeight"] + 1, item
                    try:
                        # Record a failing popup placement check and continue collecting
                        # independent page evidence. Any failure still fails the run.
                        assert abs(state["windowScreenWidthPixels"] / state["scale"] - state["windowRootWidth"]) <= 1
                        for item in items:
                            assert item["width"] > 0 and item["height"] > 0, item
                            assert item["x"] >= -1 and item["y"] >= -1, item
                            assert item["x"] + item["width"] <= state["windowRootWidth"] + 1, item
                            assert item["y"] + item["height"] <= state["windowRootHeight"] + 1, item
                    except AssertionError as error:
                        popup_screen_geometry_failures.append({"scenario": prefix + "-configuration-menu",
                                                               "failure": str(error), "items": items})
                    assert state["profileDraftSha256"] == fixture_hash, state
                    # Root captures exclude popups; the native QA hook renders the actual presenter separately.
                    shutil.copyfile(state["configurationMenuCapturePath"], output / (prefix + "-configuration-menu.png"))
                    results.append({"scenario": prefix + "-configuration-menu", "state": state})

                    state = scenario("fluentValidation")
                    check_review(state)
                    assert state["canSaveProfile"] and state["configuredReferenceCount"] == 1, state
                    assert state["profileDraftSha256"] == fixture_hash, state
                    capture(prefix + "-validation", "ApplicationShell")
                    results.append({"scenario": prefix + "-validation", "state": state})

                    state = scenario("fluentPreview")
                    fluent_frame(state, width, height)
                    bounded(state, "PreviewConnectionAction")
                    assert not element(state, "PreviewStartSamplingAction")["visible"], state
                    capture(prefix + "-offline-preview")
                    capture(prefix + "-offline-preview-shell", "ApplicationShell")
                    results.append({"scenario": prefix + "-offline-preview", "state": state})
                    state = scenario("fluentConnection")
                    assert state["scannerConnectionOpen"], state
                    assert not state["isConnected"] and not state["canStartSampling"], state
                    assert state["profileDraftSha256"] == fixture_hash, state
                    shutil.copyfile(state["scannerConnectionCapturePath"], output / (prefix + "-connection-details.png"))
                    results.append({"scenario": prefix + "-connection-details", "state": state})

            result = {"result": "FAIL_POPUP_SCREEN_GEOMETRY" if popup_screen_geometry_failures else "PASS_OFFLINE_NATIVE",
                      "language": args.language, "states": len(results),
                      "settingsDirectory": env["LocalSettingsOptions__ApplicationDataFolder"],
                      "viewportNote": "Tested native workbench viewports at 977x640 and 760x640 DIP.",
                      "popupScreenGeometryFailures": popup_screen_geometry_failures,
                      "results": results}
            (output / "fluent-review-results.json").write_text(
                json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
            print(json.dumps({"result": result["result"], "language": args.language,
                              "states": len(results), "popupScreenGeometryFailures": len(popup_screen_geometry_failures),
                              "output": str(output)}))
            if popup_screen_geometry_failures:
                raise SystemExit(1)
            return
        if args.improvements_only:
            startup = scenario("dirtyRowsRoundTrip", 977, 640, "Dark")
            assert startup["dirtyRowsRoundTripPassed"], startup
            assert not startup["hasUnsavedProfileChanges"] and not startup["workspaceIsDirty"], startup
            assert startup["workspaceChannelCount"] == 0 and startup["validationIssueCount"] > 0, startup
            bounded(startup, "TrialRowsComboBox")
            results.append({"scenario": "startup-dirty-rows-round-trip", "state": startup})
            for theme in ["Dark", "Light"]:
                for width, height in [(760, 640), (900, 650), (977, 640)]:
                    prefix = f"{theme.lower()}-{width}x{height}"
                    state = scenario("empty", width, height, theme)
                    assert abs(state["rootWidth"] - width) <= 1 and abs(state["rootHeight"] - height) <= 1, state
                    state = scenario("rowsPreset")
                    assert state["trialRowsEditorMatches"] and state["trialRows"] == state["trialRowsEditorSelection"] == "128", state
                    for name in ["TrialRowsComboBox", "TrialTargetComboBox", "TrialSkipIlluminationCheckBox",
                                 "TrialSkipMotorCheckBox", "StartTrialSampleButton"]:
                        bounded(state, name)
                    results.append({"scenario": prefix + "-sampling", "state": state})
                    if width in [760, 977]:
                        capture(prefix + "-sampling")

                    state = scenario("manageChannelLibrary")
                    assert state["focusedControl"] == "CalibrationCopySourceComboBox", state
                    assert state["activeSection"] == 1 and not state["auxiliaryPanelOpen"], state
                    assert element(state, "ChannelCalibrationLibraryCard")["visible"], state
                    bounded(state, "CalibrationCopySourceComboBox")
                    results.append({"scenario": prefix + "-library", "state": state})
                    if width == 977:
                        capture(prefix + "-library")

                    state = scenario("exposureRange")
                    assert "458.27" in state["exposureRange"] and "4390.37" in state["exposureRange"], state
                    assert state["activeSection"] == 1, state
                    bounded(state, "ExposureMicrosecondsTextBox")
                    results.append({"scenario": prefix + "-exposure", "state": state})
                    if width == 977:
                        capture(prefix + "-exposure")
                results.append(owner_workspace("Settings", theme))
            (output / "improvements-results.json").write_text(json.dumps({"result": "PASS_OFFLINE_NATIVE", "language": args.language,
                "states": len(results), "results": results}, ensure_ascii=False, indent=2), encoding="utf-8")
            print(json.dumps({"result": "PASS_OFFLINE_NATIVE", "language": args.language, "states": len(results), "output": str(output)}))
            return
        if args.toolbar_only:
            for theme in ["Dark", "Light"]:
                for width, height in [(760, 640), (900, 640), (977, 640), (977, 650)]:
                    prefix = f"{theme.lower()}-{width}x{height}"
                    state = scenario("empty", width, height, theme)
                    fluent_frame(state, width, height)
                    assert not element(state, "FreezeObservationButton")["visible"], state
                    results.append({"scenario": prefix + "-empty", "state": state})
                    if width == 977:
                        capture(prefix + "-empty")
                        capture(prefix + "-empty-shell", "ApplicationShell")

                    state = scenario("sample")
                    if not state["previewVisible"]:
                        state = scenario("preview")
                    for name in ["ZoomScaleComboBox", "PreviewAuxiliaryToolsButton", "OperationFeedbackButton"]:
                        bounded(state, name)
                    assert not element(state, "FreezeObservationButton")["visible"], state
                    results.append({"scenario": prefix + "-sample", "state": state})
                    state = scenario("previewTools")
                    bounded_popup(state, "FreezeObservationButton")
                    if width == 977:
                        capture(prefix + "-sample")
                        scenario("baseline")
                        state = scenario("compare")
                        bounded_popup(state, "ObservationCompareContent")
                        capture(prefix + "-compare-menu", "ObservationCompareContent")
                        assert scenario("freeze")["isObservationSnapshotVisible"]
                        assert not scenario("freeze")["isObservationSnapshotVisible"]

                    for name in ["engineering", "workspaceReturn", "configuration", "workspaceReturn"]:
                        state = scenario(name)
                        bounded_workflow_guide(state)
                        check_task_navigation(state)
                        results.append({"scenario": prefix + "-" + name, "state": state})

                    state = scenario("toolbarValidate")
                    check_review(state)
                    assert shell_control(state, "ValidateProfileButton")["text"] == state["validationActionText"], state
                    capture(prefix + "-review", "ApplicationShell")
                    results.append({"scenario": prefix + "-review", "state": state})

                    state = scenario("preview")
                    bounded(state, "OperationFeedbackButton")
                    state = scenario("toolbarNotice")
                    assert state["operationNoticeCount"] == 1 and "1" in state["operationFeedbackActionText"], state
                    state = scenario("toolbarFeedback")
                    assert state["feedbackOpen"], state
                    results.append({"scenario": prefix + "-feedback", "state": state})
                    state = scenario("toolbarAcknowledge")
                    assert state["operationNoticeCount"] == 0, state
                    results.append({"scenario": prefix + "-acknowledged", "state": state})
            (output / "toolbar-results.json").write_text(json.dumps({"result": "PASS_OFFLINE_NATIVE", "language": args.language,
                "states": len(results), "results": results}, ensure_ascii=False, indent=2), encoding="utf-8")
            print(json.dumps({"result": "PASS_OFFLINE_NATIVE", "language": args.language, "states": len(results), "output": str(output)}))
            return
        if args.alignment_only:
            pairs = {
                "alignmentGeneral": [("ProfileAlignmentModeComboBox", "ProfileDngExportModeComboBox")],
                "alignmentColor": [("ProfileRedWavelengthTextBox", "ProfileGreenWavelengthTextBox"),
                    ("ProfileBlueWavelengthTextBox", "ProfileOutputGammaTextBox"),
                    ("ProfileTargetWhitePointComboBox", "ProfileManualWhitePointColorTemperatureTextBox")],
                "alignmentIllumination": [("ExposureMicrosecondsTextBox", "CurrentCalibrationIlluminationLevelTextBox")],
                "alignmentSession": [("SessionTestLedIndexTextBox", "SessionTestLedLevelTextBox")],
                "alignmentFocus": [("AutofocusZProbeStepsTextBox", "AutofocusMotorIntervalUsTextBox")],
                "alignmentAdc": [("Adc1OffsetTextBox", "Adc1GainTextBox")],
            }
            for axis in [1, 2, 3]:
                pairs[f"alignmentMotion{axis}"] = [(f"Motor{axis}MoveValueTextBox", f"Motor{axis}MoveUnitComboBox"),
                    (f"Motor{axis}SpeedValueTextBox", f"Motor{axis}SpeedUnitComboBox")]
            for theme in ["Dark", "Light"]:
                for width, height in [(977, 640), (1082, 809)]:
                    prefix = f"{theme.lower()}-{width}x{height}"
                    for name in ["empty", "sample", "pending", "candidate", "alignmentGeneral", "alignmentColor",
                                 "alignmentSampling", "alignmentIllumination",
                                 "alignmentSession", "alignmentMotion1", "alignmentMotion2", "alignmentMotion3", "alignmentFocus", "alignmentAdc"]:
                        state = scenario(name, width, height, theme)
                        assert abs(state["rootWidth"] - width) <= 1 and abs(state["rootHeight"] - height) <= 1, state
                        if state["auxiliaryPanelOpen"]:
                            bounded(state, "ReturnToWorkbenchTaskButton")
                        else:
                            bounded(state, "StartTrialSampleButton")
                        if name == "alignmentSampling":
                            for control in ["TrialTargetComboBox", "TrialRowsComboBox", "TrialSkipIlluminationCheckBox",
                                            "TrialSkipMotorCheckBox", "PrototypeSamplingBar"]:
                                bounded(state, control)
                            assert state["trialRowsEditorMatches"], state
                        for left_name, right_name in pairs.get(name, []):
                            left, right = element(state, left_name), element(state, right_name)
                            assert left["visible"] and right["visible"], (name, left, right)
                            assert abs(left["y"] - right["y"]) <= 1, (name, left, right)
                            assert abs(left["height"] - right["height"]) <= 1, (name, left, right)
                            if name in ["alignmentIllumination", "alignmentAdc"]:
                                assert left["x"] + left["width"] <= right["x"] + 1, (name, left, right)
                                continue
                            assert left["height"] <= 33 and right["height"] <= 33, (name, left, right)
                            left_header, right_header = element(state, "FieldHeader_" + left_name), element(state, "FieldHeader_" + right_name)
                            assert left_header["visible"] and right_header["visible"], (name, left_header, right_header)
                            assert abs(left["y"] - left_header["y"] - left_header["height"] - 8) <= 1, (name, left, left_header)
                            assert abs(right["y"] - right_header["y"] - right_header["height"] - 8) <= 1, (name, right, right_header)
                            assert abs((left_header["y"] + left_header["height"]) - (right_header["y"] + right_header["height"])) <= 1, (name, left_header, right_header)
                        if name.startswith("alignmentMotion"):
                            axis = int(name[-1])
                            assert state["selectedMotorAxis"] == axis and state["selectedMotorLabel"].strip(), state
                            for other in (1, 2, 3):
                                assert element(state, f"Motor{other}MoveValueTextBox")["visible"] == (axis == other), state
                                assert element(state, f"PrototypeMotor{other}Select")["visible"], state
                        if name == "candidate":
                            assert state["candidateReviewOpen"] and not element(state, "ChannelCalibrationRail")["visible"], state
                            for action in ["PendingCalibrationAcceptDeviceOnlyButton", "PendingCalibrationAcceptAndSaveButton",
                                           "PendingCalibrationRestoreOriginalButton", "PendingCalibrationCancelButton"]:
                                bounded(state, action)
                        render_selected = not args.geometry_only or (width == 977 and name in ["empty", "alignmentGeneral", "alignmentColor", "alignmentSampling", "alignmentMotion1"])
                        if render_selected:
                            capture(prefix + "-" + name)
                            if name in ["empty", "alignmentGeneral"]:
                                capture(prefix + "-" + name + "-shell", "ApplicationShell")
                        results.append(dict(name=prefix + "-" + name, state=state))
                results.extend(owner_workspace(page, theme) for page in ["Settings", "Scan"])
            (output / "alignment-results.json").write_text(json.dumps(dict(language=args.language, status="PASS_OFFLINE_NATIVE", results=results), ensure_ascii=False, indent=2), encoding="utf-8")
            print(f"PASS_OFFLINE_NATIVE: {args.language}; alignment; {len(results)} states; {output}", flush=True)
            return
        for theme in ["Dark", "Light"]:
            for width, height in [(977, 640), (1082, 809)]:
                prefix = f"{theme.lower()}-{width}x{height}"
                for name in ["empty", "blackWhiteEmpty", "sample", "pending", "candidate"]:
                    state = scenario(name, width, height, theme)
                    capture(prefix + "-" + name)
                    capture(prefix + "-" + name + "-shell", "ApplicationShell")
                    assert abs(state["rootWidth"] - width) <= 1 and abs(state["rootHeight"] - height) <= 1, state
                    assert not state["hasPageBackground"], state
                    bounded(state, "StartTrialSampleButton")
                    bounded(state, "WorkbenchWorkspaceHeader")
                    if name == "empty":
                        assert state["summaryVisibility"] == state["warningVisibility"] == "Collapsed"
                        bounded(state, "ExposureTaskSection")
                        if state["previewVisible"]:
                            bounded(state, "PreviewScrollViewer")
                    if name == "candidate":
                        assert state["candidateReviewOpen"] and not element(state, "ChannelCalibrationRail")["visible"]
                        assert state["focusedControl"] == "CandidateReturnToParametersButton", state
                        for action in ["PendingCalibrationAcceptDeviceOnlyButton", "PendingCalibrationAcceptAndSaveButton",
                                       "PendingCalibrationRestoreOriginalButton", "PendingCalibrationCancelButton"]:
                            bounded(state, action)
                    if name in ["blackWhiteEmpty", "sample", "pending"]:
                        selectors = ["CalibrationChannelSelectorBar", "CalibrationChannelFallbackComboBox"]
                        visible = [control for control in selectors if element(state, control)["visible"]]
                        assert len(visible) == 1, state
                        bounded(state, visible[0])
                        editor = element(state, "ChannelCalibrationScrollViewer")
                        section = element(state, "ChannelCalibrationSection")
                        assert editor["height"] >= section["height"] * 0.60, (editor, section)
                        assert len(state["channelOptions"]) == 5, state
                    results.append(dict(name=prefix + "-" + name, state=state))
                scenario("return")
                scenario("sample")
                green = scenario("channelGreen")
                assert green["selectedChannel"] == "Green", green
                red = scenario("channelRed")
                assert red["selectedChannel"] == "Red", red
                scenario("pending")
                before = scenario("editorDraft")
                scenario("candidate")
                after = scenario("return")
                assert before["selectedChannel"] == after["selectedChannel"]
                assert before["illuminationDraft"] == after["illuminationDraft"] == "17"
                assert abs(before["editorScrollOffset"] - after["editorScrollOffset"]) < 1
                assert before["focusedControl"] == after["focusedControl"], (before, after)
                original_preview = element(after, "PreviewScrollViewer")
                for panel_name, section_index in [("configuration", 0), ("engineering", 5)]:
                    panel = scenario(panel_name)
                    assert panel["auxiliaryPanelOpen"] and panel["activeSection"] == section_index, panel
                    assert panel["lastTaskSection"] == 2 and not panel["hasProfileNameEditor"], panel
                    bounded(panel, "WorkbenchAuxiliaryHeader")
                    bounded(panel, "ReturnToWorkbenchTaskButton")
                    assert not any(element(panel, name)["visible"]
                                   for name in ["WorkbenchTaskSelectorBar", "WorkbenchTaskComboBox"]), panel
                    if panel["previewVisible"]:
                        bounded(panel, "PreviewScrollViewer")
                    capture(prefix + "-" + panel_name)
                    capture(prefix + "-" + panel_name + "-shell", "ApplicationShell")
                    results.append(dict(name=prefix + "-" + panel_name, state=panel))
                for expanded_name in ["engineeringFocusTest", "engineeringRaw"]:
                    expanded = scenario(expanded_name)
                    assert expanded["auxiliaryPanelOpen"] and expanded["activeSection"] == 5
                    bounded(expanded, "ReturnToWorkbenchTaskButton")
                    if expanded["previewVisible"]:
                        bounded(expanded, "PreviewScrollViewer")
                    capture(prefix + "-" + expanded_name)
                    results.append(dict(name=prefix + "-" + expanded_name, state=expanded))
                restored = scenario("sameTaskReturn")
                assert not restored["auxiliaryPanelOpen"] and restored["activeSection"] == 2
                assert restored["illuminationDraft"] == "17"
                assert element(restored, "PreviewScrollViewer") == original_preview
                results.append(dict(name=prefix + "-workspace-return", state=restored))
                details = scenario("channelDetails")
                assert details["activeSection"] == 1 and not details["auxiliaryPanelOpen"], details
                assert details["focusedControl"] == "ExposureMicrosecondsTextBox" and details["illuminationDraft"] == "17", details
                capture(prefix + "-channel-details")
                results.append(dict(name=prefix + "-channel-details", state=details))
                after = scenario("preview") if not details["previewVisible"] else details
                normal = element(after, "PreviewScrollViewer")
                range_state = scenario("range")
                assert element(range_state, "PreviewScrollViewer") == normal
                capture(prefix + "-range", "ObservationSelectionContent")
                scenario("compare")
                capture(prefix + "-compare", "ObservationCompareContent")
                scenario("baseline")
                baseline = scenario("showBaseline")
                assert baseline["hasObservationBaseline"] and baseline["isObservationSnapshotVisible"], baseline
                capture(prefix + "-baseline")
                cleared = scenario("clearBaseline")
                assert not cleared["hasObservationBaseline"] and not cleared["isObservationSnapshotVisible"], cleared
                frozen = scenario("freeze")
                assert frozen["isObservationSnapshotVisible"], frozen
                capture(prefix + "-frozen")
                assert not scenario("freeze")["isObservationSnapshotVisible"]
                scenario("raw")
                capture(prefix + "-raw")
                for name in ["focus", "motion", "sampling"]:
                    state = scenario(name)
                    capture(prefix + "-" + name)
                    results.append(dict(name=prefix + "-" + name, state=state))
        scenario("sample", 720, 640, "Dark")
        compact = scenario("preview")
        assert compact["rootWidth"] < 900, compact
        bounded(compact, "PreviewScrollViewer")
        capture("compact-preview")
        capture("compact-preview-shell", "ApplicationShell")
        results.append(dict(name="compact-preview", state=compact))
        (output / "results.json").write_text(json.dumps(dict(language=args.language, status="PASS_OFFLINE_NATIVE", results=results), ensure_ascii=False, indent=2), encoding="utf-8")
        print(f"PASS_OFFLINE_NATIVE: {args.language}; {len(results)} states; {output}", flush=True)
    finally:
        if process.poll() is None:
            process.terminate()
            process.wait(timeout=10)


if __name__ == "__main__":
    main()
