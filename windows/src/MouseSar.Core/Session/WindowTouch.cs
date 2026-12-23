using MouseSar.Core.Protocol;

namespace MouseSar.Core.Session;

/// <summary>What a finger on the picture of a controlled window means; positions are virtual-desktop pixels.</summary>
internal abstract record WindowGesture(int X, int Y)
{
    /// <summary>A finger landed here: the cursor goes there.</summary>
    public sealed record Land(int X, int Y) : WindowGesture(X, Y);

    /// <summary>The finger that landed drags: the cursor goes along.</summary>
    public sealed record Follow(int X, int Y) : WindowGesture(X, Y);

    public sealed record Click(MouseButton Button, int X, int Y) : WindowGesture(X, Y);

    /// <summary>The finger drags the contents along: wheel units.</summary>
    public sealed record Wheel(int Dx, int Dy, int X, int Y) : WindowGesture(X, Y);
}

/// <summary>
/// 触屏输入 while a window is controlled on its own. Windows cannot give touch to a window in the background, so the usual
/// meaning of each gesture is worked out here: a tap clicks, holding still clicks the right button, a drag scrolls. More
/// than one finger means nothing (the 手机端 zooms its picture with two).
/// </summary>
internal sealed class WindowTouch
{
    public static readonly TimeSpan LongPress = TimeSpan.FromMilliseconds(500);

    /// <summary>How far (pixels) a finger may stray before it counts as a drag.</summary>
    public const int Slop = 14;

    /// <summary>Wheel units per pixel: a notch (120) is about 100 pixels in most programs.</summary>
    private const double UnitsPerPixel = 1.2;

    /// <summary>The smallest wheel turn worth sending: a third of a notch, a line in most programs.</summary>
    private const int Step = 40;

    private int? _finger;
    private (int X, int Y) _start, _last;
    private TimeSpan _landed;
    private bool _scrolling, _spoilt;
    private double _restX, _restY;
    private readonly HashSet<int> _down = [];

    public IEnumerable<WindowGesture> Handle(TouchFrame frame, WindowPlace area, TimeSpan now)
    {
        var gestures = new List<WindowGesture>();
        foreach (var contact in frame.Contacts)
        {
            var x = area.Left + (int)Math.Round(contact.X / 65535.0 * (area.Width - 1));
            var y = area.Top + (int)Math.Round(contact.Y / 65535.0 * (area.Height - 1));
            switch (contact.Phase)
            {
                case TouchPhase.Down when _down.Add(contact.Id):
                    if (_down.Count > 1)
                    {
                        _spoilt = true;
                        break;
                    }
                    (_finger, _start, _last, _landed) = (contact.Id, (x, y), (x, y), now);
                    (_scrolling, _spoilt, _restX, _restY) = (false, false, 0, 0);
                    gestures.Add(new WindowGesture.Land(x, y));
                    break;
                case TouchPhase.Move when contact.Id == _finger && !_spoilt:
                    Drag(x, y, gestures);
                    break;
                case TouchPhase.Up when _down.Remove(contact.Id) && contact.Id == _finger:
                    if (!_spoilt) Drag(x, y, gestures);
                    if (!_spoilt && !_scrolling)
                        gestures.Add(new WindowGesture.Click(now - _landed >= LongPress ? MouseButton.Right : MouseButton.Left, _start.X, _start.Y));
                    _finger = null;
                    break;
            }
        }
        return gestures;
    }

    private void Drag(int x, int y, List<WindowGesture> gestures)
    {
        if (!_scrolling && Math.Abs(x - _start.X) <= Slop && Math.Abs(y - _start.Y) <= Slop) return;
        _scrolling = true;
        gestures.Add(new WindowGesture.Follow(x, y));
        // The contents follow the finger: down means wheel up, right means wheel left.
        _restX -= (x - _last.X) * UnitsPerPixel;
        _restY += (y - _last.Y) * UnitsPerPixel;
        _last = (x, y);
        var (dx, dy) = ((int)(_restX / Step) * Step, (int)(_restY / Step) * Step);
        if (dx == 0 && dy == 0) return;
        (_restX, _restY) = (_restX - dx, _restY - dy);
        // Where the finger landed is what scrolls, wherever the finger goes.
        gestures.Add(new WindowGesture.Wheel(dx, dy, _start.X, _start.Y));
    }
}
