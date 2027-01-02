namespace WslManager;

/// <summary>The steps that several jobs share: make a Linux, save one, remove one.</summary>
internal abstract class LinuxJob(Engine engine, Note note) : Job(engine, note)
{
    protected Target Old => new(Guid.Parse(this["id"]), this["name"], this["folder"]);
    /// <summary>The entry of the list that only this job needs for now.</summary>
    internal virtual Linux? Unready => null;
    /// <summary>A Linux that still has the name of the job, though it already stands for this one of the person.</summary>
    internal virtual (Guid Linux, string Name)? Called => null;

    // ---- A folder is of this job only on its own drive.
    // The job can go on after days, and then another stick can have the letter, with the same folders on it. So the drive is written down before anything is made,
    // and nothing is written or deleted on another one. What stays behind on a drive that is gone is told as "left".

    internal static string On(string folder) => "on " + Engine.Full(folder);
    private bool IsHere(string folder) => this[On(folder)] is { Length: > 0 } drive && Files.DriveOf(folder) == drive;
    protected void NeedDrive(string folder) { if (!IsHere(folder)) throw Gone(folder); }

    /// <summary>A drive that is away and another drive with the same letter need different things from the person.</summary>
    protected Problem Gone(string folder) => new(Problem.DriveGone, "", ("folder", folder), ("now", Files.DriveOf(folder) is { Length: > 0 } ? "other-drive" : "away"));

    /// <summary>The new Linux and the backup are on their drives. Without the first the entry could lead to the disk of somebody else, and that must not even be started.</summary>
    protected override void BeforeGoingOn()
    {
        string folder = this["newFolder"] is { Length: > 0 } other ? other : this["folder"];
        if (this["reserved"] == "1" && this[On(folder)].Length > 0) NeedDrive(folder);
        if (this["file.bytes"].Length > 0) NeedDrive(BackupFolder);
        // The new one has its place, and the person may have worked in it since. When its disk is not there now, nothing is made again in its stead.
        if (this["took"] == "1" && (ById("made") ?? ById("id")) is { } now && this[Is(now.Disk)].Length > 0 && !IsOurs(now.Disk))
            throw File.Exists(now.Disk) ? new Problem(Problem.TargetChanged, "", ("name", now.Name), ("file", now.Disk), ("now", "other-disk")) : new Problem(Problem.DiskMissing, "", ("file", now.Disk));
    }
    private string BackupFolder => Path.GetDirectoryName(this["file"])!;

    /// <summary>From here on, what is in this folder is of this job.</summary>
    protected void Reserve(string name, string folder)
    {
        Engine.CheckFree(name, folder);
        Learn(On(folder), Files.DriveOf(folder));
        NeedDrive(folder);
        Learn("reserved", "1");
    }

    // ---- A file is of this job only when it has the number that was written down for it. A name proves nothing, not even on the right drive.

    internal static string Is(string path) => "file " + Engine.Full(path);

    /// <summary>A Linux that is gone gets no more backups by itself. Those that are there stay.</summary>
    protected Step EndOfPlan() => new("plan", _ => { Engine.EndPlan(Old.Id); return Task.CompletedTask; }, _ => Task.FromResult(!Engine.HasPlan(Old.Id)));

    /// <summary>Unfinished files have the ID of the job in their name, so nobody else has one like it.</summary>
    protected string Half(string path) => $"{path}.{Note.Id}{Files.Unfinished}";

    /// <summary>The number of a file when it is of this job, otherwise nothing.</summary>
    private string Ours(string path)
    {
        string now = Files.Number(path);
        // WSL draws its picture for the Start menu anew whenever it wants, and it holds nothing of the person.
        return now == this[Is(path)] || path.EndsWith("." + Note.Id + Files.Unfinished, StringComparison.Ordinal) || Path.GetFileName(path) == Picture ? now : "";
    }
    protected bool IsOurs(string path) => Ours(path).Length > 0;

    /// <summary>How large a file of this job is under its name, or under the unfinished one. -1 when it is not there, or when another one is there.</summary>
    private long Size(string path) => (File.Exists(path) ? path : Half(path)) is var one && IsOurs(one) ? new FileInfo(one).Length : -1;

    public override long Kept => Note.Kind is "backup" or "copy-backup" && this["file"] is { Length: > 0 } file && IsOurs(Half(file)) ? new FileInfo(Half(file)).Length : 0;

    /// <summary>WSL makes the disk in a folder that was empty, and says nothing about it. So its number is written down as soon as it is there, and until then the moment of the last look.</summary>
    protected void Recognise(string disk)
    {
        if (this[Is(disk)].Length > 0) return;
        if (Files.Number(disk) is { Length: > 0 } number) Learn(Is(disk), number);
        else Learn("looked.at", DateTime.UtcNow.Ticks.ToString());
    }

    /// <summary>The power went between two looks, and in just that moment WSL had made the disk. A file from another moment is not taken for it.</summary>
    protected void RecogniseLate(string disk)
    {
        if (this[Is(disk)].Length > 0 || !File.Exists(disk) || !long.TryParse(this["looked.at"], out long ticks)) return;
        // A PC that lost its power needs longer than this to start, and after a crash of this program WSL still has its disk open. So nobody can have exchanged it.
        var after = Files.Made(disk) - new DateTime(ticks, DateTimeKind.Utc);
        // Simple file systems round to two seconds.
        if (after > TimeSpan.FromSeconds(-2) && after < TimeSpan.FromSeconds(5)) Learn(Is(disk), Files.Number(disk));
    }

    /// <summary>Delete a file of this job. One of somebody else under the same name stays.</summary>
    protected void Drop(string path)
    {
        if (Ours(path) is { Length: > 0 } number) Files.Delete(path, number);
    }

    /// <summary>The Linux of the plan as it is now, and its disk is still the one that the person said yes to.</summary>
    protected Linux SameDisk(Target target)
    {
        var now = Same(target);
        if (this[Is(now.Disk)].Length > 0 && File.Exists(now.Disk) && !IsOurs(now.Disk)) throw new Problem(Problem.TargetChanged, "", ("name", now.Name), ("file", now.Disk), ("now", "other-disk"));
        return now;
    }

    /// <summary>Write a small file into a folder of the person. It takes only the place of one of this job.</summary>
    protected void Put(string path, byte[] content)
    {
        string half = Half(path);
        NeedName(path, true);
        Drop(half);
        using (var file = Files.Begin(half))
        {
            file.Write(content);
            file.Flush(true);
        }
        Drop(path);
        Name(half, path);
    }

    /// <summary>Give a file its name, or its new folder. The number is written down first, so it is recognised after a cut in between.</summary>
    protected void Name(string from, string to)
    {
        string number = Ours(from);
        if (number.Length == 0) throw new Problem(Problem.TargetChanged, "", ("file", from), ("now", "other-file"));
        NeedName(to, false);
        Learn(Is(to), number);
        Files.Rename(from, number, to);
    }
    private void NeedName(string path, bool orOurs)
    {
        if (Path.Exists(path) && !(orOurs && IsOurs(path))) throw new Problem(Problem.FolderUsed, "", ("folder", Path.GetDirectoryName(path)!), ("file", path));
    }

    /// <summary>WSL itself, with the part of Windows that it needs. On a new PC Windows asks for permission and has to restart, and then the job goes on here.</summary>
    /// <param name="first">What would make all of it useless is looked at before anybody restarts Windows for it.</param>
    protected Step HaveWsl(Action? first = null) => new("wsl", async stop =>
    {
        first?.Invoke();
        if (!await HasWsl(stop).ConfigureAwait(false)) await Engine.GetWsl(stop).ConfigureAwait(false);
    }, HasWsl, CanStop: false);
    private async Task<bool> HasWsl(CancellationToken stop) => Wsl.HasPlatform && await Wsl.Version(stop).ConfigureAwait(false) is { } version && version >= Images.LeastWsl;

