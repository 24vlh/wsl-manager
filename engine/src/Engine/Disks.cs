using System.Text.Json;

namespace WslManager;

/// <summary>One Linux of the list with what its disk file says now. IsThere is false when the file is not where Windows expects it.</summary>
public sealed record LinuxNow(Linux Linux, bool IsThere, long Bytes, DateTime? Changed);

/// <summary>How a disk was when it was last seen. Its ID knows it again after a new letter of the drive or a new folder.</summary>
/// <param name="Others">The other disks that were connected in this Linux when it ran.</param>
public sealed record SeenDisk(Guid Linux, string File, string Identity, long Bytes, DateTime Changed, IReadOnlyList<OtherDisk>? Others = null);

/// <summary>Same: it is the disk that is missing. Older: a copy of it from an earlier day. Perhaps: this app has never seen the missing one, so only the person can know.</summary>
public enum DiskMatch { Same, Older, Perhaps }

/// <summary>A disk file that no Linux in the list uses.</summary>
/// <param name="Name">The name in the description beside it, when this app made it.</param>
/// <param name="System">Which system it holds, from the description beside it or from the disk itself.</param>
/// <param name="Holds">What the disk itself says.</param>
/// <param name="IsDeleted">It lies in the recycle bin. It has to be restored there before it can be used.</param>
/// <param name="Account">The other account of this PC that it belongs to. Empty for every other one.</param>
/// <param name="From">Where it was before it went into the recycle bin. Empty when Windows wrote nothing about it.</param>
public sealed record FoundDisk(string File, long Bytes, DateTime Changed, string Identity, DiskMatch Match, string Name = "", bool IsDeleted = false, string System = "", string Release = "", DiskHolds Holds = DiskHolds.Unreadable, string From = "", string Account = "")
{
    /// <summary>A person can be offered this disk. One that can't be read counts only with a description of this app, because it can as well hold only data.</summary>
    public bool IsLinux => !IsDeleted && (Holds == DiskHolds.Linux || Holds == DiskHolds.Unreadable && Name.Length > 0);
    /// <summary>It can be a Linux, and this app can't use it as it is: it lies in the recycle bin, or nothing says what is on it.</summary>
    public bool IsUncertain => !IsLinux && Holds != DiskHolds.Other;
}

public sealed partial class Engine
{
    private readonly Lock seen = new();
    private static readonly JsonSerializerOptions Form = new() { WriteIndented = true };
    private string SeenFile => Path.Combine(Data, "Disks.json");

    /// <summary>The list with the state of each disk. It starts nothing. What it sees is remembered, so that a disk can be found again when it is missing one day.</summary>
    public IReadOnlyList<LinuxNow> Look()
    {
        var list = Listed();
        var now = new List<LinuxNow>();
        lock (seen)
        {
            var before = Seen();
            var after = new List<SeenDisk>();
            foreach (var linux in list)
            {
                var known = before.FirstOrDefault(disk => disk.Linux == linux.Id);
                var file = new FileInfo(linux.Disk);
                now.Add(file.Exists ? new LinuxNow(linux, true, file.Length, file.LastWriteTimeUtc) : new LinuxNow(linux, false, known?.Bytes ?? 0, known?.Changed));
                // A disk in use cannot always be read. Then what is known about the same file stays.
                string identity = file.Exists ? Files.Identity(linux.Disk) : "";
                if (identity.Length == 0 && known is not null && (!file.Exists || known.File == linux.Disk)) identity = known.Identity;
                if (file.Exists) after.Add(new SeenDisk(linux.Id, linux.Disk, identity, file.Length, file.LastWriteTimeUtc, known?.Others));
                else if (known is not null) after.Add(known);
            }
            // Only what it saw, for later. The list itself never waits for it.
            try { if (!before.SequenceEqual(after)) Files.Write(SeenFile, JsonSerializer.SerializeToUtf8Bytes(after, Form)); }
            catch (Exception error) when (NoRoomHere(error) is not null) { }
        }
        return now;
    }

