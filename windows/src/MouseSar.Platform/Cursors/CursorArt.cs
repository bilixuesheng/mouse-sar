using System.Drawing;
using System.Drawing.Drawing2D;
using MouseSar.Core.Session;

namespace MouseSar.Platform.Cursors;

/// <summary>
/// Vector drawings of every standard cursor style in the 独立光标 look (仿 Codex): black fill, a coloured edge and a
/// soft glow of a second colour. Coordinates are in units of <see cref="Unit"/> pixels with the hotspot at the origin.
/// </summary>
internal static class CursorArt
{
    /// <summary>
    /// Half the thickness of thin parts (the text cursor's bar, the arrows' shafts). The edge takes half its width from
    /// each side, so anything thinner than twice this would have no black left inside. Like the arrow, all of these
    /// shapes have round corners.
    /// </summary>
    private const double Stem = 0.095;

    /// <summary>One drawing unit; the arrow is 1 unit tall. Callers scale it to the display's DPI.</summary>
    public const float Unit = 22f;

    /// <summary>The badge beside the arrow (busy, help, a place, a person): a disc of its own, so its mark reads at any size.</summary>
    private const double BadgeAt = 0.92, BadgeRadius = 0.3;

    /// <summary>The shapes for a style, hotspot at (0, 0), in drawing units; filled black with an edge. <see cref="DrawMarks"/> goes on top.</summary>
    public static GraphicsPath Shape(CursorStyle style)
    {
        var path = new GraphicsPath();
        switch (style)
        {
            case CursorStyle.IBeam:
                path.AddPath(RoundedPolygon(
                    Pts(-0.26, -0.62, 0.26, -0.62, 0.26, -0.45, Stem, -0.45, Stem, 0.45, 0.26, 0.45, 0.26, 0.62,
                        -0.26, 0.62, -0.26, 0.45, -Stem, 0.45, -Stem, -0.45, -0.26, -0.45),
                    [0.075f, 0.075f, 0.075f, 0.06f, 0.06f, 0.075f, 0.075f, 0.075f, 0.075f, 0.06f, 0.06f, 0.075f]), false);
                break;
            case CursorStyle.Hand:
                // The index finger up, the knuckles of the others stepping down beside it, the thumb out; hotspot at the
                // fingertip. Leaning a little to the left, as the arrow does.
                path.AddPath(RoundedPolygon([.. Hand.Select(p => Turned(p, HandLean))], HandRadii), false);
                break;
            case CursorStyle.Wait:
                path.AddEllipse(Disc(0, 0, 0.42));
                path.AddEllipse(Disc(0, 0, 0.17));
                break;
            case CursorStyle.Cross:
                path.AddPath(RoundedPolygon(FourTimes(Pts(-Stem, -0.56, Stem, -0.56, Stem, -Stem)), [.. Repeated(4, 0.09f, 0.09f, 0.04f)]), false);
                break;
            case CursorStyle.UpArrow:
                path.AddPath(RoundedPolygon(Pts(0, -0.05, 0.4, 0.36, Stem, 0.36, Stem, 1.02, -Stem, 1.02, -Stem, 0.36, -0.4, 0.36),
                    [0.05f, 0.055f, 0.03f, 0.09f, 0.09f, 0.03f, 0.055f]), false);
                break;
            case CursorStyle.SizeNS:
                path.AddPath(DoubleArrow(90), false);
                break;
            case CursorStyle.SizeWE:
                path.AddPath(DoubleArrow(0), false);
                break;
            case CursorStyle.SizeNWSE:
                path.AddPath(DoubleArrow(45), false);
                break;
            case CursorStyle.SizeNESW:
                path.AddPath(DoubleArrow(135), false);
                break;
            case CursorStyle.SizeAll:
                path.AddPath(RoundedPolygon(
                    FourTimes(Pts(-Stem, -0.46, -0.31, -0.46, 0, -0.78, 0.31, -0.46, Stem, -0.46, Stem, -Stem)),
                    [.. Repeated(4, 0.03f, 0.05f, 0.05f, 0.05f, 0.03f, 0.05f)]), false);
                break;
            case CursorStyle.No:
                // A disc with two half discs cut out, which leaves the ring and its bar.
                path.AddEllipse(Disc(0, 0, 0.46));
                var bar = (float)(Math.Asin(Stem / 0.25) * 180 / Math.PI);
                foreach (var side in new[] { 45, 225 })
                {
                    path.AddArc(Disc(0, 0, 0.25), side + bar, 180 - 2 * bar);
                    path.CloseFigure();
                }
                break;
            default:
                // Arrow (also the base of AppStarting, Help, Pin and Person): a tailless dart with rounded corners.
                path.AddPath(RoundedPolygon(Dart, DartRadii), false);
                if (style is CursorStyle.AppStarting or CursorStyle.Help or CursorStyle.Pin or CursorStyle.Person)
                    path.AddEllipse(Disc(BadgeAt, BadgeAt, BadgeRadius));
                break;
        }
        return path;
    }

