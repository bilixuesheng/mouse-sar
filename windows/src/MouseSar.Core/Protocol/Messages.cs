namespace MouseSar.Core.Protocol;

/// <summary>A protocol message between 手机端 and 电脑端. Byte layout: protocol/golden-samples.txt.</summary>
public abstract record Message;

public sealed record Handshake(int Version) : Message;

public sealed record RelativeMove(int Dx, int Dy) : Message;

public sealed record ButtonDown(MouseButton Button) : Message;

public sealed record ButtonUp(MouseButton Button) : Message;

/// <summary>Text typed on the 手机端 input method; the 电脑端 enters it as Unicode characters.</summary>
public sealed record TextInput(string Text) : Message;

/// <summary>Keyboard key pressed; <see cref="Key"/> is a Windows virtual-key code (VK_*).</summary>
public sealed record KeyDown(int Key) : Message;

/// <summary>Keyboard key released; <see cref="Key"/> is a Windows virtual-key code (VK_*).</summary>
public sealed record KeyUp(int Key) : Message;

/// <summary>弹窗消息 from a 手机端. <paramref name="AutoCloseSeconds"/> null means it stays until dismissed.</summary>
public sealed record PopupMessage(string Title, string Content, int FontSize, int? AutoCloseSeconds, bool FullScreen) : Message;

/// <summary>Sent to the 手机端 when the 电脑端 has turned off receiving 弹窗消息.</summary>
public sealed record PopupRejected : Message;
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
