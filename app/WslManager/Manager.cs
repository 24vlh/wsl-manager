using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace WslManager.App;

/// <summary>
/// The engine as the window needs it: one picture of the PC at a moment, and work with words that a person follows. It decides nothing about a Linux,
/// the engine has every rule. It knows no window either, so the tests give it a WSL in memory.
/// </summary>
public sealed partial class Manager : IManager, IDisposable
{
    private readonly Engine engine;
    private readonly IDesk desk;
    private readonly ITasks tasks;
    private readonly INextStart next;
    private readonly string program;
    private readonly CancellationTokenSource closing = new();
    /// <summary>Jobs that waited for the restart when the app started, each until it goes on.</summary>
    private readonly HashSet<string> afterRestart;
    private readonly ConcurrentDictionary<string, EngineWork> works = [];
    /// <summary>Why a Linux did not start when somebody opened it, and when that was. It goes as soon as it starts.</summary>
    private readonly ConcurrentDictionary<Guid, (Problem Why, long At)> broken = [];
    private readonly ConcurrentDictionary<Guid, FoundDisk> moved = [];
    private readonly ConcurrentDictionary<Guid, (string Drives, Task Search)> sought = [];
    private readonly Lock gate = new();
    private Search? search;
    private Problem? noTask;
    /// <summary>Where a new Linux goes, as the last look proposed it.</summary>
    private volatile string folder = "";

    /// <param name="program">The file that Windows starts for a backup by itself and after a restart.</param>
    public Manager(Engine engine, IDesk desk, ITasks tasks, INextStart next, string program)
    {
        (this.engine, this.desk, this.tasks, this.next, this.program) = (engine, desk, tasks, next, program);
        afterRestart = [.. engine.AfterRestart().Select(job => job.Note.Id)];
        KeepStart();
        KeepTask();
    }

    public event Action? Changed;
    /// <summary>Whatever went wrong in the background, for the log.</summary>
    public Action<string>? Log { get; init; }
    /// <summary>The messages of Windows: whether they are on, and how to turn them on.</summary>
    public (Func<bool> AreOn, Action TurnOn)? Messages { get; init; }
    public bool TellsWhenClosed => Messages is not { } all || all.AreOn();
    public Task TellWhenClosed() => Task.Run(() => Messages?.TurnOn());
    /// <summary>False when work waits for a restart and Windows can't open the app after it, because its folder lies too deep.</summary>
    public bool OpensAgain { get; private set; }

    public void Dispose() => closing.Cancel();

    // ---- What there is

    public Task<Pc> Look(CancellationToken stop) => Task.Run(async () =>
    {
        var list = engine.Look();
        var runs = list.Count == 0 ? new HashSet<Guid>() : await engine.Wsl.Running(stop).ConfigureAwait(false);
        var unready = engine.Unready();
        var backups = engine.Backups();
        var asks = engine.Questions(DateTime.Now);
        var saves = engine.SavedNow();
        var drives = desk.Drives;
        var rows = new List<LinuxRow>();
        var works = Unfinished().Cast<EngineWork>().ToArray();
        // Another program is just making one. It comes to the list when it is ready.
        foreach (var one in list.Where(one => !unready.Contains(one.Linux.Id) && one.Linux.State != LinuxState.Installing))
            rows.Add(Row(one, runs, saves, backups, asks, drives) with { Work = works.FirstOrDefault(work => work.IsAbout(one.Linux.Id)) });
        foreach (var work in works.Where(work => work.Makes.Length > 0))
            rows.Add(new LinuxRow(new Linux(work.Making, work.Makes, work.Folder), RowNow.Making, "", 0, Work: work));
        return new Pc(rows, drives, await Propose(rows, drives, stop).ConfigureAwait(false), [.. works.Where(work => !work.HasAnswered && rows.All(row => row.Work != work))]);
    }, stop);

    private LinuxRow Row(LinuxNow one, IReadOnlySet<Guid> runs, IReadOnlySet<Guid> saves, IReadOnlyList<SavedBackup> backups, IReadOnlyDictionary<Guid, BackupQuestion> asks, IReadOnlyList<PcDrive> drives)
    {
        var linux = one.Linux;
        string owner = Engine.Owner(linux);
        var found = one.IsThere || owner.Length > 0 ? null : Moved(Target.Of(linux), drives);
        // It is back. When it goes again, it is another loss with a search of its own.
        if (one.IsThere && sought.TryRemove(linux.Id, out _)) moved.TryRemove(linux.Id, out _);
        // One of WSL 1 starts and works in Windows. Only this app can't do anything with it before it is converted.
        bool isOld = linux.Generation != 2;
        var cause = isOld ? new Problem(Problem.FirstGeneration, "", ("name", linux.Name)) : Broken(linux, runs.Contains(linux.Id));
        var now = owner.Length > 0 ? RowNow.BelongsToOther : !isOld && !one.IsThere ? found is null or { IsDeleted: true } ? RowNow.DiskMissing : RowNow.DiskMoved
            : isOld ? RowNow.OldKind : cause is not null ? RowNow.Broken : saves.Contains(linux.Id) ? RowNow.Saving : runs.Contains(linux.Id) ? RowNow.Running : RowNow.Ready;
        var last = backups.FirstOrDefault(backup => IsOf(backup, linux.Name) && !backup.IsDamaged);
        return new LinuxRow(linux, now, Called.Words(linux.System, linux.Release), one.Bytes, last is null ? null : Saved(last), PlanOf(linux.Id), one.Changed?.ToLocalTime(), owner, found,
            Asks: asks.GetValueOrDefault(linux.Id), Cause: now is RowNow.Broken or RowNow.OldKind ? cause : null, IsDriveAway: !one.IsThere && engine.Files.DriveOf(linux.Folder).Length == 0,
            IsSought: now == RowNow.DiskMissing && found is null && sought.TryGetValue(linux.Id, out var seeks) && !seeks.Search.IsCompleted);
    }

