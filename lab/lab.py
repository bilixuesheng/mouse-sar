import sys, re, time
from ms import *
shell("settings put system accelerometer_rotation 0; input keyevent KEYCODE_WAKEUP; wm dismiss-keyguard; settings put secure immersive_mode_confirmations confirmed")
q = lambda v, p: sorted(v)[int((len(v) - 1) * p)]
h = s = None
def start(off):
    shell(f"am force-stop {APP}"); time.sleep(1)
    t = int(re.search(r"TotalTime: (\d+)", shell(f"am start -W -n {APP}/.MainActivity --es off '{off}'"))[1]); time.sleep(2.5)
    return t
start("")
h, s = find("主页", "设置")
def show(f):
    ui, al = zip(*f)
    return f"{len(f):4} UI {q(ui,.5):4.1f}/{q(ui,.9):5.1f} draw {q([a-u for u,a in f],.5):6.1f}/{q([a-u for u,a in f],.9):6.1f}"
for off in sys.argv[1:]:
    st = [start(off) for _ in range(3)]
    sw = f"input tap {h[0]} {h[1]}; sleep 0.7; input tap {s[0]} {s[1]}; sleep 0.7"
    shell(sw)
    f = frames(sw, 5)
    shell(f"input tap {s[0]} {s[1]}")
    m = s[1] // 2; x = s[0]
    g = frames(f"input swipe {x} {m+300} {x} {m-300} 250; sleep 0.4; input swipe {x} {m-300} {x} {m+300} 250; sleep 0.4", 4)
    print(f"LAB off={off or '-':<22} start {sorted(st)[1]:5}  switch {show(f)}  scroll {show(g)}", flush=True)
