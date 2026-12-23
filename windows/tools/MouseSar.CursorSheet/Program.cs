using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using MouseSar.Core.Session;
using MouseSar.Platform.Cursors;

// Usage: MouseSar.CursorSheet <out.png> [dpiScale]
var output = Path.GetFullPath(args.Length > 0 ? args[0] : "cursors.png");
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
var dpi = args.Length > 1 ? float.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 2f;
CursorVisual V(CursorStyle style = CursorStyle.Arrow, double scale = 1, double bx = 0, double by = 0, double angle = 0,
    int edge = 0xFFFFFF, int glow = 0x1C94FF, int strength = 70, string? label = null, double size = 1,
    double labelSize = 1, int labelRgb = 0x121216) =>
    new(1, 0, 0, style, scale, bx, by, edge, glow, strength, label, angle, size, LabelSize: labelSize, LabelRgb: labelRgb);

var samples = new List<(string Name, CursorVisual Visual)>
{
    ("静止", V()),
    ("带名字", V(label: "Pixel 8")),
    ("点击中", V(scale: 0.78)),
    ("向右移动", V(bx: 24, angle: 18)),
    ("快速向右", V(bx: 56, angle: 32)),
    ("向左移动", V(bx: -36, angle: -22)),
    ("向下移动", V(by: 36)),
    ("斜着快速移动", V(bx: 40, by: 39, angle: 28)),
    ("大小 50%", V(size: 0.5, label: "Pixel 8", labelSize: 0.5)),
    ("大小 200%", V(size: 2, label: "Pixel 8", labelSize: 2)),
    ("只放大标签", V(label: "Pixel 8", labelSize: 2, labelRgb: 0xEAB308)),
    ("红边绿光", V(edge: 0xEF4444, glow: 0x22C55E, strength: 100)),
    ("无发光", V(strength: 0)),
};
samples.AddRange(Enum.GetValues<CursorStyle>().Where(s => s is not (CursorStyle.Arrow or CursorStyle.Custom or CursorStyle.Unknown))
    .Select(s => (s.ToString(), V(s))));

const int cell = 300;
const int columns = 5;
var rows = (samples.Count + columns - 1) / columns;
using var sheet = new Bitmap(columns * cell, rows * cell, PixelFormat.Format32bppArgb);
using (var g = Graphics.FromImage(sheet))
{
    g.Clear(Color.White);
    for (var i = 0; i < samples.Count; i++)
    {
        var (name, visual) = samples[i];
        var (cx, cy) = (i % columns * cell, i / columns * cell);
        // Light and dark halves, like typical desktops.
        using (var light = new SolidBrush(Color.FromArgb(236, 239, 244))) g.FillRectangle(light, cx, cy, cell / 2, cell);
        using (var dark = new SolidBrush(Color.FromArgb(32, 34, 40))) g.FillRectangle(dark, cx + cell / 2, cy, cell / 2, cell);
        var (bgra, w, h, pad) = CursorOverlay.RenderSample(visual, dpi);
        var handle = GCHandle.Alloc(bgra, GCHandleType.Pinned);
        using var image = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, handle.AddrOfPinnedObject());
        g.DrawImage(image, cx + cell / 2 - pad, cy + cell / 3 - pad);
        handle.Free();
        using var font = new Font("Microsoft YaHei UI", 11);
        g.DrawString(name, font, Brushes.Gray, cx + 8, cy + cell - 28);
    }
}
sheet.Save(output, ImageFormat.Png);
Console.WriteLine($"Wrote {output}");

// How long one frame takes to draw while the cursor sweeps back and forth: this has to stay far below a display refresh
// (16.7 ms at 60 Hz, 6.9 ms at 144 Hz).
foreach (var scale in new[] { 1f, 1.5f, 2f, 3f })
{
    var times = CursorOverlay.MeasureFrames(Enumerable.Range(0, 260).Select(i => V(bx: 50 * Math.Sin(i / 9.0), by: 20 * Math.Cos(i / 9.0),
        angle: 30 * Math.Sin(i / 9.0), label: "Pixel 8") with { X = 400 + i, Y = 300 }), scale)[60..];
    Array.Sort(times);
    Console.WriteLine($"Frame time at {scale:P0}: median {times[times.Length / 2]:F2} ms, 95th percentile {times[times.Length * 95 / 100]:F2} ms");
}