    private void Remember(Guid linux, IReadOnlyList<OtherDisk> others)
    {
        Look();
        lock (seen)
        {
            var all = Seen();
            int at = all.FindIndex(disk => disk.Linux == linux);
            // How full they are changes all the time and is not worth remembering.
            if (at < 0 || (all[at].Others ?? []).Select(disk => (disk.Folder, disk.Kind)).SequenceEqual(others.Select(disk => (disk.Folder, disk.Kind)))) return;
            all[at] = all[at] with { Others = others };
            Files.Write(SeenFile, JsonSerializer.SerializeToUtf8Bytes(all, Form));
        }
    }
    internal IReadOnlyList<OtherDisk> OtherDisks(Guid linux) { lock (seen) return Seen().FirstOrDefault(disk => disk.Linux == linux)?.Others ?? []; }

    private List<SeenDisk> Seen()
    {
        try { return JsonSerializer.Deserialize<List<SeenDisk>>(File.ReadAllBytes(SeenFile), Form) ?? []; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    /// <summary>
    /// Look for the disk of a Linux on every drive of this PC. Folders near the top of all drives come first, because disks of Linux mostly lie there.
    /// It only reads. Each find is told at once, and the search ends with the one that is surely the same.
    /// </summary>
    /// <param name="at">The folder that it looks into now.</param>
    public Task<IReadOnlyList<FoundDisk>> FindDisk(Target target, Action<FoundDisk>? found = null, Action<string>? at = null, CancellationToken stop = default)
    {
        Known(target, isAnyone: true);
        SeenDisk? missing;
        lock (seen) missing = Seen().FirstOrDefault(disk => disk.Linux == target.Id);
        return Search(missing, found, at, stop);
    }

    /// <summary>Every virtual disk on the drives of this PC that no Linux on the list uses. The newest ones come first.</summary>
    public Task<IReadOnlyList<FoundDisk>> OtherLinuxDisks(Action<FoundDisk>? found = null, Action<string>? at = null, CancellationToken stop = default) => Search(null, found, at, stop);

    /// <summary>
    /// Everything on the drives of this PC from which a Linux can come back: disks that no Linux of the list uses, and backups. A folder with backups is
    /// remembered, so <see cref="Backups"/> names them from then on, also while its drive is away.
    /// </summary>
    /// <param name="found">Called with each disk, and with null after another folder with backups.</param>
    public Task FindLinux(Action<FoundDisk?> found, CancellationToken stop = default) => Task.Run(() =>
    {
        var used = Wsl.List().Select(linux => Full(linux.Disk)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var places = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in Files.Find([DiskEnding, BackupEnding, Checksum.Beside("")], null, stop))
        {
            string folder = Path.GetDirectoryName(file)!;
            if (file.EndsWith(DiskEnding, StringComparison.OrdinalIgnoreCase))
            {
                // Docker leaves its disks behind as well. Only Docker can do something with them.
                if (!used.Contains(Full(file)) && (Judge(file, null) ?? Unread(file)) is { } disk && Owner(new Linux(Guid.Empty, disk.Name, folder)).Length == 0) found(disk);
            }
            // A whole disk can be a backup as well.
            if (!places.Contains(folder) && !IsDeleted(file) && (Description.Read(Description.BesideBackup(file)) is { Name.Length: > 0 }
                || file.EndsWith(Checksum.Beside(""), StringComparison.OrdinalIgnoreCase) && file[..^Checksum.Beside("").Length] is var one && File.Exists(one) && CanBeBackup(one)))
            {
                places.Add(folder);
                // The drive went away in this moment.
                try { KeepPlace(folder); } catch (Problem) { continue; }
                found(null);
            }
        }
    }, stop);

    private const string DiskEnding = ".vhdx", BackupEnding = ".tar.gz";
    private static bool IsDeleted(string file) => file.Split('\\', '/').Contains(Bin, StringComparer.OrdinalIgnoreCase);
    private const string Bin = "$Recycle.Bin";

    /// <summary>
    /// Windows keeps what was deleted under "$R" and a few letters, and beside it, under "$I" and the same letters, where it was: a version, the size and the time with 8 bytes each,
    /// then the path with its length before it. Windows 8 and older gave the path a fixed length instead. A whole folder goes in as one.
    /// </summary>
    private static string FromBin(string file)
    {
        string[] parts = file.Split(Path.DirectorySeparatorChar);
        int bin = Array.FindIndex(parts, part => part.Equals(Bin, StringComparison.OrdinalIgnoreCase)), gone = bin + 2;
        if (bin < 0 || gone >= parts.Length || !parts[gone].StartsWith("$R", StringComparison.OrdinalIgnoreCase)) return "";
        try
        {
            byte[] about = File.ReadAllBytes(string.Join(Path.DirectorySeparatorChar, [.. parts[..gone], "$I" + parts[gone][2..]]));
            int begins = about.Length > 28 && about[0] == 2 ? 28 : 24;
            string from = begins < about.Length ? System.Text.Encoding.Unicode.GetString(about, begins, (about.Length - begins) & ~1).Split('\0')[0] : "";
            return from.Length == 0 ? "" : string.Join('\\', [from, .. parts[(gone + 1)..]]);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>A virtual disk that the person chose, or nothing when the file is none.</summary>
    public FoundDisk? DiskIn(string file) => Judge(Full(file), null);

    private Task<IReadOnlyList<FoundDisk>> Search(SeenDisk? missing, Action<FoundDisk>? found, Action<string>? at, CancellationToken stop) =>
        Task.Run<IReadOnlyList<FoundDisk>>(() =>
        {
            var used = Wsl.List().Select(linux => Full(linux.Disk)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var all = new List<FoundDisk>();
            foreach (string file in Files.Find([DiskEnding], at, stop))
            {
                if (used.Contains(Full(file)) || Judge(file, missing) is not { } disk) continue;
                all.Add(disk);
                found?.Invoke(disk);
                if (disk is { Match: DiskMatch.Same, IsDeleted: false }) break;
            }
            return [.. all.OrderBy(disk => (disk.IsDeleted, disk.Match)).ThenByDescending(disk => disk.Changed)];
        }, stop);

    /// <summary>A disk of which nobody can say what it holds: another program keeps it for itself, or it is damaged. Null for a file that only has such a name.</summary>
    private static FoundDisk? Unread(string file) => Vhdx.IsDisk(file) != false && new FileInfo(file) is { Exists: true } now
        ? new FoundDisk(file, now.Length, now.LastWriteTimeUtc, "", DiskMatch.Perhaps, Description.OfDisk(file)?.Name ?? "", IsDeleted(file), From: FromBin(file)) : null;

    /// <summary>What a file is for the missing disk. Null when it is surely another one.</summary>
    private FoundDisk? Judge(string file, SeenDisk? missing)
    {
        var now = new FileInfo(file);
        if (!now.Exists) return null;
        string identity = Files.Identity(file);
        // A backup of the missing one has its number too. It comes back as a backup and not by being used up.
        if (missing is not null && IsKept(file)) return null;
        if (identity.Length == 0 || missing is { Identity.Length: > 0 } && missing.Identity != identity) return null;
        // Drives with a file system of cameras and sticks keep the local time, which moves by an hour twice a year.
        var match = missing is not { Identity.Length: > 0 } ? DiskMatch.Perhaps : now.LastWriteTimeUtc < missing.Changed.AddHours(-2) ? DiskMatch.Older : DiskMatch.Same;
        var about = Description.OfDisk(file);
        var (holds, system, release) = LinuxDisk.Look(file);
        return new FoundDisk(file, now.Length, now.LastWriteTimeUtc, identity, match, about?.Name ?? "", IsDeleted(file), about is { System.Length: > 0 } ? about.System : system, about is { Release.Length: > 0 } ? about.Release : release, holds, FromBin(file), Files.Account(file));
    }

    /// <summary>A Linux whose disk is missing gets it back from where it lies now. Nothing is copied. When it does not start from there, its entry is as before.</summary>
    public Job UseDisk(Target target, FoundDisk disk)
    {
        var now = Known(target);
        string file = Full(disk.File), folder = Path.GetDirectoryName(file)!;
        if (File.Exists(now.Disk)) throw new Problem(Problem.TargetChanged, "", ("name", target.Name), ("now", "there"));
        if (disk.IsDeleted || !File.Exists(file)) throw new Problem(Problem.DiskMissing, "", ("file", file));
        if (Wsl.List().FirstOrDefault(linux => linux.Id != target.Id && (Inside(linux.Folder, folder) || Inside(folder, linux.Folder))) is { } near) throw new Problem(Problem.FolderUsed, "", ("folder", folder), ("name", near.Name));
        return Add("use-disk", [.. Of(now), ("disk", now.DiskFile), ("file", file), .. Chosen(disk)]);
    }

    /// <summary>This disk is a backup of this app.</summary>
    public static bool IsKept(string disk) => Description.Read(Description.BesideBackup(disk)) is { Name.Length: > 0 };

    /// <summary>A disk that is not on the list becomes a Linux, in its place. Nothing is copied. When it does not start, it is as it was and not on the list.</summary>
    /// <param name="isTrusted">The person said yes to a disk that somebody else made. Without that it is refused.</param>
    public Job AddDisk(FoundDisk disk, string name, bool isTrusted = false)
    {
        string file = Full(disk.File);
        CheckName(name);
        CheckName(name, "");
        CheckNew(disk with { File = file });
        // From its first start on it is another one than on the day of its checksum, so here that says nothing.
        Trusted(file, isTrusted);
        return Add("add-disk", [("name", name), ("folder", Path.GetDirectoryName(file)!), ("file", file), .. Chosen(disk)]);
    }

    /// <summary>A copy of a disk that is not on the list becomes a Linux. The disk itself is only read. So it can stay on a stick, or go with it.</summary>
    public Job BringDisk(FoundDisk disk, string name, string folder, bool isTrusted = false)
    {
        var chosen = disk with { File = Full(disk.File) };
        CheckName(name);
        CheckFree(name, folder);
        CheckChosen(chosen);
        return Add("bring-disk", [("name", name), ("folder", Full(folder)), .. On(folder), ("disk", "ext4.vhdx"), ("file", chosen.File), .. Trusted(chosen.File, isTrusted), .. Chosen(disk)]);
    }

    /// <summary>A disk is known by its own ID, which a copy has too, and by its number on the drive, which only this file has.</summary>
    private static (string, string)[] Chosen(FoundDisk disk) => [("identity", disk.Identity), (LinuxJob.Is(disk.File), Files.Number(disk.File))];

    /// <summary>The disk is there, it is the one that the person chose, and no Linux of the list lives on it.</summary>
    internal void CheckChosen(FoundDisk disk)
    {
        if (disk.IsDeleted || !File.Exists(disk.File)) throw new Problem(Problem.DiskMissing, "", ("file", disk.File));
        if (Wsl.List().FirstOrDefault(linux => SameFolder(linux.Disk, disk.File)) is { } owner) throw new Problem(Problem.FolderUsed, "", ("folder", owner.Folder), ("name", owner.Name));
        CheckSame(disk.File, disk.Identity);
        CheckWhole(disk.File);
    }

    /// <summary>Windows refuses a disk whose end is missing. It is said before anything is done with it.</summary>
    internal static void CheckWhole(string file)
    {
        if (LinuxDisk.Look(file).Holds == DiskHolds.Damaged) throw new Problem(Problem.DiskDamaged, "", ("file", file));
    }

    /// <summary>The disk is the one that the person saw. One that cannot be read, because another program has it, is not another one.</summary>
    internal void CheckSame(string file, string identity)
    {
        string now = Files.Identity(file);
        if (now == identity) return;
        if (now.Length == 0) using (var free = Files.Own(file)) if (free is null) throw new Problem(Problem.DiskInUse, "", ("file", file));
        throw new Problem(Problem.TargetChanged, "", ("file", file), ("now", "other-disk"));
    }

    /// <summary>A disk that is used where it lies. Its folder is of no other Linux either, because removing that one could take this disk with it.</summary>
    internal void CheckNew(FoundDisk disk)
    {
        string folder = Path.GetDirectoryName(disk.File)!;
        CheckChosen(disk);
        if (IsKept(disk.File)) throw new ArgumentException("A backup is only copied. Otherwise it would be none any more.", nameof(disk));
        // Two accounts that write to one disk destroy it. A copy only reads it.
        if (Files.Account(disk.File) is { Length: > 0 } account) throw new Problem(Problem.OtherAccount, "", ("account", account), ("file", disk.File));
        if (Wsl.List().FirstOrDefault(linux => Inside(linux.Folder, folder) || Inside(folder, linux.Folder)) is { } near) throw new Problem(Problem.FolderUsed, "", ("folder", folder), ("name", near.Name));
    }

    /// <summary>Take a Linux whose disk is missing off the list. Its disk is never deleted, also when the drive comes back in the middle of it.</summary>
    /// <param name="typed">The name as the person typed it.</param>
    public Job TakeOff(Target target, string typed)
    {
        var now = Known(target, isAnyone: true);
        if (!string.Equals(typed.Trim(), target.Name, StringComparison.OrdinalIgnoreCase)) throw new Problem(Problem.NameWrong, "", ("name", target.Name));
        if (File.Exists(now.Disk)) throw new Problem(Problem.TargetChanged, "", ("name", target.Name), ("now", "there"));
        return Add("take-off", [.. Of(now), ("disk", now.DiskFile)]);
    }
}

/// <summary>The entry of a Linux leads to its disk again.</summary>
internal sealed class UseDisk(Engine engine, Note note) : LinuxJob(engine, note)
{
    private string Before => Path.Combine(this["folder"], this["disk"]);
    private bool IsThere => ById("id") is { } now && Engine.SameFolder(now.Disk, this["file"]);

    protected override IReadOnlyList<Step> Make() =>
    [
        new("look", _ => { Look(); Learn("looked", "1"); return Task.CompletedTask; }, _ => Task.FromResult(this["looked"] == "1")),
        Switch(async () =>
        {
            Look();
            var now = ById("id")!;
            await Wsl.Stop(now.Name, default).ConfigureAwait(false);
            if (!IsThere) await Wsl.Relocate(now.Id, this["file"], default).ConfigureAwait(false);
        }, () => Starts(ById("id")!, "", default), async () =>
        {
            if (ById("id") is not { } now) return;
            await Wsl.Stop(now.Name, default).ConfigureAwait(false);
            if (IsThere) await Wsl.Relocate(now.Id, Before, default).ConfigureAwait(false);
        }, () => IsThere)
    ];

    /// <summary>The old place is still empty, and the disk is the one that the person saw. With two disks of one Linux only the person can decide.</summary>
    private void Look()
    {
        if (IsThere) return;
        Same(Old);
        if (File.Exists(Before)) throw new Problem(Problem.TargetChanged, "", ("name", this["name"]), ("now", "there"));
        if (!File.Exists(this["file"])) throw new Problem(Problem.DiskMissing, "", ("file", this["file"]));
        Engine.CheckSame(this["file"], this["identity"]);
        Engine.CheckWhole(this["file"]);
    }

    protected override Task Undo(CancellationToken stop) => Task.CompletedTask;
}

/// <summary>
/// Windows deletes the disk together with the entry. The drive could come back in just that moment, so the entry leads to an empty folder of this app first.
/// Then there is nothing that the command of Windows could delete.
/// </summary>
internal sealed class TakeOff(Engine engine, Note note) : LinuxJob(engine, note)
{
    private bool IsAside => ById("id") is { } now && Engine.SameFolder(now.Folder, Aside);

    protected override IReadOnlyList<Step> Make() =>
    [
        new("aside", async stop =>
        {
            if (IsAside) return;
            var now = Same(Old);
            if (File.Exists(now.Disk)) throw new Problem(Problem.TargetChanged, "", ("name", now.Name), ("now", "there"));
            await LeadAway(now, stop).ConfigureAwait(false);
        }, _ => Task.FromResult(IsAside)),
        new("remove", async stop =>
        {
            Learn("switched", "1");
            if (ById("id") is { } now)
            {
                if (!IsAside) throw new Problem(Problem.TargetChanged, "", ("name", now.Name), ("now", now.Folder));
                await Unlist(now, stop).ConfigureAwait(false);
            }
            Tidy(Aside, this["disk"]);
        }, _ => Task.FromResult(ById("id") is null && IsTidy(Aside, this["disk"])), CanStop: false),
        EndOfPlan()
    ];

    protected override async Task Undo(CancellationToken stop)
    {
        // Its drive is away, so nobody can look whether the disk is there. The entry is as before.
        if (IsAside) await Wsl.Relocate(Old.Id, Path.Combine(this["folder"], this["disk"]), stop).ConfigureAwait(false);
        Tidy(Aside, this["disk"]);
    }
}

/// <summary>A disk with a Linux gets an entry on the list, where it lies. The disk is of the person all the time.</summary>
internal sealed class AddDisk(Engine engine, Note note) : LinuxJob(engine, note)
{
    protected override IReadOnlyList<Step> Make() =>
    [
        HaveWsl(() => Engine.CheckChosen(new FoundDisk(this["file"], 0, default, this["identity"], DiskMatch.Perhaps))),
        Adopt(this["name"], this["file"], () => Engine.CheckNew(new FoundDisk(this["file"], 0, default, this["identity"], DiskMatch.Perhaps))),
        // The list of the PC before had the login as a number, and that list is gone.
        Login(() => FirstLogin),
        Try("try", () => this["login"])
    ];

    internal override Linux? Unready => Made(this["name"], this["folder"]);
    protected override Task Undo(CancellationToken stop) => DropEntry(this["name"], this["file"], stop);
}

/// <summary>A copy of a disk gets an entry on the list. The disk of the person is read once and never written to.</summary>
internal sealed class BringDisk(Engine engine, Note note) : LinuxJob(engine, note)
{
    protected override IReadOnlyList<Step> Make()
    {
        string name = this["name"], folder = this["folder"], file = this["file"];
        var chosen = new FoundDisk(file, 0, default, this["identity"], DiskMatch.Perhaps);
        return
        [
            HaveWsl(() => Engine.CheckChosen(chosen)),
            new("look", _ =>
            {
                Engine.CheckChosen(chosen);
                Files.Need(folder, new FileInfo(file).Length);
                Learn("looked", "1");
                return Task.CompletedTask;
            }, _ => Task.FromResult(this["looked"] == "1")),
            // The drive can have changed since the first look, so the disk is looked at again right before it is read.
            CopyDisk(folder, _ => { Engine.CheckChosen(chosen); return Task.FromResult(Own(file)); }, () =>
            {
                var before = Description.Read(Path.Combine(Path.GetDirectoryName(file)!, Description.BesideDisk));
                return new Description(name, "", before?.System ?? "", before?.Release ?? "", Note.Begun, Note.Id);
            }, keeps: false, this["sum.outside"]),
            ReadCopy(folder),
            Adopt(name, Path.Combine(folder, this["disk"]), () => NeedDrive(folder)),
            Login(() => FirstLogin),
            Try("try", () => this["login"])
        ];
    }

    internal override Linux? Unready => Made(this["name"], this["folder"]);
    protected override Task Undo(CancellationToken stop) => ClearCopy(this["name"], this["folder"], stop);
}
