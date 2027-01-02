using System.Reflection;
using System.Text.RegularExpressions;

namespace WslManager;

/// <summary>
/// Installs, checks, backs up, restores and removes Linux on this PC. It knows no window. An interface or a command line starts a job, listens to its progress and shows it.
/// </summary>
public sealed partial class Engine
{
    private readonly Dictionary<string, Job> open = [];
    /// <summary>The jobs on which this program works now. Their state here is newer than the one on the disk.</summary>
    private readonly HashSet<string> working = [];
    private readonly Lock gate = new();

    /// <param name="data">The folder with the notes of all jobs and the downloaded images. It lies beside the program.</param>
    public Engine(string data, IWsl wsl, Files? files = null, HttpClient? web = null)
    {
        (Data, Wsl, Files) = (data, wsl, files ?? new Files());
        web ??= new HttpClient { Timeout = TimeSpan.FromSeconds(100) };
        (Images, versions) = (new Images(this, web), new Versions(new Web(web)));
    }

    public string Data { get; }
    public IWsl Wsl { get; }
    public Files Files { get; }
    public Images Images { get; }
    private readonly Versions versions;
    internal string NotesFolder => Path.Combine(Data, "Jobs");
    /// <summary>How long a job waits before it tries the internet again.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(3);
    /// <summary>How long Linux may take for one short script, together with its start. After that it counts as one that does not answer.</summary>
    public TimeSpan LinuxPatience { get; init; } = TimeSpan.FromMinutes(3);
    /// <summary>For how many milliseconds Windows runs. Shutting down with a quick start doesn't begin it again, and neither does it install anything.</summary>
    public Func<long> Uptime { get; init; } = () => Environment.TickCount64;

    // ---- Starting a job. What cannot work is said here, before anything is written.

    /// <summary>A new Linux: only the system, ready to use. Developer tools are a job of their own. Its login has no password yet.</summary>
    /// <param name="right">Free: the login administers without being asked. Asks: it has to type a password, which the person chooses afterwards with <see cref="ChoosePassword"/>. There is no default here, because this opens something.</param>
    /// <param name="release">One of <see cref="Images.Releases"/>. Empty takes the recommended one.</param>
    public Job Install(Distro system, string name, string folder, string user, AdminRight right, bool makeDefault = false, string release = "")
    {
        if (release.Length > 0 && Images.Releases(system).All(one => one.Id != release)) throw new ArgumentException($"No such version: {system} {release}", nameof(release));
        CheckName(name);
        CheckLogin(user);
        CheckFree(name, folder);
        return Add("install", [("system", system.ToString()), ("name", name), ("folder", Full(folder)), .. On(folder), ("user", user), ("right", Word(right)), ("default", makeDefault ? "1" : ""), ("version", release)]);
    }

    // Every job that stops a Linux takes "seen": what the person saw running and said yes to. Without it nobody was asked, and then the job never stops a Linux that is in use.

    /// <summary>One file with everything that is on the disk of a Linux, read again before it counts. Other disks that are connected in it are not part of it, and the description names them.</summary>
    /// <param name="asDisk">The whole disk as a VHDX file instead of a packed archive.</param>
    public Job Backup(Target target, string folder, string remark = "", LinuxUse? seen = null, DateTime? time = null, bool asDisk = false)
    {
        var now = Known(target);
        return Add("backup", [.. Of(now), .. Yes(seen), ("file", BackupFile(target.Name, folder, time, asDisk ? DiskEnding : BackupEnding)), .. On(folder), ("remark", remark), .. asDisk ? ((string, string)[])[("as", "disk")] : []]);
    }

    /// <summary>A Linux from a backup, beside everything that is there.</summary>
    /// <param name="isTrusted">The person said yes to a file without a checksum, or to one that somebody else made. Without that it is refused.</param>
    public Job Restore(string backup, string name, string folder, bool isTrusted = false)
    {
        CheckName(name);
        CheckFree(name, folder);
        return Add("restore", [("backup", Full(backup)), .. Trusted(backup, isTrusted), ("name", name), ("folder", Full(folder)), .. On(folder)]);
    }

