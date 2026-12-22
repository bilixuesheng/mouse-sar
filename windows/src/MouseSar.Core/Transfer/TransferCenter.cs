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
/// <param name="receiveFolder">Where files from 手机端 go; created when the first one arrives.</param>
/// <param name="sentFolder">For clipboard pictures and long texts on their way out, which are no files yet.</param>
public sealed class TransferCenter(IClipboardPort clipboard, string receiveFolder, string sentFolder, TimeProvider? time = null) : ITransferPort
{
    /// <summary>Finished transfers that stay in <see cref="Transfers"/>.</summary>
    private const int MaxFinished = 20;

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _lock = new();
    private readonly List<Item> _items = [];
    private readonly Dictionary<int, string?> _syncing = []; // 手机端 that follow the clipboard, and the last text each has
    private int _nextId;
    private bool _listening;

    public event Action<int, Message>? Outgoing;

    /// <summary>Something in <see cref="Transfers"/> has changed. Raised on any thread, often while files move.</summary>
    public event Action? Changed;

    /// <summary>A file from a 手机端 has arrived. Raised on any thread.</summary>
    public event Action<Transfer>? Received;

    /// <summary>A 手机端 put this text on the clipboard. Raised on any thread.</summary>
    public event Action<ConnectedDevice, string>? TextReceived;

    public string ReceiveFolder => receiveFolder;

    /// <summary>Newest first.</summary>
    public IReadOnlyList<Transfer> Transfers
    {
        get { lock (_lock) return [.. _items.Select(i => i.Shown).Reverse()]; }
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
                lock (_lock)
                    if (_syncing.ContainsKey(from.Id)) _syncing[from.Id] = t.Text; // it has this one already
                clipboard.WriteText(t.Text);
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
            case SendFile file: Receive(from, file, stream, drop); break;
            case FetchFile fetch: Deliver(from, fetch.Id, stream, drop); break;
        }
    }

    /// <summary>The clipboard has changed: every 手机端 that follows it gets the text it does not have yet.</summary>
    private void Sync()
    {
        lock (_lock) if (_syncing.Count == 0) return;
        var content = clipboard.Read();
        if (content.Private || content.Text is not { Length: > 0 } text || Encoding.UTF8.GetByteCount(text) > ClipboardText.MaxBytes) return;
        List<int> behind;
        lock (_lock)
        {
            behind = [.. _syncing.Where(s => s.Value != text).Select(s => s.Key)];
            foreach (var id in behind) _syncing[id] = text;
        }
        foreach (var id in behind) Outgoing?.Invoke(id, new ClipboardText(text));
    }

    private void SendText(int deviceId, string text)
    {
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
        try
        {
            using var file = File.OpenRead(item.Shown.Path!);
            Write(stream, new FileAccepted());
            FileChunks.Send(file, stream, moved => Progress(item, moved));
            if (ProtocolCodec.ReadFrame(stream) is not FileDone) throw new IOException("手机没有存好这个文件");
            Finish(item, item.Shown.Path!);
        }
        catch (Exception e) when (IsTransferProblem(e))
        {
            if (!Fail(item, Explain(e, "手机那边断开了"))) return;
            // Before any contents went out the 手机端 can still be told why.
            if (item.Shown.Moved == 0 && e is FileNotFoundException or UnauthorizedAccessException) TryWrite(stream, new FileRefused(item.Shown.Problem!));
        }
    }

    /// <summary>手机端 → 电脑端.</summary>
    private void Receive(ConnectedDevice from, SendFile request, Stream stream, Action drop)
    {
        var item = Add(from, ReceivedFiles.SafeName(request.Name), request.Size, incoming: true, path: null, drop);
        var part = Path.Combine(receiveFolder, $"{Guid.NewGuid():N}.part");
        try
        {
            Directory.CreateDirectory(receiveFolder);
            if (request.Size > FreeSpace(receiveFolder)) throw new IOException("电脑磁盘空间不够");
            long size;
            using (var file = new FileStream(part, FileMode.CreateNew, FileAccess.Write))
            {
                Write(stream, new FileAccepted());
                size = FileChunks.Receive(stream, file, moved => Progress(item, moved));
            }
            if (request.Size >= 0 && size != request.Size) throw new IOException("文件在传输过程中变了，请重发");
            var path = ReceivedFiles.MoveIntoPlace(part, receiveFolder, request.Name);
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

    private static bool IsTransferProblem(Exception e) =>
        e is IOException or UnauthorizedAccessException or ProtocolException or ObjectDisposedException or InvalidOperationException;

    /// <summary>For the user: our own words and Windows's as they are, network errors as <paramref name="brokeOff"/>.</summary>
    private static string Explain(Exception e, string brokeOff) => e switch
    {
        EndOfStreamException or ObjectDisposedException or InvalidOperationException or ProtocolException => brokeOff,
        IOException { InnerException: System.Net.Sockets.SocketException } => brokeOff,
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

    private Item Add(ConnectedDevice device, string name, long size, bool incoming, string? path, Action? drop)
    {
        Item item;
        lock (_lock)
        {
            var state = incoming ? TransferState.Running : TransferState.Waiting;
            item = new Item(device, new Transfer(++_nextId, device.Name, name, size, incoming, state, 0, path, null)) { Drop = drop };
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
        if (!item.Shown.Incoming && Path.GetDirectoryName(item.Shown.Path) == sentFolder)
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
    }
}
