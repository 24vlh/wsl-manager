using System.Formats.Tar;
using System.IO.Pipelines;
using System.Text.Json;
using Entry = System.Formats.Tar.TarEntry;

namespace WslManager;

/// <summary>Something in a folder of a backup. For a folder, Bytes and Files count everything below it.</summary>
/// <param name="Path">Without a slash at the beginning, for example home/maria/photos.</param>
public sealed record BackupItem(string Path, string Name, bool IsFolder, long Bytes, int Files, DateTime Changed);

/// <summary>The files in a backup, to look through and to choose from.</summary>
public sealed class BackupFiles
{
    private sealed class Node(string path, string name, bool isFolder)
    {
        public readonly string Path = path, Name = name;
        public readonly bool IsFolder = isFolder;
        public long Bytes;
        public int Files;
        public DateTime Changed;
        public readonly Dictionary<string, Node> Inside = new(StringComparer.Ordinal);
    }
    private readonly Node top = new("", "", true);

    /// <summary>The folder of the person, or the top one when nobody has any.</summary>
    public string Home { get; private set; } = "";

    /// <summary>What lies in this folder, folders first. Empty is the top.</summary>
    public IReadOnlyList<BackupItem> In(string folder)
    {
        var node = top;
        foreach (string part in Parts(folder))
            if (!node.Inside.TryGetValue(part, out node!)) return [];
        return [.. node.Inside.Values.OrderBy(one => !one.IsFolder).ThenBy(one => one.Name, StringComparer.CurrentCultureIgnoreCase).Select(one => new BackupItem(one.Path, one.Name, one.IsFolder, one.Bytes, one.Files, one.Changed))];
    }

    internal void Add(string path, bool isFolder, long bytes, DateTime changed)
    {
        string[] parts = Parts(path);
        if (parts.Length == 0) return;
        var way = new List<Node> { top };
        for (int i = 0; i < parts.Length; i++)
        {
            bool folder = isFolder || i < parts.Length - 1;
            if (!way[^1].Inside.TryGetValue(parts[i], out var next) || next.IsFolder != folder) way[^1].Inside[parts[i]] = next = new Node(string.Join('/', parts[..(i + 1)]), parts[i], folder);
            way.Add(next);
        }
        way[^1].Changed = changed;
        if (isFolder) return;
        foreach (var node in way) { node.Bytes += bytes; node.Files++; }
    }
    /// <summary>The one folder in /home. With several the person begins at /home.</summary>
    internal void End() => Home = top.Inside.GetValueOrDefault("home") is { } home ? home.Inside.Values.Where(one => one.IsFolder).ToList() is [var only] ? only.Path : home.Path : "";

    /// <summary>The names in a path. A step to the folder above has no place in a backup and is left out.</summary>
    internal static string[] Parts(string path) => [.. path.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(part => part is not ("." or ".."))];
    internal static string Clean(string path) => string.Join('/', Parts(path));
}

public sealed partial class Engine
{
    /// <summary>Read through a backup once and give back what is in it. It changes nothing.</summary>
    public async Task<BackupFiles> FilesIn(string backup, Action<double, double>? progress = null, CancellationToken stop = default)
    {
        var all = new BackupFiles();
        await ReadBackup(Full(backup), progress, (entry, _) =>
        {
            if (entry.EntryType is TarEntryType.Directory) all.Add(entry.Name, true, 0, entry.ModificationTime.UtcDateTime);
            else if (IsFile(entry) || entry.EntryType is TarEntryType.HardLink) all.Add(entry.Name, false, entry.Length, entry.ModificationTime.UtcDateTime);
            return Task.CompletedTask;
        }, stop).ConfigureAwait(false);
        all.End();
        return all;
    }