    /// <summary>
    /// A Linux becomes as it was in a backup. Today's state is saved first. The old state is made beside the present one and started once. Only then they change places.
    /// </summary>
    /// <param name="folder">Where the restored one lives from then on. It has to be another folder than now.</param>
    public Job GoBack(Target target, string backup, string folder, string backupFolder, LinuxUse? seen = null, DateTime? time = null, bool isTrusted = false)
    {
        var now = Known(target);
        CheckFree("", folder);
        return Add("go-back", [.. Of(now), .. Yes(seen), ("disk", now.DiskFile), ("backup", Full(backup)), .. Trusted(backup, isTrusted), ("newFolder", Full(folder)), .. On(folder), ("file", BackupFile(target.Name, backupFolder, time)), .. On(backupFolder), ("remark", "Before going back")]);
    }

    /// <summary>Its disk gets another folder, also on another drive.</summary>
    /// <param name="keepsRights">Who may open the folder in Windows stays as it is. Otherwise the new place decides.</param>
    public Job Move(Target target, string folder, LinuxUse? seen = null, bool keepsRights = false)
    {
        var now = Known(target);
        CheckFree("", folder);
        return Add("move", [.. Of(now), .. Yes(seen), ("newFolder", Full(folder)), .. On(folder), ("disk", now.DiskFile), ("drive", Files.IsSameDrive(now.Folder, folder) ? "same" : "other"), .. keepsRights ? ((string, string)[])[("rights", "keep")] : []]);
    }

    /// <summary>A second Linux with the same files. It has the same logins, passwords and keys.</summary>
    /// <param name="keepsRights">Who may open the folder in Windows stays as in the folder of the first one. Otherwise the new place decides.</param>
    public Job Copy(Target target, string name, string folder, LinuxUse? seen = null, bool keepsRights = false)
    {
        var now = Known(target);
        CheckName(name);
        CheckFree(name, folder);
        return Add("copy", [.. Of(now), .. Yes(seen), ("newName", name), ("newFolder", Full(folder)), .. On(folder), ("disk", now.DiskFile), ("uid", now.Uid.ToString()), .. keepsRights ? ((string, string)[])[("rights", "keep")] : []]);
    }

    /// <summary>Give the space that Linux does not use any more back to Windows.</summary>
    /// <param name="clean">Delete the packages that were loaded for installations before. They can be loaded again.</param>
    public Job Shrink(Target target, bool clean, LinuxUse? seen = null)
    {
        var now = Known(target);
        return Add("shrink", [.. Of(now), .. Yes(seen), ("clean", clean ? "1" : "")]);
    }

    /// <summary>Delete a Linux and its disk for good.</summary>
    /// <param name="typed">The name as the person typed it.</param>
    public Job Remove(Target target, string typed, LinuxUse? seen = null)
    {
        var now = Known(target, isAnyone: true);
        if (!string.Equals(typed.Trim(), target.Name, StringComparison.OrdinalIgnoreCase)) throw new Problem(Problem.NameWrong, "", ("name", target.Name));
        return Add("remove", [.. Of(now), .. Yes(seen), ("disk", now.DiskFile)]);
    }

    // ---- Going on

    /// <summary>Jobs that are not finished, also from before the last start of the program. Nothing goes on by itself.</summary>
    public IReadOnlyList<Job> Unfinished(Action<string, Exception>? wrong = null)
    {
        lock (gate)
        {
            // Another program can work on the same notes, for example the backups by themselves beside the window. What it changed counts here too.
            foreach (var note in Note.Read(NotesFolder, wrong))
                if (!open.TryGetValue(note.Id, out var known) ? note.State is not (JobState.Done or JobState.GivenUp) : !working.Contains(note.Id) && known.Note.Changed != note.Changed) open[note.Id] = Make(note);
            return [.. open.Values.Where(job => job.Note.State is not (JobState.Done or JobState.GivenUp))];
        }
    }

    /// <summary>
    /// Entries of the list that only a job needs for now: a new Linux until it is ready, and the one from before after going back until it is gone.
    /// An interface leaves them out, because nobody should open or remove them.
    /// </summary>
    public IReadOnlySet<Guid> Unready() => Unfinished().OfType<LinuxJob>().Select(job => job.Unready).OfType<Linux>().Select(linux => linux.Id).ToHashSet();

