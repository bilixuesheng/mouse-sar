namespace MouseSar.Core.Protocol;

/// <summary>A protocol message between 手机端 and 电脑端. Byte layout: protocol/golden-samples.txt.</summary>
public abstract record Message;

public sealed record Handshake(int Version) : Message;

public sealed record RelativeMove(int Dx, int Dy) : Message;

/// <summary>When the finger made the <see cref="RelativeMove"/> that follows, by the 手机端's own clock, which starts over when it is full.</summary>
public sealed record MovedAt(uint Millis) : Message;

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

/// <summary>
/// 心跳: the 手机端 sends one every few seconds and the 电脑端 answers each, so both notice a dead link and the
/// 手机端 can reconnect.
/// </summary>
public sealed record Heartbeat : Message;

/// <summary>Zoom, equivalent to Ctrl + wheel by <c>Delta</c> wheel units. Positive zooms in.</summary>
public sealed record Zoom(int Delta) : Message;

/// <summary>
/// 配对请求 from an unpaired 手机端. <see cref="Proof"/> is the 32-byte pairing proof as lowercase hex
/// (see protocol/pairing-samples.txt); <see cref="DeviceName"/> is how the 电脑端 will show this 手机端.
/// </summary>
public sealed record PairRequest(PairMethod Method, string Proof, string DeviceName) : Message;

/// <summary>The 电脑端's answer to a <see cref="PairRequest"/>.</summary>
public sealed record PairResult(PairOutcome Result) : Message;

/// <summary>The 电脑端's reply to a valid handshake: whether this 手机端 is already paired, and the 电脑端's name.</summary>
public sealed record Welcome(bool Paired, string PcName) : Message;

/// <summary>
/// The name a paired 手机端 wants the 电脑端 to show for it (cursor label, device lists). Sent after every handshake
/// and whenever the user changes it on the phone.
/// </summary>
public sealed record SetDeviceName(string Name) : Message;

/// <summary>
/// UDP 广播 announcing a running 电脑端 on the LAN. <see cref="Fingerprint"/> is its certificate's SHA-256 as
/// lowercase hex, so a 手机端 can recognise a paired 电脑端 whatever its current IP.
/// </summary>
public sealed record Announce(int Port, string Fingerprint, string PcName) : Message;

/// <summary>
/// Sent right before the 电脑端 drops a 手机端 on purpose, so it does not reconnect on its own (and, when its
/// pairing was removed, forgets this 电脑端).
/// </summary>
public sealed record Disconnected(DisconnectReason Reason) : Message;

/// <summary>A display of the 电脑端 that can be cast. <see cref="Id"/> is stable while the display layout does not change.</summary>
public sealed record DisplayInfo(int Id, string Name, int Width, int Height, bool Primary);

/// <summary>The 电脑端's displays, answering <see cref="RequestDisplays"/>.</summary>
public sealed record DisplayList(IReadOnlyList<DisplayInfo> Displays) : Message
{
    public bool Equals(DisplayList? other) => other is not null && Displays.SequenceEqual(other.Displays);

    public override int GetHashCode() => Displays.Aggregate(0, HashCode.Combine);
}

/// <summary>Asks for the <see cref="DisplayList"/>.</summary>
public sealed record RequestDisplays : Message;

/// <summary>
/// Starts 投屏 of a display, or switches an ongoing one to new settings. <see cref="MaxHeight"/> 0 keeps the native
/// resolution; <see cref="BitrateKbps"/> 0 lets the 电脑端 adapt the bitrate (and resolution) to the network.
/// </summary>
public sealed record StartCast(int DisplayId, int MaxHeight, int BitrateKbps, int Fps) : Message;

public sealed record StopCast : Message;

/// <summary>The 投屏 is set up: the 手机端 should open (or keep) the video connection. Width and height are the display's own.</summary>
public sealed record CastStarted(int DisplayId, int Width, int Height) : Message;

/// <summary>First frame on a video connection, instead of a handshake; the 手机端 is identified by its certificate.</summary>
public sealed record VideoHello : Message;

