"""Pairs the real app on a running emulator with the fake 电脑端, opens 投屏 and looks at the screen: is the picture there,
at its place and whole? Also with the keyboard panel open, sideways, and after leaving the app and coming back.

Decoders draw straight onto the screen, beside everything Android's tests can see, so only a screenshot of a running
system shows a black picture.

Usage: try-cast-on-android.py <app-debug.apk> <MouseSar.DevPc.dll> <folder for the screenshots> [patience]
Needs adb with one device, dotnet and ffmpeg. [patience] multiplies the time it waits (an emulator without KVM: 10).
"""
import re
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

    def save(self, name):
        rows = b"".join(b"\0" + bytes(self.pixels[y * self.width * 4:(y + 1) * self.width * 4]) for y in range(self.height))
        chunk = lambda kind, body: struct.pack(">I", len(body)) + kind + body + struct.pack(">I", zlib.crc32(kind + body))
        (OUT / f"{name}.png").write_bytes(
            b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", self.width, self.height, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(rows, 6)) + chunk(b"IEND", b""))


def nodes():
    shell("uiautomator dump /sdcard/ui.xml")
    return re.findall(r"<node [^>]*>", adb("exec-out", "cat", "/sdcard/ui.xml").decode(errors="replace"))


def centre(node):
    left, top, right, bottom = map(int, re.search(r'bounds="\[(\d+),(\d+)\]\[(\d+),(\d+)\]"', node).groups())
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


def start(*extras):
    shell(" ".join(["am start -W -n", f"{APP}/.MainActivity", *extras]))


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
    # The address, the port and the PIN.
    fields = lambda: (lambda found: found if len(found) == 3 else None)([n for n in nodes() if "EditText" in n])

    def open_pairing():
        """The page is there before the opening animation over it is done, which takes the taps."""
        button = next((n for n in nodes() if 'text="输入地址"' in n), None)
        if button: tap(*centre(button))
        time.sleep(PATIENCE)
        return fields()

    tap(*centre(until("配对页", open_pairing, 40)[0]))
    time.sleep(PATIENCE)
    shell("input text 10.0.2.2")
    close_keyboard()
    tap(*centre(until("PIN 的输入框", fields, 30)[2]))
    time.sleep(PATIENCE)
    shell(f"input text {pin}")
    close_keyboard()
    tap_text("配对")
    until("手机连上电脑端", lambda: re.search(r"已连接：\S", log()), 30)

    start("--es", f"{APP}.TAB", "Cast")
    upright = check_picture("cast")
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