    /// <summary>Copy files and folders from a backup into a new folder of Windows. The backup and every Linux stay as they are.</summary>
    /// <param name="paths">As they are in <see cref="BackupItem.Path"/>. A folder brings everything below it.</param>
    /// <param name="folder">A folder that is not there yet, or an empty one.</param>
    public Job TakeOut(string backup, IReadOnlyList<string> paths, string folder)
    {
        if (paths.Count == 0) throw new ArgumentException("Nothing was chosen.", nameof(paths));
        folder = Full(folder);
        if (!File.Exists(backup)) throw new Problem(Problem.BackupUnknown, "", ("file", backup));
        CheckEmpty(folder);
        return Add("take-out", [("name", Path.GetFileName(folder)), ("backup", Full(backup)), ("folder", folder), ("paths", JsonSerializer.Serialize(paths.Select(BackupFiles.Clean)))]);
    }

    /// <summary>Copy files and folders from a backup into a new folder in the home of a Linux. They keep their names, their links and what each login may do with them.</summary>
    /// <param name="name">The name of the new folder. When it is taken, a number comes behind it, and the fact "into" says where the files are.</param>
    public Job PutBack(Target target, string backup, IReadOnlyList<string> paths, string name)
    {
        var now = Known(target);
        if (paths.Count == 0) throw new ArgumentException("Nothing was chosen.", nameof(paths));
        if (name.Length is 0 or > 200 || name[0] is '.' or ' ' || name.Any(sign => sign == '/' || char.IsControl(sign))) throw new ArgumentException("This is no name for a folder.", nameof(name));
        if (!File.Exists(backup)) throw new Problem(Problem.BackupUnknown, "", ("file", backup));
        return Add("take-out", [.. Of(now), ("backup", Full(backup)), ("into.name", name), ("paths", JsonSerializer.Serialize(paths.Select(BackupFiles.Clean)))]);
    }

    internal static void CheckEmpty(string folder)
    {
        if (File.Exists(folder) || Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()) throw new Problem(Problem.FolderUsed, "", ("folder", folder));
    }

    internal static bool IsFile(Entry entry) => entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile;

    /// <summary>Go through every entry of a backup. A damaged one ends it, also when the damage lies behind the last file.</summary>
    internal async Task ReadBackup(string backup, Action<double, double>? progress, Func<Entry, CancellationToken, Task> each, CancellationToken stop)
    {
        if (!File.Exists(backup)) throw new Problem(Problem.BackupUnknown, "", ("file", backup));
        if (!Pack.IsArchive(backup)) throw new Problem(Problem.NotLinux, "", ("file", backup));
        if (!Pack.CanOpen(backup)) throw new Problem(Problem.NeedsLinux, "", ("file", backup));
        long whole = new FileInfo(backup).Length;
        using var file = new Counted(new FileStream(backup, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous), bytes => progress?.Invoke(bytes, whole));
        using var files = OpenBackup(backup, file);
        try
        {
            await using var tar = new TarReader(files);
            while (await tar.GetNextEntryAsync(false, stop).ConfigureAwait(false) is { } entry) await each(entry, stop).ConfigureAwait(false);
            await files.Check(stop).ConfigureAwait(false);
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException or FormatException) { throw new Problem(Problem.BackupDamaged, error.Message, ("file", backup)); }
    }
}

/// <summary>A new folder that receives what was chosen in a backup. What was chosen lies at its top, without the folders above it, and nothing is written over.</summary>
internal abstract class Place(IReadOnlyList<string> wanted, StringComparer names)
{
    private readonly Dictionary<string, string> places = new(StringComparer.Ordinal);
    private readonly HashSet<string> used = new(names);

    public int Count { get; protected set; }
    public int Renamed { get; private set; }
    /// <summary>What is no file and means nothing in the new place.</summary>
    public int Skipped { get; private set; }
    /// <summary>What a person hears about it at the end.</summary>
    public static readonly string[] Tells = ["files", "bytes", "renamed", "skipped", "into"];
    public long Bytes { get; protected set; }