    /// <summary>What lies on the black: the hand's fingers, the mark in a badge, and the arc that turns while something is busy.</summary>
    public static void DrawMarks(Graphics g, CursorStyle style, Color edge, Color glow, double seconds)
    {
        const double x = BadgeAt, y = BadgeAt;
        using var brush = new SolidBrush(edge);
        switch (style)
        {
            case CursorStyle.Hand:
                // Between the fingers.
                foreach (var gap in new[] { Pts(0.145, 0.48, 0.145, 0.72), Pts(0.35, 0.53, 0.35, 0.74), Pts(0.555, 0.6, 0.555, 0.76) })
                    Line(g, edge, 0.055, [.. gap.Select(p => Turned(p, HandLean))]);
                break;
            case CursorStyle.Wait:
                Arc(g, glow, 0.09, Disc(0, 0, 0.295), seconds * 360 % 360, 100);
                break;
            case CursorStyle.AppStarting:
                Arc(g, glow, 0.075, Disc(x, y, 0.15), seconds * 360 % 360, 250);
                break;
            case CursorStyle.Help:
                using (var hook = new GraphicsPath())
                using (var pen = RoundPen(edge, 0.062))
                {
                    hook.AddArc(Disc(x, y - 0.075, 0.085), 180, 270);
                    hook.AddLine((float)x, (float)y + 0.01f, (float)x, (float)y + 0.055f);
                    g.DrawPath(pen, hook);
                }
                g.FillEllipse(brush, Disc(x, y + 0.15, 0.038));
                break;
            case CursorStyle.Pin:
                using (var pin = new GraphicsPath())
                {
                    pin.AddArc(Disc(x, y - 0.06, 0.12), 160, 220);
                    pin.AddLine((float)x, (float)y + 0.19f, (float)x, (float)y + 0.19f);
                    pin.CloseFigure();
                    pin.AddEllipse(Disc(x, y - 0.06, 0.045));
                    g.FillPath(brush, pin);
                }
                break;
            case CursorStyle.Person:
                g.FillEllipse(brush, Disc(x, y - 0.08, 0.075));
                g.FillPie(brush, (float)x - 0.14f, (float)y + 0.02f, 0.28f, 0.26f, 180, 180);
                break;
        }
    }