    /// <summary>
    /// Windows calls a Linux running also when no program can start in it, so only a program that did proves that it is well again.
    /// While it runs it is tried now and then, because the person can have repaired it in another way. One that is closed is never started for this.
    /// </summary>
    private Problem? Broken(Linux linux, bool runs)
    {
        if (!broken.TryGetValue(linux.Id, out var known)) return null;
        if (runs && Environment.TickCount64 - known.At > 15_000)
        {
            broken[linux.Id] = known with { At = Environment.TickCount64 };
            _ = Quietly(() => Home(Target.Of(linux)));
        }
        return known.Why;
    }

    private static bool IsOf(SavedBackup backup, string name) => backup.Name.Equals(name, StringComparison.OrdinalIgnoreCase);
    private static Saved Saved(SavedBackup one) => new(one.File, one.Made.ToLocalTime(), one.Bytes, one.Remark, one.Without, one.IsDamaged ? Problem.BackupDamaged : one.Proof == Proof.Unreadable ? Problem.ChecksumUnreadable : "", one.IsAway,
        one.Name, Called.Words(one.System, one.Release), one.Number, one.Proof, one.IsForeign, one.Checked?.ToLocalTime(), one.IsDisk, one.Damaged?.ToLocalTime(), one.Expected);

    private BackupPlan? PlanOf(Guid linux)
    {
        try
        {
            if (engine.PlanOf(linux) is not { } plan) return null;
            var cause = plan.ProblemCode.Length > 0 ? new Problem(plan.ProblemCode, "", [("folder", plan.Folder), .. (plan.ProblemFacts ?? new Dictionary<string, string>()).Where(fact => fact.Key != "folder").Select(fact => (fact.Key, fact.Value))]) : noTask;
            return new BackupPlan(plan.Folder, plan.Day, plan.Keep, cause is null ? plan.WaitsSince : null, plan.Made.Count, cause);
        }
        catch (Problem problem) when (problem.Code == Problem.PlanBroken) { return BackupPlan.Usual(engine.BackupFolder(desk.SystemDrive + Path.DirectorySeparatorChar)) with { Cause = problem }; }
    }

    /// <summary>
    /// The disk of a Linux that is missing, once it turned up somewhere else. All drives are searched in the background, and again when another drive comes,
    /// when the disk is no longer where it was found, and when the person asks for it.
    /// </summary>
    private FoundDisk? Moved(Target linux, IReadOnlyList<PcDrive> drives)
    {
        if (moved.GetValueOrDefault(linux.Id) is { } known)
        {
            if (File.Exists(known.File)) return known;
            moved.TryRemove(linux.Id, out _);
            sought.TryRemove(linux.Id, out _);
        }
        string now = string.Join(' ', drives.Select(drive => drive.Name));
        if (sought.TryGetValue(linux.Id, out var last) && (last.Drives == now || !last.Search.IsCompleted)) return null;
        var search = Quietly(async () =>
        {
            // One that can be used comes before one in the recycle bin.
            if ((await engine.FindDisk(linux, stop: closing.Token).ConfigureAwait(false)).FirstOrDefault(one => one.Match == DiskMatch.Same) is { } disk) moved[linux.Id] = disk;
        });
        sought[linux.Id] = (now, search);
        // Also when nothing was found, because until then the window says that it looks.
        _ = search.ContinueWith(_ => Tell(), TaskScheduler.Default);
        return null;
    }

    public LinuxRow Seek(LinuxRow row)
    {
        if (row.Found is not null) return row;
        if (sought.TryGetValue(row.Linux.Id, out var last) && last.Search.IsCompleted) sought.TryRemove(row.Linux.Id, out _);
        Tell();
        return row with { IsSought = true };
    }

    private async Task<Proposal> Propose(IReadOnlyList<LinuxRow> rows, IReadOnlyList<PcDrive> drives, CancellationToken stop)
    {
        string? wanted = engine.NewFolder;
        string folder = this.folder = wanted ?? Beside(rows) ?? Roomy(drives) + Path.DirectorySeparatorChar + "Linux";
        // Only the first Linux of a PC can need something of Windows. The others show that it is there.
        bool isFirst = rows.Count == 0, needs = isFirst && !(engine.Wsl.HasPlatform && await engine.Wsl.Version(stop).ConfigureAwait(false) >= Images.LeastWsl);
        Distro[] systems = [Distro.Ubuntu, Distro.Debian, Distro.CentOS];
        return new Proposal(systems, Called.Login(desk.Person), folder, needs, engine.BackupFolder(folder), needs && !desk.HasVirtualization ? "virtualization" : "", wanted is not null,
            systems.ToDictionary(system => system, system => (IReadOnlyList<Release>)[.. Images.Releases(system).Select(one => new Release(one.Id, one.Name, one.Until.Year, engine.HasTools(system, one.Id)))]));
    }

    /// <summary>Where the others of the person lie, when each has a folder with its own name there.</summary>
    private static string? Beside(IReadOnlyList<LinuxRow> rows) => rows.Where(row => row.IsMine && row.Now is RowNow.Ready or RowNow.Running or RowNow.Saving && Engine.Unnumbered(Path.GetFileName(row.Linux.Folder)).Equals(Engine.Unnumbered(row.Name), StringComparison.OrdinalIgnoreCase))
        .GroupBy(row => Path.GetDirectoryName(row.Linux.Folder)!, StringComparer.OrdinalIgnoreCase).MaxBy(folder => folder.Count())?.Key;

    /// <summary>The drive of Windows, unless it is nearly full and another one has more room.</summary>
    private string Roomy(IReadOnlyList<PcDrive> drives) => drives.FirstOrDefault(drive => drive.Name.Equals(desk.SystemDrive, StringComparison.OrdinalIgnoreCase)) is { Free: < 20L << 30 }
        ? drives.MaxBy(drive => drive.Free)!.Name : desk.SystemDrive;