    /// <summary>Read the backup and take what was chosen. A file that has several names is in it once, under the first of them. When only another one was chosen, a second look brings it.</summary>
    /// <param name="room">Asked before each file, with its size.</param>
    public async Task Fill(Engine engine, string backup, Action<double, double> progress, Action<long> room, CancellationToken stop)
    {
        var later = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        await engine.ReadBackup(backup, progress, async (entry, token) =>
        {
            string path = BackupFiles.Clean(entry.Name);
            if (Under(path) is null) return;
            if (entry.EntryType is TarEntryType.Directory) await Make(entry, path, token).ConfigureAwait(false);
            else if (Engine.IsFile(entry)) await Write(entry, [path], token).ConfigureAwait(false);
            else if (entry.EntryType is TarEntryType.HardLink)
            {
                string first = BackupFiles.Clean(entry.LinkName);
                if (await Again(first, path, token).ConfigureAwait(false)) return;
                if (!later.TryGetValue(first, out var others)) later[first] = others = [];
                others.Add(path);
            }
            else await Other(entry, path, token).ConfigureAwait(false);
        }, stop).ConfigureAwait(false);
        if (later.Count > 0) await engine.ReadBackup(backup, progress, (entry, token) => Engine.IsFile(entry) && later.TryGetValue(BackupFiles.Clean(entry.Name), out var others) ? Write(entry, others, token) : Task.CompletedTask, stop).ConfigureAwait(false);

        async Task Write(Entry entry, IReadOnlyList<string> paths, CancellationToken token)
        {
            room(entry.Length);
            await this.Write(entry, paths[0], token).ConfigureAwait(false);
            (Count, Bytes) = (Count + 1, Bytes + entry.Length);
            foreach (string other in paths.Skip(1)) await Again(paths[0], other, token).ConfigureAwait(false);
        }
    }

    /// <summary>What was chosen and holds this path, or is it.</summary>
    protected virtual string? Under(string path) => wanted.FirstOrDefault(one => path == one || one.Length == 0 || path.StartsWith(one + "/", StringComparison.Ordinal));

    /// <summary>The place in the new folder, with a slash between the names. Empty is that folder itself.</summary>
    protected string At(string path)
    {
        if (path.Length == 0) return "";
        if (places.TryGetValue(path, out string? known)) return known;
        int cut = path.LastIndexOf('/');
        string over = Under(path) == path || cut < 0 || At(path[..cut]) is not { Length: > 0 } above ? "" : above + "/", name = path[(cut + 1)..], good = Good(name), place = over + good;
        for (int more = 2; !used.Add(place); more++) place = $"{over}{Path.GetFileNameWithoutExtension(good)} ({more}){Path.GetExtension(good)}";
        if (place != over + name) Renamed++;
        return places[path] = place;
    }
    protected bool IsKnown(string path) => places.ContainsKey(path);

    protected virtual string Good(string name) => name;
    protected abstract Task Make(Entry entry, string path, CancellationToken stop);
    protected abstract Task Write(Entry entry, string path, CancellationToken stop);
    /// <summary>The same content under another name. False when the first one is not here.</summary>
    protected abstract Task<bool> Again(string first, string path, CancellationToken stop);
    /// <summary>A link to another place, a device or a socket.</summary>
    protected virtual Task Other(Entry entry, string path, CancellationToken stop) { Skipped++; return Task.CompletedTask; }
}

/// <summary>Files from a backup in a folder of Windows. The folder has its name only when everything is in it.</summary>
internal sealed class TakeOut(Engine engine, Note note) : Job(engine, note)
{
    private string Folder => this["folder"];
    private string Half => $"{Folder}.{Note.Id}{Files.Unfinished}";
    protected override IReadOnlyList<string> Tells => Place.Tells;