/// <summary>The 投屏 could not start or has ended on the 电脑端's side.</summary>
public sealed record CastStopped(string Reason) : Message;

/// <summary>
/// 触屏输入: every finger currently on the 投屏 picture, sent whenever any of them goes down, moves or lifts.
/// Coordinates are fractions of the display, 0..65535 from its left/top edge to its right/bottom edge.
/// </summary>
public sealed record TouchFrame(int DisplayId, IReadOnlyList<TouchContact> Contacts) : Message
{
    public bool Equals(TouchFrame? other) => other is not null && DisplayId == other.DisplayId && Contacts.SequenceEqual(other.Contacts);

    public override int GetHashCode() => Contacts.Aggregate(DisplayId, HashCode.Combine);
}

/// <param name="Id">Stable for one finger while it touches, 0..9, chosen by the 手机端.</param>
public sealed record TouchContact(int Id, TouchPhase Phase, int X, int Y);

public enum TouchPhase : byte
{
    Down = 0,
    Move = 1,
    Up = 2,
}

/// <summary>光标模式 of the sending 手机端: <see cref="CursorMode.Takeover"/> drives the system cursor, <see cref="CursorMode.Independent"/> its own.</summary>
public sealed record SetCursorMode(CursorMode Mode) : Message;

public enum CursorMode : byte
{
    Takeover = 0,
    Independent = 1,
}

/// <summary>
/// How the sending 手机端's 独立光标 looks: edge and glow colours as 0xRRGGBB, glow strength 0..100, whether its
/// device name label shows, and the 光标大小 in percent of the normal size. The fill is always black.
/// </summary>
public sealed record CursorAppearance(int EdgeRgb, int GlowRgb, int GlowStrength, bool ShowLabel, int SizePercent = 100) : Message
{
    public const int MinSizePercent = 50, MaxSizePercent = 250;

    /// <summary>Codex-like: white edge, blue glow, name label on.</summary>
    public static readonly CursorAppearance Default = new(0xFFFFFF, 0x1C94FF, 70, true);
}

/// <summary>
/// How the name label beside the sending 手机端's 独立光标 looks: its size in percent of the normal one (whether that goes
/// with the 光标大小 is the phone's business) and what it is filled with, as 0xRRGGBB.
/// </summary>
public sealed record CursorLabel(int SizePercent, int FillRgb = CursorLabel.DefaultFill) : Message
{
    public const int MinSizePercent = 25, MaxSizePercent = 500, DefaultFill = 0x121216;
}

/// <summary>During 投屏: whether the 电脑端 should keep telling where this 手机端's cursor is, so the picture can go along with it.</summary>
public sealed record FollowCursor(bool On) : Message;

/// <summary>Where the 手机端's cursor (its 独立光标, or the system's) is on the cast display, as fractions 0..65535 like <see cref="TouchContact"/>.</summary>
public sealed record CursorPosition(int X, int Y) : Message;

/// <summary>
/// During 投屏: whether the 手机端 draws its 独立光标 itself, over the picture, where the finger has already moved it
/// instead of where it was when the picture was made. The 电脑端 then leaves it out of the picture and sends <see cref="OwnCursor"/>.
/// </summary>
public sealed record DrawOwnCursor(bool On) : Message;

/// <summary>
/// The 手机端's 独立光标, in pixels of the display or window it watches (<paramref name="Width"/> × <paramref name="Height"/>).
/// </summary>
/// <param name="Moves">How many <see cref="RelativeMove"/> of this connection are in it, modulo 65536: later ones go on top.</param>
/// <param name="Style">The <see cref="Session.CursorStyle"/>, or <see cref="NothingToDraw"/>.</param>
public sealed record OwnCursor(int X, int Y, int Width, int Height, int Moves, int Style) : Message
{
    /// <summary>It is on another display, or in the picture after all (others watch as well).</summary>
    public const int NothingToDraw = 255;
}