    // ---- A new system from its publisher

    protected Step Download(Distro system, string version = "") => new("download", async stop =>
    {
        Engine.Images.Clean();
        var image = await Engine.Images.Get(this, system, version, Learn, (done, total) => Report("download", done, total), stop).ConfigureAwait(false);
        Learn("image", image);
    }, _ => Task.FromResult(this["image"].Length > 0 && File.Exists(this["image"])), () => File.Exists(this["image"]));

    protected Step Prepare(string user, string right) => new("prepare", async stop =>
    {
        var made = ById("made")!;
        string said = await Engine.Ask(made.Id, "root", Engine.Script("first.sh"), [user, right], stop).ConfigureAwait(false);
        if (!said.Contains("ready ")) throw new Problem(Problem.LinuxFailed, said);
        await Wsl.SkipFirstQuestions(made.Id, stop).ConfigureAwait(false);
        // The login and the settings count from the next start.
        await Wsl.Stop(made.Name, stop).ConfigureAwait(false);
        Learn("prepared", "1");
    }, _ => Task.FromResult(this["prepared"] == "1"));

    // ---- Make a Linux. "name" and "folder" were free when the job began, and that was written down before anything was made.
    // Later, what stands there under both is of this job. A Linux of somebody else is never taken for it.

    protected Linux? Made(string name, string folder) => ById("made") ?? Wsl.List().FirstOrDefault(linux => string.Equals(linux.Name, name, StringComparison.OrdinalIgnoreCase) && (Engine.SameFolder(linux.Folder, folder) || Engine.SameFolder(linux.Folder, Aside)));
    private bool IsMine(Linux linux, string folder) => this["reserved"] == "1" && (this["made"] == linux.Id.ToString() || linux.State != LinuxState.Ready || !File.Exists(linux.Disk) || Description.Read(Path.Combine(folder, Description.BesideDisk))?.Job == Note.Id);

    protected Step Create(string id, string name, string folder, Func<Description> about, Func<Action, CancellationToken, Task> make, Func<bool>? whole = null) => new(id,
        async stop =>
        {
            await Clear(name, folder, stop).ConfigureAwait(false);
            Reserve(name, folder);
            Put(Path.Combine(folder, Description.BesideDisk), about().Bytes8());
            string disk = Path.Combine(folder, "ext4.vhdx");
            Learn(Is(disk), "");
            Recognise(disk);
            await make(() => Recognise(disk), stop).ConfigureAwait(false);
        },
        _ =>
        {
            var made = Made(name, folder);
            if (made is not null && IsHere(folder)) RecogniseLate(made.Disk);
            bool there = made is { State: LinuxState.Ready } && IsHere(folder) && IsOurs(made.Disk) && IsMine(made, folder) && whole?.Invoke() != false;
            if (there) Learn("made", made!.Id.ToString());
            return Task.FromResult(there);
        },
        () => ById("made") is { State: LinuxState.Ready } made && IsHere(folder) && IsOurs(made.Disk));

    /// <summary>Take away what this job made, whole or half. It does nothing when nothing is there.</summary>
    protected async Task Clear(string name, string folder, CancellationToken stop, string disk = "ext4.vhdx")
    {
        if (this["reserved"] != "1") return;
        if (IsHere(folder)) RecogniseLate(Path.Combine(folder, disk));
        if (Made(name, folder) is { } half)
        {
            // On another drive nothing can say whose it is. The right one tells.
            if (!IsMine(half, folder)) throw IsHere(folder) ? new Problem(Problem.NameTaken, "", ("name", half.Name)) : Gone(folder);
            await Erase(half, stop).ConfigureAwait(false);
        }
        Learn("made", "");
        Tidy(folder, disk);
    }

    /// <summary>Remove a Linux from the list, together with the disk that its entry leads to.</summary>
    protected Task Unlist(Linux gone, CancellationToken stop) => IsGoing(gone, () => Wsl.Unregister(gone.Name, stop), stop);

    /// <summary>
    /// After a creation that failed, WSL removes the half one itself. It says to every command that there is none while the list still has it, so this waits until the list is right.
    /// True when WSL took it away, so nothing more is to do for its entry.
    /// </summary>
    private async Task<bool> IsGoing(Linux gone, Func<Task> command, CancellationToken stop)
    {
        try { await command().ConfigureAwait(false); return false; }
        catch (Problem problem) when (problem.Code == Problem.TargetChanged)
        {
            // It tries again and again to delete the half disk, and a slow PC took 20 seconds. One that is ready in the list is no half one, so WSL is not at work on it.
            try
            {
                for (int look = 0; Wsl.List().FirstOrDefault(linux => linux.Id == gone.Id) is { } now; look++)
                {
                    if (look == (now.State == LinuxState.Ready ? 50 : 2000)) throw;
                    if (look == 5) Wait("wsl");
                    await Task.Delay(Engine.Patience / 10, stop).ConfigureAwait(false);
                }
            }
            finally { Wait(""); }
            return true;
        }
    }

    /// <summary>
    /// Take a Linux off the list together with its disk. While WSL has the disk open nobody can exchange it and only WSL can let go of it, so its own command deletes it then.
    /// Otherwise the entry leads to an empty folder first, so that the command finds nothing, and the disk goes through the opening in which it was recognised.
    /// A disk that is not the one of this job stays where it is.
    /// </summary>
    protected async Task Erase(Linux gone, CancellationToken stop)
    {
        if (await IsGoing(gone, () => Wsl.Stop(gone.Name, stop), stop).ConfigureAwait(false)) { LetGo(); Tidy(Aside, gone.DiskFile); return; }
        if (!Engine.SameFolder(gone.Folder, Aside) && !(own is null && IsHere(gone.Folder) && IsOurs(gone.Disk) && IsHeld(gone.Disk))) await LeadAway(gone, stop).ConfigureAwait(false);
        // From here on nobody can start it any more, so its disk can be let go.
        LetGo();
        await Unlist(gone, stop).ConfigureAwait(false);
        Tidy(Aside, gone.DiskFile);
    }

    private bool IsHeld(string disk)
    {
        using var free = Files.Own(disk);
        return free is null;
    }

    /// <summary>Everything in the folder of a Linux that belongs to it: its disk, our description, and the picture that WSL makes for the Start menu. Anything else is of the person.</summary>
    internal static string[] Belongs(string disk) => [disk, Description.BesideDisk, Picture];
    private const string Picture = "shortcut.ico";

    /// <summary>Delete what belongs to a Linux that is not there any more, and the folder when nothing else is in it.</summary>
    protected void Tidy(string folder, string disk)
    {
        if (!IsHere(folder))
        {
            if (this[On(folder)].Length > 0) Learn("left", folder);
            return;
        }
        if (!Directory.Exists(folder)) return;
        foreach (string path in Names(folder, disk)) Drop(path);
        Files.DeleteEmpty(folder);
        // Something else has one of these names. It is of the person.
        if (Belongs(disk).Any(name => File.Exists(Path.Combine(folder, name)))) Learn("left", folder);
    }

    /// <summary>Nothing of it is there any more. A folder with other files stays.</summary>
    protected bool IsTidy(string folder, string disk) => !IsHere(folder) || !Directory.Exists(folder) || Directory.EnumerateFileSystemEntries(folder).Any() && !Names(folder, disk).Any(IsOurs);

