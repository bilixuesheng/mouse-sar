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
    /// <summary>One drawing unit; the arrow is 1 unit tall. Callers scale it to the display's DPI.</summary>
    public const float Unit = 22f;

    /// <summary>The shapes for a style, hotspot at (0, 0), in drawing units. Extra marks (spinner, "?") come separately.</summary>
    public static GraphicsPath Shape(CursorStyle style, double seconds)
    {
        var path = new GraphicsPath();
        switch (style)
        {
            case CursorStyle.IBeam:
                path.AddPolygon(Pts(-0.18, -0.5, 0.18, -0.5, 0.18, -0.43, 0.04, -0.43, 0.04, 0.43, 0.18, 0.43, 0.18, 0.5,
                    -0.18, 0.5, -0.18, 0.43, -0.04, 0.43, -0.04, -0.43, -0.18, -0.43));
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
                path.AddPolygon(Pts(-0.05, -0.45, 0.05, -0.45, 0.05, -0.05, 0.45, -0.05, 0.45, 0.05, 0.05, 0.05, 0.05, 0.45,
                    -0.05, 0.45, -0.05, 0.05, -0.45, 0.05, -0.45, -0.05, -0.05, -0.05));
                break;
            case CursorStyle.UpArrow:
                path.AddPolygon(Pts(0, 0, 0.25, 0.3, 0.07, 0.3, 0.07, 0.9, -0.07, 0.9, -0.07, 0.3, -0.25, 0.3));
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
    /// Codex's angle. Polygon corners — tip, right wing, notch, bottom wing — and how far each corner's rounding reaches
    /// along the edge before it and the edge after it. One unit across, hotspot at the tip. The same numbers are in
    /// the phone's CursorShape and the app icon.
    /// </summary>
    public static readonly PointF[] Dart = Pts(-0.1211, -0.1273, 1.1253, 0.3885, 0.5705, 0.5931, 0.337, 1.1344);

    private static readonly float[] DartRadii = [0.3787f, 0.3893f, 0.4117f, 0.2956f, 0.0559f, 0.0637f, 0.2947f, 0.3957f];

    /// <summary>Middle (centroid) of the arrow.</summary>
    public static readonly PointF DartCentre = new(0.394f, 0.41f);

    /// <summary>Width of the edge stroke, centred on the outline, in units.</summary>
    public const float EdgeWidth = 0.087f;

    /// <summary>
    /// The halo, as measured on Codex's cursor: a Gaussian of the glow colour centred a little up and left of the
    /// arrow's middle, <see cref="GlowSigma"/> units wide and faded out by <see cref="GlowReach"/>, reaching
    /// <see cref="GlowPeak"/> opacity at full glow strength. The phone's CursorShape has the same numbers.
    /// </summary>
    public static readonly PointF GlowCentre = new(DartCentre.X - 0.11f, DartCentre.Y - 0.09f);
    public const float GlowSigma = 1.74f, GlowReach = 3.6f, GlowPeak = 0.54f;

    /// <summary>Halo strength (0..1) at <paramref name="distance"/> units from its centre.</summary>
    public static float GlowFalloff(float distance)
    {
        if (distance >= GlowReach) return 0;
        var floor = MathF.Exp(-(GlowReach / GlowSigma) * (GlowReach / GlowSigma));
        return (MathF.Exp(-(distance / GlowSigma) * (distance / GlowSigma)) - floor) / (1 - floor);
    }

    /// <summary>
    /// A closed polygon whose corners are rounded (convex or concave alike): <paramref name="radii"/> holds, per corner,
    /// how far the rounding reaches along the edge before it and along the edge after it.
    /// </summary>
    public static GraphicsPath RoundedPolygon(PointF[] points, float[] radii)
    {
        var path = new GraphicsPath();
        var n = points.Length;
        PointF Along(PointF from, PointF to, float distance)
        {
            var (dx, dy) = (to.X - from.X, to.Y - from.Y);
            var length = MathF.Sqrt(dx * dx + dy * dy);
            var t = Math.Min(distance / length, 0.5f);
            return new PointF(from.X + dx * t, from.Y + dy * t);
        }
        for (var i = 0; i < n; i++)
        {
            var (previous, corner, next) = (points[(i + n - 1) % n], points[i], points[(i + 1) % n]);
            var start = Along(corner, previous, radii[2 * i]);
            var end = Along(corner, next, radii[2 * i + 1]);
            // A quadratic curve through the corner, written as the equivalent cubic.
            var c1 = new PointF(start.X + 2f / 3 * (corner.X - start.X), start.Y + 2f / 3 * (corner.Y - start.Y));
            var c2 = new PointF(end.X + 2f / 3 * (corner.X - end.X), end.Y + 2f / 3 * (corner.Y - end.Y));
            if (i > 0) path.AddLine(path.GetLastPoint(), start);
            path.AddBezier(start, c1, c2, end);
        }
        path.CloseFigure();
        return path;
    }

    private static PointF[] DoubleArrow(double degrees)
    {
        PointF[] arrow = Pts(-0.45, 0, -0.22, -0.2, -0.22, -0.06, 0.22, -0.06, 0.22, -0.2, 0.45, 0, 0.22, 0.2, 0.22, 0.06,
            -0.22, 0.06, -0.22, 0.2);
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
