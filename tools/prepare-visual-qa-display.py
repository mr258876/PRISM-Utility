"""Give the disposable Windows QA desktop enough space for real wide windows.

Uses a driver-advertised display mode and a nonpersistent ChangeDisplaySettingsW
call. No registry update, display driver installation, or application size
override is involved. Run before launching the native QA processes.
"""

import argparse
import ctypes
from ctypes import wintypes
import json
import os
from pathlib import Path
import sys
import time


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--width", type=int, default=1920)
    parser.add_argument("--height", type=int, default=1080)
    parser.add_argument("--output", required=True, help="Desktop and maximum-window metrics JSON")
    args = parser.parse_args()
    if os.name != "nt":
        parser.error("This tool configures a disposable Windows QA desktop.")
    if args.width <= 0 or args.height <= 0:
        parser.error("Display dimensions must be positive.")

    # Display arm of the native DEVMODEW union; its size is the same as the
    # printer arm. See Microsoft Learn's DEVMODEW and ChangeDisplaySettingsW.
    class DevMode(ctypes.Structure):
        _fields_ = [
            ("dmDeviceName", ctypes.c_wchar * 32),
            ("dmSpecVersion", wintypes.WORD), ("dmDriverVersion", wintypes.WORD),
            ("dmSize", wintypes.WORD), ("dmDriverExtra", wintypes.WORD),
            ("dmFields", wintypes.DWORD),
            ("dmPositionX", wintypes.LONG), ("dmPositionY", wintypes.LONG),
            ("dmDisplayOrientation", wintypes.DWORD), ("dmDisplayFixedOutput", wintypes.DWORD),
            ("dmColor", wintypes.SHORT), ("dmDuplex", wintypes.SHORT),
            ("dmYResolution", wintypes.SHORT), ("dmTTOption", wintypes.SHORT),
            ("dmCollate", wintypes.SHORT), ("dmFormName", ctypes.c_wchar * 32),
            ("dmLogPixels", wintypes.WORD), ("dmBitsPerPel", wintypes.DWORD),
            ("dmPelsWidth", wintypes.DWORD), ("dmPelsHeight", wintypes.DWORD),
            ("dmDisplayFlags", wintypes.DWORD), ("dmDisplayFrequency", wintypes.DWORD),
            ("dmICMMethod", wintypes.DWORD), ("dmICMIntent", wintypes.DWORD),
            ("dmMediaType", wintypes.DWORD), ("dmDitherType", wintypes.DWORD),
            ("dmReserved1", wintypes.DWORD), ("dmReserved2", wintypes.DWORD),
            ("dmPanningWidth", wintypes.DWORD), ("dmPanningHeight", wintypes.DWORD),
        ]

    output = Path(args.output).resolve()
    output.parent.mkdir(parents=True, exist_ok=True)
    report = {"requestedWidth": args.width, "requestedHeight": args.height, "applied": False}
    try:
        if ctypes.sizeof(DevMode) != 220:
            raise RuntimeError(f"Unexpected DEVMODEW layout: {ctypes.sizeof(DevMode)} bytes.")
        user32 = ctypes.WinDLL("user32", use_last_error=True)
        user32.SetProcessDPIAware.restype = wintypes.BOOL
        user32.SetProcessDPIAware()
        user32.GetSystemMetrics.argtypes = [ctypes.c_int]
        user32.GetSystemMetrics.restype = ctypes.c_int
        user32.EnumDisplaySettingsW.argtypes = [wintypes.LPCWSTR, wintypes.DWORD, ctypes.POINTER(DevMode)]
        user32.EnumDisplaySettingsW.restype = wintypes.BOOL
        user32.ChangeDisplaySettingsW.argtypes = [ctypes.POINTER(DevMode), wintypes.DWORD]
        user32.ChangeDisplaySettingsW.restype = wintypes.LONG

        def metrics():
            return {name: user32.GetSystemMetrics(index) for name, index in [
                ("primaryWidth", 0), ("primaryHeight", 1),
                ("maxTrackWidth", 59), ("maxTrackHeight", 60),
                ("virtualWidth", 78), ("virtualHeight", 79), ("monitorCount", 80)]}

        def read_mode(index):
            mode = DevMode()
            mode.dmSize = ctypes.sizeof(DevMode)
            return mode if user32.EnumDisplaySettingsW(None, index, ctypes.byref(mode)) else None

        def sufficient(value):
            return value["primaryWidth"] >= args.width and value["primaryHeight"] >= args.height

        report["before"] = metrics()
        current = read_mode(0xFFFFFFFF)  # ENUM_CURRENT_SETTINGS
        if current is None:
            raise RuntimeError("Windows did not return the current display mode.")
        if not sufficient(report["before"]):
            modes = []
            index = 0
            while (mode := read_mode(index)) is not None:
                modes.append(mode)
                index += 1
            report["supportedResolutions"] = sorted({f"{mode.dmPelsWidth}x{mode.dmPelsHeight}" for mode in modes})
            candidates = [mode for mode in modes if mode.dmPelsWidth >= args.width
                          and mode.dmPelsHeight >= args.height and mode.dmBitsPerPel >= 32]
            if not candidates:
                raise RuntimeError(f"The QA display driver offers no mode at least {args.width}x{args.height}.")
            target = min(candidates, key=lambda mode: (
                mode.dmPelsWidth * mode.dmPelsHeight,
                abs(mode.dmDisplayFrequency - current.dmDisplayFrequency)))
            target.dmDriverExtra = 0
            target.dmFields = 0x40000 | 0x80000 | 0x100000 | 0x200000 | 0x400000
            report["selectedMode"] = {"width": target.dmPelsWidth, "height": target.dmPelsHeight,
                                      "bitsPerPixel": target.dmBitsPerPel, "frequency": target.dmDisplayFrequency}
            report["testResult"] = user32.ChangeDisplaySettingsW(ctypes.byref(target), 2)  # CDS_TEST
            if report["testResult"] != 0:
                raise RuntimeError(f"Windows rejected the display mode test: {report['testResult']}.")
            report["applyResult"] = user32.ChangeDisplaySettingsW(ctypes.byref(target), 0)
            if report["applyResult"] != 0:
                raise RuntimeError(f"Windows could not apply the QA display mode: {report['applyResult']}.")
            report["applied"] = True
            deadline = time.monotonic() + 5
            while not sufficient(metrics()) and time.monotonic() < deadline:
                time.sleep(0.1)

        report["after"] = metrics()
        if not sufficient(report["after"]):
            raise RuntimeError(f"The QA desktop did not reach {args.width}x{args.height}: {report['after']}.")
        report["status"] = "PASS_NATIVE_QA_DISPLAY"
        print(json.dumps(report, ensure_ascii=False), flush=True)
        return 0
    except Exception as error:
        report["status"] = "FAIL_NATIVE_QA_DISPLAY"
        report["error"] = str(error)
        print(f"FAIL_NATIVE_QA_DISPLAY: {error}", file=sys.stderr, flush=True)
        return 1
    finally:
        output.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")


if __name__ == "__main__":
    raise SystemExit(main())
