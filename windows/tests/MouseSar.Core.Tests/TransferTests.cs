using System.IO.Pipelines;
using MouseSar.Core.Pairing;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;
using MouseSar.Core.Transfer;

namespace MouseSar.Core.Tests;

/// <summary>剪贴板互传 and 文件互传 through the 会话核心, with a fake clipboard and real folders.</summary>
public sealed class TransferTests : IDisposable
{
    private const string Phone = "aa", OtherPhone = "bb";
    private readonly string _folder = Directory.CreateTempSubdirectory("mousesar-transfer").FullName;
    private readonly FakeClipboard _clipboard = new();
    private readonly TransferCenter _center;
    private readonly SessionCore _session;

    public TransferTests()
    {
        _center = new TransferCenter(_clipboard, Received, Path.Combine(_folder, "sent"));
        var store = new InMemoryPairedDeviceStore();
        store.Save([new PairedDevice(Phone, "Pixel", default), new PairedDevice(OtherPhone, "小米", default)]);
        _session = new SessionCore(new RecordingDesktopPort(), new SessionOptions { PairedDeviceStore = store, Transfers = _center });
    }

    private string Received => Path.Combine(_folder, "received");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private (DeviceConnection Connection, List<Message> Sent) Connect(string fingerprint = Phone)
    {
        var sent = new List<Message>();
        var connection = _session.Accept(fingerprint, m => { lock (sent) sent.Add(m); });
        connection.Receive(new Handshake(0));
        lock (sent) sent.Clear();
        return (connection, sent);
    }

    private static async Task<T> Next<T>(List<Message> sent) where T : Message
    {
        for (var i = 0; i < 200; i++)
        {
            lock (sent)
                if (sent.OfType<T>().FirstOrDefault() is { } found) return found;
            await Task.Delay(10);
        }
        throw new TimeoutException($"No {typeof(T).Name}");
    }

