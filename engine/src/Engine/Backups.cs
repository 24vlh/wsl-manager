using System.Text.Json;
using System.Text.Json.Serialization;

namespace WslManager;

/// <summary>A backup, as it was when its folder was looked at last.</summary>
/// <param name="Number">Of the file. Something else under the same name is another backup.</param>
/// <param name="Name">The Linux that it was made of, as it is called now when it was renamed since.</param>
/// <param name="Expected">How large it was when it was made. A copy that was cut off is smaller. 0 when nobody noted it.</param>
/// <param name="Without">Folders that lay on other disks and are not in it.</param>
/// <param name="Damaged">When it was read and its content was wrong. Null while nothing is known against it. It goes as soon as it was read well again, because a loose cable looks the same.</param>
/// <param name="Checked">When it was read to its end last and was the same as on the day when it was made. Null as long as nobody did, and always without a checksum.</param>
/// <param name="Proof">Where the checksum comes from with which it is compared.</param>
/// <param name="IsForeign">Another program made it.</param>
public sealed record SavedBackup(string File, string Number, string Name, string System, string Release, DateTime Made, long Bytes, long Expected, string Remark, IReadOnlyList<string> Without, DateTime? Damaged = null, DateTime? Checked = null, Proof Proof = Proof.Own, bool IsForeign = false)
{
    [JsonIgnore] public bool IsDamaged => Damaged is not null || Expected > 0 && Expected != Bytes;
    /// <summary>It is a whole disk and no archive. WSL itself can save a Linux like this.</summary>
    [JsonIgnore] public bool IsDisk => File.EndsWith(".vhdx", StringComparison.OrdinalIgnoreCase);
    /// <summary>Its drive is not connected, so this is what was seen there last.</summary>
    [JsonIgnore] public bool IsAway { get; init; }
}

public sealed partial class Engine
{
    /// <summary>A folder with backups on its own drive. On another stick with the same letter it is another place.</summary>
    private sealed record Place(string Folder, string Drive, IReadOnlyList<SavedBackup> Backups);
    /// <param name="Chosen">The folder that the person chose for all backups. Null leaves it to the app.</param>
    private sealed record Shelf(string? Chosen, IReadOnlyList<Place> Places)
    {
        public int Format { get; init; } = 1;
        /// <summary>The oldest first.</summary>
        public IReadOnlyList<NewName> Names { get; init; } = [];
        /// <summary>A backup says the name of its day. The Linux can have another one since.</summary>
        public string NameNow(SavedBackup one) => Names.Aggregate(one.Name, (name, next) => one.Made <= next.Day && name.Equals(next.From, StringComparison.OrdinalIgnoreCase) ? next.To : name);
    }
    private sealed record NewName(string Job, string From, string To, DateTime Day);

    /// <summary>With less room than this a drive is not proposed for backups.</summary>
    private const long RoomForBackups = 10L << 30;
    private string ShelfFile => Path.Combine(Data, "Backups.json");

    /// <summary>Every backup that this app knows, the newest first. Folders are looked at again, and what lies on a drive that is not connected is named from the last look.</summary>
    public IReadOnlyList<SavedBackup> Backups()
    {
        // The look can take seconds, for example when a drive sleeps. Nobody waits for it, and only what it found is written alone.
        // A folder that may not be read stays as it was seen last.
        var seen = ReadShelf().Places.Where(IsHere).Select(place => (Place: place, Backups: LookAt(place.Folder))).Where(one => one.Backups is not null).Select(one => one.Place with { Backups = one.Backups! }).ToArray();
        var shelf = ChangeShelf(now => now with
        {
            Places = [.. now.Places.Select(place => seen.FirstOrDefault(one => IsSame(one, place)) is { } looked && IsHere(place) ? place with { Backups = Marked(looked.Backups, place.Backups) } : place)
                // The person deleted the folder.
                .Where(place => !IsHere(place) || Directory.Exists(place.Folder))]
        });
        // A whole disk that a Linux took for its own is no backup any more. Deleting it would delete that Linux.
        var used = Wsl.List().Select(linux => Full(linux.Disk)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. shelf.Places.SelectMany(place => IsHere(place) ? place.Backups : place.Backups.Select(one => one with { IsAway = true })).Where(one => !one.IsDisk || !used.Contains(Full(one.File))).Select(one => one with { Name = shelf.NameNow(one) }).OrderByDescending(one => one.Made)];
    }