/// <summary>
/// Whether this 手机端 draws the system cursor itself while it casts a display in 接管光标. The 电脑端 then leaves it out of
/// the picture and sends <see cref="SystemCursorAt"/> and <see cref="SystemCursorShape"/>. Sent before the cast starts,
/// each time: the looks sent before then no longer count as known.
/// </summary>
public sealed record DrawSystemCursor(bool On) : Message;

/// <summary>The system cursor, in pixels of the display that is cast (<paramref name="Width"/> × <paramref name="Height"/>).</summary>
/// <param name="Moves">As in <see cref="OwnCursor"/>.</param>
/// <param name="Shape">Which <see cref="SystemCursorShape"/>, or 0: nothing to draw.</param>
public sealed record SystemCursorAt(int X, int Y, int Width, int Height, int Moves, int Shape) : Message;

/// <summary>What a system cursor looks like. The 手机端 keeps the last <see cref="Kept"/>.</summary>
/// <param name="HotX">The spot it points with, in its picture.</param>
/// <param name="Percent">How big one of its pixels is on the screen, in percent of one there.</param>
/// <param name="Packed">zlib: its pixels from the top left, 4 bytes each, ARGB, the colour not multiplied with the alpha.</param>
public sealed record SystemCursorShape(int Id, int Width, int Height, int HotX, int HotY, int Percent, byte[] Packed) : Message
{
    public const int Kept = 64, MaxSize = 512;

    /// <summary>The most <see cref="Packed"/> bytes one frame can hold.</summary>
    public const int MaxPacked = ushort.MaxValue - 13;

    // Records compare arrays by reference; messages are compared by value.
    public bool Equals(SystemCursorShape? other) => other is not null
        && (Id, Width, Height, HotX, HotY, Percent) == (other.Id, other.Width, other.Height, other.HotX, other.HotY, other.Percent)
        && Packed.AsSpan().SequenceEqual(other.Packed);

    public override int GetHashCode() => HashCode.Combine(Id, Width, Height, HotX, HotY, Percent, Packed.Length);
}

/// <summary>Asks for a <see cref="Pong"/> with the same number, to see how long that takes.</summary>
public sealed record Ping(int Id) : Message;

public sealed record Pong(int Id) : Message;

/// <summary>剪贴板互传: puts this text on the other side's clipboard. Empty answers "there is nothing to send".</summary>
public sealed record ClipboardText(string Text) : Message
{
    /// <summary>The most UTF-8 bytes one frame can hold; longer text travels as a file.</summary>
    public const int MaxBytes = ushort.MaxValue - 1;
}

/// <summary>The 手机端 wants what is on the 电脑端's clipboard: text comes as <see cref="ClipboardText"/>, files and pictures as <see cref="FileOffer"/>.</summary>
public sealed record RequestClipboard : Message;

/// <summary>Whether the 电脑端 should send its clipboard text to this 手机端 whenever it changes.</summary>
public sealed record SetClipboardSync(bool On) : Message;

/// <summary>The 电脑端 has a file for the 手机端, which fetches it on a connection of its own with <see cref="FetchFile"/>.</summary>
public sealed record FileOffer(int Id, long Size, string Name) : Message;

/// <summary>First frame on a file connection: the 手机端 sends a file. <see cref="Size"/> is -1 when it does not know.</summary>
/// <param name="Folder">浏览磁盘: the folder it goes to; empty for where received files go.</param>
public sealed record SendFile(long Size, string Name, string Folder = "") : Message;

/// <summary>First frame on a file connection: the 手机端 takes up a <see cref="FileOffer"/>.</summary>
public sealed record FetchFile(int Id) : Message;

/// <summary>The sending side may go on with the file's contents (see <see cref="FileChunks"/>).</summary>
public sealed record FileAccepted : Message;

/// <summary>The file cannot be sent or stored; the reason is for the user.</summary>
public sealed record FileRefused(string Reason) : Message;

/// <summary>The receiving side has the whole file safely stored.</summary>
public sealed record FileDone : Message;

/// <summary>浏览磁盘, first frame on a connection of its own: what is in this folder? Empty asks for the drives and usual folders.</summary>
public sealed record ListFolder(string Path) : Message;