    private string FileWith(string name, byte[] contents)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, contents);
        return path;
    }

    // --- clipboard ---

    [Fact]
    public void Text_from_a_phone_goes_on_the_clipboard()
    {
        Connect().Connection.Receive(new ClipboardText("你好"));

        Assert.Equal(["你好"], _clipboard.Written);
    }

    [Fact]
    public void A_phone_that_is_not_paired_cannot_touch_the_clipboard()
    {
        var connection = _session.Accept("cc");
        connection.Receive(new Handshake(0));

        Assert.Throws<ProtocolException>(() => connection.Receive(new ClipboardText("x")));
        Assert.Empty(_clipboard.Written);
    }

    [Fact]
    public async Task A_phone_gets_the_clipboard_text_when_it_asks()
    {
        var (connection, sent) = Connect();
        _clipboard.Content = new ClipboardContent("地址");

        connection.Receive(new RequestClipboard());

        Assert.Equal("地址", (await Next<ClipboardText>(sent)).Text);
    }

    [Fact]
    public async Task An_empty_clipboard_answers_with_empty_text()
    {
        var (connection, sent) = Connect();

        connection.Receive(new RequestClipboard());

        Assert.Equal("", (await Next<ClipboardText>(sent)).Text);
    }

    [Fact]
    public async Task A_picture_and_a_text_too_long_for_a_message_arrive_as_files()
    {
        var (connection, sent) = Connect();
        _clipboard.Content = new ClipboardContent(Png: [1, 2, 3]);
        connection.Receive(new RequestClipboard());
        Assert.EndsWith(".png", (await Next<FileOffer>(sent)).Name);

        lock (sent) sent.Clear();
        _clipboard.Content = new ClipboardContent(new string('字', 30_000));
        connection.Receive(new RequestClipboard());
        var offer = await Next<FileOffer>(sent);
        Assert.EndsWith(".txt", offer.Name);
        Assert.Equal(90_000, offer.Size);
    }

    [Fact]
    public async Task Following_phones_get_new_text_once_and_never_their_own()
    {
        var (a, sentToA) = Connect();
        var (_, sentToB) = Connect(OtherPhone);
        a.Receive(new SetClipboardSync(true));

        _clipboard.Change(new ClipboardContent("一"));
        Assert.Equal("一", (await Next<ClipboardText>(sentToA)).Text);

        _clipboard.Change(new ClipboardContent("一")); // copied again: it has that
        a.Receive(new ClipboardText("来自手机"));
        _clipboard.Change(new ClipboardContent("来自手机")); // what the write above causes on a real clipboard
        _clipboard.Change(new ClipboardContent("密码", Private: true));
        await Task.Delay(100);

        Assert.Single(sentToA);
        Assert.Empty(sentToB);
    }

    [Fact]
    public async Task A_phone_that_stopped_following_gets_nothing()
    {
        var (a, sent) = Connect();
        a.Receive(new SetClipboardSync(true));
        a.Receive(new SetClipboardSync(false));

        _clipboard.Change(new ClipboardContent("一"));
        await Task.Delay(100);

        Assert.Empty(sent);
    }

    // --- files ---

    [Fact]
    public async Task A_file_from_a_phone_is_stored_whole()
    {
        Connect();
        var contents = Enumerable.Range(0, 300_000).Select(i => (byte)i).ToArray();

        var answers = await SendToPc(new SendFile(contents.Length, "照片.jpg"), contents);

        Assert.Equal([new FileAccepted(), new FileDone()], answers);
        Assert.Equal(contents, File.ReadAllBytes(Path.Combine(Received, "照片.jpg")));
        Assert.Equal(["照片.jpg"], Directory.GetFiles(Received).Select(Path.GetFileName));
        var shown = Assert.Single(_center.Transfers);
        Assert.Equal((TransferState.Done, 300_000L, true, "Pixel"), (shown.State, shown.Moved, shown.Incoming, shown.DeviceName));
    }

    [Fact]
    public async Task A_taken_name_gets_a_number_and_nothing_is_overwritten()
    {
        Connect();
        await SendToPc(new SendFile(-1, "a.txt"), [1]);
        await SendToPc(new SendFile(-1, "a.txt"), [2]);

        Assert.Equal([1], File.ReadAllBytes(Path.Combine(Received, "a.txt")));
        Assert.Equal([2], File.ReadAllBytes(Path.Combine(Received, "a (1).txt")));
    }

    [Theory]
    [InlineData(true)] // the connection breaks
    [InlineData(false)] // the file is shorter than announced
    public async Task A_file_that_did_not_arrive_whole_leaves_nothing_behind(bool breaks)
    {
        Connect();

        await SendToPc(new SendFile(10, "a.txt"), [1, 2, 3], breakOff: breaks);

        Assert.Empty(Directory.GetFiles(Received));
        Assert.Equal(TransferState.Failed, Assert.Single(_center.Transfers).State);
    }

    [Theory]
    [InlineData("../../evil.exe", "evil.exe")]
    [InlineData(@"C:\Windows\x.dll", "x.dll")]
    [InlineData("a:b?.txt", "a_b_.txt")]
    [InlineData("con.tar.gz", "_con.tar.gz")]
    [InlineData("  .. ", "文件")]
    [InlineData("x\u202Etxt.exe", "xtxt.exe")]
    [InlineData("name.txt. .", "name.txt")]
    public void A_name_is_never_a_path_or_something_windows_cannot_store(string name, string expected) =>
        Assert.Equal(expected, ReceivedFiles.SafeName(name));

    [Fact]
    public void A_very_long_name_keeps_its_extension()
    {
        var name = ReceivedFiles.SafeName(new string('长', 400) + ".pdf");
        Assert.EndsWith("长.pdf", name);
        Assert.InRange(name.Length, 100, 200);
    }

    [Fact]
    public async Task A_file_for_a_phone_waits_until_the_phone_fetches_it()
    {
        var (_, sent) = Connect();
        _center.SendFile(_session.ConnectedDevices[0], FileWith("报告.pdf", [1, 2, 3]));
        var offer = await Next<FileOffer>(sent);
        Assert.Equal(("报告.pdf", 3L), (offer.Name, offer.Size));

        var (contents, _) = await Fetch(Phone, offer.Id);

        Assert.Equal([1, 2, 3], contents);
        Assert.Equal(TransferState.Done, Assert.Single(_center.Transfers).State);
        Assert.IsType<FileRefused>((await Fetch(Phone, offer.Id)).Refusal); // only once
    }

    [Fact]
    public async Task Another_phone_cannot_fetch_the_file()
    {
        var (_, sent) = Connect();
        Connect(OtherPhone);
        _center.SendFile(_session.ConnectedDevices[0], FileWith("报告.pdf", [1, 2, 3]));
        var offer = await Next<FileOffer>(sent);

        Assert.IsType<FileRefused>((await Fetch(OtherPhone, offer.Id)).Refusal);
        Assert.Equal(TransferState.Waiting, Assert.Single(_center.Transfers).State);
    }

    [Fact]
    public async Task A_cancelled_file_is_not_handed_out_and_a_departed_phone_leaves_none_waiting()
    {
        var (connection, sent) = Connect();
        var path = FileWith("a.txt", [1]);
        _center.SendFile(_session.ConnectedDevices[0], path);
        _center.SendFile(_session.ConnectedDevices[0], path);
        var offer = await Next<FileOffer>(sent);

        _center.Cancel(offer.Id);
        Assert.IsType<FileRefused>((await Fetch(Phone, offer.Id)).Refusal);

        connection.Close();
        Assert.All(_center.Transfers, t => Assert.Equal(TransferState.Failed, t.State));
        Assert.True(File.Exists(path)); // the user's own file is never touched
    }

    [Fact]
    public void Only_a_connected_paired_phone_gets_a_file_connection()
    {
        Assert.Null(_session.AuthorizeTransfer(Phone));
        Connect();
        Assert.Equal("Pixel", _session.AuthorizeTransfer(Phone)?.Name);
        Assert.Null(_session.AuthorizeTransfer(OtherPhone));
        Assert.Null(_session.AuthorizeTransfer(null));
    }

    /// <summary>Plays the phone's part of 手机端 → 电脑端 and returns what the 电脑端 answered.</summary>
    private async Task<List<Message>> SendToPc(SendFile request, byte[] contents, bool breakOff = false)
    {
        var (phone, pc) = Duplex();
        var serve = Task.Run(() =>
        {
            _center.Serve(_session.AuthorizeTransfer(Phone)!, request, pc, pc.Dispose);
            pc.Dispose();
        });
        var answers = new List<Message>();
        if (ProtocolCodec.ReadFrame(phone) is { } first) answers.Add(first);
        if (breakOff)
        {
            phone.Write([0, 0, 0, 5, 1]);
            phone.Dispose();
        }
        else
        {
            FileChunks.Send(new MemoryStream(contents), phone, _ => { });
            if (ProtocolCodec.ReadFrame(phone) is { } last) answers.Add(last);
        }
        await serve.WaitAsync(TimeSpan.FromSeconds(10));
        return answers;
    }

    private async Task<(byte[]? Contents, Message? Refusal)> Fetch(string fingerprint, int id)
    {
        var (phone, pc) = Duplex();
        var serve = Task.Run(() => _center.Serve(_session.AuthorizeTransfer(fingerprint)!, new FetchFile(id), pc, pc.Dispose));
        var answer = ProtocolCodec.ReadFrame(phone);
        byte[]? contents = null;
        if (answer is FileAccepted)
        {
            var file = new MemoryStream();
            FileChunks.Receive(phone, file, _ => { });
            contents = file.ToArray();
            phone.Write(ProtocolCodec.Encode(new FileDone()));
        }
        await serve.WaitAsync(TimeSpan.FromSeconds(10));
        return (contents, answer as FileRefused);
    }

    private static (Stream, Stream) Duplex()
    {
        var (up, down) = (new Pipe(new PipeOptions(pauseWriterThreshold: 0)), new Pipe(new PipeOptions(pauseWriterThreshold: 0)));
        return (new PipeEnd(down.Reader.AsStream(), up.Writer.AsStream()), new PipeEnd(up.Reader.AsStream(), down.Writer.AsStream()));
    }

    /// <summary>One end of a two-way in-memory connection.</summary>
    private sealed class PipeEnd(Stream input, Stream output) : Stream
    {
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => input.Read(buffer, offset, count);
        public override void Write(byte[] buffer, int offset, int count) { output.Write(buffer, offset, count); output.Flush(); }
        public override void Flush() => output.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { output.Dispose(); input.Dispose(); }
    }

    private sealed class FakeClipboard : IClipboardPort
    {
        public ClipboardContent Content { get; set; } = new();
        public List<string> Written { get; } = [];
        public event Action? Changed;

        public ClipboardContent Read() => Content;

        public void WriteText(string text) => Written.Add(text);

        public void Change(ClipboardContent content)
        {
            Content = content;
            Changed?.Invoke();
            Thread.Sleep(30); // the center reads it on another thread
        }
    }
}
