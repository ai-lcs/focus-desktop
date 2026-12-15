"""Time disposable FocusPreview=Integration, StartupProbe=true packages with the Windows performance counter."""

import ctypes
import json
import math
import os
from pathlib import Path
import statistics
import subprocess
import sys
import time

root = Path.cwd()
stages = 'startup profile config window loaded environment controller ready painted confirmed'.split()


def counter(fn):
    value = ctypes.c_longlong()
    fn(ctypes.byref(value))
    return value.value


frequency = counter(ctypes.windll.kernel32.QueryPerformanceFrequency)


def measure(name, i, mode):
    folder = root / name
    exe = folder / 'focus-desktop.exe'
    if mode == 'fresh':
        folder = root / 'fresh' / (name + str(i))
        folder.mkdir(exist_ok=False, parents=True)
        os.link(exe, folder / exe.name)
        exe = folder / exe.name

    data = folder / 'preview-data'
    output = data / 'probe.json'
    output.unlink(missing_ok=True)
    clock = ctypes.windll.kernel32.QueryPerformanceCounter
    start = counter(clock)
    process = subprocess.Popen([exe], cwd=folder)
    try:
        code = process.wait(23)
    except subprocess.TimeoutExpired:
        process.terminate()
        process.wait(6)
        code = 'timeout'

    row = dict(build=name, i=i, mode=mode, code=code, exit=round((counter(clock) - start) * 1000 / frequency, 1))
    if output.is_file():
        values = json.loads(output.read_text())
        row.update({k: round((v - start) * 1000 / frequency, 1) for k, v in values.items()})
    row['ok'] = code == 0 and all(k in row for k in stages) and not (data / 'session_state.json').exists()
    return row


def summary(rows):
    for name in sorted(set(r['build'] for r in rows)):
        group = [r for r in rows if r['build'] == name]
        times = sorted(r['confirmed'] for r in group if r['ok'])
        print(name, len(times), '/', len(group))
        if times:
            print('median p95 max (ms)', statistics.median(times), times[math.ceil(len(times) * .95) - 1], max(times))


if __name__ == '__main__':
    label, mode, count, *names = sys.argv[1:]
    if not names or mode not in ('warm', 'fresh') or int(count) < 1:
        sys.exit('Use a unique label, warm|fresh, positive count and probe directory names')
    for name in names:
        folder = root / name
        if folder.resolve().parent != root or not (folder / 'startup-probe.flag').is_file():
            sys.exit('Expected a marked isolated startup probe build')

    rows = []
    with (root / (label + '.jsonl')).open('x') as log:
        for i in range(int(count)):
            for name in (names if i % 2 == 0 else names[::-1]):
                row = measure(name, i, mode)
                rows.append(row)
                print(json.dumps(row), file=log, flush=True)
                if sum(not r['ok'] for r in rows) > 2:
                    sys.exit(2)
                time.sleep(.35)
    summary(rows)
    sys.exit(0 if all(r['ok'] for r in rows) else 1)