    /// <summary>The backups of one Linux. Those of an earlier one with the same name are among them: its files are what somebody looks for who installed it again.</summary>
    public IReadOnlyList<SavedBackup> BackupsOf(string name) => [.. Backups().Where(one => string.Equals(one.Name, name, StringComparison.OrdinalIgnoreCase))];

    /// <summary>Where a backup goes that has no folder of its own: what the person chose, otherwise the drive with the most room that is not the one of this Linux.</summary>
    public string BackupFolder(string linux)
    {
        if (ReadShelf().Chosen is { } chosen) return chosen;
        string own = Files.DriveOf(linux);
        return Files.Drives().Where(drive => Files.DriveOf(drive) is { Length: > 0 } id && id != own && Files.Free(drive) >= RoomForBackups).MaxBy(Files.Free) is { } other
            ? Path.Combine(other, "Linux") : Path.Combine(Path.GetPathRoot(Full(linux))!, "Backups");
    }

    /// <summary>One folder for all backups. Those that are made stay where they are, and a Linux whose backups by themselves have a folder keeps it.</summary>
    public void SetBackupFolder(string folder)
    {
        folder = Full(folder);
        KeepPlace(folder);
        ChangeShelf(now => now with { Chosen = folder });
    }

    /// <summary>A Linux has another name from now on, and the backups made before belong to it.</summary>
    internal void KeepName(string job, string from, string to) => ChangeShelf(now => now.Names.Any(one => one.Job == job) ? now : now with { Names = [.. now.Names, new(job, from, to, DateTime.UtcNow)] });

    /// <summary>Backups come into this folder, or are there already. From now on it is looked at.</summary>
    internal void KeepPlace(string folder)
    {
        if (Files.DriveOf(folder) is not { Length: > 0 } drive) throw new Problem(Problem.DriveGone, "", ("folder", folder), ("now", "away"));
        var place = new Place(Full(folder), drive, []);
        ChangeShelf(now => now.Places.Any(one => IsSame(one, place)) ? now : now with { Places = [.. now.Places, place] });
    }

    /// <summary>Open a backup for reading. Whoever reads it to its end knows whether it is whole, and that is remembered.</summary>
    /// <param name="sum">What it is compared with. A job has it from the moment when it was ordered.</param>
    internal Guarded OpenBackup(string backup, Counted file, Checksum? sum = null)
    {
        sum ??= Checksum.Of(backup);
        if (sum.From == Proof.Unreadable) throw new Problem(Problem.ChecksumUnreadable, "", ("file", backup), ("sum", sum.File));
        return new(Pack.Open(backup, file), sum, file, backup, isRight => Mark(backup, isRight, sum.From != Proof.None));
    }

    /// <summary>It was read to its end. Remember what came out, for just this file.</summary>
    /// <param name="wasCompared">Without a checksum only the way to its end is known, and that proves nothing.</param>
    internal void Mark(string backup, bool isRight, bool wasCompared)
    {
        string number = Files.Number(backup), path = Full(backup);
        // It can be read before anybody looked at the list.
        if (ReadShelf().Places.Where(IsHere).Any(place => SameFolder(place.Folder, Path.GetDirectoryName(path)!) && place.Backups.All(one => one.File != path || one.Number != number))) Backups();
        ChangeShelf(now => now with
        {
            Places = [.. now.Places.Select(place => !IsHere(place) ? place : place with { Backups = [.. place.Backups.Select(one => one.File != path || one.Number != number ? one
                : one with { Damaged = isRight ? null : one.Damaged ?? DateTime.UtcNow, Checked = !isRight ? null : wasCompared ? DateTime.UtcNow : one.Checked })] })]
        });
    }

    // ---- What the person does with one backup