    private static Pen RoundPen(Color color, double width) =>
        new(color, (float)width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

    private static void Line(Graphics g, Color color, double width, PointF[] points)
    {
        using var pen = RoundPen(color, width);
        g.DrawLines(pen, points);
    }

    private static void Arc(Graphics g, Color color, double width, RectangleF circle, double start, float sweep)
    {
        using var pen = RoundPen(color, width);
        g.DrawArc(pen, circle, (float)start, sweep);
    }

    private static readonly PointF[] Hand = Pts(-0.145, -0.065, 0.145, -0.065, 0.145, 0.46, 0.217, 0.388, 0.35, 0.41, 0.35, 0.51,
        0.422, 0.438, 0.555, 0.46, 0.555, 0.58, 0.627, 0.508, 0.76, 0.53, 0.76, 0.95, 0.63, 1.36, 0.07, 1.36, -0.12, 1.05,
        -0.47, 0.69, -0.31, 0.48, -0.145, 0.66);

    private static readonly float[] HandRadii =
        [0.141f, 0.141f, 0.015f, 0.12f, 0.1f, 0.015f, 0.12f, 0.1f, 0.015f, 0.12f, 0.1f, 0.4f, 0.19f, 0.19f, 0.3f, 0.118f, 0.118f, 0.05f];

    private const double HandLean = -10;

    /// <summary>
    /// The 独立光标 arrow: the shape the user picked (black fill, thick white edge, a soft concave notch), turned to
    /// Codex's angle. Straight edges between corners rounded to circles: tip, right wing, notch, bottom wing, and their
    /// radii. One unit across, hotspot at the tip. The same numbers are in the phone's CursorShape and the app icon.
    /// </summary>
    public static readonly PointF[] Dart = Pts(-0.1247, -0.1299, 1.1593, 0.4, 0.5595, 0.5833, 0.3463, 1.1708);

    private static readonly float[] DartRadii = [0.1221f, 0.1054f, 0.2101f, 0.1057f];

    /// <summary>Middle (centroid) of the arrow.</summary>
    public static readonly PointF DartCentre = new(0.391f, 0.408f);

    /// <summary>Width of the edge stroke, centred on the outline, in units.</summary>
    public const float EdgeWidth = 0.087f;

    /// <summary>
    /// The halo, as measured on Codex's cursor: a Gaussian of the glow colour centred a little up and left of the
    /// arrow's middle, <see cref="GlowSigma"/> units wide and faded out by <see cref="GlowReach"/>, reaching
    /// <see cref="GlowPeak"/> opacity at full glow strength. The phone's CursorShape has the same numbers.
    /// </summary>
    public static readonly PointF GlowCentre = new(DartCentre.X - 0.11f, DartCentre.Y - 0.09f);
    public const float GlowSigma = 1.74f, GlowReach = 3.6f, GlowPeak = 0.54f;

    /// <summary>Halo strength (0..1) by squared distance from its centre, over 0..<see cref="GlowReach"/>² units.</summary>
    /// <remarks>A table: the painter needs this for every pixel of every frame.</remarks>
    public static readonly float[] GlowFalloff = [.. Enumerable.Range(0, 2049).Select(i =>
    {
        const double edge = GlowReach / GlowSigma * (GlowReach / GlowSigma);
        var floor = Math.Exp(-edge);
        return (float)((Math.Exp(-edge * i / 2048) - floor) / (1 - floor));
    })];

    /// <summary>A closed polygon whose corners are rounded to circles of the given radii (convex or concave alike).</summary>
    public static GraphicsPath RoundedPolygon(PointF[] points, float[] radii)
    {
        var path = new GraphicsPath();
        for (var i = 0; i < points.Length; i++)
        {
            var corner = points[i];
            var (ux, uy) = Direction(corner, points[(i + points.Length - 1) % points.Length]);
            var (vx, vy) = Direction(corner, points[(i + 1) % points.Length]);
            var half = Math.Acos(Math.Clamp(ux * vx + uy * vy, -1, 1)) / 2;
            // The circle touches both edges: its centre lies on the bisector, the arc turns by what the edges do not.
            var (bx, by) = Direction(default, new PointF((float)(ux + vx), (float)(uy + vy)));
            var away = radii[i] / Math.Sin(half);
            var (cx, cy) = (corner.X + bx * away, corner.Y + by * away);
            var reach = radii[i] / Math.Tan(half);
            var start = Math.Atan2(corner.Y + uy * reach - cy, corner.X + ux * reach - cx) * 180 / Math.PI;
            var sweep = (180 - half * 360 / Math.PI) * Math.Sign(uy * vx - ux * vy);
            path.AddArc(R(cx - radii[i], cy - radii[i], 2 * radii[i], 2 * radii[i]), (float)start, (float)sweep);
        }
        path.CloseFigure();
        return path;
    }

    private static (double X, double Y) Direction(PointF from, PointF to)
    {
        var (dx, dy) = ((double)to.X - from.X, (double)to.Y - from.Y);
        var length = Math.Sqrt(dx * dx + dy * dy);
        return (dx / length, dy / length);
    }

    private static GraphicsPath DoubleArrow(double degrees)
    {
        PointF[] arrow = Pts(-0.68, 0, -0.33, -0.37, -0.33, -Stem, 0.33, -Stem, 0.33, -0.37, 0.68, 0, 0.33, 0.37, 0.33, Stem,
            -0.33, Stem, -0.33, 0.37);
        return RoundedPolygon([.. arrow.Select(p => Turned(p, degrees))], [.. Repeated(2, 0.05f, 0.055f, 0.03f, 0.03f, 0.055f)]);
    }

    /// <summary>One arm of a cross, and the same turned to the other three sides.</summary>
    private static PointF[] FourTimes(PointF[] arm) => [.. Enumerable.Range(0, 4).SelectMany(quarter => arm.Select(p => Turned(p, quarter * 90)))];

    private static IEnumerable<float> Repeated(int times, params float[] radii) => Enumerable.Repeat(radii, times).SelectMany(r => r);

    private static PointF Turned(PointF p, double degrees)
    {
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        return new((float)(p.X * cos - p.Y * sin), (float)(p.X * sin + p.Y * cos));
    }

    private static RectangleF Disc(double x, double y, double radius) => R(x - radius, y - radius, 2 * radius, 2 * radius);

    private static RectangleF R(double x, double y, double w, double h) => new((float)x, (float)y, (float)w, (float)h);

    private static PointF[] Pts(params double[] xy) => [.. Enumerable.Range(0, xy.Length / 2).Select(i => new PointF((float)xy[2 * i], (float)xy[2 * i + 1]))];
}
