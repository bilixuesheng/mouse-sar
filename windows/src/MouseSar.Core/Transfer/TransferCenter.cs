using System.Text;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;

namespace MouseSar.Core.Transfer;

public enum TransferState
{
    /// <summary>Offered; the 手机端 has not fetched it yet.</summary>
    Waiting,
    Running,
    Done,
    Failed,
}

/// <summary>One file on its way to or from a 手机端, as the user sees it.</summary>
/// <param name="Size">-1 when not known.</param>
/// <param name="Path">Where it is on this 电脑端; null while it is coming in.</param>
/// <param name="Problem">Why it failed.</param>
public sealed record Transfer(
    int Id, string DeviceName, string Name, long Size, bool Incoming, TransferState State, long Moved, string? Path, string? Problem);

/// <summary>剪贴板互传 and 文件互传 with every connected 手机端. Thread-safe.</summary>
/// <param name="receiveFolder">The <see cref="ReceiveFolder"/> to begin with.</param>
/// <param name="sentFolder">For clipboard pictures and long texts on their way out, which are no files yet.</param>
/// <param name="folders">浏览磁盘; null when this 电脑端 has none to show.</param>
public sealed class TransferCenter(
    IClipboardPort clipboard, string receiveFolder, string sentFolder, PcFolders? folders = null, TimeProvider? time = null) : ITransferPort
{
    /// <summary>For the user of a 手机端 that asks while <see cref="BrowsingAllowed"/> is off.</summary>
    public const string BrowsingOff = "电脑端没有开这个功能。在电脑上打开 Mouse SAR，把设置里的“允许手机浏览电脑磁盘”打开，再回来重试。";

    /// <summary>Finished transfers that stay in <see cref="Transfers"/>.</summary>
    private const int MaxFinished = 20;

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _lock = new();
    private readonly List<Item> _items = [];
    private readonly Lock _clipboardOrder = new(); // so that text from a 手机端 is never compared with what the clipboard had before it; taken before _lock
    private readonly Dictionary<int, string?> _syncing = []; // 手机端 that follow the clipboard, and the last text each has
    private int _nextId;
    private bool _listening;
    private volatile bool _browsingAllowed;
    private volatile string _receiveFolder = receiveFolder;

    public event Action<int, Message>? Outgoing;

    /// <summary>Something in <see cref="Transfers"/> has changed. Raised on any thread, often while files move.</summary>
    public event Action? Changed;

    /// <summary>A file from a 手机端 has arrived. Raised on any thread.</summary>
    public event Action<Transfer>? Received;

    /// <summary>A 手机端 put this text on the clipboard. Raised on any thread.</summary>
    public event Action<ConnectedDevice, string>? TextReceived;

    /// <summary>接收文件夹: where files from 手机端 go; created when one arrives. Those already on their way go where they were to go.</summary>
    public string ReceiveFolder
    {
        get => _receiveFolder;
        set => _receiveFolder = value;
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<Transfer> Transfers
    {
        get { lock (_lock) return [.. _items.Select(i => i.Shown).Reverse()]; }
    }

    /// <summary>浏览磁盘: whether 手机端 may look into the folders here, take files from them and put files there. Off stops what is running.</summary>
    public bool BrowsingAllowed
    {
        get => _browsingAllowed;
        set
        {
            _browsingAllowed = value;
            if (value) return;
            List<int> running;
            lock (_lock) running = [.. _items.Where(i => i.Browsed).Select(i => i.Shown.Id)];
            foreach (var id in running) Cancel(id);
        }
    }

    /// <summary>Offers a file to a 手机端, which then fetches it.</summary>
    public void SendFile(ConnectedDevice to, string path) => Offer(to, path, Path.GetFileName(path));

    /// <summary>Sends what is on the clipboard: text to its clipboard, pictures and files as files. Returns false when there is nothing to send.</summary>
    public bool SendClipboard(ConnectedDevice to)
    {
        var content = clipboard.Read();
        if (content.Files is { Count: > 0 } files)
        {
            var any = false;
            foreach (var file in files.Where(File.Exists))
            {
                SendFile(to, file);
                any = true;
            }
            return any;
        }
        if (content.Text is { Length: > 0 } text)
        {
            if (Encoding.UTF8.GetByteCount(text) <= ClipboardText.MaxBytes) SendText(to.Id, text);
            else SendAsFile(to, "剪贴板", ".txt", Encoding.UTF8.GetBytes(text));
            return true;
        }
        if (content.Png is not { } png) return false;
        SendAsFile(to, "截图", ".png", png);
        return true;
    }

    /// <summary>Stops a transfer that is waiting or running.</summary>
    public void Cancel(int id)
    {
        Item? item;
        lock (_lock) item = _items.Find(i => i.Shown.Id == id);
        if (item is null || !Fail(item, "已取消")) return;
        item.Drop?.Invoke();
    }

    public void Handle(ConnectedDevice from, Message message)
    {
        switch (message)
        {
            case ClipboardText { Text.Length: > 0 } t:
                lock (_clipboardOrder)
                {
                    lock (_lock)
                        if (_syncing.ContainsKey(from.Id)) _syncing[from.Id] = PhoneLines(t.Text); // it has this one already
                    clipboard.WriteText(t.Text);
                }
                TextReceived?.Invoke(from, t.Text);
                break;
            case RequestClipboard:
                // Reading a picture takes a while; this 手机端's input goes on meanwhile.
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    if (!SendClipboard(from)) Outgoing?.Invoke(from.Id, new ClipboardText(""));
                });
                break;
            case SetClipboardSync { On: true }:
                lock (_lock)
                {
                    _syncing.TryAdd(from.Id, null);
                    if (_listening) break;
                    _listening = true;
                }
                clipboard.Changed += () => ThreadPool.QueueUserWorkItem(_ => Sync());
                break;
            case SetClipboardSync:
                lock (_lock) _syncing.Remove(from.Id);
                break;
        }
    }

    public void Gone(int deviceId)
    {
        List<Item> waiting;
        lock (_lock)
        {
            _syncing.Remove(deviceId);
            waiting = [.. _items.Where(i => i.DeviceId == deviceId && i.Shown.State == TransferState.Waiting)];
        }
        foreach (var item in waiting) Fail(item, "手机断开了");
    }

    public void Serve(ConnectedDevice from, Message request, Stream stream, Action drop)
    {
        switch (request)
        {
            case SendFile { Folder: "" } file: Receive(from, file, null, stream, drop); break;
            case SendFile file: Browse(stream, _ => Receive(from, file, PcFolders.Full(file.Folder), stream, drop)); break;
            case FetchFile fetch: Deliver(from, fetch.Id, stream, drop); break;
            case FetchPath fetch: Browse(stream, _ => Deliver(from, new FileInfo(PcFolders.Full(fetch.Path)), stream, drop)); break;
            case ListFolder list:
                Browse(stream, f =>
                {
                    foreach (var part in PcFolders.InFrames(f.List(list.Path))) Write(stream, part);
                });
                break;
        }
    }

    /// <summary>浏览磁盘: serves a request, or tells the 手机端 why not.</summary>
    private void Browse(Stream stream, Action<PcFolders> serve)
    {
        if (folders is null || !BrowsingAllowed)
        {
            TryWrite(stream, new FileRefused(BrowsingOff));
            return;
        }
        try { serve(folders); }
        catch (Exception e) when (IsTransferProblem(e)) { TryWrite(stream, new FileRefused(Explain(e, "手机那边断开了"))); }
    }

    /// <summary>The clipboard has changed: every 手机端 that follows it gets the text it does not have yet.</summary>
    private void Sync()
    {
        lock (_lock) if (_syncing.Count == 0) return;
        string text;
        List<int> behind;
        lock (_clipboardOrder)
        {
            var content = clipboard.Read();
            if (content.Private || content.Text is not { Length: > 0 } read || Encoding.UTF8.GetByteCount(read) > ClipboardText.MaxBytes) return;
            text = PhoneLines(read);
            lock (_lock)
            {
                behind = [.. _syncing.Where(s => s.Value != text).Select(s => s.Key)];
                foreach (var id in behind) _syncing[id] = text;
            }
        }
        foreach (var id in behind) Outgoing?.Invoke(id, new ClipboardText(text));
    }

    /// <summary>With the line ends of a 手机端: the clipboard here has those of Windows, also in what came from one.</summary>
    private static string PhoneLines(string text) => text.Replace("\r\n", "\n");

    private void SendText(int deviceId, string text)
    {
        text = PhoneLines(text);
        lock (_lock)
            if (_syncing.ContainsKey(deviceId)) _syncing[deviceId] = text;
        Outgoing?.Invoke(deviceId, new ClipboardText(text));
    }

    private void SendAsFile(ConnectedDevice to, string kind, string extension, byte[] contents)
    {
        Directory.CreateDirectory(sentFolder);
        var path = Path.Combine(sentFolder, Guid.NewGuid().ToString("N") + extension);
        File.WriteAllBytes(path, contents);
        Offer(to, path, $"{kind} {_time.GetLocalNow():yyyy-MM-dd HH.mm.ss}{extension}");
    }

    private void Offer(ConnectedDevice to, string path, string name)
    {
        var item = Add(to, name, new FileInfo(path).Length, incoming: false, path, drop: null);
        Outgoing?.Invoke(to.Id, new FileOffer(item.Shown.Id, item.Shown.Size, name));
    }

    /// <summary>电脑端 → 手机端.</summary>
    private void Deliver(ConnectedDevice to, int id, Stream stream, Action drop)
    {
        Item? item;
        lock (_lock)
        {
            // Only what was offered to this very 手机端 (also if it has reconnected since).
            item = _items.Find(i => i.Shown.Id == id && !i.Shown.Incoming && i.Fingerprint == to.Fingerprint && i.Shown.State == TransferState.Waiting);
            if (item is not null)
            {
                item.Drop = drop;
                item.Shown = item.Shown with { State = TransferState.Running };
            }
        }
        if (item is null)
        {
            Write(stream, new FileRefused("电脑端已经取消了这个文件"));
            return;
        }
        Changed?.Invoke();
        Deliver(item, stream);
    }

    /// <summary>电脑端 → 手机端: a file that the 手机端 found itself.</summary>
    private void Deliver(ConnectedDevice to, FileInfo file, Stream stream, Action drop)
    {
        if (!file.Exists) throw new FileNotFoundException();
        Deliver(Add(to, file.Name, file.Length, incoming: false, file.FullName, drop, browsed: true), stream);
    }

    private void Deliver(Item item, Stream stream)
    {
        var accepted = false;
        try
        {
            // Also one that a program is still writing to, such as a log.
            using var file = new FileStream(item.Shown.Path!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Write(stream, new FileAccepted());
            accepted = true;
            FileChunks.Send(file, stream, moved => Progress(item, moved));
            if (ProtocolCodec.ReadFrame(stream) is not FileDone) throw new IOException("手机没有存好这个文件");
            Finish(item, item.Shown.Path!);
        }
        catch (Exception e) when (IsTransferProblem(e))
        {
            if (!Fail(item, Explain(e, "手机那边断开了"))) return;
            // Before any contents went out the 手机端 can still be told why.
            if (!accepted) TryWrite(stream, new FileRefused(item.Shown.Problem!));
        }
    }

    /// <summary>手机端 → 电脑端.</summary>
    /// <param name="chosen">浏览磁盘: the folder it goes to instead of <see cref="ReceiveFolder"/>.</param>
    private void Receive(ConnectedDevice from, SendFile request, string? chosen, Stream stream, Action drop)
    {
        if (chosen is not null && !Directory.Exists(chosen)) throw new DirectoryNotFoundException();
        var folder = chosen ?? ReceiveFolder;
        var item = Add(from, ReceivedFiles.SafeName(request.Name), request.Size, incoming: true, path: null, drop, browsed: chosen is not null);
        var part = Path.Combine(folder, $"{Guid.NewGuid():N}.part");
        try
        {
            if (chosen is null) CreateReceiveFolder(folder);
            if (request.Size > FreeSpace(folder)) throw new IOException("电脑磁盘空间不够");
            long size;
            using (var file = new FileStream(part, FileMode.CreateNew, FileAccess.Write))
            {
                Write(stream, new FileAccepted());
                size = FileChunks.Receive(stream, file, moved => Progress(item, moved));
            }
            if (request.Size >= 0 && size != request.Size) throw new IOException("文件在传输过程中变了，请重发");
            var path = ReceivedFiles.MoveIntoPlace(part, folder, request.Name);
            Finish(item, path);
            TryWrite(stream, new FileDone());
            Received?.Invoke(item.Shown);
        }
        catch (Exception e) when (IsTransferProblem(e))
        {
            Fail(item, Explain(e, "手机那边断开了"));
            TryWrite(stream, new FileRefused(item.Shown.Problem!));
        }
        finally
        {
            try { File.Delete(part); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void CreateReceiveFolder(string folder)
    {
        try { Directory.CreateDirectory(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new IOException("电脑上的接收文件夹打不开，请在电脑的 Mouse SAR 设置里换一个", e); // its drive is gone, say
        }
    }

    private static bool IsTransferProblem(Exception e) =>
        e is IOException or UnauthorizedAccessException or ProtocolException or ObjectDisposedException or InvalidOperationException;

    /// <summary>For the user: our own words and Windows's as they are, network errors as <paramref name="brokeOff"/>.</summary>
    private static string Explain(Exception e, string brokeOff) => e switch
    {
        EndOfStreamException or ObjectDisposedException or InvalidOperationException or ProtocolException => brokeOff,
        IOException { InnerException: System.Net.Sockets.SocketException } => brokeOff,
        UnauthorizedAccessException => "电脑上没有权限读写这里",
        FileNotFoundException or DirectoryNotFoundException => "它已经不在电脑上了",
        IOException { HResult: unchecked((int)0x80070020) } => "电脑上别的程序正占着它", // ERROR_SHARING_VIOLATION
        IOException { HResult: unchecked((int)0x80070070) } => "电脑磁盘空间不够", // ERROR_DISK_FULL
        _ => e.Message,
    };

    private static long FreeSpace(string folder)
    {
        try { return new DriveInfo(Path.GetFullPath(folder)).AvailableFreeSpace; }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return long.MaxValue; } // a network share
    }

    private static void Write(Stream stream, Message message)
    {
        stream.Write(ProtocolCodec.Encode(message));
        stream.Flush();
    }

    private static void TryWrite(Stream stream, Message message)
    {
        try { Write(stream, message); }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
    }

    private Item Add(ConnectedDevice device, string name, long size, bool incoming, string? path, Action? drop, bool browsed = false)
    {
        Item item;
        lock (_lock)
        {
            var state = incoming || browsed ? TransferState.Running : TransferState.Waiting;
            item = new Item(device, new Transfer(++_nextId, device.Name, name, size, incoming, state, 0, path, null)) { Drop = drop, Browsed = browsed };
            _items.Add(item);
        }
        Changed?.Invoke();
        return item;
    }

    private void Progress(Item item, long moved)
    {
        lock (_lock)
        {
            if (item.Shown.State != TransferState.Running) return;
            item.Shown = item.Shown with { Moved = moved };
        }
        Changed?.Invoke();
    }

    private void Finish(Item item, string path)
    {
        lock (_lock)
        {
            item.Shown = item.Shown with { State = TransferState.Done, Path = path, Size = item.Shown.Moved };
            Tidy(item);
        }
        Changed?.Invoke();
    }

    /// <summary>Returns false when it was over already.</summary>
    private bool Fail(Item item, string problem)
    {
        lock (_lock)
        {
            if (item.Shown.State is TransferState.Done or TransferState.Failed) return false;
            item.Shown = item.Shown with { State = TransferState.Failed, Problem = problem };
            Tidy(item);
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>After <paramref name="item"/> is over: drops its temporary file, and the oldest finished transfers from the list.</summary>
    private void Tidy(Item item)
    {
        if (!item.Shown.Incoming && !item.Browsed && Path.GetDirectoryName(item.Shown.Path) == sentFolder)
        {
            try { File.Delete(item.Shown.Path!); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        var over = _items.Where(i => i.Shown.State is TransferState.Done or TransferState.Failed).ToList();
        foreach (var old in over.Take(over.Count - MaxFinished)) _items.Remove(old);
    }

    private sealed class Item(ConnectedDevice device, Transfer shown)
    {
        public int DeviceId => device.Id;
        public string Fingerprint => device.Fingerprint;
        public Transfer Shown { get; set; } = shown;
        public Action? Drop { get; set; }

        /// <summary>浏览磁盘: from or to a folder that the 手机端 chose.</summary>
        public bool Browsed { get; init; }
    }
}