    /// <summary>Read a backup to its end and compare it with its checksum. Nothing is changed.</summary>
    public Job CheckBackup(string backup)
    {
        backup = Full(backup);
        NeedBackup(backup);
        return Add("check-backup", [("name", Path.GetFileName(backup)), ("backup", backup), .. Trusted(backup, true)]);
    }

    /// <summary>A second file of the same backup in another folder, for example on a stick. It is read again there, and only then it has its name and is on the list.</summary>
    public Job CopyBackup(string backup, string folder)
    {
        (backup, folder) = (Full(backup), Full(folder));
        NeedBackup(backup);
        string file = Path.Combine(folder, Path.GetFileName(backup));
        if (File.Exists(folder)) throw new Problem(Problem.FolderUsed, "", ("folder", folder));
        if (((string[])[file, Description.BesideBackup(file), Checksum.Beside(file)]).FirstOrDefault(File.Exists) is { } there) throw new Problem(Problem.BackupThere, "", ("file", there), ("folder", folder));
        return Add("copy-backup", [("name", Path.GetFileName(backup)), ("backup", backup), .. Trusted(backup, true), ("folder", folder), ("file", file), .. On(folder)]);
    }

    /// <summary>Change the note of a backup. An automatic one with a note stays until the person removes it. For one that another program made this writes a description, which takes over its checksum.</summary>
    /// <param name="number">Of the file that the person saw.</param>
    public void DescribeBackup(string backup, string number, string remark)
    {
        backup = Full(backup);
        remark = string.Join(' ', remark.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (remark.Length > LongestRemark) throw new ArgumentOutOfRangeException(nameof(remark), remark.Length, "At most " + LongestRemark);
        NeedBackup(backup, number);
        string beside = Description.BesideBackup(backup);
        var now = Description.Read(beside);
        if (now is null)
        {
            var sum = Checksum.Of(backup);
            // Writing over it would lose the checksum for good.
            if (sum.From == Proof.Unreadable) throw new Problem(Problem.ChecksumUnreadable, "", ("file", backup), ("sum", sum.File));
            now = new Description(NameFrom(backup), "", "", "", File.GetLastWriteTimeUtc(backup), Sha256: sum.Outside);
        }
        if (now.Remark == remark) return;
        // First it leaves the automatic ones. The other way round a cut of the power would leave a note on a backup that still goes by itself.
        if (remark.Length > 0) Keep(backup, Files.Number(backup));
        Files.Write(beside, (now with { Remark = remark }).Bytes8());
    }
    public const int LongestRemark = 200;

    /// <summary>Delete a backup for good, with its description. Only the file that the person saw goes, and none that a job still needs.</summary>
    public void RemoveBackup(string backup, string number)
    {
        backup = Full(backup);
        NeedBackup(backup, number);
        if (Unfinished().FirstOrDefault(job => ((string[])["backup", "file"]).Any(name => job.Note[name].Length > 0 && SameFolder(job.Note[name], backup))) is { } busy)
            throw Busy(busy);
        string[] beside = [.. ((string[])[Description.BesideBackup(backup), Checksum.Beside(backup)]).Where(File.Exists)];
        var numbers = beside.Select(Files.Number).ToArray();
        try
        {
            // The backup first. When the power goes in between, only a few lines about nothing are left, and no large file that nobody sees.
            if (!Files.Delete(backup, number)) throw new Problem(Problem.TargetChanged, "", ("file", backup), ("now", "other-file"));
            foreach (var (path, its) in beside.Zip(numbers)) Files.Delete(path, its);
        }
        catch (IOException error) { throw Files.Explain(error, backup); }
        catch (UnauthorizedAccessException error) { throw new Problem(Problem.AccessRefused, error.Message, ("folder", backup)); }
    }

    /// <summary>Backups that lie in another folder now, or that another PC made. From now on the folder is looked at.</summary>
    /// <returns>How many are in it. A folder without any is not remembered.</returns>
    public int AddBackupPlace(string folder)
    {
        folder = Full(folder);
        if (Files.DriveOf(folder) is not { Length: > 0 }) throw new Problem(Problem.DriveGone, "", ("folder", folder), ("now", "away"));
        int count = (LookAt(folder) ?? throw new Problem(Problem.AccessRefused, "", ("folder", folder))).Length;
        if (count > 0) KeepPlace(folder);
        return count;
    }

    /// <summary>The backup is there, and it is the one that the person saw.</summary>
    private void NeedBackup(string backup, string number = "")
    {
        if (!File.Exists(backup)) throw Files.DriveOf(Path.GetDirectoryName(backup)!) is { Length: > 0 } ? new Problem(Problem.BackupUnknown, "", ("file", backup)) : new Problem(Problem.DriveGone, "", ("folder", Path.GetDirectoryName(backup)!), ("now", "away"));
        if (number.Length > 0 && Files.Number(backup) != number) throw new Problem(Problem.TargetChanged, "", ("file", backup), ("now", "other-file"));
    }

    private bool IsHere(Place place) => Files.DriveOf(place.Folder) == place.Drive;
    private static bool IsSame(Place one, Place other) => one.Drive == other.Drive && SameFolder(one.Folder, other.Folder);

    /// <summary>
    /// The backups in one folder. A backup counts when its description lies beside it, and that comes last. One of another program counts when its checksum lies beside it.
    /// Null when the folder may not be read.
    /// </summary>
    private SavedBackup[]? LookAt(string folder)
    {
        try
        {
            return [.. Directory.EnumerateFiles(folder, "*" + Description.BesideBackup("")).Select(beside => (File: beside[..^Description.BesideBackup("").Length], About: Description.Read(beside)))
                .Where(one => one.About is { Name.Length: > 0 } && File.Exists(one.File))
                .Select(one => new SavedBackup(Full(one.File), Files.Number(one.File), one.About!.Name, one.About.System, one.About.Release, one.About.Made, new FileInfo(one.File).Length, one.About.Bytes, one.About.Remark, one.About.Without ?? [],
                    Proof: Checksum.Of(one.File).From, IsForeign: one.About.Job.Length == 0)),
                .. Directory.EnumerateFiles(folder, "*" + Checksum.Beside("")).Select(beside => beside[..^Checksum.Beside("").Length])
                .Where(file => File.Exists(file) && Description.Read(Description.BesideBackup(file)) is not { Name.Length: > 0 } && CanBeBackup(file))
                .Select(file => new SavedBackup(Full(file), Files.Number(file), NameFrom(file), "", "", File.GetLastWriteTimeUtc(file), new FileInfo(file).Length, 0, "", [], Proof: Checksum.Of(file).From, IsForeign: true))];
        }
        catch (Exception error) when (error is DirectoryNotFoundException or FileNotFoundException) { return []; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A checksum can lie beside anything that was downloaded.</summary>
    private static bool CanBeBackup(string file)
    {
        try { return file.EndsWith(DiskEnding, StringComparison.OrdinalIgnoreCase) || file.Contains(".tar", StringComparison.OrdinalIgnoreCase) && Pack.IsArchive(file); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }
    private static SavedBackup[] Marked(IReadOnlyList<SavedBackup> seen, IReadOnlyList<SavedBackup> before) => [.. seen.Select(one => before.FirstOrDefault(was => was.File == one.File && was.Number == one.Number) is { } was ? one with { Damaged = was.Damaged, Checked = was.Checked } : one)];

    /// <summary>It holds what the app saw, and one choice. When it cannot be read, the folders come back with the next backups, so nobody is stopped by it.</summary>
    private Shelf ReadShelf()
    {
        try { if (JsonSerializer.Deserialize<Shelf>(File.ReadAllBytes(ShelfFile), PlanForm) is { Places: not null, Names: not null, Format: 1 } shelf) return shelf; }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or JsonException) { }
        return new Shelf(null, []);
    }

    /// <summary>Read, change and write it while no other program does. Without a change nothing is written.</summary>
    private Shelf ChangeShelf(Func<Shelf, Shelf> change)
    {
        FileStream? held;
        try { held = Alone("backups.lock"); }
        catch (Problem problem) when (problem.Facts.ContainsKey("own")) { return change(ReadShelf()); }
        using var alone = held;
        var now = ReadShelf();
        var next = change(now);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(next, PlanForm);
        if (!bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(now, PlanForm))) Files.Write(ShelfFile, bytes);
        return next;
    }
}