    /// <summary>The names under which this job has files in this folder, finished or not.</summary>
    private IEnumerable<string> Names(string folder, string disk) => Belongs(disk).Select(name => Path.Combine(folder, name)).SelectMany(path => (string[])[Half(path), path]);

    private static string[] Others(string folder, string disk) => [.. Directory.EnumerateFileSystemEntries(folder).Select(path => Path.GetFileName(path)!).Where(name => !Belongs(disk).Contains(name, StringComparer.OrdinalIgnoreCase))];

    /// <summary>It starts, and the login is the right one.</summary>
    protected Step Try(string id, Func<string> user) => new(id,
        async stop =>
        {
            await Starts(ById("made") ?? throw new Problem(Problem.TargetChanged, "", ("now", "gone")), user(), stop).ConfigureAwait(false);
            Learn("tried." + id, "1");
        },
        _ => Task.FromResult(this["tried." + id] == "1"));

    /// <summary>The first login of every Linux has this number. It counts when nothing else says who logs in.</summary>
    protected const string FirstLogin = "#1000";

    /// <summary>Give the Linux that was made the login that opens it, and remember its name. When Linux names one itself, a number changes nothing.</summary>
    /// <param name="who">A name, or # and the number from the list of Windows.</param>
    protected Step Login(Func<string> who) => new("login", async stop =>
    {
        var made = ById("made")!;
        string said;
        try { said = await Engine.Ask(made.Id, "root", Engine.Script("login.sh"), [who()], stop).ConfigureAwait(false); }
        // A Linux in which nobody but the administrator exists.
        catch (Problem problem) when (who() == FirstLogin && problem.Code == Problem.LinuxFailed && problem.Detail.Contains("missing user", StringComparison.Ordinal)) { said = "ready 0 root"; }
        if (said.Split('\n').FirstOrDefault(line => line.StartsWith("ready ", StringComparison.Ordinal))?.Split(' ') is not [_, _, var user]) throw new Problem(Problem.LinuxFailed, said);
        await Wsl.Stop(made.Name, stop).ConfigureAwait(false);
        Learn("login", user);
    }, _ => Task.FromResult(this["login"].Length > 0));

    protected async Task Starts(Linux linux, string user, CancellationToken stop)
    {
        string who = (await Engine.Ask(linux.Id, "", "id -un", [], stop).ConfigureAwait(false)).Trim();
        if (user.Length > 0 && who != user) throw new Problem(Problem.LinuxFailed, "The login is " + who, ("user", user));
    }

    // ---- Stop a Linux without taking anything from the person

    /// <summary>
    /// Stop it, unless something runs in it that the person has not seen. What was started since the yes is new, so the job asks again and leaves everything running.
    /// Without a yes nobody was asked, for example for a backup by itself. Then an open window is enough to wait.
    /// </summary>
    protected Task<LinuxUse?> Close(Linux now, CancellationToken stop) => Engine.Close(now, this["asked"] == "1" ? this["yes"] : null, stop);

    // ---- Have the disk of a stopped Linux alone

    private FileStream? own;

    /// <summary>
    /// The disk alone, until <see cref="LetGo"/>. WSL keeps the disk of a Linux that is stopped or was saved until its whole machine ends, and that would close
    /// everything else that runs. Only one command gives back a single disk: the one that makes it smaller. It also leaves less to copy.
    /// </summary>
    protected async Task<FileStream> Own(Linux now, CancellationToken stop)
    {
        if (own is not null) return own;
        if (!File.Exists(now.Disk)) throw new Problem(Problem.DiskMissing, "", ("file", now.Disk));
        await Close(now, stop).ConfigureAwait(false);
        return await Hold(now, stop).ConfigureAwait(false);
    }

    /// <summary>A disk that no Linux of the list uses, alone until <see cref="LetGo"/>. It can still be connected in Windows or in another program.</summary>
    protected FileStream Own(string file) => TakeAlone(file) ? own! : throw new Problem(Problem.DiskInUse, "", ("file", file));

    /// <summary>Open a disk for this job alone. The one that is open has to be the one that was meant, whatever stood under its name a moment ago.</summary>
    /// <returns>False while somebody else has it.</returns>
    private bool TakeAlone(string file)
    {
        own ??= Files.Own(file);
        if (own is null) return false;
        if (this[Is(file)] is not { Length: > 0 } number || Files.Number(own) == number) return true;
        LetGo();
        throw new Problem(Problem.TargetChanged, "", ("file", file), ("now", "other-disk"));
    }