    /// <summary>What is asked about one Linux. A refusal that doesn't say which one gets its name, because a sentence with a gap helps nobody.</summary>
    private static Task<T> Of<T>(Target linux, Func<Task<T>> ask, CancellationToken stop) => Task.Run(async () =>
    {
        try { return await ask().ConfigureAwait(false); }
        catch (Problem problem) when (!problem.Facts.ContainsKey("name")) { throw problem.About(linux.Name); }
    }, stop);

    public Task<LinuxUse> Uses(Target linux, CancellationToken stop) => Of(linux, () => engine.Uses(linux, stop), stop);
    public Task<IReadOnlyList<Saved>> Backups(Target linux, CancellationToken stop) => Task.Run<IReadOnlyList<Saved>>(() => [.. engine.BackupsOf(linux.Name).Select(Saved)], stop);
    public Task<IReadOnlyList<Saved>> AllBackups(CancellationToken stop) => Task.Run<IReadOnlyList<Saved>>(() => [.. engine.Backups().Select(Saved)], stop);
    public Task<int> LookIn(string folder) => Task.Run(() => { int count = engine.AddBackupPlace(folder); if (count > 0) Tell(); return count; });
    public Task<int> FindBackups(CancellationToken stop) => Task.Run(async () =>
    {
        var before = engine.Backups().Select(backup => backup.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
        await engine.FindLinux(_ => { }, stop).ConfigureAwait(false); // It keeps every folder with backups that it meets.
        int count = engine.Backups().Count(backup => !before.Contains(backup.File));
        if (count > 0) Tell();
        return count;
    }, stop);
    public Task ShowFile(string file) => Task.Run(() => desk.ShowFile(file));
    public Task TakeBack(Saved backup) => Task.Run(async () =>
    {
        foreach (var work in Unfinished().Cast<EngineWork>().Where(work => work.IsAbout(backup.File)))
        {
            if (work.IsRunning) throw new Problem(Problem.TargetBusy, "", ("name", Path.GetFileName(backup.File)));
            await work.GiveUp(default).ConfigureAwait(false);
        }
    });
    public IWork Check(Saved backup) => Work(engine.CheckBackup(backup.File));
    public IWork SaveTo(Saved backup, string folder) => Work(engine.CopyBackup(backup.File, folder));
    public Task Describe(Saved backup, string remark) => Task.Run(() => { engine.DescribeBackup(backup.File, backup.Number, remark); Tell(); });
    public Task RemoveBackup(Saved backup) => Task.Run(() =>
    {
        try { engine.RemoveBackup(backup.File, backup.Number); }
        catch (Problem problem) when (!problem.Facts.ContainsKey("name")) { throw problem.About(Path.GetFileName(backup.File)); }
        finally { Tell(); }
    });
    public Task<Access> Access(Target linux, CancellationToken stop) => Of(linux, () => engine.Access(linux, stop), stop);
    public Task<IReadOnlyList<FolderName>> Names(Target linux, IReadOnlyList<string> also, CancellationToken stop) => Of(linux, () => engine.Names(linux, also, stop), stop);
    public Task<FolderName> FreeName(Target linux, FolderName seen, CancellationToken stop) => Of(linux, () => engine.FreeName(linux, seen, stop), stop);
    public Task<IBackupFiles> FilesIn(Saved backup, CancellationToken stop) => Task.Run<IBackupFiles>(async () => new FilesOf(await engine.FilesIn(backup.File, stop: stop).ConfigureAwait(false), desk.Downloads), stop);
    public Task<long> Download(Distro system, string release, CancellationToken stop) => Task.Run(() => engine.Images.Size(system, release, stop), stop);

    public Task<Room> Room(Target linux, CancellationToken stop) => Of(linux, async () =>
    {
        var room = await engine.Room(linux, stop).ConfigureAwait(false);
        return new Room(room.Disk, room.Empty, room.Packages);
    }, stop);

    public Task<WindowsPart> Windows(CancellationToken stop) => Task.Run(async () =>
    {
        var newest = engine.NewestWsl(stop);
        var ends = await engine.EndsWithWsl(stop).ConfigureAwait(false);
        var version = await engine.Wsl.Version(stop).ConfigureAwait(false) ?? throw new Problem(Problem.NoWsl);
        offered = await newest.ConfigureAwait(false);
        return new WindowsPart(version.ToString(), offered is null ? null : offered > version ? offered.ToString() : "", ends);
    }, stop);
    /// <summary>The version of WSL that the person was told.</summary>
    private Version? offered;

    public Task<FoundLinux> Recognise(string file, CancellationToken stop) => Task.Run(async () =>
    {
        var found = await engine.Recognise(file, stop).ConfigureAwait(false);
        return new FoundLinux(found.File, found.Name, Called.Words(found.System, found.Release), found.Made.ToLocalTime(), found.Bytes, found.IsDisk, found.ProblemCode, found.IsForeign, found.Proof, found.IsDisk ? engine.Files.Account(found.File) : "", found.IsDisk && Engine.IsKept(found.File));
    }, stop);

    private sealed record FilesOf(BackupFiles All, string Into) : IBackupFiles
    {
        public string Home => All.Home;
        public IReadOnlyList<BackupItem> In(string folder) => All.In(folder);
    }

    // ---- What lies on the drives

    /// <summary>One walk over all drives. The first folders of each drive come first, so whoever asks gets the likely ones after a moment and the walk goes on.</summary>
    private sealed class Search
    {
        public readonly ConcurrentDictionary<string, FoundDisk> Disks = new(StringComparer.OrdinalIgnoreCase);
        public readonly long Began = Environment.TickCount64;
        public Task All = Task.CompletedTask;
    }
    /// <summary>So long somebody waits for the first finds.</summary>
    public TimeSpan Glance { get; init; } = TimeSpan.FromSeconds(3);

    public async Task<IReadOnlyList<LostDisk>> LostDisks(CancellationToken stop)
    {
        var now = Walk();
        await now.All.WaitAsync(stop).ConfigureAwait(false);
        return await Task.Run<IReadOnlyList<LostDisk>>(() =>
        {
            var list = engine.Wsl.List();
            return [.. now.Disks.Values.Where(disk => disk.IsUncertain && File.Exists(disk.File) && list.All(linux => !Engine.SameFolder(linux.Disk, disk.File))).OrderBy(disk => !disk.IsDeleted).ThenByDescending(disk => disk.Changed)
                .Select(disk => new LostDisk(disk.File, LostName(disk), disk.Changed.ToLocalTime(), disk.Bytes, disk.IsDeleted, disk.From, disk.Holds == DiskHolds.Damaged))];
        }, stop).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<LostDisk>> StillLost(IReadOnlyList<LostDisk> seen) => Task.Run<IReadOnlyList<LostDisk>>(() =>
    {
        var list = engine.Wsl.List();
        return [.. seen.Where(disk => File.Exists(disk.File) && list.All(linux => !Engine.SameFolder(linux.Disk, disk.File)))];
    });

    public Task OpenBin() => Task.Run(desk.OpenBin);
    public Checked? LastCheck => engine.LastCheck;
    public Task<Checked> CheckHealth(Target? linux, Action<string> begins, Action<Finding> ends, CancellationToken stop) => Task.Run(async () =>
    {
        var all = await new Checkup(engine).Run(linux?.Id, begins, ends, stop).ConfigureAwait(false);
        // The list says the same as the check.
        if (all.Of("starts") is { IsGood: true }) broken.TryRemove(all.Linux, out _);
        else if (all.Of("starts") is { IsGood: false, Problem: { } why }) KeepBroken(all.Linux, why);
        Tell();
        return all;
    }, stop);

    /// <summary>In the recycle bin every file has a name of chance. Where it was says more, and then its system.</summary>
    private static string LostName(FoundDisk disk) => disk.Name.Length > 0 ? disk.Name
        : !disk.IsDeleted ? Engine.NameFrom(disk.File, disk.System, disk.Release)
        : disk.From.Length > 0 || disk.System.Length > 0 ? Engine.NameFrom(disk.From.Replace('\\', Path.DirectorySeparatorChar), disk.System, disk.Release)
        : Path.GetFileName(disk.File) is "ext4.vhdx" ? Path.GetFileName(Path.GetDirectoryName(disk.File))! : Path.GetFileName(disk.File);

    private Search Walk()
    {
        lock (gate)
        {
            // A drive that came since is found by a new walk.
            if (search is not null && (!search.All.IsCompleted || Environment.TickCount64 - search.Began <= 10_000)) return search;
            var fresh = search = new Search();
            fresh.All = Quietly(() => engine.FindLinux(disk => { if (disk is { IsLinux: true } or { IsUncertain: true }) fresh.Disks[disk.File] = disk; }, closing.Token));
            return fresh;
        }
    }

    public async Task<IReadOnlyList<FoundLinux>> Others(CancellationToken stop)
    {
        var now = Walk();
        await Task.WhenAny(now.All, Task.Delay(Glance, stop)).ConfigureAwait(false);
        stop.ThrowIfCancellationRequested();
        return await Task.Run(() => Unused([.. now.Disks.Values.Where(disk => disk.IsLinux && File.Exists(disk.File))]), stop).ConfigureAwait(false);
    }

    /// <summary>
    /// One line for each Linux that is not on the list: its disk, otherwise its newest good backup, otherwise the one that is damaged.
    /// A disk that this app didn't make has no name of its own, so each of them is a Linux for itself, also when its folder is called like another one.
    /// </summary>
    private IReadOnlyList<FoundLinux> Unused(IReadOnlyList<FoundDisk> disks)
    {
        var list = engine.Wsl.List();
        var free = disks.Where(disk => list.All(linux => !Engine.SameFolder(linux.Disk, disk.File))).ToArray();
        FoundLinux Disk(FoundDisk disk, string name) => new(disk.File, name, Called.Words(disk.System, disk.Release), disk.Changed.ToLocalTime(), disk.Bytes, true, IsForeign: Engine.IsForeign(disk.File), Account: disk.Account, IsKept: Engine.IsKept(disk.File));
        var known = free.Where(disk => disk.Name.Length > 0).Select(disk => Disk(disk, disk.Name))
            .Concat(engine.Backups().Where(backup => backup is { IsAway: false, IsDisk: false }).Select(backup => new FoundLinux(backup.File, backup.Name, Called.Words(backup.System, backup.Release), backup.Made.ToLocalTime(), backup.Bytes, false, backup.IsDamaged ? Problem.BackupDamaged : "", backup.IsForeign, backup.Proof)))
            .Where(one => list.All(linux => !linux.Name.Equals(one.Name, StringComparison.OrdinalIgnoreCase)))
            .GroupBy(one => one.Name, StringComparer.OrdinalIgnoreCase).Select(same => same.OrderBy(one => one.Problem.Length > 0).ThenByDescending(one => one.IsDisk && !one.IsKept).ThenByDescending(one => one.Made).First()).ToList();
        // All of them can be brought in with one press, so no two have the same name.
        var taken = new HashSet<string>([.. list.Select(linux => linux.Name), .. known.Select(one => one.Name)], StringComparer.OrdinalIgnoreCase);
        foreach (var disk in free.Where(disk => disk.Name.Length == 0).OrderBy(disk => disk.File, StringComparer.OrdinalIgnoreCase))
        {
            string first = Engine.NameFrom(disk.File, disk.System, disk.Release), name = first;
            for (int number = 2; !taken.Add(name); number++) name = $"{first}-{number}";
            known.Add(Disk(disk, name));
        }
        return [.. known.OrderBy(one => one.Problem.Length > 0).ThenBy(one => one.IsForeign).ThenBy(one => one.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    // ---- Work

    public Task TakeBack(Target linux) => Task.Run(async () =>
    {
        foreach (var work in Unfinished().Cast<EngineWork>().Where(work => work.IsAbout(linux.Id)))
        {
            if (work.IsRunning || !work.Now.CanGiveUp) throw new Problem(Problem.TargetBusy, "", ("name", linux.Name), ("waits", work.IsRunning ? "" : "yes"));
            await work.GiveUp(closing.Token).ConfigureAwait(false);
        }
    });

    public IReadOnlyList<IWork> Unfinished() => [.. engine.Unfinished(Unreadable).Where(job => job.Note["due"].Length == 0).Select(Work)]; // A backup by itself goes on by itself.

    private EngineWork Work(Job job) => works.GetOrAdd(job.Note.Id, _ => new EngineWork(this, job));

    public IWork Install(Wish wish) => Work(engine.Install(wish.System, wish.Name, engine.FreeFolder(wish.Folder), wish.User, wish.AsksPassword ? AdminRight.Asks : AdminRight.Free, makeDefault: wish.IsFirst || engine.Wsl.List().All(linux => Engine.Owner(linux).Length > 0), release: wish.Release));
    public IWork Backup(Target linux, LinuxUse seen, string remark = "", bool asDisk = false) => Work(engine.Backup(linux, engine.PlanOf(linux.Id)?.Folder ?? engine.BackupFolder(linux.Folder), remark, seen, asDisk: asDisk));
    /// <summary>The restored one is made beside today's, so it needs a folder of its own: "Shop-2" beside "Shop", and the next time "Shop" again.</summary>
    public IWork GoBack(Target linux, Saved backup, LinuxUse seen) => Work(engine.GoBack(linux, backup.File, engine.FreeFolder(Engine.Unnumbered(engine.BackFolder(linux.Id) is { } wanted ? Path.Combine(wanted, linux.Name) : linux.Folder)), engine.PlanOf(linux.Id)?.Folder ?? engine.BackupFolder(linux.Folder), seen, isTrusted: backup.NeedsYes));
    public string? BackFolder(Target linux) => engine.BackFolder(linux.Id);
    public Task SetBackFolder(Target linux, string? folder) => Of(linux, () => { engine.SetBackFolder(linux, folder); return Task.FromResult(true); }, closing.Token);
    public Task SetNewFolder(string? folder) => Task.Run(() => { engine.SetNewFolder(folder); Tell(); });
    public Task<LinuxData> DataOf(Target linux, CancellationToken stop) => Of(linux, () => engine.DataOf(linux, stop), stop);
    public IWork Rebuild(Target linux, Wish wish, LinuxData data, LinuxUse seen) => Work(engine.Rebuild(linux, wish.System, wish.Name, engine.FreeFolder(wish.Folder), engine.PlanOf(linux.Id)?.Folder ?? engine.BackupFolder(linux.Folder), data, wish.AsksPassword ? AdminRight.Asks : AdminRight.Free, seen));
    public IWork UseDisk(Target linux, FoundDisk disk) => Work(engine.UseDisk(linux, disk.Identity.Length > 0 ? disk : Disk(disk.File)));
    public IWork Move(Target linux, string folder, LinuxUse seen, bool keepsRights = false) => Work(engine.Move(linux, engine.FreeFolder(folder), seen, keepsRights));
    public IWork Copy(Target linux, string name, string folder, LinuxUse seen, bool keepsRights = false) => Work(engine.Copy(linux, name, engine.FreeFolder(folder), seen, keepsRights));
    public IWork Beside(Saved backup, string name, string folder) => Work(backup.IsDisk ? engine.BringDisk(Disk(backup.File), name, engine.FreeFolder(folder), backup.NeedsYes) : engine.Restore(backup.File, name, engine.FreeFolder(folder), backup.NeedsYes));
    public IWork Shrink(Target linux, bool clean, LinuxUse seen) => Work(engine.Shrink(linux, clean, seen));
    public IWork Remove(Target linux, string typed, LinuxUse seen) => Work(engine.Remove(linux, typed, seen));
    public IWork TakeOff(Target linux, string typed) => Work(engine.TakeOff(linux, typed));
    public IWork TakeOut(Saved backup, IReadOnlyList<string> paths, string folder) => Work(engine.TakeOut(backup.File, paths, folder));
    public IWork PutBack(Target linux, Saved backup, IReadOnlyList<string> paths, string name) => Work(engine.PutBack(linux, backup.File, paths, name));
    public IWork Add(FoundLinux found, string name, bool asCopy, string folder = "")
    {
        string into = engine.FreeFolder(folder.Length > 0 ? folder : Path.Combine(this.folder.Length > 0 ? this.folder : Roomy(desk.Drives) + Path.DirectorySeparatorChar + "Linux", name));
        return Work(!found.IsDisk ? engine.Restore(found.File, name, into, found.NeedsYes) : asCopy ? engine.BringDisk(Disk(found.File), name, into, found.NeedsYes) : engine.AddDisk(Disk(found.File), name, found.NeedsYes));
    }

    public Task<LinuxUpdates> Updates(Target linux, CancellationToken stop) => Of(linux, () => engine.Updates(linux, stop), stop);
    public IWork Update(Target linux) => Work(engine.Update(linux));
    public IWork Repair(Target linux, Problem cause) => Work(cause.Code == Problem.FirstGeneration ? engine.ConvertOld(linux) : engine.Repair(linux));

    public bool? KeepsRunning() => engine.KeepsRunning();
    public Task KeepRunning(bool on) => Task.Run(() => engine.KeepRunning(on));

    public IWork UpdateWindows(IReadOnlyList<Ending> seen) => Work(engine.UpdateWsl(offered!, seen));
    public IWork RepairWindows(IReadOnlyList<Ending> seen) => Work(engine.RepairWsl(seen));
    public IWork RenewNetwork(IReadOnlyList<Ending> seen) => Work(engine.RenewNetwork(seen));
    /// <summary>When WSL itself is gone nothing runs in it, and just then somebody wants to repair it.</summary>
    public Task<IReadOnlyList<Ending>> Ends(CancellationToken stop) => Task.Run<IReadOnlyList<Ending>>(async () =>
    {
        try { return await engine.EndsWithWsl(stop).ConfigureAwait(false); }
        catch (Problem problem) when (problem.Code is Problem.NoWsl or Problem.OldWsl or Problem.WindowsFailed) { return []; }
    }, stop);
    public Task<AppRelease?> NewestApp(CancellationToken stop) => Task.Run(() => engine.NewestApp(Version, stop), stop);
    /// <summary>The version of this app, as its build wrote it. What comes behind a plus sign only says from which source.</summary>
    public static string Version { get; } = (System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(Manager).Assembly)?.InformationalVersion ?? "0.0.0").Split('+')[0];

    private FoundDisk Disk(string file) => engine.DiskIn(file) ?? throw new Problem(Problem.NotLinux, "", ("file", file));

    /// <summary>Work ended, well or not. What Windows does for it later is brought up to date, and the window looks again.</summary>
    internal void Ended(Note note)
    {
        afterRestart.Remove(note.Id);
        if (note.Kind == "repair" && Guid.TryParse(note["id"], out var linux))
        {
            if (note.State == JobState.Done) broken.TryRemove(linux, out _);
            else if (note.State == JobState.Failed) KeepBroken(linux, new Problem(note.ProblemCode, note.ProblemDetail, [.. note.ProblemFacts.Select(fact => (fact.Key, fact.Value))]));
        }
        KeepStart();
        if (note.State is JobState.Done or JobState.GivenUp && engine.IsWaitedFor(note.Id)) looksAtPlans = true;
        Tell();
    }
    internal bool GoesOn(string job) => afterRestart.Contains(job);
    internal Engine Engine => engine;

    // ---- Small things that are done at once

    public async Task Open(Target linux)
    {
        await Home(linux).ConfigureAwait(false);
        desk.Open(linux.Id, "~", Shell);
        Tell();
    }

    public async Task Start(Target linux)
    {
        await Home(linux).ConfigureAwait(false);
        await Task.Run(() => engine.Start(linux, closing.Token)).ConfigureAwait(false);
        Tell();
    }

    public async Task OpenFiles(Target linux, string folder = "")
    {
        string home = await Home(linux).ConfigureAwait(false);
        desk.Show($@"\\wsl.localhost\{linux.Name}{(folder.Length > 0 ? folder : home).Replace('/', '\\')}");
    }

    /// <summary>Start it first. When that fails, the window that would open could only show an error of Linux, so the list says what is wrong and what helps.</summary>
    private async Task<string> Home(Target linux)
    {
        try
        {
            string home = await Task.Run(() => engine.Home(linux, closing.Token)).ConfigureAwait(false);
            if (broken.TryRemove(linux.Id, out _)) Tell();
            return home;
        }
        catch (Problem problem)
        {
            if (KeepBroken(linux.Id, problem)) Tell();
            throw;
        }
    }

    /// <summary>Why a Linux doesn't start. An error of WSL while it starts one is the same for the person as an error of that Linux. Every other problem is not its own.</summary>
    /// <returns>The list says something else now.</returns>
    private bool KeepBroken(Guid linux, Problem problem)
    {
        if (problem.Code == Problem.WindowsFailed) problem = new Problem(Problem.LinuxFailed, problem.Detail);
        if (problem.Code is not (Problem.LinuxFailed or Problem.NoAnswer or Problem.NoSpace or Problem.DiskDamaged)) return false;
        bool isNew = !broken.TryGetValue(linux, out var known) || known.Why.Code != problem.Code;
        broken[linux] = (problem, Environment.TickCount64);
        return isNew;
    }

    public Task SetBackupFolder(string folder) => Task.Run(() => { engine.SetBackupFolder(folder); Tell(); });
    public Task LeaveBackup(Target linux) => Task.Run(() => { engine.LeaveQuestion(linux.Id, DateTime.Now); Tell(); });
    public Task SetPlan(Target linux, BackupPlan? plan) => Task.Run(() =>
    {
        if (plan is null) engine.EndPlan(linux.Id);
        else engine.SetPlan(linux, plan.Folder, plan.Day, plan.Keep);
        KeepTask();
        Tell();
    });
    public Task Stop(Target linux, LinuxUse seen) => Task.Run(async () => { await engine.Stop(linux, seen, closing.Token).ConfigureAwait(false); Tell(); });
    public Task ShutDown(IReadOnlyList<Ending> seen) => Task.Run(async () => { await engine.ShutDown(seen, closing.Token).ConfigureAwait(false); Tell(); });
    public Task MakeFirst(Target linux) => Task.Run(async () => { await engine.MakeDefault(linux, closing.Token).ConfigureAwait(false); Tell(); });
    public Task<bool> ChoosePassword(Target linux, string login) => Task.Run(() => engine.ChoosePassword(linux, login, closing.Token));
    public Task SetAsks(Target linux, string login, bool asks) => Task.Run(() => engine.SetRight(linux, login, asks ? AdminRight.Asks : AdminRight.Free, closing.Token));
    public Task Forget(Target linux, SshKey key) => Task.Run(() => engine.Forget(linux, key, closing.Token));
    public Task RestartPc()
    {
        try { desk.Restart(); }
        catch (System.ComponentModel.Win32Exception error)
        {
            Log?.Invoke($"Windows did not restart: {error.NativeErrorCode} {error.Message}");
            return Task.FromException(new Problem(Problem.WindowsFailed, error.Message, ("work", "restart")));
        }
        return Task.CompletedTask;
    }

    // ---- Without a press

    /// <summary>Windows opens the app once after a restart for which work waits.</summary>
    private void KeepStart()
    {
        try { OpensAgain = engine.KeepNextStart(next, program); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log?.Invoke("Windows doesn't open the app after the restart: " + error.Message); OpensAgain = false; }
    }

    /// <summary>Windows starts the app once an hour while a plan is on. Without this task the backups by themselves would only be made while the window is open, so a refusal of Windows is told.</summary>
    private void KeepTask()
    {
        try { engine.KeepTask(tasks, program, "--backups", DateTime.Now); noTask = null; }
        catch (Problem problem) { noTask = problem; Log?.Invoke("No task for the automatic backups: " + problem.Message); }
    }

    /// <summary>Make the backups that are due. An open window does it as well, because nobody knows which of both comes first. The engine lets only one work.</summary>
    public Task RunPlans(CancellationToken stop) => Task.Run(async () =>
    {
        await engine.RunPlans(DateTime.Now, Unreadable, stop).ConfigureAwait(false);
        KeepTask();
        Tell();
    }, stop);

    /// <summary>
    /// What Windows says after a start without a window. A message that it did not take comes again within the hour, one that was shown a week later, and it goes when the trouble is over.
    /// </summary>
    /// <param name="show">Show it, and say whether Windows took it.</param>
    public async Task TellLate(Func<LinuxRow, bool> show, Action<LinuxRow> takeBack, CancellationToken stop)
    {
        var all = await Look(stop).ConfigureAwait(false);
        var late = engine.ToTell(DateTime.Now);
        foreach (var row in all.Linux.Where(row => row.IsMine))
        {
            if (row.Asks is not (BackupQuestion.Failed or BackupQuestion.AlwaysInUse)) takeBack(row);
            else if (late.ContainsKey(row.Linux.Id) && show(row)) engine.Told(row.Linux.Id, DateTime.Now);
        }
    }

    private Func<bool> isSeen = () => false;
    /// <summary>The work that a backup by itself waited for is over.</summary>
    private volatile bool looksAtPlans;
    private Task? watch;
    /// <summary>The window can be made anew, for example in another language. There is one watch all the same.</summary>
    public void Watch(Func<bool> isSeen)
    {
        this.isSeen = isSeen;
        watch ??= Task.Run(Watch);
    }

    /// <summary>What changes outside every few seconds, and once an hour the backups that are due.</summary>
    private async Task Watch()
    {
        var looks = TimeSpan.FromSeconds(4);
        long hour = Environment.TickCount64;
        string before = "";
        // They take minutes, and meanwhile the window looks on. Otherwise the list would say what was true before them.
        var plans = Task.CompletedTask;
        using var timer = new PeriodicTimer(looks);
        try
        {
            do
            {
                if (isSeen())
                    await Quietly(async () =>
                    {
                        string now = await Outside().ConfigureAwait(false);
                        if (before.Length > 0 && now != before) Tell();
                        before = now;
                    }).ConfigureAwait(false);
                if (!plans.IsCompleted || Environment.TickCount64 < hour && !looksAtPlans) continue;
                looksAtPlans = false;
                hour = Environment.TickCount64 + 3_600_000;
                plans = Quietly(() => RunPlans(closing.Token));
            }
            while (await timer.WaitForNextTickAsync(closing.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>What another program can change: the list of Windows, what runs, what is saved by itself, and the drives.</summary>
    private async Task<string> Outside()
    {
        var list = engine.Wsl.List();
        var runs = list.Count == 0 ? new HashSet<Guid>() : await engine.Wsl.Running(closing.Token).ConfigureAwait(false);
        var saves = engine.SavedNow();
        return string.Join('\n', [.. list.Select(linux => $"{linux.Id} {linux.Name} {linux.Folder} {linux.IsDefault} {linux.State} {runs.Contains(linux.Id)} {saves.Contains(linux.Id)} {File.Exists(linux.Disk)}"), .. desk.Drives.Select(drive => drive.Name), "."]);
    }

    private void Tell() => Changed?.Invoke();
    private void Unreadable(string path, Exception error) => Log?.Invoke($"Not readable: {path}. {error.Message}");

    /// <summary>For looks that nobody ordered. A failure stands in the log, and the next look comes anyway.</summary>
    private async Task Quietly(Func<Task> look)
    {
        try { await look().ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is Problem or IOException or UnauthorizedAccessException) { Log?.Invoke(error.Message); }
    }
}

/// <summary>A job of the engine, as the window follows it.</summary>
internal sealed class EngineWork : IWork, IHasRelease
{
    /// <summary>What an installation takes after the download on an ordinary PC.</summary>
    private static readonly TimeSpan Rest = TimeSpan.FromSeconds(40);
    private readonly Manager manager;
    private readonly Job job;
    private (long At, double Done) from;

    public EngineWork(Manager manager, Job job)
    {
        (this.manager, this.job) = (manager, job);
        Making = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(job.Note.Id)).AsSpan(0, 16));
        Linux = Guid.TryParse(job.Note["id"], out var id) ? id : IsAboutFile ? Saved.IdOf(job.Note["backup"]) : Making;
        job.Changed += now => { Measure(now); Changed?.Invoke(now); };
    }

    /// <summary>The Linux that it works on. An installation has none, so it stands under the one that it makes.</summary>
    public Guid Linux { get; }
    /// <summary>The Linux that it makes is not in the list of Windows yet. Its row has an ID of its own, because a copy is made beside the one that it comes from.</summary>
    public Guid Making { get; }
    /// <summary>It works on this Linux. After going back the new one has the place of the one that the work was ordered for.</summary>
    public bool IsAbout(Guid linux) => Linux == linux || Fact("made") == linux.ToString();
    /// <summary>It only reads or copies this backup, so it can be taken back without a loss.</summary>
    public bool IsAbout(string backup) => IsAboutFile && Engine.SameFolder(job.Note["backup"], backup);
    /// <summary>A check that found damage is no unfinished work. The backup says it from now on.</summary>
    public bool HasAnswered => job.Note is { Kind: "check-backup", State: JobState.Failed };
    private bool IsAboutFile => job.Note.Kind is "check-backup" or "copy-backup";
    public string Makes => job.Note.Kind switch { "install" or "restore" or "add-disk" or "bring-disk" => job.Note["name"], "copy" or "rebuild" => job.Note["newName"], _ => "" };
    /// <summary>The version of the system that it installs, as the person chose it. Empty for one without a choice.</summary>
    public string Release => job.Note.Kind == "install" && Enum.TryParse<Distro>(job.Note["system"], out var system) ? Images.Releases(system).FirstOrDefault(one => one.Id == job.Note["version"] || job.Note["version"].Length == 0)?.Name ?? job.Note["version"] : "";
    /// <summary>The tools that it adds.</summary>
    public IReadOnlyList<string> Tools => job.Note is { Kind: "tools" or "tool" } note && note["update"].Length == 0 ? note["tools"].Split(',') : [];
    public bool IsRunning { get; private set; }
    public string Folder => Fact("into") is { Length: > 0 } into ? into : job.Note["newFolder"] is { Length: > 0 } other ? other : job.Note["folder"];
    public string User => job.Note["user"] is { Length: > 0 } user ? user : job.Note["who"] is { Length: > 0 } who ? who : Fact("login");
    public bool AsksPassword => job.Note.Kind is "install" or "rebuild" && job.Note["right"] == "asks";
    public JobProgress Now => job.Progress();
    public bool GoesOn => manager.GoesOn(job.Note.Id);
    public event Action<JobProgress>? Changed;
    public TimeSpan? Left { get; private set; }
    public long Kept => IsRunning ? 0 : job.Kept;

    public async Task Run(CancellationToken stop)
    {
        IsRunning = true;
        try { await Task.Run(() => manager.Engine.Run(job, stop), CancellationToken.None).ConfigureAwait(false); }
        finally { (IsRunning, Left) = (false, null); manager.Ended(job.Note); }
    }

    public async Task GiveUp(CancellationToken stop)
    {
        IsRunning = true;
        try { await Task.Run(() => manager.Engine.GiveUp(job, stop), CancellationToken.None).ConfigureAwait(false); }
        finally { IsRunning = false; manager.Ended(job.Note); }
        if (job.Note.State != JobState.GivenUp) throw new Problem(job.Note.ProblemCode, job.Note.ProblemDetail, [.. job.Note.ProblemFacts.Select(fact => (fact.Key, fact.Value))]);
    }

    private string Fact(string name) => job.Note.Facts.GetValueOrDefault(name, "");

    /// <summary>Only a download says how fast it is. Until it has run for some seconds nobody knows, and a wrong time is worse than none.</summary>
    private void Measure(JobProgress now)
    {
        var step = now.Steps.FirstOrDefault(step => step.State == StepState.Running);
        if (now.Kind != "install" || step is not { Id: "download", Total: > 0, Done: > 0 } || now.WaitsFor.Length > 0) { (Left, from) = (null, default); return; }
        long time = Environment.TickCount64;
        if (from.At == 0) { from = (time, step.Done); return; }
        double seconds = (time - from.At) / 1000d, speed = (step.Done - from.Done) / Math.Max(seconds, 0.001);
        if (seconds >= 4 && speed > 0) Left = TimeSpan.FromSeconds((step.Total - step.Done) / speed) + Rest;
    }
}

/// <summary>Names of systems and logins, made from what Windows and the publishers write.</summary>
internal static partial class Called
{
    /// <summary>"ubuntu" and "26.04", or "debian" and "Debian GNU/Linux 13 (trixie)", or the name of an image.</summary>
    public static string Words(string system, string release)
    {
        string both = system + " " + release;
        string name = both.Contains("ubuntu", StringComparison.OrdinalIgnoreCase) ? "Ubuntu" : both.Contains("debian", StringComparison.OrdinalIgnoreCase) ? "Debian" : both.Contains("centos", StringComparison.OrdinalIgnoreCase) ? "CentOS Stream"
            : system.Length > 0 ? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(system) : release;
        // The name of an image has numbers that are no version of the system. Only Ubuntu writes its own there.
        bool isImage = release.EndsWith(".wsl", StringComparison.OrdinalIgnoreCase);
        var number = isImage ? YearMonth().Match(release) : Version().Match(release);
        // Until version 8 there was one without Stream, and both say the same about themselves.
        if (name == "CentOS Stream" && !both.Contains("stream", StringComparison.OrdinalIgnoreCase) && number.Success && !isImage && double.Parse(number.Value, CultureInfo.InvariantCulture) < 9) name = "CentOS";
        return number.Success && !name.Contains(number.Value) ? $"{name} {number.Value}" : name;
    }

    /// <summary>A login for Linux from the one of Windows: "Maria Popescu" becomes "maria".</summary>
    public static string Login(string person)
    {
        var letters = person.Split(' ', '.', '@')[0].Normalize(NormalizationForm.FormD).ToLowerInvariant().Where(letter => letter is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_').SkipWhile(letter => letter is not (>= 'a' and <= 'z')).Take(32);
        return string.Concat(letters) is { Length: > 0 } login ? login : "user";
    }

    [GeneratedRegex(@"\d+(\.\d+)?")] private static partial Regex Version();
    [GeneratedRegex(@"\d\d\.\d\d")] private static partial Regex YearMonth();
}
