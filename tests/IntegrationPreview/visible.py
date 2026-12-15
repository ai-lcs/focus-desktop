"""Visible timing on the 2400 x 1440, 200% DPI acceptance machine, using isolated preview copies only."""
import ctypes
from ctypes import wintypes as w
import json
import math
from pathlib import Path
import statistics
import subprocess
import sys
import time
from PIL import Image, ImageChops

u = ctypes.windll.user32
g = ctypes.windll.gdi32
u.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4))
callback = ctypes.WINFUNCTYPE(w.BOOL, w.HWND, w.LPARAM)
button = (2050, 341, 2171, 388)
clock = (1450, 329, 1715, 406)


def window(pid):
    found = []

    @callback
    def scan(hwnd, _):
        owner = w.DWORD()
        u.GetWindowThreadProcessId(hwnd, ctypes.byref(owner))
        if owner.value == pid and u.IsWindowVisible(hwnd):
            r = w.RECT()
            u.GetWindowRect(hwnd, ctypes.byref(r))
            if (r.right - r.left, r.bottom - r.top) == (2400, 1440):
                found.append(hwnd)
        return True

    u.EnumWindows(scan, 0)
    return found[0] if found else None


def snap(hwnd):
    dc = u.GetWindowDC(hwnd)
    temp = g.CreateCompatibleDC(dc)
    bitmap = g.CreateCompatibleBitmap(dc, 2400, 1440)
    old = g.SelectObject(temp, bitmap)
    try:
        if not u.PrintWindow(hwnd, temp, 2):
            raise RuntimeError("PrintWindow failed")
        buf = ctypes.create_string_buffer(2400 * 1440 * 4)
        if not g.GetBitmapBits(bitmap, len(buf), buf):
            raise RuntimeError("GetBitmapBits failed")
        return Image.frombytes("RGB", (2400, 1440), buf.raw, "raw", "BGRX")
    finally:
        g.SelectObject(temp, old)
        g.DeleteObject(bitmap)
        g.DeleteDC(temp)
        u.ReleaseDC(hwnd, dc)


def diff(image, reference, region):
    delta = ImageChops.difference(image.crop(region), reference.crop(region)).convert("L")
    return sum(delta.histogram()[45:])


def click(hwnd):
    rect = w.RECT()
    u.GetWindowRect(hwnd, ctypes.byref(rect))
    pt = w.POINT(rect.left + 2108, rect.top + 361)
    children = []

    @callback
    def scan(child, _):
        bounds = w.RECT()
        u.GetWindowRect(child, ctypes.byref(bounds))
        if u.IsWindowVisible(child) and u.PtInRect(ctypes.byref(bounds), pt):
            name = ctypes.create_unicode_buffer(128)
            u.GetClassNameW(child, name, 128)
            if name.value == "Chrome_RenderWidgetHostHWND":
                children.append(child)
        return True

    u.EnumChildWindows(hwnd, scan, 0)
    if not children or not u.IsChild(hwnd, children[-1]):
        raise RuntimeError("No renderer in this preview")
    child = children[-1]
    u.ScreenToClient(child, ctypes.byref(pt))
    coords = pt.x + (pt.y << 16)
    for msg, key in ((512, 0), (513, 1), (514, 0)):
        if not u.PostMessageW(child, msg, key, coords):
            raise RuntimeError("Could not dispatch mouse input")


def measure(name, index, reference, pause, check_tick):
    folder = Path.cwd() / name
    row = dict(build=name, i=index, ok=False)
    hwnd = None
    start = time.perf_counter()

    def elapsed():
        return round((time.perf_counter() - start) * 1000)

    proc = subprocess.Popen([folder / "focus-desktop.exe"], cwd=folder)
    try:
        while elapsed() < 15000:
            hwnd = window(proc.pid)
            if hwnd:
                row.setdefault("window", elapsed())
                image = snap(hwnd)
                if diff(image, reference, button) < 120 and diff(image, reference, clock) < 200:
                    break
            if proc.poll() is not None:
                raise RuntimeError("Exited during launch")
            time.sleep(.06)
        else:
            raise RuntimeError("Start button not found at expected 200% DPI")
        row["painted"] = elapsed()
        click(hwnd)
        while elapsed() - row["painted"] < 4000:
            time.sleep(.035)
            image = snap(hwnd)
            if diff(image, pause, button) < 155:
                break
        else:
            raise RuntimeError("Pause button not observed")
        row["confirmed"] = elapsed()
        if check_tick:
            time.sleep(2.45)
            image = snap(hwnd)
            if diff(image, reference, clock) < 180:
                raise RuntimeError("Timer did not advance")
            row["ticking"] = True
            image.save(f"{name}-running.png")
    except Exception as exc:
        row["error"] = str(exc)
        if hwnd and u.IsWindow(hwnd):
            snap(hwnd).save(f"{name}-failed-{index}.png")
    finally:
        if hwnd:
            u.PostMessageW(hwnd, 16, 0, 0)
        try:
            row["code"] = proc.wait(timeout=7)
        except subprocess.TimeoutExpired:
            proc.terminate()
            proc.wait(timeout=5)
            row["code"] = "timeout"
    row["exit"] = elapsed()
    row["ok"] = "error" not in row and row["code"] == 0 and not (folder / "preview-data/session_state.json").exists()
    return row


if __name__ == "__main__":
    label, count, *names = sys.argv[1:]
    if not names or int(count) < 1:
        sys.exit("Use a new label, positive count and disposable preview directories")
    for name in names:
        if Path(name).resolve().parent != Path.cwd() or not (Path(name) / "visible-test.flag").is_file():
            sys.exit("Expected a marked isolated integration preview")
    idle = Image.open("smoke-idle.png").convert("RGB")
    paused = Image.open("running.png").convert("RGB")
    rows = []
    with open(label + ".jsonl", "x") as log:
        for i in range(int(count)):
            for name in (names if i % 2 == 0 else names[::-1]):
                row = measure(name, i, idle, paused, i == int(count) - 1)
                print(json.dumps(row), file=log, flush=True)
                rows.append(row)
                if sum(not r["ok"] for r in rows) >= 2:
                    sys.exit(str(row))
                time.sleep(.5)
    for name in names:
        group = [r for r in rows if r["build"] == name and r["ok"]]
        times = sorted(r["confirmed"] for r in group)
        if times:
            print(name, len(times), "median, P95, max", statistics.median(times),
                  times[math.ceil(len(times) * .95) - 1], max(times))
    sys.exit(0 if all(r["ok"] for r in rows) else 1)