    private async Task<FileStream> Hold(Linux now, CancellationToken stop)
    {
        if (TakeAlone(now.Disk)) return own!;
        // WSL gives the disk back before it makes the file smaller. So a disk that cannot be made smaller is free as well, and only that counts here.
        Problem? refused = null;
        try { await Wsl.Shrink(now.Name, stop).ConfigureAwait(false); }
        catch (Problem problem) when (problem.Code != Problem.StoppedOutside) { refused = problem; }
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); !TakeAlone(now.Disk); await Task.Delay(100, stop).ConfigureAwait(false))
            if (clock.Elapsed > Engine.Patience || !await IsStopped(now.Id, stop).ConfigureAwait(false))
                // It was free a moment ago, so somebody has opened this Linux.
                throw refused ?? new Problem(Problem.ChangedMeanwhile, "", ("name", now.Name));
        return own!;
    }

    protected void LetGo()
    {
        own?.Dispose();
        own = null;
    }
    protected override void Leave() => LetGo();

    /// <summary>
    /// What was saved or copied is still everything. When somebody has opened this Linux since, there is new work in it that the backup or the copy does not hold.
    /// Then these steps are done again, because the old one is removed at the end. When WSL is removing it already, there is nothing to compare any more.
    /// </summary>
    private bool IsUnchanged() => own is not null || this["stamp"].Length == 0 || ById("id") is not { State: not LinuxState.Removing } now || !Engine.SameFolder(now.Folder, this["folder"]) || Files.Stamp(now.Disk) == this["stamp"];

    /// <summary>The state that was saved just now. From here on this job has the disk alone. When somebody was faster, nobody knows what is new in it.</summary>
    private async Task Mark(Linux now, CancellationToken stop)
    {
        // Nothing is stopped here. That would end work which began just now, and nobody would know of it.
        await StillStopped(now, stop).ConfigureAwait(false);
        await Hold(now, stop).ConfigureAwait(false);
        Learn("stamp", Files.Stamp(now.Disk));
    }

    protected async Task StillStopped(Linux now, CancellationToken stop)
    {
        if (!await IsStopped(now.Id, stop).ConfigureAwait(false)) throw new Problem(Problem.ChangedMeanwhile, "", ("name", now.Name));
    }

    /// <summary>The last look before the old one goes. After a restart of the program its disk was free for a while, so its state has to be the same.</summary>
    protected async Task CloseUnchanged(Linux now, CancellationToken stop)
    {
        if (own is null) await Close(now, stop).ConfigureAwait(false);
        if (this["stamp"].Length == 0 || own is not null || now.State == LinuxState.Removing) return;
        if (!TakeAlone(now.Disk) || Files.Stamp(now.Disk) != this["stamp"]) throw new Problem(Problem.ChangedMeanwhile, "", ("name", now.Name));
    }

    /// <summary>Stop the Linux of the person, when there is room for what comes. Somebody can open it again at any moment, so each step that needs it stopped looks once more. It is written down whether it ran, so that it can start again.</summary>
    protected Step Pause(Action<Linux> room) => new("stop", async stop =>
    {
        var now = SameDisk(Old);
        if (!File.Exists(now.Disk)) throw new Problem(Problem.DiskMissing, "", ("file", now.Disk));
        room(now);
        // One in which no program can start is not worth starting again.
        if (this["ran"].Length == 0) Learn("ran", this["yes"] == LinuxUse.Anything || await IsStopped(now.Id, stop).ConfigureAwait(false) ? "0" : "1");
        if (await Close(now, stop).ConfigureAwait(false) is { IsHeld: true }) Learn("held", "1");
        Learn("closed", "1");
    }, _ => Task.FromResult(this["closed"] == "1"));

    /// <summary>WSL ends a Linux that nobody uses after a few seconds. So the proof is that it was started, not that it still runs.</summary>
    protected Step StartsAgain() => new("start", async stop => { await StartAgain(stop).ConfigureAwait(false); Learn("started", "1"); }, _ => Task.FromResult(this["started"] == "1"), CanStop: false);

    /// <summary>
    /// The one step in which the new takes the place of the old. It holds its own way back: when the new one does not start in its place, everything is put back and the job can still be given up.
    /// After a cut in the middle nobody knows whether the person has worked in the new one since. So the job only goes on then, and this step decides again.
    /// </summary>
    /// <param name="there">Change the places. It can run again.</param>
    /// <param name="starts">Start the new one in its place.</param>
    /// <param name="back">Put everything back, from any point of "there".</param>
    /// <param name="isThere">The new one has the place.</param>
    protected Step Switch(Func<Task> there, Func<Task> starts, Func<Task> back, Func<bool> isThere) => new("switch", async _ =>
    {
        Learn("switched", "1");
        try
        {
            await there().ConfigureAwait(false);
            await starts().ConfigureAwait(false);
        }
        catch (Exception error) when (error is Problem or IOException or UnauthorizedAccessException)
        {
            await back().ConfigureAwait(false);
            Learn("switched", "");
            throw;
        }
        Learn("took", "1");
    }, _ => Task.FromResult(this["took"] == "1" && isThere()), isThere, CanStop: false);

    // ---- Copy a disk to another folder, and read the copy again before it counts

    /// <param name="open">The disk to copy, for this job alone.</param>
    /// <param name="about">What is written beside the copy. Nothing before a move, which takes along what is there.</param>
    /// <param name="keeps">Before a move nobody may write to the first one any more. A copy that stays beside it needs it no longer.</param>
    /// <param name="sum">The SHA-256 that was noted for the disk. Nothing when nobody did.</param>
    protected Step CopyDisk(string folder, Func<CancellationToken, Task<FileStream>> open, Func<Description?> about, bool keeps, string sum = "")
    {
        string disk = Path.Combine(folder, this["disk"]), half = Half(disk);
        bool IsCopied() => long.TryParse(this["copy.bytes"], out long bytes) && Size(disk) == bytes;

        return new Step("copy", async stop =>
        {
            if (this["reserved"] != "1") Reserve("", folder);
            NeedDrive(folder);
            var source = await open(stop).ConfigureAwait(false);
            Learn("copy.bytes", "");
            Drop(half);
            Drop(disk); // From before somebody changed the original.
            if (about() is { } words) Put(Path.Combine(folder, Description.BesideDisk), words.Bytes8());
            var (sha, bytes) = await Files.Copy(source, half, (done, whole) => Report("copy", done, whole), stop).ConfigureAwait(false);
            if (sum.Length > 0 && sha != sum) throw new Problem(Problem.BackupDamaged, "", ("file", source.Name));
            Learn("copy.sha", sha);
            if (keeps) Learn("stamp", Files.Stamp(source.Name));
            else LetGo();
            Learn("copy.bytes", bytes.ToString());
        }, _ => Task.FromResult(IsCopied() && IsUnchanged()), () => IsCopied() && IsUnchanged());
    }

    /// <summary>The copy is read again from the drive. Only then it has its name and counts.</summary>
    protected Step ReadCopy(string folder)
    {
        string disk = Path.Combine(folder, this["disk"]), half = Half(disk);
        return new Step("read", async stop =>
        {
            NeedDrive(folder);
            string path = File.Exists(disk) ? disk : half;
            long whole = new FileInfo(path).Length;
            await using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan | FileOptions.Asynchronous))
            using (var counted = new Counted(file, bytes => Report("read", bytes, whole)))
            {
                await counted.Rest(stop).ConfigureAwait(false);
                if (counted.Hash() != this["copy.sha"]) throw new Problem(Problem.CopyDamaged, "", ("file", disk));
            }
            if (File.Exists(half)) Name(half, disk);
            Learn("copied", "1");
        }, _ => Task.FromResult(this["copied"] == "1" && IsOurs(disk)), () => IsOurs(disk));
    }

    // ---- Read a backup, compared with the checksum that it had when the job was ordered

    protected Checksum Sum => this["sum"].Length > 0 ? new Checksum(Enum.Parse<Proof>(this["sum"]), this["sum.inside"], this["sum.outside"]) : Checksum.Of(this["backup"]);

    /// <summary>Another file can have taken its name since. That one is not damaged, it is only not the one that was meant.</summary>
    protected void SameSum(string backup)
    {
        var now = Checksum.Of(backup);
        if (now.From == Proof.Unreadable) throw new Problem(Problem.ChecksumUnreadable, "", ("file", backup), ("sum", now.File));
        if (now with { File = "" } != Sum with { File = "" }) throw new Problem(Problem.TargetChanged, "", ("file", backup), ("now", "other-file"));
    }

    /// <summary>It is there and as large as on the day when it was made. This says at once what reading would say after an hour.</summary>
    protected static void NeedSize(string backup)
    {
        if (!File.Exists(backup)) throw new Problem(Problem.BackupUnknown, "", ("file", backup));
        long size = new FileInfo(backup).Length;
        if (Description.Read(Description.BesideBackup(backup)) is { Bytes: > 0 } about && about.Bytes != size) throw new Problem(Problem.BackupDamaged, "", ("file", backup), ("bytes", size.ToString()), ("expected", about.Bytes.ToString()));
    }

    protected static Counted Read(string file, Action<long> progress) => new(Pack.Read(file), progress);
    protected Guarded OpenBackup(string backup, Counted file)
    {
        SameSum(backup);
        return Engine.OpenBackup(backup, file, Sum);
    }

    // ---- Save a Linux into one file. It has its name only when it was read again.

    /// <param name="whose">The Linux, by the name that it has then.</param>
    /// <param name="startsAgain">It goes on afterwards. Otherwise it is removed, so from the end of saving on nobody can open it.</param>
    protected IEnumerable<Step> Save(Func<Target> whose, bool startsAgain)
    {
        string file = this["file"], half = Half(file);
        bool IsSaved() => long.TryParse(this["file.bytes"], out long bytes) && Size(file) == bytes;
        // When Windows takes it off the list, the job is at its end, and there is nothing any more that could be saved again.
        bool IsOver() => ById("id") is null or { State: LinuxState.Removing };

        yield return new Step("save", async stop =>
        {
            LetGo(); // WSL reads the disk itself.
            NeedDrive(BackupFolder);
            await LeadBack(stop).ConfigureAwait(false);
            var now = SameDisk(whose());
            await Close(now, stop).ConfigureAwait(false);
            Learn("file.bytes", "");
            ClearSaved();
            long most = new FileInfo(now.Disk).Length, looked = 0;
            await using (var target = Files.Begin(half))
            {
                await using var pack = new Pack(target, bytes =>
                {
                    // Windows gets into trouble on a full drive, so the job ends before that.
                    if (bytes - looked > 128L << 20) { looked = bytes; if (Files.Free(Path.GetDirectoryName(file)!) < Files.Reserve) throw new Problem(Problem.NoSpace, "", ("folder", Path.GetDirectoryName(file)!)); }
                    Report("save", bytes, most, true);
                });
                await Wsl.Export(now.Name, pack, stop).ConfigureAwait(false);
                SameDisk(whose()); // WSL has the disk open still, so what has its name now is what was saved.
                if (!startsAgain) await Mark(now, stop).ConfigureAwait(false);
                var (inside, outside) = await pack.Finish(stop).ConfigureAwait(false);
                target.Flush(true);
                Files.At("after saving");
                Learn("files.sha", inside);
                Learn("files.bytes", pack.BytesIn.ToString());
                Learn("file.sha", outside);
                Learn("file.bytes", pack.BytesOut.ToString());
            }
        }, _ => Task.FromResult(IsSaved()), () => IsOver() || IsSaved() && IsUnchanged());

        if (startsAgain) yield return StartsAgain();

        yield return new Step("read", async stop =>
        {
            string path = File.Exists(file) ? file : half;
            long whole = new FileInfo(path).Length;
            var (inside, outside, files) = await Pack.Check(path, bytes => Report("read", bytes, whole), stop).ConfigureAwait(false);
            if (inside != this["files.sha"] || outside != this["file.sha"]) throw new Problem(Problem.BackupDamaged, "", ("file", file));
            Learn("user", files.Login(Same(whose()).Uid));
            Learn("release", files.System);
            Learn("read", outside);
        }, _ => Task.FromResult(this["read"].Length > 0 && this["read"] == this["file.sha"]), () => IsOver() || IsSaved());

        yield return new Step("name", async stop =>
        {
            var version = await Wsl.Version(stop).ConfigureAwait(false);
            var now = Same(whose());
            Engine.KeepPlace(Path.GetDirectoryName(file)!);
            Put(Description.BesideBackup(file), new Description(Old.Name, this["user"], now.System, this["release"], Note.Begun, Note.Id, this["remark"], version?.ToString() ?? "",
                long.Parse(this["file.bytes"]), this["file.sha"], long.Parse(this["files.bytes"]), this["files.sha"], Engine.OtherDisks(Old.Id) is { Count: > 0 } others ? [.. others.Select(disk => disk.Folder)] : null).Bytes8());
            if (File.Exists(half)) Name(half, file);
        }, _ => Task.FromResult(IsOurs(file) && Description.Read(Description.BesideBackup(file))?.Sha256 == this["file.sha"]), () => IsOver() || IsOurs(file), CanStop: false);
    }

    /// <summary>The disk itself as the backup, read again from the other drive. It is as large as the disk, and other programs can open it.</summary>
    protected IEnumerable<Step> SaveDisk()
    {
        string file = this["file"], half = Half(file);
        bool IsSaved() => long.TryParse(this["file.bytes"], out long bytes) && Size(file) == bytes;

        yield return new Step("save", async stop =>
        {
            NeedDrive(BackupFolder);
            var source = await Own(SameDisk(Old), stop).ConfigureAwait(false);
            Learn("file.bytes", "");
            ClearSaved();
            var (sha, bytes) = await Files.Copy(source, half, (done, whole) => Report("save", done, whole), stop).ConfigureAwait(false);
            LetGo();
            Learn("file.sha", sha);
            Learn("file.bytes", bytes.ToString());
        }, _ => Task.FromResult(IsSaved()), IsSaved);

        yield return StartsAgain();

        yield return new Step("read", async stop =>
        {
            NeedDrive(BackupFolder);
            string path = File.Exists(file) ? file : half;
            long whole = new FileInfo(path).Length;
            using var counted = Read(path, bytes => Report("read", bytes, whole));
            await counted.Rest(stop).ConfigureAwait(false);
            if (counted.Hash() != this["file.sha"]) throw new Problem(Problem.BackupDamaged, "", ("file", file));
            Learn("read", this["file.sha"]);
        }, _ => Task.FromResult(this["read"].Length > 0 && this["read"] == this["file.sha"]), IsSaved);

        yield return new Step("name", async stop =>
        {
            var version = await Wsl.Version(stop).ConfigureAwait(false);
            var now = Same(Old);
            Engine.KeepPlace(Path.GetDirectoryName(file)!);
            Put(Description.BesideBackup(file), new Description(Old.Name, "", now.System, now.Release, Note.Begun, Note.Id, this["remark"], version?.ToString() ?? "",
                long.Parse(this["file.bytes"]), this["file.sha"], Without: Engine.OtherDisks(Old.Id) is { Count: > 0 } others ? [.. others.Select(disk => disk.Folder)] : null).Bytes8());
            if (File.Exists(half)) Name(half, file);
        }, _ => Task.FromResult(IsOurs(file) && Description.Read(Description.BesideBackup(file))?.Sha256 == this["file.sha"]), () => IsOurs(file), CanStop: false);
    }

    /// <summary>Who may open the new folder is as in the old one, before anything lies in it.</summary>
    protected Step Rights(Func<string> from, string folder) => new("rights", _ =>
    {
        if (this["reserved"] != "1") Reserve("", folder);
        NeedDrive(folder);
        Files.GiveRights(from(), folder);
        // Under a name of its own: what the person asked for comes before what the job found out.
        Learn("rights.given", "1");
        return Task.CompletedTask;
    }, _ => Task.FromResult(this["rights.given"] == "1"));

    protected void RoomToSave(Linux now) => Files.Need(BackupFolder, new FileInfo(now.Disk).Length);

    protected async Task StartAgain(CancellationToken stop)
    {
        if (this["ran"] != "1" || Wsl.List().FirstOrDefault(linux => linux.Id == Old.Id && linux.State == LinuxState.Ready && Engine.SameFolder(linux.Folder, Old.Folder)) is not { } now || !IsHere(Old.Folder)) return;
        await Engine.Ask(Old.Id, "", "true", [], stop).ConfigureAwait(false);
        // One that the person had started stays open again, and doesn't end by itself a moment later.
        if (this["held"] == "1") await Engine.Hold(now, stop).ConfigureAwait(false);
    }

    /// <summary>An empty folder of this app, for an entry of the list that has to lead nowhere.</summary>
    protected string Aside => Path.Combine(Engine.Full(Engine.Data), "Aside", Note.Id);

    /// <summary>The entry leads to the place where that folder was before the person moved the app. The number of the job says that it is this one.</summary>
    protected override async Task Follow(CancellationToken stop)
    {
        bool WasAside(string folder) => !Engine.SameFolder(folder, Aside) && Path.GetFileName(folder) == Note.Id && Path.GetFileName(Path.GetDirectoryName(folder)) == "Aside";
        if (Directory.Exists(Aside)) Learn(On(Aside), Files.DriveOf(Aside));
        foreach (var entry in Wsl.List().Where(linux => WasAside(linux.Folder)).ToList()) await LeadAway(entry, stop).ConfigureAwait(false);
    }

    /// <summary>The entry of a Linux leads to an empty folder of this app. Then the command of Windows that removes the entry finds no disk to delete.</summary>
    protected async Task LeadAway(Linux now, CancellationToken stop)
    {
        if (await IsGoing(now, () => Wsl.Stop(now.Name, stop), stop).ConfigureAwait(false)) return;
        Learn(On(Aside), Files.DriveOf(Aside));
        Files.MakeFolder(Aside);
        await Wsl.Relocate(now.Id, Path.Combine(Aside, now.DiskFile), stop).ConfigureAwait(false);
    }

    /// <summary>The entry leads to its own disk again, when that is still there.</summary>
    protected async Task LeadBack(CancellationToken stop)
    {
        string disk = Path.Combine(this["folder"], this["disk"]);
        if (ById("id") is { State: LinuxState.Ready } now && Engine.SameFolder(now.Folder, Aside) && IsHere(this["folder"])) await Wsl.Relocate(now.Id, disk, stop).ConfigureAwait(false);
    }

    /// <summary>
    /// Put a disk on the list where it lies. When this was cut off, a half entry is left that leads to the disk already. The command of Windows that removes it would delete the disk too,
    /// so it leads aside first.
    /// </summary>
    protected Step Adopt(string name, string file, Action check) => new("add", async stop =>
    {
        await DropEntry(name, file, stop).ConfigureAwait(false);
        Engine.CheckName(name, "");
        check();
        Learn("reserved", "1");
        await Wsl.Adopt(name, file, stop).ConfigureAwait(false);
    }, _ =>
    {
        bool isThere = Entry(name, file) is { State: LinuxState.Ready } made && Engine.SameFolder(made.Disk, file);
        if (isThere) Learn("made", Entry(name, file)!.Id.ToString());
        return Task.FromResult(isThere);
    }, () => ById("made") is { State: LinuxState.Ready } made && File.Exists(made.Disk), CanStop: false);

    /// <summary>The entry that this job made for a disk, also a half one, and also when it leads aside already.</summary>
    protected Linux? Entry(string name, string file) => ById("made") ?? (this["reserved"] != "1" ? null
        : Wsl.List().FirstOrDefault(linux => string.Equals(linux.Name, name, StringComparison.OrdinalIgnoreCase) && (Engine.SameFolder(linux.Disk, file) || Engine.SameFolder(linux.Folder, Aside))));

    /// <summary>Take the entry off the list and leave its disk.</summary>
    protected async Task DropEntry(string name, string file, CancellationToken stop)
    {
        if (Entry(name, file) is { } entry)
        {
            if (!Engine.SameFolder(entry.Folder, Aside)) await LeadAway(entry, stop).ConfigureAwait(false);
            if (Wsl.List().Any(linux => linux.Id == entry.Id)) await Unlist(entry, stop).ConfigureAwait(false);
        }
        Learn("made", "");
        Tidy(Aside, Path.GetFileName(file));
    }

    /// <summary>Take away the copy of a disk together with its entry. WSL may hold it still, so the entry leads to it again, and the command of Windows takes away both.</summary>
    protected async Task ClearCopy(string name, string folder, CancellationToken stop)
    {
        string file = Path.Combine(folder, this["disk"]);
        if (IsHere(folder) && IsOurs(file) && Entry(name, file) is { } entry && !Engine.SameFolder(entry.Disk, file)) await Wsl.Relocate(entry.Id, file, stop).ConfigureAwait(false);
        Tidy(Aside, this["disk"]);
        await Clear(name, folder, stop, this["disk"]).ConfigureAwait(false);
    }

    /// <summary>Take away a backup that this job has not finished.</summary>
    protected void ClearSaved()
    {
        string file = this["file"];
        if (this[On(BackupFolder)].Length > 0 && !IsHere(BackupFolder)) { Learn("left", BackupFolder); return; }
        foreach (string path in (string[])[Half(file), file, Half(Description.BesideBackup(file)), Description.BesideBackup(file)]) Drop(path);
    }

    // ---- Remove a Linux for good

    /// <param name="isSafe">Its files are in a backup. Without that its disk stays, whatever happened to the backup since.</param>
    protected IEnumerable<Step> Take(string prefix, Func<Target> target, Func<bool>? isSafe = null)
    {
        bool Stays() => isSafe?.Invoke() == false;
        string Said(string id) => prefix.Length > 0 ? prefix + "-" + id : id;
        void Look()
        {
            // Up to WSL 3.0.5 removing can delete what lies beside the disk. So nothing of the person may be there.
            var now = Same(target());
            // Without its disk only the entry could go, and the disk would come back with its drive. For that there is another job, which says so.
            if (!IsHere(now.Folder) || !File.Exists(now.Disk) && this[Said("freed")].Length == 0 && now.State != LinuxState.Removing) throw new Problem(Problem.DiskMissing, "", ("file", now.Disk));
            if (!Directory.Exists(now.Folder)) return;
            string[] other = Others(now.Folder, now.DiskFile);
            if (other.Length > 0) throw new Problem(Problem.OtherFiles, "", ("folder", now.Folder), ("files", string.Join("\n", other.Take(20))), ("count", other.Length.ToString()));
        }
        yield return new Step(Said("look"), _ => { SameDisk(target()); Look(); Learn(Said("looked"), "1"); return Task.CompletedTask; }, _ => Task.FromResult(this[Said("looked")] == "1"));
        yield return new Step(Said("remove"), async stop =>
        {
            var gone = target();
            if (Wsl.List().FirstOrDefault(linux => linux.Id == gone.Id) is { } entry)
            {
                bool isAway = Engine.SameFolder(entry.Folder, Aside);
                if (isAway || !IsHere(gone.Folder) || File.Exists(entry.Disk) && !IsOurs(entry.Disk))
                {
                    // Its drive went away meanwhile, or another drive or another disk has its place now. That one stays, and Windows gets nothing to delete.
                    Learn("switched", "1");
                    await Erase(isAway ? entry : Same(gone), stop).ConfigureAwait(false);
                }
                else
                {
                    Look();
                    var now = Same(gone);
                    if (this[Said("freed")].Length == 0) Learn(Said("freed"), (File.Exists(now.Disk) ? new FileInfo(now.Disk).Length : 0).ToString());
                    await CloseUnchanged(now, stop).ConfigureAwait(false);
                    Learn("switched", "1");
                    await Erase(now, stop).ConfigureAwait(false);
                }
            }
            Tidy(Aside, this["disk"]);
            if (Stays()) Learn("left", gone.Folder);
            else Tidy(gone.Folder, this["disk"]);
        }, _ => Task.FromResult(Wsl.List().All(linux => linux.Id != target().Id) && (Stays() || IsTidy(target().Folder, this["disk"])) && IsTidy(Aside, this["disk"])), CanStop: false);
    }
}