    protected override IReadOnlyList<Step> Make() =>
    [
        new("take", async stop =>
        {
            Engine.CheckEmpty(Folder);
            Files.DeleteFolder(Half);
            var place = new WindowsPlace(Half, JsonSerializer.Deserialize<string[]>(this["paths"])!);
            await place.Fill(Engine, this["backup"], (done, whole) => Report("take", done, whole), bytes =>
            {
                if (Files.Free(Path.GetDirectoryName(Folder)!) < bytes + Files.Reserve) throw new Problem(Problem.NoSpace, "", ("folder", Folder));
                Files.At("while taking");
            }, stop).ConfigureAwait(false);
            Learn("files", place.Count.ToString());
            Learn("bytes", place.Bytes.ToString());
            Learn("renamed", place.Renamed.ToString());
            Learn("skipped", place.Skipped.ToString());
            Learn("took", "1");
        }, _ => Task.FromResult(this["took"] == "1" && (Directory.Exists(Half) || Directory.Exists(Folder))), () => Directory.Exists(Half) || Directory.Exists(Folder)),
        new("name", _ =>
        {
            if (!Directory.Exists(Half)) return Task.CompletedTask;
            Engine.CheckEmpty(Folder);
            // From the moment when it has its name the person may work in it, so giving up must not delete it.
            Learn("switched", "1");
            try
            {
                Files.DeleteEmpty(Folder);
                Files.Rename(Half, Files.Number(Half), Folder);
            }
            catch (IOException) { Learn("switched", ""); throw; }
            return Task.CompletedTask;
        }, _ => Task.FromResult(!Directory.Exists(Half) && Directory.Exists(Folder)), CanStop: false)
    ];

    protected override Task Undo(CancellationToken stop) { Files.DeleteFolder(Half); return Task.CompletedTask; }
}