public enum PcEntryKind : byte
{
    File = 0,
    Folder = 1,
    Drive = 2,

    /// <summary>A usual folder, such as 桌面, among the drives.</summary>
    Place = 3,
}

/// <summary>Something in a folder, or among the drives.</summary>
/// <param name="Size">Of a file; of a drive, what is free on it.</param>
/// <param name="Time">When it was changed, in Unix seconds.</param>
/// <param name="Path">Of drives and places only: the others are in the folder that was asked for.</param>
public sealed record PcEntry(PcEntryKind Kind, string Name, long Size = 0, long Time = 0, string Path = "");

/// <summary>Part of the answer to <see cref="ListFolder"/>, in no particular order.</summary>
public sealed record FolderEntries(bool Last, IReadOnlyList<PcEntry> Entries) : Message
{
    public bool Equals(FolderEntries? other) => other is not null && Last == other.Last && Entries.SequenceEqual(other.Entries);

    public override int GetHashCode() => Entries.Aggregate(Last.GetHashCode(), HashCode.Combine);
}

/// <summary>浏览磁盘, first frame on a file connection: the 手机端 takes this file. Goes on as after <see cref="FetchFile"/>.</summary>
public sealed record FetchPath(string Path) : Message;

/// <summary>单独控制窗口: asks for the <see cref="WindowList"/>.</summary>
public sealed record RequestWindows : Message;

/// <summary>A program's window that can be controlled on its own. <see cref="Id"/> is its HWND, which fits in 32 bits.</summary>
public sealed record WindowInfo(uint Id, string Title, string Program, int Width, int Height, bool Minimized);

/// <summary>The windows open on the 电脑端, front to back, answering <see cref="RequestWindows"/>.</summary>
public sealed record WindowList(IReadOnlyList<WindowInfo> Windows) : Message
{
    public bool Equals(WindowList? other) => other is not null && Windows.SequenceEqual(other.Windows);

    public override int GetHashCode() => Windows.Aggregate(0, HashCode.Combine);
}

/// <summary>
/// 单独控制窗口: 投屏 of just this window, with all further input of this 手机端 going to it alone, until the cast stops or
/// another begins. The settings are those of <see cref="StartCast"/>. A minimized window is brought back behind the others.
/// </summary>
public sealed record StartWindowCast(uint WindowId, int MaxHeight, int BitrateKbps, int Fps) : Message;

/// <summary>The window's 投屏 is set up, like <see cref="CastStarted"/>.</summary>
public sealed record WindowCastStarted(uint WindowId, int Width, int Height, string Title) : Message;

/// <summary>Something about the controlled window that its user should know; sent whenever it changes.</summary>
public sealed record WindowState(WindowCondition State) : Message;

public enum WindowCondition : byte
{
    Normal = 0,

    /// <summary>Minimized at the PC: its picture stands still until it is started again.</summary>
    Minimized = 1,

    /// <summary>The program did not take input in the background: it has to come to the front (<see cref="SetWindowInFront"/>).</summary>
    IgnoresInput = 2,
}

/// <summary>Whether the controlled window should come to the front and get real mouse and keyboard input, for programs that need it.</summary>
public sealed record SetWindowInFront(bool On) : Message;

/// <summary>A type this version does not know, from a newer one: to be ignored.</summary>
public sealed record UnknownMessage(byte Type) : Message;

public enum DisconnectReason : byte
{
    /// <summary>The user disconnected this one 手机端 from the main window.</summary>
    ByUser = 0,

    /// <summary>一键断开.</summary>
    All = 1,

    /// <summary>The user removed this 手机端's pairing.</summary>
    Removed = 2,
}

public enum PairMethod : byte
{
    QrCode = 0,
    Pin = 1,
}

public enum PairOutcome : byte
{
    Accepted = 0,
    Rejected = 1,
    WrongCode = 2,
}

public enum MouseButton : byte
{
    Left = 0,
    Right = 1,
    Middle = 2,
}

public sealed class ProtocolException(string message) : Exception(message);