/// <summary>Stage 1: only Linux, ready to use.</summary>
internal sealed class Install(Engine engine, Note note) : LinuxJob(engine, note)
{
    protected override IReadOnlyList<Step> Make()
    {
        string name = this["name"], folder = this["folder"], user = this["user"];
        var system = Enum.Parse<Distro>(this["system"]);
        return
        [
            HaveWsl(() => Files.Need(folder, 3L << 30)),
            Download(system, this["version"]),
            Create("create", name, folder, () => new Description(name, user, system.ToString(), this["release"], Note.Begun, Note.Id), (made, stop) => Wsl.Create(name, folder, this["image"], made, stop)),
            Prepare(user, this["right"]),
            Try("try", () => user),
            .. this["default"] == "1" ? (Step[])[new("default", stop => Wsl.MakeDefault(name, stop), _ => Task.FromResult(ById("made")?.IsDefault == true))] : []
        ];
    }

    internal override Linux? Unready => Made(this["name"], this["folder"]);
    protected override Task Undo(CancellationToken stop) => Clear(this["name"], this["folder"], stop);
}

internal sealed class Backup(Engine engine, Note note) : LinuxJob(engine, note)
{
    protected override IReadOnlyList<Step> Make() => [Pause(now => RoomToSave(now)), .. this["as"] == "disk" ? SaveDisk() : Save(() => Old, true)];
    // A half file is worth nothing, and the person goes on working.
    protected override async Task Settle()
    {
        if (this["read"].Length == 0 && this["file.bytes"].Length == 0) ClearSaved();
        await StartAgain(CancellationToken.None).ConfigureAwait(false);
    }
    protected override Task Undo(CancellationToken stop) { ClearSaved(); return Task.CompletedTask; }
}

