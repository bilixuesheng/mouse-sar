using MouseSar.Core.Protocol;
using MouseSar.Core.Session;

namespace MouseSar.Core.Transfer;

/// <summary>剪贴板互传 and 文件互传: the 会话核心 routes the messages here, and file connections are served by it.</summary>
public interface ITransferPort
{
    /// <summary>A clipboard message from a connected 手机端. Must not block for long.</summary>
    void Handle(ConnectedDevice from, Message message);

    /// <summary>This 手机端 has disconnected.</summary>
    void Gone(int deviceId);

    /// <summary>Carries one file, or what is in a folder, over a connection of its own, whose first frame was <paramref name="request"/>. Blocks until done.</summary>
    /// <param name="drop">Closes the connection from any thread.</param>
    void Serve(ConnectedDevice from, Message request, Stream stream, Action drop);

    /// <summary>A message for a connected 手机端.</summary>
    event Action<int, Message>? Outgoing;
}

/// <summary>What is on the 电脑端's clipboard. At most one of the three is there.</summary>
/// <param name="Private">The program that put it there (a password manager) asked that it is not passed on by itself.</param>
public sealed record ClipboardContent(string? Text = null, IReadOnlyList<string>? Files = null, byte[]? Png = null, bool Private = false);

/// <summary>The 电脑端's clipboard. All of it may be called from any thread and may take a moment.</summary>
public interface IClipboardPort
{
    ClipboardContent Read();

    void WriteText(string text);

    /// <summary>Something new is on the clipboard. Raised on any thread; handlers must not block.</summary>
    event Action? Changed;
}