/// <summary>A folder of Windows. Windows forbids some signs and names, and to it Photo and photo are one name. Such a file gets another name.</summary>
internal sealed class WindowsPlace(string root, IReadOnlyList<string> wanted) : Place(wanted, StringComparer.OrdinalIgnoreCase)
{
    private static readonly HashSet<string> Taken = new(["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(i => (string[])[$"COM{i}", $"LPT{i}"])], StringComparer.OrdinalIgnoreCase);

    private string Full(string path) => Path.Combine(root, At(path).Replace('/', Path.DirectorySeparatorChar));

    protected override string Good(string name)
    {
        string good = string.Concat(name.Select(sign => sign < ' ' || "<>:\"/\\|?*".Contains(sign) ? '_' : sign));
        if (good[^1] is '.' or ' ') good = good[..^1] + "_";
        return Taken.Contains(good.Split('.')[0].TrimEnd()) ? "_" + good : good;
    }

    protected override Task Make(Entry entry, string path, CancellationToken stop) { Directory.CreateDirectory(Full(path)); return Task.CompletedTask; }

    protected override async Task Write(Entry entry, string path, CancellationToken stop)
    {
        string place = Full(path);
        Directory.CreateDirectory(Path.GetDirectoryName(place)!);
        await using (var file = new FileStream(place, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous))
            if (entry.DataStream is { } content) await content.CopyToAsync(file, stop).ConfigureAwait(false);
        File.SetLastWriteTimeUtc(place, entry.ModificationTime.UtcDateTime);
    }

    protected override Task<bool> Again(string first, string path, CancellationToken stop)
    {
        if (!IsKnown(first) || !File.Exists(Full(first))) return Task.FromResult(false);
        string place = Full(path);
        Directory.CreateDirectory(Path.GetDirectoryName(place)!);
        File.Copy(Full(first), place);
        (Count, Bytes) = (Count + 1, Bytes + new FileInfo(place).Length);
        return Task.FromResult(true);
    }
}

/// <summary>
/// Files from a backup in a new folder of a Linux. The engine reads and checks the backup and sends what was chosen as an archive of its own to tar in Linux, which runs with the login of the person.
/// So nothing lands where that login may not write. The folder has its name only when everything is in it.
/// </summary>
internal sealed class PutBack(Engine engine, Note note) : LinuxJob(engine, note)
{
    /// <summary>The name of the new folder until everything is in it.</summary>
    private string Early => $".wsl-manager-{Note.Id}{Files.Unfinished}";
    protected override IReadOnlyList<string> Tells => Place.Tells;
    private async Task<string> Say(string word, CancellationToken stop, params string[] more) => await Engine.Ask(Old.Id, "", Engine.Script("put.sh"), [word, Early, .. more], stop).ConfigureAwait(false);
    private static string Value(string said, string word) => said.Split('\n').FirstOrDefault(line => line.StartsWith(word + " ", StringComparison.Ordinal))?[(word.Length + 1)..] ?? "";

    protected override IReadOnlyList<Step> Make() =>
    [
        new("take", async stop =>
        {
            var now = SameDisk(Old);
            Learn("began", "1");
            string said = await Say("begin", stop).ConfigureAwait(false), home = Value(said, "home");
            if (home.Length == 0 || !long.TryParse(Value(said, "room"), out long room)) throw new Problem(Problem.LinuxFailed, said);
            Learn("home", home.TrimEnd('/'));
            var pipe = new Pipe();
            // When one side ends early, the other one must not wait for it.
            using var both = CancellationTokenSource.CreateLinkedTokenSource(stop);
            var sends = Send(pipe.Writer, now, room * 1024, both.Token);
            try { await Wsl.Give(now.Id, ["tar", "--extract", "--file=-", $"--directory={this["home"]}/{Early}", "--no-same-owner", "--same-permissions"], pipe.Reader.AsStream(), stop).ConfigureAwait(false); }
            catch
            {
                await both.CancelAsync().ConfigureAwait(false);
                await pipe.Reader.CompleteAsync().ConfigureAwait(false);
                // What is wrong with the backup is the reason, and not that tar in Linux missed the rest of it.
                try { await sends.ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                throw;
            }
            await pipe.Reader.CompleteAsync().ConfigureAwait(false);
            var place = await sends.ConfigureAwait(false);
            // It counts only when Linux has written it to the disk.
            await Say("whole", stop).ConfigureAwait(false);
            Learn("files", place.Count.ToString());
            Learn("bytes", place.Bytes.ToString());
            Learn("renamed", place.Renamed.ToString());
            Learn("skipped", place.Skipped.ToString());
            Learn("took", "1");
        }, _ => Task.FromResult(this["took"] == "1")),
        new("name", async stop =>
        {
            SameDisk(Old);
            if (Value(await Say("free", stop, this["into.name"]).ConfigureAwait(false), "free") is { Length: > 0 } free) Learn("into", $"{this["home"]}/{free}");
            else if (this["into"].Length == 0) throw new Problem(Problem.TargetChanged, "", ("name", Old.Name), ("file", Early), ("now", "gone"));
            // From the moment when it has its name the person may work in it, so giving up must not delete it.
            Learn("switched", "1");
            try { await Say("name", stop, this["into"][(this["home"].Length + 1)..]).ConfigureAwait(false); }
            // The script itself said no, so nothing has the name. After any other end nobody knows it.
            catch (Problem problem) when (problem.Code == Problem.LinuxFailed) { Learn("switched", ""); throw; }
            Learn("named", "1");
        }, _ => Task.FromResult(this["named"] == "1"), CanStop: false)
    ];

    /// <summary>What was chosen, as an archive. It ends as a broken one when the backup is damaged, so that tar does not take it for complete.</summary>
    private async Task<Place> Send(PipeWriter pipe, Linux now, long room, CancellationToken stop)
    {
        Exception? wrong = null;
        try
        {
            await using var tar = new TarWriter(pipe.AsStream(leaveOpen: true), TarEntryFormat.Pax, leaveOpen: true);
            var place = new LinuxPlace(tar, JsonSerializer.Deserialize<string[]>(this["paths"])!);
            await place.Fill(Engine, this["backup"], (done, whole) => Report("take", done, whole), bytes =>
            {
                // Its disk grows on the drive of Windows, and has a limit of its own.
                if (Math.Min(room - place.Bytes, Files.Free(now.Folder)) < bytes + Files.Reserve) throw new Problem(Problem.NoSpace, "", ("folder", now.Folder));
                Files.At("while taking");
            }, stop).ConfigureAwait(false);
            return place;
        }
        catch (Exception error) { wrong = error; throw; }
        finally { await pipe.CompleteAsync(wrong).ConfigureAwait(false); }
    }

    protected override async Task Undo(CancellationToken stop)
    {
        // Without its Linux the folder is gone too. One that does not start keeps it, and whoever repairs it by going back needs this job out of the way.
        if (this["began"].Length == 0 || ById("id") is null) return;
        try { await Say("end", stop).ConfigureAwait(false); }
        catch (Problem problem) when (problem.Code is Problem.LinuxFailed or Problem.NoAnswer or Problem.DiskMissing) { Learn("left.half", Early); }
    }
}

/// <summary>An archive for a folder of Linux. Everything keeps its name and its rights. Whoever unpacks it owns it, so a file that would run as somebody else no longer does.</summary>
/// <param name="without">Folders that stay behind although they lie in one that was chosen.</param>
/// <param name="owner">Gives everything the number of an owner in place of the one that it has in the backup. Without it whoever unpacks owns it.</param>
internal sealed class LinuxPlace(TarWriter tar, IReadOnlyList<string> wanted, IReadOnlyList<string>? without = null, Func<int, int>? owner = null) : Place(wanted, StringComparer.Ordinal)
{
    protected override string? Under(string path) => without?.Any(one => path == one || path.StartsWith(one + "/", StringComparison.Ordinal)) == true ? null : base.Under(path);

    private readonly HashSet<string> written = new(StringComparer.Ordinal);
    /// <summary>The archive holds nothing.</summary>
    public bool IsEmpty { get; private set; } = true;

    private const UnixFileMode Rights = (UnixFileMode)0b111_111_111;
    private Task Put(TarEntryType type, string path, Entry from, CancellationToken stop, string link = "", Stream? content = null)
    {
        var entry = new PaxTarEntry(type, At(path)) { Mode = from.Mode & Rights, ModificationTime = from.ModificationTime };
        if (owner is not null) (entry.Uid, entry.Gid) = (owner(from.Uid), owner(from.Gid));
        if (link.Length > 0) entry.LinkName = link;
        if (content is not null) entry.DataStream = content;
        IsEmpty = false;
        return tar.WriteEntryAsync(entry, stop);
    }

    // The new folder itself is there already, only for this login.
    protected override Task Make(Entry entry, string path, CancellationToken stop) => path.Length == 0 ? Task.CompletedTask : Put(TarEntryType.Directory, path, entry, stop);
    protected override Task Write(Entry entry, string path, CancellationToken stop)
    {
        written.Add(path);
        return Put(TarEntryType.RegularFile, path, entry, stop, content: entry.DataStream is { } content ? new Known(content, entry.Length) : null);
    }
    protected override async Task<bool> Again(string first, string path, CancellationToken stop)
    {
        if (!written.Contains(first)) return false;
        await tar.WriteEntryAsync(new PaxTarEntry(TarEntryType.HardLink, At(path)) { LinkName = At(first) }, stop).ConfigureAwait(false);
        Count++;
        return true;
    }
    protected override async Task Other(Entry entry, string path, CancellationToken stop)
    {
        if (entry.EntryType is not TarEntryType.SymbolicLink || entry.LinkName.Length == 0) { await base.Other(entry, path, stop).ConfigureAwait(false); return; }
        await Put(TarEntryType.SymbolicLink, path, entry, stop, entry.LinkName).ConfigureAwait(false);
        Count++;
    }

    /// <summary>The content of one file, with its size. Without that the archive would keep a whole file in memory before it writes the first byte.</summary>
    private sealed class Known(Stream from, long length) : Stream
    {
        private long done;
        private int Take(int read) { done += read; return read; }
        public override int Read(byte[] buffer, int offset, int count) => Take(from.Read(buffer, offset, count));
        public override int Read(Span<byte> buffer) => Take(from.Read(buffer));
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken stop = default) => Take(await from.ReadAsync(buffer, stop).ConfigureAwait(false));
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken stop) => ReadAsync(buffer.AsMemory(offset, count), stop).AsTask();
        public override long Length => length;
        public override long Position { get => done; set { if (value != done) throw new NotSupportedException(); } }
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() { }
    }
}