/// <summary>A Linux from the files in a backup, checked while they are read.</summary>
internal abstract class FromBackup(Engine engine, Note note) : LinuxJob(engine, note)
{
    protected Description About => Description.Read(Description.BesideBackup(this["backup"])) ?? new Description(Path.GetFileName(this["backup"]), "", "", "", File.GetLastWriteTimeUtc(this["backup"]));

    /// <param name="before">What comes after the first look at the backup and before anything is made from it.</param>
    protected IEnumerable<Step> Bring(string name, string folder, params Step[] before)
    {
        string backup = this["backup"];
        yield return new Step("look", _ =>
        {
            NeedSize(backup);
            if (!Pack.IsArchive(backup)) throw new Problem(Problem.NotLinux, "", ("file", backup));
            var about = About;
            Files.Need(folder, about.FilesBytes > 0 ? about.FilesBytes : new FileInfo(backup).Length * 3); // Packed files need about three times the room.
            Learn("looked", "1");
            return Task.CompletedTask;
        }, _ => Task.FromResult(this["looked"] == "1"));
        foreach (var step in before) yield return step;
        yield return Create("create", name, folder, () => About with { Name = name, Job = Note.Id, Bytes = 0, Sha256 = "", FilesBytes = 0, FilesSha256 = "" }, async (made, stop) =>
        {
            var about = About;
            long whole = new FileInfo(backup).Length;
            Learn("whole", "");
            using var file = Read(backup, bytes => Report("create", bytes, whole));
            using var files = OpenBackup(backup, file);
            try { await Wsl.Import(name, folder, files, made, stop).ConfigureAwait(false); }
            catch (Problem problem) when (problem.Facts.GetValueOrDefault("code", "").EndsWith("WSL_E_IMPORT_FAILED", StringComparison.OrdinalIgnoreCase))
            {
                // Linux could not unpack it. That is the file, unless the drive is full.
                if (Files.Free(folder) < Files.Reserve) throw new Problem(Problem.NoSpace, "", ("folder", folder));
                throw new Problem(Problem.BackupDamaged, problem.Detail, ("file", backup));
            }
            await files.Check(stop).ConfigureAwait(false);
            Learn("whole", "1");
        }, () => this["whole"] == "1");
        foreach (var step in AfterCreate) yield return step;
        yield return Login(() => About.User.Length > 0 ? About.User : FirstLogin);
        yield return Try("try", () => this["login"]);
    }

