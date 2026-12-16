"""Two-hour idle/clock regression on a fresh copy of the marked 4B-1 preview.

Requires Windows, Pillow, psutil and the same display setup and reference PNGs
as visible.py. Only the new, isolated window is moved off-screen and closed.
"""
import ctypes
from pathlib import Path
import json
import shutil
import subprocess
import sys
import time

import psutil
from PIL import Image
import visible


def sample(parent, hwnd, started):
    group = [parent] + parent.children(recursive=True)
    private = cpu = count = 0
    for process in group:
        try:
            with process.oneshot():
                private += process.memory_info().private
                usage = process.cpu_times()
                cpu += usage.user + usage.system
                count += 1
        except psutil.NoSuchProcess:
            pass
    if not visible.u.IsWindow(hwnd) or visible.u.IsHungAppWindow(hwnd):
        raise RuntimeError("Preview exited or stopped responding")
    return dict(seconds=round(time.monotonic() - started, 2), processes=count,
                private_mib=round(private / 1048576, 1), cpu_seconds=round(cpu, 2))


def run(source):
    if not (source / "visible-test.flag").is_file():
        sys.exit("Use a marked, isolated Integration preview")
    idle = Image.open("smoke-idle.png").convert("RGB")
    running = Image.open("running.png").convert("RGB")
    folder = Path.cwd() / time.strftime("soak-%Y%m%d-%H%M%S")
    folder.mkdir()
    exe = folder / "focus-desktop.exe"
    shutil.copyfile(source / exe.name, exe)
    proc = subprocess.Popen([exe], cwd=folder)
    hwnd = None
    try:
        parent = psutil.Process(proc.pid)
        deadline = time.monotonic() + 40
        while proc.poll() is None and time.monotonic() < deadline:
            hwnd = visible.window(proc.pid)
            if hwnd and visible.diff(visible.snap(hwnd), idle, visible.button) < 120:
                break
            time.sleep(.25)
        else:
            raise RuntimeError("No interactive preview found")
        visible.click(hwnd)
        time.sleep(2)
        if visible.diff(visible.snap(hwnd), running, visible.button) >= 155:
            raise RuntimeError("Free timer did not start")
        if not visible.u.SetWindowPos(hwnd, 0, -15000, -15000, 0, 0, 0x15):
            raise ctypes.WinError()
        started = time.monotonic()
        with (folder / "samples.jsonl").open("x") as log:
            for index in range(121):
                time.sleep(max(0, started + index * 60 - time.monotonic()))
                if (folder / "preview-data/session_state.json").exists():
                    raise RuntimeError("Unexpected desktop marker")
                row = sample(parent, hwnd, started)
                print(json.dumps(row), file=log, flush=True)
                if index % 10 == 0:
                    print(row, flush=True)
        before = visible.snap(hwnd)
        time.sleep(3)
        after = visible.snap(hwnd)
        after.save(folder / "end.png")
        if visible.diff(after, running, visible.button) >= 155 or visible.diff(before, after, visible.clock) < 180:
            raise RuntimeError("Timer did not advance after two hours")
    finally:
        if hwnd and proc.poll() is None and visible.window(proc.pid) == hwnd:
            visible.u.PostMessageW(hwnd, 16, 0, 0)
        try:
            proc.wait(timeout=10)
        except subprocess.TimeoutExpired:
            proc.terminate()
            proc.wait(timeout=5)
            raise
    if proc.returncode:
        raise RuntimeError("Unexpected exit code")
    print("PASS two-hour preview, timer still running, clean exit", folder)


if __name__ == "__main__":
    run(Path(sys.argv[1]).resolve())