    /// <summary>
    /// The list of Windows with the names that a person knows. While two change places, and after a cut in the middle of it, one can still have the name that only the job gave it.
    /// Its backups and its plan are found under the name of the person too.
    /// </summary>
    private IReadOnlyList<Linux> Listed()
    {
        var called = Unfinished().OfType<LinuxJob>().Select(job => job.Called).OfType<(Guid Linux, string Name)>().ToDictionary(one => one.Linux, one => one.Name);
        return called.Count == 0 ? Wsl.List() : [.. Wsl.List().Select(linux => called.TryGetValue(linux.Id, out string? name) ? linux with { Name = name } : linux)];
    }

    /// <summary>Start a job, or go on with it. It ends in the state of its note and throws only for a mistake of the program.</summary>
    public async Task Run(Job job, CancellationToken stop = default)
    {
        NotReplaced(job);
        using var hold = Hold(job);
        try
        {
            if (job.Note.State == JobState.GivingUp) await job.GiveUp(stop).ConfigureAwait(false);
            else await job.Run(stop).ConfigureAwait(false);
        }
        finally { lock (gate) working.Remove(job.Note.Id); }
    }

    /// <summary>Take back what a job made. Afterwards everything is as before.</summary>
    public async Task GiveUp(Job job, CancellationToken stop = default)
    {
        using var hold = Hold(job);
        try { await job.GiveUp(stop).ConfigureAwait(false); }
        finally { lock (gate) working.Remove(job.Note.Id); }
    }

    private Job Add(string kind, IEnumerable<(string Name, string Value)> plan)
    {
        // A backup can lie on the drive of its Linux. Then the same drive is named twice.
        var values = plan.DistinctBy(value => value.Name).ToDictionary(value => value.Name, value => value.Value);
        NotBusy(values.GetValueOrDefault("id"), values.GetValueOrDefault("name"));
        var note = new Note { Id = $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}", Kind = kind, Plan = values };
        try { note.Save(Files, NotesFolder); }
        catch (Exception error) when (NoRoomHere(error) is { } closed) { throw closed; }
        var job = Make(note);
        lock (gate) open[note.Id] = job;
        return job;
    }

    private Job Make(Note note) => note.Kind switch
    {
        "install" => new Install(this, note),
        "backup" => new Backup(this, note),
        "restore" => new Restore(this, note),
        "go-back" => new GoBack(this, note),
        "check-backup" => new CheckBackup(this, note),
        "try-backup" => new TryBackupJob(this, note),
        "copy-backup" => new CopyBackup(this, note),
        "remove" => new Remove(this, note),
        "move" => new Move(this, note),
        "copy" => new Copy(this, note),
        "rename" => new Rename(this, note),
        "shrink" => new Shrink(this, note),
        "use-disk" => new UseDisk(this, note),
        "take-off" => new TakeOff(this, note),
        "wsl-update" or "wsl-repair" or "wsl-install" => new WslUpdate(this, note),
        "wsl-network" => new WslNetwork(this, note),
        "wsl-save" => new SaveInstaller(this, note),
        "tools" or "tool" or "setup" => new AddTools(this, note),
        "android" or "browser-tests" => new AddExtra(this, note),
        "update" => new UpdateLinux(this, note),
        "rebuild" => new Rebuild(this, note),
        "repair" => new RepairLinux(this, note),
        "convert" => new ConvertLinux(this, note),
        "add-disk" => new AddDisk(this, note),
        "bring-disk" => new BringDisk(this, note),
        "take-out" => note["id"].Length > 0 ? new PutBack(this, note) : new TakeOut(this, note),
        _ => throw new InvalidDataException("Unknown job " + note.Kind)
    };

    /// <summary>One job for each Linux, also when it waits for the person.</summary>
    private void NotBusy(string? id, string? name)
    {
        if (Unfinished().FirstOrDefault(job => job.Note["id"].Length > 0 && job.Note["id"] == id || string.Equals(job.Note["name"], name, StringComparison.OrdinalIgnoreCase)) is { } busy)
            throw Busy(busy);
    }

    /// <summary>A failed job can have made room for a newer one while its page was still open. It can be tried again, but not beside that one.</summary>
    private void NotReplaced(Job job)
    {
        Unfinished();
        lock (gate) if (open.GetValueOrDefault(job.Note.Id)?.Note.State != JobState.GivenUp) return;
        NotBusy(job.Note["id"], job.Note["name"]);
    }