    /// <summary>What needs the new Linux as it came from the backup, before it starts for the first time.</summary>
    protected virtual Step[] AfterCreate => [];
}

internal sealed class Restore(Engine engine, Note note) : FromBackup(engine, note)
{
    protected override IReadOnlyList<Step> Make() => [HaveWsl(), .. Bring(this["name"], this["folder"])];
    internal override Linux? Unready => Made(this["name"], this["folder"]);
    protected override Task Undo(CancellationToken stop) => Clear(this["name"], this["folder"], stop);
}

/// <summary>
/// Read the backup, make the earlier state beside the present one, try it, change places and try it again. Then the person can work in it. The one from before has another name now.
/// It is saved to a file and only then removed. So everything that was done in it until the change is in the backup.
/// </summary>
internal sealed class GoBack(Engine engine, Note note) : FromBackup(engine, note)
{
    private string Beside => $"{this["name"]}-new-{Note.Id[^6..]}";
    private string OldName => $"{this["name"]}-old-{Note.Id[^6..]}";
    private Target Before => new(Old.Id, OldName, Old.Folder);

    protected override IReadOnlyList<Step> Make()
    {
        string name = this["name"];
        return
        [
            .. Bring(Beside, this["newFolder"], ReadFirst(), Pause(RoomToSave)),
            Switch(async () =>
            {
                var old = ById("id") ?? throw new Problem(Problem.TargetChanged, "", ("now", "gone"));
                if (old.Name != OldName) await Close(Same(Old), default).ConfigureAwait(false);
                Learn("default", old.IsDefault ? "1" : "0");
                await Call(old, OldName).ConfigureAwait(false);
                await Call(ById("made")!, name).ConfigureAwait(false);
            }, () => Starts(ById("made")!, this["login"], default), async () =>
            {
                if (ById("made") is { } made) await Call(made, Beside).ConfigureAwait(false);
                if (ById("id") is { } old) await Call(old, name).ConfigureAwait(false);
            }, () => ById("made")?.Name == name),
            new("default", stop => this["default"] == "1" ? Wsl.MakeDefault(name, stop) : Task.CompletedTask, _ => Task.FromResult(this["default"] != "1" || ById("made")?.IsDefault == true)),
            new("plan", _ =>
            {
                Engine.PassPlan(Old.Id, Guid.Parse(this["made"]));
                Engine.PassFolder(Old.Id, Guid.Parse(this["made"]));
                return Task.CompletedTask;
            }, _ => Task.FromResult(!Engine.HasPlan(Old.Id) && Engine.BackFolder(Old.Id) is null)),
            .. Save(() => Before, false),
            .. Take("old", () => Before, () => IsOurs(this["file"]))
        ];
    }

    /// <summary>Read the backup to its end while the present one still runs. A damaged backup then costs nobody the programs that are open.</summary>
    private Step ReadFirst() => new("check", async stop =>
    {
        string backup = this["backup"];
        long whole = new FileInfo(backup).Length;
        using var file = Read(backup, bytes => Report("check", bytes, whole));
        using var files = OpenBackup(backup, file);
        await files.Check(stop).ConfigureAwait(false);
        Learn("checked", "1");
    }, _ => Task.FromResult(this["checked"] == "1"));

    // The present one can be used again while it still has its name.
    protected override async Task Settle()
    {
        if (ById("id")?.Name == this["name"]) await StartAgain(CancellationToken.None).ConfigureAwait(false);
    }

    private async Task Call(Linux linux, string name)
    {
        if (linux.Name == name) return;
        await Wsl.Stop(linux.Name, default).ConfigureAwait(false);
        try { await Wsl.Rename(linux.Id, name, default).ConfigureAwait(false); }
        catch (Problem)
        {
            // WSL gives no other name to a Linux that runs. So somebody may have opened it a moment ago.
            await StillStopped(linux, default).ConfigureAwait(false);
            throw;
        }
    }

    internal override Linux? Unready => HasSwitched ? ById("id") : Made(Beside, this["newFolder"]);
    internal override (Guid, string)? Called => HasSwitched && Guid.TryParse(this["made"], out var made) ? (made, this["name"]) : null;
    // Only before the switch, or after the switch has put everything back.
    protected override Task Undo(CancellationToken stop) => Clear(Beside, this["newFolder"], stop);
}

/// <summary>The disk of a Linux gets another folder. On the same drive it only changes its place. To another drive it is copied and compared, and the old one goes when the new one has started.</summary>
internal sealed class Move(Engine engine, Note note) : LinuxJob(engine, note)
{
    // What goes with the disk.
    private static readonly string[] Beside = [Description.BesideDisk, "shortcut.ico"];

