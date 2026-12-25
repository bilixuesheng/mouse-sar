"""Pairs the real app on a running emulator with the fake 电脑端, opens 投屏 and looks at the screen: is the picture there,
at its place and whole? Also with the keyboard panel open, sideways, and after leaving the app and coming back. And does
the cursor, which the phone draws over it (the system's in 接管光标, its own otherwise), go with a finger: on the 触控板, and on
the picture as a touch screen, which the app has to remember when it is started again? Before that, a look at the bar's glass.

Decoders draw straight onto the screen, beside everything Android's tests can see, so only a screenshot of a running
system shows a black picture.

Usage: try-cast-on-android.py <the APK> <MouseSar.DevPc.dll> <folder for the screenshots> [patience]
Needs adb with one device, dotnet and ffmpeg. [patience] multiplies the time it waits (an emulator without KVM: 10).
"""
import re
import shutil
import struct
import subprocess
import sys
import time
import zlib
from pathlib import Path

APK, DEVPC, OUT = sys.argv[1], sys.argv[2], Path(sys.argv[3])
PATIENCE = float(sys.argv[4]) if len(sys.argv) > 4 else 1
APP = "top.xueshg.mousesar"
WIDTH, HEIGHT = 1280, 720
# A quarter of the picture each, so that its place, its size and which way up it is can be told from a screenshot.
QUARTERS = {"red": (0, 0), "lime": (1, 0), "blue": (0, 1), "yellow": (1, 1)}


def adb(*args, **kw):
    return subprocess.run(["adb", *args], capture_output=True, **kw).stdout


def shell(command):
    return adb("shell", command).decode(errors="replace")


def until(what, check, seconds):
    end = time.monotonic() + seconds * PATIENCE
    while True:
        result = check()
        if result:
            return result
        if time.monotonic() > end:
            raise AssertionError(f"没有等到：{what}")
        time.sleep(0.5 * PATIENCE)


