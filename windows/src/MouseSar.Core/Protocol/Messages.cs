namespace MouseSar.Core.Protocol;

/// <summary>A protocol message between 手机端 and 电脑端. Byte layout: protocol/golden-samples.txt.</summary>
public abstract record Message;

public sealed record Handshake(int Version) : Message;

public sealed record RelativeMove(int Dx, int Dy) : Message;

public sealed record ButtonDown(MouseButton Button) : Message;

public sealed record ButtonUp(MouseButton Button) : Message;

/// <summary>Wheel scroll in Windows wheel units (120 = one notch). <c>Dy</c> &gt; 0 scrolls up, <c>Dx</c> &gt; 0 scrolls right.</summary>
public sealed record Scroll(int Dx, int Dy) : Message;

/// <summary>Zoom, equivalent to Ctrl + wheel by <c>Delta</c> wheel units. Positive zooms in.</summary>
public sealed record Zoom(int Delta) : Message;

public enum MouseButton : byte
{
    Left = 0,
    Right = 1,
    Middle = 2,
}

public sealed class ProtocolException(string message) : Exception(message);