    protected override IReadOnlyList<Step> Make()
    {
        string from = this["folder"], to = this["newFolder"], file = this["disk"];
        bool copies = this["drive"] != "same";
        void Change(string one, string other)
        {
            if (!copies && File.Exists(Path.Combine(one, file))) Name(Path.Combine(one, file), Path.Combine(other, file));
        }
        return
        [
            Pause(now => { if (copies) Files.Need(to, new FileInfo(now.Disk).Length); }),
            .. this["rights"].Length > 0 ? (Step[])[Rights(() => from, to)] : [],
            .. copies ? (Step[])[CopyDisk(to, stop => Own(SameDisk(Old), stop), () => null, keeps: true), ReadCopy(to)] : [],
            Switch(async () =>
            {
                var now = ById("id") ?? throw new Problem(Problem.TargetChanged, "", ("now", "gone"));
                if (!Engine.SameFolder(now.Folder, to)) await CloseUnchanged(Same(Old), default).ConfigureAwait(false);
                if (this["reserved"] != "1") Reserve("", to);
                NeedDrive(to);
                if (copies && !IsOurs(Path.Combine(to, file))) throw new Problem(Problem.TargetChanged, "", ("file", Path.Combine(to, file)), ("now", "other-file"));
                await Wsl.Stop(now.Name, default).ConfigureAwait(false);
                // Windows changes the place of a file only when WSL has let go of it.
                if (!copies && File.Exists(now.Disk) && Engine.SameFolder(now.Folder, from)) await Own(now, default).ConfigureAwait(false);
                foreach (string name in Beside)
                    if (File.Exists(Path.Combine(from, name))) Put(Path.Combine(to, name), File.ReadAllBytes(Path.Combine(from, name)));
                Change(from, to);
                if (!Engine.SameFolder(now.Folder, to)) await Wsl.Relocate(now.Id, Path.Combine(to, file), default).ConfigureAwait(false);
                LetGo();
            }, () => Starts(ById("id")!, "", default), async () =>
            {
                var now = ById("id")!;
                await Wsl.Stop(now.Name, default).ConfigureAwait(false);
                // On one drive the disk goes back. A copy is deleted when the job is given up. For both WSL has to let go of it.
                if (Engine.SameFolder(now.Folder, to) && File.Exists(now.Disk)) await Own(now, default).ConfigureAwait(false);
                Change(to, from);
                LetGo();
                if (!Engine.SameFolder(now.Folder, from)) await Wsl.Relocate(now.Id, Path.Combine(from, file), default).ConfigureAwait(false);
            }, () => ById("id") is { } now && Engine.SameFolder(now.Folder, to)),
            new("remove", _ => { Tidy(from, file); return Task.CompletedTask; }, _ => Task.FromResult(IsTidy(from, file)), CanStop: false)
        ];
    }

    protected override Task Settle() => StartAgain(CancellationToken.None);
    protected override Task Undo(CancellationToken stop) { if (this["reserved"] == "1") Tidy(this["newFolder"], this["disk"]); return Task.CompletedTask; }
}

/// <summary>A second Linux with the same files. The first one stops only while its disk is copied.</summary>
internal sealed class Copy(Engine engine, Note note) : LinuxJob(engine, note)
{
    protected override IReadOnlyList<Step> Make()
    {
        string name = this["newName"], folder = this["newFolder"];
        return
        [
            Pause(now => Files.Need(folder, new FileInfo(now.Disk).Length)),
            .. this["rights"].Length > 0 ? (Step[])[Rights(() => Same(Old).Folder, folder)] : [],
            CopyDisk(folder, stop => Own(SameDisk(Old), stop), () =>
            {
                var now = Same(Old);
                return new Description(name, "", now.System, now.Release, Note.Begun, Note.Id);
            }, keeps: false),
            StartsAgain(),
            ReadCopy(folder),
            Adopt(name, Path.Combine(folder, this["disk"]), () => NeedDrive(folder)),
            // A Linux that names no login itself had it only in the list of Windows, as a number. The copy names it.
            Login(() => "#" + this["uid"]),
            Try("try", () => this["login"])
        ];
    }

    protected override Task Settle() => StartAgain(CancellationToken.None);
    internal override Linux? Unready => Made(this["newName"], this["newFolder"]);
    protected override Task Undo(CancellationToken stop) => ClearCopy(this["newName"], this["newFolder"], stop);
}

/// <summary>Give the space that Linux does not use any more back to Windows. Windows checks the files of Linux before.</summary>
internal sealed class Shrink(Engine engine, Note note) : LinuxJob(engine, note)
{
    protected override IReadOnlyList<Step> Make() =>
    [
        new("look", _ =>
        {
            var now = Same(Old);
            if (!File.Exists(now.Disk)) throw new Problem(Problem.DiskMissing, "", ("file", now.Disk));
            Learn("before", new FileInfo(now.Disk).Length.ToString());
            return Task.CompletedTask;
        }, _ => Task.FromResult(this["before"].Length > 0)),
        .. this["clean"] == "1" ? (Step[])[new("clean", async stop => { await Engine.Ask(Old.Id, "root", Engine.Script("clean.sh"), [], stop).ConfigureAwait(false); Learn("cleaned", "1"); }, _ => Task.FromResult(this["cleaned"] == "1"))] : [],
        Pause(_ => { }),
        // The service of WSL goes on with it even when its command ends, so stopping it would only hide it.
        new("shrink", async stop =>
        {
            await Close(Same(Old), stop).ConfigureAwait(false);
            await Wsl.Shrink(Old.Name, stop).ConfigureAwait(false);
            Learn("after", new FileInfo(Same(Old).Disk).Length.ToString());
        }, _ => Task.FromResult(this["after"].Length > 0), CanStop: false),
        StartsAgain()
    ];
    protected override Task Settle() => StartAgain(CancellationToken.None);
    protected override Task Undo(CancellationToken stop) => Task.CompletedTask;
}

internal sealed class Remove(Engine engine, Note note) : LinuxJob(engine, note)
{
    protected override IReadOnlyList<Step> Make() => [.. Take("", () => Old), EndOfPlan()];
    protected override Task Undo(CancellationToken stop) => Task.CompletedTask;
}

/// <summary>Holds the end of the files back until their SHA-256 is right, so Windows never finishes a Linux from a damaged backup.</summary>
/// <param name="file">The file as it lies there, on which "from" stands. Some checksums are only about this one.</param>
internal sealed class Guarded(Stream from, Checksum sum, Counted file, string path, Action<bool> found) : Stream
{
    private readonly Counted counted = new(from);
    private bool isRight;

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken stop = default)
    {
        int read;
        try { read = await counted.ReadAsync(buffer, stop).ConfigureAwait(false); }
        catch (InvalidDataException error) { found(false); throw new Problem(Problem.BackupDamaged, error.Message, ("file", path)); }
        if (read == 0 && buffer.Length > 0 && !isRight)
        {
            // What nobody unpacked, behind the end of the archive, belongs to the file as well.
            if (sum.Inside.Length == 0 && sum.Outside.Length > 0) await file.Rest(stop).ConfigureAwait(false);
            isRight = sum.Inside.Length > 0 ? counted.Hash() == sum.Inside : sum.Outside.Length == 0 || file.Hash() == sum.Outside;
            found(isRight);
            if (!isRight) throw new Problem(Problem.BackupDamaged, "", ("file", path));
        }
        return read;
    }
    /// <summary>Read what nobody asked for, so that everything was checked.</summary>
    public async Task Check(CancellationToken stop)
    {
        byte[] buffer = new byte[1 << 16];
        while (!isRight) await ReadAsync(buffer, stop).ConfigureAwait(false);
    }
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken stop) => ReadAsync(buffer.AsMemory(offset, count), stop).AsTask();
    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { if (disposing) counted.Dispose(); base.Dispose(disposing); }
}