    /// <summary>What another job keeps. "waits" says that nobody works on it: it was cut off or failed, and the person continues it or leaves it first. A backup by itself goes on by itself.</summary>
    internal Problem Busy(Job job) => new(Problem.TargetBusy, "", ("job", job.Note.Id), ("kind", job.Note.Kind), ("name", job.Note["name"]), ("waits", job.Note["due"].Length > 0 || IsHeld(job) ? "" : "yes"), ("saves", IsSaving(job) ? "1" : ""));

    /// <summary>Every Linux of which a backup by itself is being written now, by this program or by the one without a window. WSL starts none of them until the file is written. The check afterwards needs only the file.</summary>
    public IReadOnlySet<Guid> SavedNow() => Unfinished().Where(IsSaving).Select(job => Guid.Parse(job.Note["id"])).ToHashSet();

    /// <summary>It only looks whether the lock is there and never opens it. Whoever is about to begin would find it taken, and the backup would wait for the next hour.</summary>
    private bool IsSaving(Job job)
    {
        if (job.Note["due"].Length == 0 || job.Note.State == JobState.GivingUp || job.Note.Facts.GetValueOrDefault("file.bytes", "").Length > 0) return false;
        lock (gate) if (working.Contains(job.Note.Id)) return true;
        return File.Exists(Path.Combine(NotesFolder, job.Note.Id + ".lock"));
    }

    /// <summary>WSL starts no Linux while it saves, moves or makes it. That says nothing about the Linux itself, and it ends by itself.</summary>
    private Problem Locked(Guid id, Problem said) => Unfinished().FirstOrDefault(job => job.Note["id"] == id.ToString()) is { } job ? Busy(job)
        : new Problem(Problem.TargetBusy, said.Detail, ("name", Wsl.List().FirstOrDefault(linux => linux.Id == id)?.Name ?? ""));