class Screen:
    """What is on the screen now, as the system puts it together (with the video)."""

    def __init__(self):
        data = adb("exec-out", "screencap")
        self.width, self.height = struct.unpack("<II", data[:8])
        self.pixels = memoryview(data)[len(data) - self.width * self.height * 4:]

    def colour(self, x, y):
        at = (y * self.width + x) * 4
        r, g, b = self.pixels[at:at + 3]
        if r > 170 and g < 90 and b < 90: return "red"
        if g > 170 and r < 90 and b < 90: return "lime"
        if b > 170 and r < 90 and g < 90: return "blue"
        if r > 170 and g > 170 and b < 90: return "yellow"
        return None

    def picture(self, step=4):
        """Where each quarter is: left, top, right, bottom; None when one is missing."""
        found = {}
        for y in range(0, self.height, step):
            for x in range(0, self.width, step):
                name = self.colour(x, y)
                if name is None: continue
                box = found.setdefault(name, [x, y, x, y])
                box[0], box[1] = min(box[0], x), min(box[1], y)
                box[2], box[3] = max(box[2], x), max(box[3], y)
        return found if len(found) == 4 else None

    def cursor(self, box):
        """The tip of the cursor within the picture: nothing else there is white (its name label is further down right)."""
        left, top, right, bottom = box
        white = [(x, y) for y in range(top, bottom) for x in range(left, right) if min(self.pixels[(y * self.width + x) * 4:][:3]) > 200]
        return (min(x for x, _ in white), min(y for _, y in white)) if white else None

    def system_cursor(self, box):
        """The tip of the one the fake 电脑端 has, which is pink, in the picture or out of it."""
        left, top, right, bottom = box
        pink = []
        for y in range(top, bottom):
            for x in range(left, right):
                r, g, b = self.pixels[(y * self.width + x) * 4:][:3]
                if r > 200 and g < 60 and 150 < b < 230: pink.append((x, y))
        return (min(x for x, _ in pink), min(y for _, y in pink)) if pink else None

    def differs(self, other, box):
        """Whether more than a few pixels within [box] are not the same on the [other] one."""
        left, top, right, bottom = box
        places = [(y * self.width + x) * 4 for y in range(top, bottom, 2) for x in range(left, right, 2)]
        changed = sum(any(abs(a - b) > 2 for a, b in zip(self.pixels[at:at + 3], other.pixels[at:at + 3])) for at in places)
        return changed > len(places) / 100

    def save(self, name):
        rows = b"".join(b"\0" + bytes(self.pixels[y * self.width * 4:(y + 1) * self.width * 4]) for y in range(self.height))
        chunk = lambda kind, body: struct.pack(">I", len(body)) + kind + body + struct.pack(">I", zlib.crc32(kind + body))
        (OUT / f"{name}.png").write_bytes(
            b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", self.width, self.height, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(rows, 6)) + chunk(b"IEND", b""))


def nodes():
    # It fails now and then, and would leave the last one.
    shell("rm -f /sdcard/ui.xml; uiautomator dump /sdcard/ui.xml")
    return re.findall(r"<node [^>]*>", adb("exec-out", "cat", "/sdcard/ui.xml").decode(errors="replace"))


def bounds(node):
    return tuple(map(int, re.search(r'bounds="\[(\d+),(\d+)\]\[(\d+),(\d+)\]"', node).groups()))


def centre(node):
    left, top, right, bottom = bounds(node)
    return (left + right) // 2, (top + bottom) // 2


def tap(x, y):
    shell(f"input tap {x} {y}")


def tap_text(text):
    node = until(f"“{text}”", lambda: next((n for n in nodes() if f'text="{text}"' in n), None), 30)
    tap(*centre(node))


def close_keyboard():
    """It covers what comes next. Without one (a device with keys of its own) 返回 would leave the page instead."""
    time.sleep(PATIENCE)
    if "mInputShown=true" in shell("dumpsys input_method"):
        shell("input keyevent KEYCODE_BACK")
        time.sleep(PATIENCE)


def check_picture(name, whole=True):
    """Waits for the picture and checks its shape; [whole]: all of it is to be seen, not only the middle."""
    def right():
        screen = Screen()
        boxes = screen.picture()
        if not boxes: return None
        left, top = min(b[0] for b in boxes.values()), min(b[1] for b in boxes.values())
        right, bottom = max(b[2] for b in boxes.values()), max(b[3] for b in boxes.values())
        for quarter, (column, row) in QUARTERS.items():
            box = boxes[quarter]
            # Each on its own side of the middle, where they all meet.
            if (box[0] > left + 8) != bool(column) or (box[1] > top + 8) != bool(row): return None
        if whole and abs((right - left) / (bottom - top) - WIDTH / HEIGHT) > 0.05: return None
        return screen, (left, top, right, bottom)

    try:
        screen, box = until(f"投屏画面（{name}）", right, 30)
    except AssertionError:
        Screen().save(f"{name}-failed")
        raise
    screen.save(name)
    print(f"{name}: 画面在 {box}，屏幕 {screen.width}×{screen.height}")
    return box


def check_cursor(box, name="cast-cursor", find=Screen.cursor, back=False):
    """It has to be there, go with a finger, and still be there when the 电脑端 has said where it is."""
    before = until(f"手机画的光标（{name}）", lambda: find(Screen(), box), 20)
    x, y = (box[0] + box[2]) // 2, box[3] + 60
    way = [(x, y), (x + 100, y + 50)]
    (x0, y0), (x1, y1) = reversed(way) if back else way
    shell(f"input swipe {x0} {y0} {x1} {y1} 600")
    time.sleep(2 * PATIENCE)
    screen = Screen()
    screen.save(name)
    after = find(screen, box)
    print(f"{name}: 光标从 {before} 到 {after}")
    sign = -1 if back else 1
    assert after and (after[0] - before[0]) * sign > 15 and (after[1] - before[1]) * sign > 5, "手指划过后光标应该跟着走"


def check_touch(name, box, to):
    """With 触屏 the cursor ends where the finger did."""
    left, top, right, bottom = box
    at = lambda u, v: (round(left + u * (right - left)), round(top + v * (bottom - top)))
    (x0, y0), (x1, y1) = at(0.5, 0.5), at(*to)
    shell(f"input swipe {x0} {y0} {x1} {y1} 600")
    time.sleep(2 * PATIENCE)
    screen = Screen()
    screen.save(name)
    tip = screen.cursor(box)
    print(f"{name}: 手指到 {(x1, y1)}，光标在 {tip}")
    near = (right - left) / 40
    assert tip and abs(tip[0] - x1) < near and abs(tip[1] - y1) < near, "触屏时光标应该在手指抬起的地方"


def start(*extras):
    shell(" ".join(["am start -W -n", f"{APP}/.MainActivity", *extras]))


def check_bar():
    """The page shows through the bar as it is now, also when it has been scrolled, and the bubble swells over the bar while held.
    Below Android 12 the glass library may go on showing the page as it was before the scrolling, in Ghost Downloader as well."""
    start("--es", f"{APP}.TAB", "Settings")
    tab = until("设置页", lambda: next((n for n in nodes() if 'content-desc="设置"' in n), None), 20)
    time.sleep(2 * PATIENCE)
    (left, top, right, bottom), (x, y) = bounds(tab), centre(tab)
    dp = (bottom - top) / 56
    still = Screen()
    page = still.height // 2
    shell(f"input swipe {x} {page} {x} {page - round(45 * dp)} 600")
    time.sleep(2 * PATIENCE)
    scrolled = Screen()
    scrolled.save("bar")
    finger = subprocess.Popen(["adb", "shell", f"input swipe {x} {y} {x} {y} {round(3000 * PATIENCE)}"])
    time.sleep(1.5 * PATIENCE)
    held = Screen()
    held.save("bar-held")
    finger.wait()
    follows = still.differs(scrolled, (left, top, right, bottom))
    assert follows or int(shell("getprop ro.build.version.sdk")) < 31, "页面滚动后，底栏玻璃里的画面应该跟着变"
    assert scrolled.differs(held, (left, round(top - 12 * dp), right, round(top - 7 * dp))), "按住底栏时，气泡应该放大到栏的外面"
    print(f"bar: 底栏{'' if follows else '没有'}跟着页面变，按住会放大")

    # To look at: the bubble on its way between two tabs, whose icons are blue as far as it covers them.
    start("--es", f"{APP}.TAB", "Touchpad")
    begin, end = (centre(until(f"底栏的{name}", lambda: next((n for n in nodes() if f'content-desc="{name}"' in n), None), 20)) for name in ("触控板", "键盘"))
    finger = subprocess.Popen(["adb", "shell", f"input swipe {begin[0]} {begin[1]} {end[0]} {end[1]} {round(4000 * PATIENCE)}"])
    time.sleep(2.8 * PATIENCE)
    Screen().save("bar-between")
    finger.wait()


def run(devpc_log):
    log = lambda: devpc_log.read_text(errors="replace")
    pin = until("电脑端的 PIN", lambda: re.search(r"PIN (\d{6})", log()), 20)[1]
    adb("install", "-r", "-g", APK)
    shell(f"pm clear {APP}")
    # What the system would ask, over the picture: whether the app may notify, and that one can leave full screen again.
    shell(f"pm grant {APP} android.permission.POST_NOTIFICATIONS")
    shell("settings put secure immersive_mode_confirmations confirmed")
    shell("settings put system accelerometer_rotation 0; settings put system user_rotation 0; input keyevent KEYCODE_WAKEUP; wm dismiss-keyguard")
    start()
    # Once a field blinks its cursor, Android 9 waits for the screen to come to rest in vain, and tells nothing about it any
    # more: this has to know all places before.
    def places():
        """The address, the PIN and 配对."""
        page = nodes()
        fields, buttons = [n for n in page if "EditText" in n], [n for n in page if 'text="配对"' in n]
        return (centre(fields[0]), centre(fields[2]), centre(buttons[0])) if len(fields) == 3 and buttons else None

    def open_pairing():
        """The page is there before the opening animation over it is done, which takes the taps."""
        button = next((n for n in nodes() if 'text="输入地址"' in n), None)
        if button: tap(*centre(button))
        time.sleep(PATIENCE)
        return places()

    address, code, pair = until("配对页", open_pairing, 40)
    tap(*address)
    time.sleep(PATIENCE)
    shell("input text 10.0.2.2")
    close_keyboard()
    tap(*code)
    time.sleep(PATIENCE)
    shell(f"input text {pin}")
    close_keyboard()
    tap(*pair)
    until("手机连上电脑端", lambda: re.search(r"已连接：\S", log()), 30)

    check_bar()

    # 接管光标: the phone draws the system's cursor, which the fake 电脑端 has not in its picture.
    start("--es", f"{APP}.TAB", "Cast")
    check_cursor(check_picture("cast-system"), "cast-system-cursor", Screen.system_cursor)
    start("--es", f"{APP}.TAB", "Touchpad")
    until("离开投屏页", lambda: any('text="接管光标"' in n for n in nodes()), 20)
    start("--es", f"{APP}.TAB", "Cast")
    check_cursor(check_picture("cast-system-again"), "cast-system-cursor-again", Screen.system_cursor, back=True)
    assert "画面里没有系统光标" in log(), "电脑端应该把系统光标留在画面外"

    # With a cursor of its own, which is drawn on the phone too.
    start("--es", f"{APP}.TAB", "Touchpad")
    tap_text("接管光标")
    until("换成独立光标", lambda: any('text="独立光标"' in n for n in nodes()), 20)
    start("--es", f"{APP}.TAB", "Cast")
    upright = check_picture("cast")
    check_cursor(upright)
    tap_text("触屏")
    check_touch("cast-touch", upright, (0.25, 0.25))
    shell(f"am force-stop {APP}")
    before = until("手机断开", lambda: re.search(r"(?s).*已连接：$", log(), re.M), 20).end()
    # With the read-out, to look at in the pictures from here on.
    settings = f"/data/data/{APP}/shared_prefs/settings.xml"
    changed = shell(f"su 0 cat {settings}").replace("</map>", '<boolean name="cast_readout" value="true" /></map>')
    subprocess.run(["adb", "shell", f"su 0 tee {settings}"], input=changed.encode(), stdout=subprocess.DEVNULL, check=True)
    start()
    tap_text("连接")  # by itself only when it hears the 电脑端 on the Wi-Fi, which an emulator does not
    until("手机又连上电脑端", lambda: re.search(r"已连接：\S", log()[before:]), 30)
    start("--es", f"{APP}.TAB", "Cast")
    upright = check_picture("cast-started-again")
    check_touch("cast-touch-again", upright, (0.7, 0.3))
    tap_text("键盘")
    time.sleep(2 * PATIENCE)
    filled = check_picture("cast-keyboard", whole=False)
    assert filled[3] - filled[1] > (upright[3] - upright[1]) * 1.1, "键盘打开后画面应该放大到填满剩下的地方"
    shell("input keyevent KEYCODE_BACK")
    time.sleep(2 * PATIENCE)
    check_picture("cast-keyboard-closed")

    shell("input keyevent KEYCODE_HOME")
    time.sleep(3 * PATIENCE)
    start()
    check_picture("cast-after-leaving")

    shell("settings put system user_rotation 1")
    time.sleep(3 * PATIENCE)
    sideways = check_picture("cast-sideways")
    assert sideways[2] - sideways[0] > upright[2] - upright[0], "横屏时画面应该更大"


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    shutil.rmtree(OUT / "devpc", ignore_errors=True)  # it would know the phone from the last time
    video = OUT / "quarters.h264"
    quarter = lambda c: f"color={c}:s={WIDTH // 2}x{HEIGHT // 2}:r=60:d=2"
    subprocess.run(
        # A small black box moves over them, so that no two pictures are the same.
        ["ffmpeg", "-v", "error", "-y", *(a for c in QUARTERS for a in ("-f", "lavfi", "-i", quarter(c))),
         "-f", "lavfi", "-i", "color=black:s=40x20:r=60:d=2",
         "-filter_complex", f"[0][1]hstack[top];[2][3]hstack[low];[top][low]vstack[all];[all][4]overlay=x='mod(n*10,{WIDTH - 40})':y=20",
         "-c:v", "libx264", "-profile:v", "main", "-pix_fmt", "yuv420p", "-tune", "zerolatency", "-g", "60",
         "-bsf:v", "h264_metadata=aud=insert", str(video)], check=True)
    devpc_log = OUT / "devpc.log"
    with devpc_log.open("w") as log:
        devpc = subprocess.Popen(["dotnet", DEVPC, str(OUT / "devpc"), "47800", str(video), str(WIDTH), str(HEIGHT)], stdout=log, stderr=subprocess.STDOUT)
    adb("logcat", "-c")
    try:
        run(devpc_log)
        crashes = [line for line in adb("logcat", "-d").decode(errors="replace").splitlines() if "FATAL EXCEPTION" in line or f"ANR in {APP}" in line]
        assert not crashes, crashes
        print("投屏画面在每种情况下都显示出来了")
    finally:
        devpc.terminate()
        (OUT / "logcat.txt").write_bytes(adb("logcat", "-d"))
        shell("settings put system user_rotation 0")


if __name__ == "__main__":
    main()
