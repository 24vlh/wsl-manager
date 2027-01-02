using System.Security.Cryptography;
using System.Text;

namespace WslManager;

public sealed partial class Engine
{
    /// <summary>
    /// Prove that a backup comes back: make a Linux from it under another name, compare every file with the backup, start it once and remove it again.
    /// No other Linux is touched.
    /// </summary>
    /// <param name="folder">Where the trial lies meanwhile. A free folder is made in it.</param>
    public Job TryBackup(string backup, string folder, bool isTrusted = false)
    {
        backup = Full(backup);
        NeedBackup(backup);
        string name = Description.Read(Description.BesideBackup(backup)) is { Name.Length: > 0 } about ? about.Name : NameFrom(backup);
        folder = FreeFolder(Path.Combine(Full(folder), TryBackupJob.Word(name)));
        CheckFree("", folder);
        return Add("try-backup", [("name", name), ("backup", backup), .. Trusted(backup, isTrusted), ("newFolder", folder), .. On(folder)]);
    }
}

internal sealed class TryBackupJob(Engine engine, Note note) : FromBackup(engine, note)
{
    internal static string Word(string name) => name + "-trial";
    private string Trial => $"{Word(this["name"])}-{Note.Id[^6..]}";
    private string Folder => this["newFolder"];
    protected override IReadOnlyList<string> Tells => ["same", "left"];

    protected override IReadOnlyList<Step> Make() =>
    [
        // While it is being removed, nothing that was made before has to be there any more.
        .. ((Step[])[HaveWsl(), .. Bring(Trial, Folder)]).Select(step => step.Holds is { } holds ? step with { Holds = () => this["going"] == "1" || holds() } : step),
        new("remove", async stop =>
        {
            Learn("going", "1");
            await Clear(Trial, Folder, stop).ConfigureAwait(false);
        }, _ => Task.FromResult(this["going"] == "1" && Made(Trial, Folder) is null && IsTidy(Folder, "ext4.vhdx")))
    ];

    /// <summary>
    /// The trial is saved into nothing and compared with the backup on the way. It comes before the first start, because a Linux that started has other files already.
    /// </summary>
    protected override Step[] AfterCreate => [new("compare", async stop =>
    {
        var made = ById("made") ?? throw new Problem(Problem.TargetChanged, "", ("now", "gone"));
        string backup = this["backup"];
        long packed = new FileInfo(backup).Length, about = Math.Max(About.FilesBytes, packed);
        var trial = new Likeness();
        await using (var into = new Listening(trial.Feed, bytes => Report("compare", Math.Min(bytes, about), about + packed)))
            await Wsl.Export(made.Name, into, stop).ConfigureAwait(false);
        trial.NeedWhole(Trial);
        var saved = new Likeness(trial);
        using (var file = Read(backup, bytes => Report("compare", about + bytes, about + packed)))
        using (var files = OpenBackup(backup, file))
        {
            byte[] buffer = new byte[1 << 20];
            for (int read; (read = await files.ReadAsync(buffer, stop).ConfigureAwait(false)) > 0;) saved.Feed(buffer.AsSpan(0, read));
            await files.Check(stop).ConfigureAwait(false);
        }
        if (saved.Others > 0) throw new Problem(Problem.BackupDiffers, "", ("file", backup), ("path", "/" + saved.FirstOther), ("count", saved.Others.ToString()));
        Learn("same", saved.Files.ToString());
    }, _ => Task.FromResult(this["same"].Length > 0))];

    internal override Linux? Unready => Made(Trial, Folder);
    protected override Task Undo(CancellationToken stop) => Clear(Trial, Folder, stop);
}

/// <summary>
/// What is in a Linux, as one short number for each path: its kind, rights, owner, target and content. The order does not count, and neither does the time.
/// Two names of one file are compared by the file, because either of them can come first.
/// </summary>
internal sealed class Likeness
{
    private readonly Dictionary<UInt128, UInt128> all = [];
    private readonly Tar tar = new();
    private readonly Likeness? with;

    /// <param name="with">What came before. Everything that is read now is looked up there.</param>
    public Likeness(Likeness? with = null)
    {
        this.with = with;
        tar.Ended += Take;
    }

    public long Files { get; private set; }
    public long Others { get; private set; }
    public string FirstOther { get; private set; } = "";

    public void Feed(ReadOnlySpan<byte> data) => tar.Feed(data);
    public void NeedWhole(string name) { if (!tar.IsWhole) throw new Problem(Problem.LinuxFailed, "The archive has no end", ("name", name)); }

    private void Take(TarEntry entry, byte[] content)
    {
        if (entry.Path.Length == 0) return;
        var path = Short(Encoding.UTF8.GetBytes(entry.Path));
        string link = entry.Link.StartsWith("./", StringComparison.Ordinal) && entry.Kind == '1' ? entry.Link[2..] : entry.Link;
        // The rights of a link are those of what it leads to, and every program writes something else for them.
        int mode = entry.Kind == '2' ? 0 : entry.Mode & 0xFFF;
        var value = entry.Kind == '1' && all.TryGetValue(Short(Encoding.UTF8.GetBytes(link)), out var first) ? first
            : Short([.. Encoding.UTF8.GetBytes($"{(entry.Kind == '7' ? '0' : entry.Kind)} {mode} {entry.User} {entry.Group} {(entry.Kind is '1' or '2' ? link : "")}\n"), .. content]);
        all[path] = value;
        if (!entry.IsFolder) Files++;
        if (with is null || with.all.TryGetValue(path, out var other) && other == value) return;
        if (Others++ == 0) FirstOther = entry.Path;
    }

    private static UInt128 Short(ReadOnlySpan<byte> bytes) => System.Buffers.Binary.BinaryPrimitives.ReadUInt128LittleEndian(SHA256.HashData(bytes));
}

/// <summary>A place to write to that only looks at what goes by.</summary>
internal sealed class Listening(Listening.Ear hears, Action<long>? progress = null) : Stream
{
    internal delegate void Ear(ReadOnlySpan<byte> data);
    private long bytes;

    public override void Write(ReadOnlySpan<byte> buffer) { hears(buffer); progress?.Invoke(bytes += buffer.Length); }
    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken stop = default) { stop.ThrowIfCancellationRequested(); Write(buffer.Span); return ValueTask.CompletedTask; }
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken stop) => WriteAsync(buffer.AsMemory(offset, count), stop).AsTask();
    public override void Flush() { }
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