    /// <summary>This program or another one works on the job now.</summary>
    private bool IsHeld(Job job)
    {
        lock (gate) if (working.Contains(job.Note.Id)) return true;
        string held = Path.Combine(NotesFolder, job.Note.Id + ".lock");
        try { using var _ = new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None); return false; }
        catch (FileNotFoundException) { return false; }
        catch (IOException) { return true; }
    }

    /// <summary>Run a short script in Linux. The engine never waits for ever: a Linux that says nothing for too long is a problem with a way out.</summary>
    /// <param name="shorter">For something that a healthy Linux says at once.</param>
    internal async Task<string> Ask(Guid id, string user, string script, IReadOnlyList<string> values, CancellationToken stop, TimeSpan? shorter = null)
    {
        var patience = shorter < LinuxPatience ? shorter.Value : LinuxPatience;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(patience);
        try { return await Wsl.Say(id, user, script, values, limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new Problem(Problem.NoAnswer, "", ("seconds", patience.TotalSeconds.ToString("0"))); }
        catch (Problem problem) when (problem.Facts.GetValueOrDefault("code", "").EndsWith("E_ILLEGAL_STATE_CHANGE", StringComparison.OrdinalIgnoreCase)) { throw Locked(id, problem); }
    }

    /// <summary>Only one program works on a job. The lock ends with the program, also when that crashes.</summary>
    private FileStream Hold(Job job)
    {
        Directory.CreateDirectory(NotesFolder);
        try
        {
            var hold = new FileStream(Path.Combine(NotesFolder, job.Note.Id + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            lock (gate) working.Add(job.Note.Id);
            return hold;
        }
        catch (IOException) { throw Busy(job); }
    }

    // ---- Rules for names and folders

    /// <summary>The drive that the person chose. Without one the first step says so.</summary>
    private (string, string)[] On(string folder) => Files.DriveOf(folder) is { Length: > 0 } drive ? [(LinuxJob.On(folder), drive)] : [];
    /// <summary>The Linux to which the person says yes, with its drive and the numbers of its files. What has another number later is not what they meant.</summary>
    private (string, string)[] Of(Linux now) => [("id", now.Id.ToString()), ("name", now.Name), ("folder", now.Folder), (LinuxJob.On(now.Folder), Files.DriveOf(now.Folder)),
        .. LinuxJob.Belongs(now.DiskFile).Select(name => Path.Combine(now.Folder, name)).Select(path => (LinuxJob.Is(path), Files.Number(path))).Where(file => file.Item2.Length > 0)];
    private static (string, string)[] Yes(LinuxUse? seen) => seen is null ? [] : [("asked", "1"), ("yes", seen.Yes)];
    /// <param name="isAnyone">Also one that belongs to another program. Its program keeps its place and its files, so it can only be looked at, or removed when the program has left it behind.</param>
    private Linux Known(Target target, bool isAnyone = false, int generation = 2)
    {
        var now = Wsl.List().FirstOrDefault(linux => linux.Id == target.Id);
        if (now is null || now.Name != target.Name || !SameFolder(now.Folder, target.Folder)) throw new Problem(Problem.TargetChanged, "", ("name", target.Name));
        if (!isAnyone && Owner(now) is { Length: > 0 } owner) throw new Problem(Problem.BelongsTo, "", ("name", target.Name), ("owner", owner));
        // The first generation has a folder of files in place of a disk. Windows converts it with a command of its own.
        if (now.Generation != generation) throw new Problem(now.Generation == 1 ? Problem.FirstGeneration : Problem.TargetChanged, "", ("name", target.Name));
        return now;
    }
    /// <summary>The name is free, or the disk already has it.</summary>
    internal void CheckName(string name, string disk)
    {
        if (Wsl.List().FirstOrDefault(linux => string.Equals(linux.Name, name, StringComparison.OrdinalIgnoreCase) && !string.Equals(linux.Disk, disk, StringComparison.OrdinalIgnoreCase)) is { } taken) throw new Problem(Problem.NameTaken, "", ("name", taken.Name));
    }
    private static void CheckName(string name)
    {
        if (!LinuxName().IsMatch(name)) throw new Problem(Problem.NameWrong, "", ("name", name));
    }
    internal void CheckFree(string name, string folder)
    {
        var all = Wsl.List();
        if (all.FirstOrDefault(linux => string.Equals(linux.Name, name, StringComparison.OrdinalIgnoreCase)) is { } taken) throw new Problem(Problem.NameTaken, "", ("name", taken.Name));
        if (Near(all, folder) is { } near) throw new Problem(Problem.FolderUsed, "", ("folder", folder), ("name", near.Name));
        if (IsFilled(folder)) throw new Problem(Problem.FolderUsed, "", ("folder", folder));
    }
    private static Linux? Near(IEnumerable<Linux> all, string folder) => all.FirstOrDefault(linux => Inside(linux.Folder, folder) || Inside(folder, linux.Folder));
    private static bool IsFilled(string folder) => File.Exists(folder) || Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any();

    /// <summary>
    /// A folder for the disk of a Linux: the wanted one, or the same with the next number when something is there. A folder can be called like another Linux than the one in it,
    /// for example after going back to a backup, and a disk that nobody uses any more can still lie there. When none is free it is the wanted one, and the work says why it can't be used.
    /// </summary>
    public string FreeFolder(string wanted)
    {
        var all = Wsl.List();
        return Enumerable.Range(2, 98).Select(number => $"{Unnumbered(wanted)}-{number}").Prepend(wanted).FirstOrDefault(folder => Near(all, folder) is null && !IsFilled(folder)) ?? wanted;
    }
    /// <summary>"Shop" for "Shop-2".</summary>
    public static string Unnumbered(string folder) => Numbered().Replace(folder, "");

    /// <summary>One folder lies in the other, or both are the same. Removing one Linux could then take the other with it.</summary>
    private static bool Inside(string folder, string outer) => (Full(folder) + Path.DirectorySeparatorChar).StartsWith(Full(outer) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    public static bool SameFolder(string one, string other) => string.Equals(Full(one), Full(other), StringComparison.OrdinalIgnoreCase);
    internal static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path));

    private static string BackupFile(string name, string folder, DateTime? time, string ending = BackupEnding) => Path.Combine(Full(folder), $"{name}-{time ?? DateTime.Now:yyyyMMdd-HHmmss}{ending}");

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}\z")] private static partial Regex LinuxName();
    [GeneratedRegex(@"^[a-z_][a-z0-9_-]{0,31}\z")] private static partial Regex UserName();
    [GeneratedRegex(@"-\d{1,2}\z")] private static partial Regex Numbered();

    /// <summary>A script for Linux, with what all of them share before it.</summary>
    internal static string Script(string name) => Text("common.sh") + Text(name);
    /// <summary>A script alone.</summary>
    internal static string Text(string name)
    {
        using var file = Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
        using var reader = new StreamReader(file);
        return reader.ReadToEnd().Replace("\r\n", "\n");
    }
}
