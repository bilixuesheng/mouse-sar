#!/usr/bin/env python3
"""How smooth the app is on the connected Android, as it is right after an update: how long it takes to start, and what
each picture takes while the settings are scrolled, the tabs are switched and a page is opened and left.

Usage: measure-smoothness.py <file for the numbers> <APK>...
Needs adb with one device. Only numbers of the same run can be compared: put an older release beside the new APK.

"UI" is what the app itself needs for a picture, "all" also what drawing it takes; an emulator draws without a graphics
chip, so on a phone "all" is a lot less. A phone with 60 pictures a second has 16.7 ms for each.
"""
import re
import subprocess
import sys
import time
from pathlib import Path

APP = "top.xueshg.mousesar"


def shell(command):
    return subprocess.run(["adb", "shell", command], capture_output=True, timeout=120).stdout.decode(errors="replace")


def places():
    """Where the tabs and the row 外观 are."""
    for _ in range(20):
        # It fails now and then, and would leave the last one: the page the app before this one ended on.
        shell("rm -f /sdcard/ui.xml; uiautomator dump /sdcard/ui.xml")
        page = shell("cat /sdcard/ui.xml")
        found = {}
        for node in re.findall(r"<node [^>]*>", page):
            name = re.search(r'(?:content-desc|text)="(主页|设置|外观)"', node)
            if name:
                left, top, right, bottom = map(int, re.search(r'bounds="\[(\d+),(\d+)\]\[(\d+),(\d+)\]"', node).groups())
                found.setdefault(name[1], ((left + right) // 2, (top + bottom) // 2))
        yield found
        time.sleep(1)


def find(*names):
    for found in places():
        if all(name in found for name in names):
            return [found[name] for name in names]
    raise SystemExit(f"not on the screen: {names}")


def frames(act, times):
    """[act], a shell command, over and over: for each picture the app's milliseconds and all of them."""
    seen = {}
    shell(f"dumpsys gfxinfo {APP} reset")
    for _ in range(times):
        shell(act)
        for block in shell(f"dumpsys gfxinfo {APP} framestats").split("---PROFILEDATA---")[1::2]:
            head, *rows = block.strip().splitlines()
            names = head.strip(",").split(",")
            for row in rows:
                f = dict(zip(names, map(int, row.strip(",").split(","))))
                if f["Flags"] == 0:
                    seen[f["IntendedVsync"]] = ((f["SyncQueued"] - f["HandleInputStart"]) / 1e6, (f["FrameCompleted"] - f["HandleInputStart"]) / 1e6)
    return list(seen.values()) or nothing_moved(act)


def nothing_moved(act):
    """Leaves behind what there was to see instead."""
    out = Path(sys.argv[1])
    for name, command in ("nothing-moved.png", "screencap -p"), ("nothing-moved.txt", f"dumpsys window windows; dumpsys power; dumpsys gfxinfo {APP}; logcat -d"):
        (out.parent / name).write_bytes(subprocess.run(["adb", "exec-out", command], capture_output=True, timeout=120).stdout)
    raise SystemExit(f"Not one picture while this ran: {act}")


def describe(name, pictures):
    def at(values, share):
        return sorted(values)[int((len(values) - 1) * share)]

    ui, whole = zip(*pictures)
    late = sum(1 for t in whole if t > 16.7) / len(whole)
    return (f"  {name:<22} {len(pictures):4} pictures   UI {at(ui, .5):5.1f} ms, one in ten {at(ui, .9):5.1f}   "
            f"all {at(whole, .5):5.1f} ms, one in ten {at(whole, .9):5.1f}   over 16.7 ms: {late:4.0%}")


def measure(apk):
    subprocess.run(["adb", "uninstall", APP], capture_output=True)
    subprocess.run(["adb", "install", "-g", str(apk)], check=True, capture_output=True)
    lines = [f"{Path(apk).name}, {Path(apk).stat().st_size / 1e6:.1f} MB"]
    starts = []
    for _ in range(4):
        shell(f"am force-stop {APP}")
        time.sleep(1)
        starts.append(int(re.search(r"TotalTime: (\d+)", shell(f"am start -W -n {APP}/.MainActivity"))[1]))
        time.sleep(3)
    lines.append(f"  start                  {starts[0]} ms the first time, then {sorted(starts[1:])[1]} ms")
    home, settings = find("主页", "设置")
    shell(f"input tap {settings[0]} {settings[1]}")
    time.sleep(2)
    x, middle = settings[0], settings[1] // 2
    up, down = f"input swipe {x} {middle + 300} {x} {middle - 300} 250", f"input swipe {x} {middle - 300} {x} {middle + 300} 250"
    scroll = f"{up}; sleep 0.4; {down}; sleep 0.4"
    lines.append(describe("scrolling, at first", frames(scroll, 3)))
    frames(scroll, 8)
    lines.append(describe("scrolling, later", frames(scroll, 5)))
    switch = f"input tap {home[0]} {home[1]}; sleep 0.7; input tap {settings[0]} {settings[1]}; sleep 0.7"
    lines.append(describe("switching tabs", frames(switch, 6)))
    [row] = find("外观")
    lines.append(describe("opening a page", frames(f"input tap {row[0]} {row[1]}; sleep 0.8; input keyevent KEYCODE_BACK; sleep 0.8", 5)))
    return lines


def main():
    out, *apks = sys.argv[1:]
    text = [f"Android {shell('getprop ro.build.version.release').strip()}"]
    for apk in apks:
        text += measure(apk)
        print("\n".join(text), flush=True)
        Path(out).write_text("\n".join(text) + "\n")


main()
