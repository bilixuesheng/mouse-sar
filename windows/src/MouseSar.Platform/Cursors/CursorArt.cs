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
    /// each side, so anything thinner than twice this would have no black left inside.
    /// </summary>
    private const double Stem = 0.085;

    /// <summary>One drawing unit; the arrow is 1 unit tall. Callers scale it to the display's DPI.</summary>
    public const float Unit = 22f;

    /// <summary>The shapes for a style, hotspot at (0, 0), in drawing units. Extra marks (spinner, "?") come separately.</summary>
    public static GraphicsPath Shape(CursorStyle style, double seconds)
    {
        var path = new GraphicsPath();
        switch (style)
        {
            case CursorStyle.IBeam:
                path.AddPolygon(Pts(-0.25, -0.58, 0.25, -0.58, 0.25, -0.41, Stem, -0.41, Stem, 0.41, 0.25, 0.41, 0.25, 0.58,
                    -0.25, 0.58, -0.25, 0.41, -Stem, 0.41, -Stem, -0.41, -0.25, -0.41));
                break;
            case CursorStyle.Hand:
                // Index finger pointing up from a rounded palm; hotspot at the fingertip.
                path.AddPath(Rounded(-0.07, 0, 0.14, 0.55, 0.07), false);
                path.AddPath(Rounded(-0.22, 0.4, 0.5, 0.5, 0.14), false);
                path.CloseAllFigures();
                break;
            case CursorStyle.Wait:
                path.AddEllipse(R(-0.36, -0.36, 0.72, 0.72));
                path.AddEllipse(R(-0.22, -0.22, 0.44, 0.44));
                break;
            case CursorStyle.Cross:
                path.AddPolygon(Pts(-Stem, -0.5, Stem, -0.5, Stem, -Stem, 0.5, -Stem, 0.5, Stem, Stem, Stem, Stem, 0.5,
                    -Stem, 0.5, -Stem, Stem, -0.5, Stem, -0.5, -Stem, -Stem, -Stem));
                break;
            case CursorStyle.UpArrow:
                path.AddPolygon(Pts(0, 0, 0.3, 0.34, Stem, 0.34, Stem, 0.95, -Stem, 0.95, -Stem, 0.34, -0.3, 0.34));
                break;
            case CursorStyle.SizeNS:
                path.AddPolygon(DoubleArrow(90));
                break;
            case CursorStyle.SizeWE:
                path.AddPolygon(DoubleArrow(0));
                break;
            case CursorStyle.SizeNWSE:
                path.AddPolygon(DoubleArrow(45));
                break;
            case CursorStyle.SizeNESW:
                path.AddPolygon(DoubleArrow(135));
                break;
            case CursorStyle.SizeAll:
                path.AddPolygon(DoubleArrow(0));
                path.AddPolygon(DoubleArrow(90));
                path.FillMode = FillMode.Winding;
                break;
            case CursorStyle.No:
                path.AddEllipse(R(-0.36, -0.36, 0.72, 0.72));
                path.AddEllipse(R(-0.24, -0.24, 0.48, 0.48));
                path.AddPolygon(Pts(-0.2, -0.27, -0.27, -0.2, 0.2, 0.27, 0.27, 0.2));
                path.FillMode = FillMode.Alternate;
                break;
            default:
                // Arrow (also the base of AppStarting, Help, Pin and Person): a tailless dart with rounded corners.
                path.AddPath(RoundedPolygon(Dart, DartRadii), false);
                break;
        }
        return path;
    }

    /// <summary>Small companions drawn beside the arrow: a spinner, a question mark, a pin, a person.</summary>
    public static GraphicsPath? Badge(CursorStyle style, double seconds)
    {
        var path = new GraphicsPath();
        switch (style)
        {
            case CursorStyle.AppStarting:
            {
                var angle = (float)(seconds * 360 % 360);
                path.AddArc(R(0.55, 0.55, 0.38, 0.38), angle, 270);
                path.AddArc(R(0.62, 0.62, 0.24, 0.24), angle + 270, -270);
                path.CloseFigure();
                return path;
            }
            case CursorStyle.Help:
                path.AddString("?", FontFamily.GenericSansSerif, (int)FontStyle.Bold, 0.7f, new PointF(0.5f, 0.35f), StringFormat.GenericDefault);
                return path;
            case CursorStyle.Pin:
                path.AddEllipse(R(0.58, 0.5, 0.3, 0.3));
                path.AddPolygon(Pts(0.6, 0.7, 0.86, 0.7, 0.73, 0.98));
                path.FillMode = FillMode.Winding;
                return path;
            case CursorStyle.Person:
                path.AddEllipse(R(0.63, 0.48, 0.2, 0.2));
                path.AddPath(Rounded(0.55, 0.7, 0.36, 0.26, 0.1), false);
                return path;
            default:
                path.Dispose();
                return null;
        }
    }

    /// <summary>The Wait spinner's moving arc, drawn in the glow colour on top of the ring.</summary>
    public static (RectangleF Ring, float Start)? Spinner(CursorStyle style, double seconds) =>
        style == CursorStyle.Wait ? (R(-0.29, -0.29, 0.58, 0.58), (float)(seconds * 360 % 360)) : null;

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

    private static PointF[] DoubleArrow(double degrees)
    {
        PointF[] arrow = Pts(-0.56, 0, -0.26, -0.27, -0.26, -Stem, 0.26, -Stem, 0.26, -0.27, 0.56, 0, 0.26, 0.27, 0.26, Stem,
            -0.26, Stem, -0.26, 0.27);
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        return [.. arrow.Select(p => new PointF((float)(p.X * cos - p.Y * sin), (float)(p.X * sin + p.Y * cos)))];
    }

    private static GraphicsPath Rounded(double x, double y, double w, double h, double r)
    {
        var path = new GraphicsPath();
        var d = (float)(r * 2);
        path.AddArc((float)x, (float)y, d, d, 180, 90);
        path.AddArc((float)(x + w) - d, (float)y, d, d, 270, 90);
        path.AddArc((float)(x + w) - d, (float)(y + h) - d, d, d, 0, 90);
        path.AddArc((float)x, (float)(y + h) - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static RectangleF R(double x, double y, double w, double h) => new((float)x, (float)y, (float)w, (float)h);

    private static PointF[] Pts(params double[] xy) => [.. Enumerable.Range(0, xy.Length / 2).Select(i => new PointF((float)xy[2 * i], (float)xy[2 * i + 1]))];
}
