using Jsy.Desktop;
using Jsy.Desktop.Testing;
using WslManager.App;

namespace WslManager.App.Tests;

/// <summary>
/// Answers the window in place of the engine, with invented systems, names and times. It touches nothing on the PC.
/// Every state can be chosen: none yet, halfway, cut off, a disk that is missing, a program that starts after the question.
/// </summary>
public sealed partial class SampleManager : IManager
{
    /// <summary>The folders of the invented person in Linux and in Windows.</summary>
    public const string Home = "/home/maria", Profile = @"C:\Users\maria";

    private static readonly DateTime today = Lang.Now.Date;
    private readonly List<LinuxRow> all;
    private readonly List<IWork> unfinished = [];

    /// <summary>Every backup there is. The last one of a Linux is the newest of them.</summary>
    private readonly List<Saved> kept = [];

    public SampleManager(params LinuxRow[] all)
    {
        this.all = [.. all];
        foreach (var row in all) if (row.Last is { } last) Keep(row.Name, row.System, last);
    }

    private void Keep(string linux, string system, Saved one) =>
        kept.Add(one with { File = one.File.Length > 0 ? one.File : $@"{folder}\{linux}-{one.Made:yyyyMMdd-HHmmss}.tar.gz", Linux = linux, System = system, Number = Guid.NewGuid().ToString() });
    private Saved? LastOf(string linux) => kept.Where(one => one.Linux == linux && !one.IsForeign).MaxBy(one => one.Made) is { } last ? Now(last) : null;
    private Saved Now(Saved one) => one with { IsAway = one.File.StartsWith(Away) || Drives.All(drive => !one.File.StartsWith(drive.Name)) };

    private static readonly InventedDrives computer = new();

    /// <summary>The fields for a folder ask this computer, and never the one on which the checks run. So they say the same everywhere, and no picture shows its drives.</summary>
    public void Ground()
    {
        Shown = this;
        foreach (char letter in "CDEFG") computer.Gone($"{letter}:");
        foreach (var drive in Drives)
        {
            computer.Drive(drive.Name, drive.Free);
            foreach (string name in new[] { "Linux", "Downloads" }) computer.Folder($@"{drive.Name}\{name}");
        }
        foreach (string there in new[] { @"C:\Backups", @"D:\WSL backups", @"D:\Old PC", @"D:\Invoices", folder }) computer.Folder(there);
    }

    public event Action? Changed;

    /// <summary>What runs in each Linux, by its name.</summary>
    public Dictionary<string, LinuxUse> Running { get; } = [];
    public IReadOnlyList<PcDrive> Drives { get; set; } = [new("C:", 61L << 30, 475L << 30), new("D:", 410L << 30, 931L << 30)];
    public List<string> Done { get; } = [];
    /// <summary>The questions of the window whose answer comes only when the check gives it, by their name in <see cref="IManager"/>.</summary>
    public HashSet<string> AnswersLater { get; } = [];
    /// <summary>Those that were asked, in their order. The check answers each of them.</summary>
    public List<Question> Asked { get; } = [];

    /// <summary>Where the next work stops by itself: the step and how much of it is done. Null lets it run to its end.</summary>
    public (string Step, double Share)? Hold { get; set; }
    /// <summary>The step in which a job is waiting now.</summary>
    public string Held { get; set; } = "";
    /// <summary>The image is on the PC from an earlier installation, so nothing is downloaded.</summary>
    public bool HasDownload { get; set; }
    /// <summary>The work that is held there.</summary>
    internal SampleWork? HeldWork { get; set; }
    /// <summary>Whether what came in last was copied, or used where it lies.</summary>
    public bool? CameAsCopy { get; private set; }

    // ---- For pictures, which wait until the work stands where they show it

    /// <summary>The one of the window that opened last. Each picture has its own.</summary>
    internal static SampleManager? Shown { get; private set; }
    /// <summary>How many times faster the invented work goes than a person would see it.</summary>
    internal static double Pace { get; set; } = 1;
    private int begun, moving;
    /// <summary>Work began, and all of it has ended or is held at its step.</summary>
    internal bool Stands => Volatile.Read(ref begun) > 0 && Volatile.Read(ref moving) == 0;
    internal void Moves(bool isMoving) { if (isMoving) { Interlocked.Increment(ref begun); Interlocked.Increment(ref moving); } else Interlocked.Decrement(ref moving); }

    /// <summary>The code with which the next work fails at a step, and what is said about it.</summary>
    public (string Step, Problem Cause)? Fails { get; set; }
    public Problem? LookFails { get; set; }
    /// <summary>What the engine says to new work on a Linux, for example that earlier work isn't finished.</summary>
    public Problem? Refused { get; set; }
    /// <summary>Why nobody can look for an earlier Linux.</summary>
    public Exception? OthersFail { get; set; }
    public List<FoundLinux> Found { get; } = [];
    public string Blocked { get; set; } = "";
    public bool HasPassword { get; set; }

    /// <summary>A program starts in Shop after the person answered the first question.</summary>
    public bool StartsLater { get; set; }

    public static Linux Of(string name, string folder, LinuxState state = LinuxState.Ready, bool isDefault = false) => new(Guid.NewGuid(), name, folder, isDefault, state);
    public static Saved Backup(int daysAgo, int hour, int minute, double gigabytes, string remark = "") => new("", today.AddDays(-daysAgo).AddHours(hour).AddMinutes(minute), (long)(gigabytes * (1L << 30)), remark);

    /// <summary>Four systems on an ordinary morning, and one that belongs to another program.</summary>
    public static SampleManager Four(bool isMissing = true)
    {
        var week = new BackupPlan(@"D:\Linux", DayOfWeek.Sunday, 3, Made: 3);
        var made = new SampleManager(
            new(Of("Work", isMissing ? @"E:\Linux\Work" : @"D:\Linux\Work"), isMissing ? RowNow.DiskMissing : RowNow.Ready, "CentOS Stream 10", 42L << 30, Backup(5, 19, 2, 9.8), Used: today.AddDays(-1), IsDriveAway: isMissing),
            new(Of("Shop", @"C:\Linux\Shop", isDefault: true), RowNow.Running, "Ubuntu 24.04", 18L << 30, Backup(0, 7, 40, 1.9), week, today.AddHours(8)),
            new(Of("Test", @"C:\Linux\Test"), RowNow.Ready, "Debian 13", 3L << 30, Used: today.AddDays(-9), Asks: BackupQuestion.NoBackup),
            new(Of("Ubuntu", Profile + @"\AppData\Local\wsl\{5f1c2b7e-90d4-4a36-8c1f-27ab6e03d915}"), RowNow.Running, "Ubuntu 26.04", 21L << 30, Backup(5, 20, 0, 4.1), week with { WaitsSince = today.AddHours(6) }, today.AddDays(-2)),
            new(Of("docker-desktop", Profile + @"\AppData\Local\Docker\wsl\main"), RowNow.BelongsToOther, "", 9L << 30, Owner: "Docker Desktop"));
        made.Keep("Shop", "Ubuntu 24.04", Backup(4, 18, 5, 1.8, "Before the update") with { Checked = today.AddDays(-1).AddHours(9) });
        made.Keep("Shop", "Ubuntu 24.04", Backup(5, 20, 0, 1.7));
        // One of each kind that needs a word: made by another program, without a checksum, damaged, away, a whole disk, and those of a Linux that is gone.
        made.Keep("Ubuntu", "Ubuntu 24.04", Backup(96, 21, 14, 3.2, "Before Ubuntu 26.04") with { File = @"D:\WSL backups\ubuntu-20260802.tar.gz", IsForeign = true, Proof = Proof.Beside });
        made.Keep("Blog", "Ubuntu 24.04", Backup(25, 20, 10, 2.2, "The last one before I removed it") with { Checked = today.AddDays(-3).AddHours(18) });
        made.Keep("Notes", "", Backup(140, 11, 32, 0.9) with { File = @"D:\Downloads\notes-rootfs.tar.gz", IsForeign = true, Proof = Proof.None });
        made.Keep("Old", "Debian 12", Backup(299, 16, 45, 0.7) with { Problem = Problem.BackupDamaged, Damaged = today.AddDays(-6).AddHours(12), Expected = 1130L << 20 });
        made.Keep("Office", "Debian 13", Backup(39, 11, 5, 6) with { File = @"D:\WSL backups\Office.vhdx", IsDisk = true, IsForeign = true, Proof = Proof.None });
        if (isMissing) made.Keep("Work", "CentOS Stream 10", Backup(12, 19, 0, 9.6) with { File = $@"E:\Backups\Work-{today.AddDays(-12):yyyyMMdd}-190000.tar.gz" });
        made.Running["Shop"] = new LinuxUse(true,
        [
            new("npm run dev", "/projects/shop", "maria", today.AddHours(8).AddMinutes(5), 1, [5173], ["1"]),
            new("python3 train.py", "~/model", "maria", today.AddHours(8).AddMinutes(20), 2, [], ["2"]),
            new("postgresql", "", "postgres", today.AddHours(7).AddMinutes(41), 1, [5432], ["3"])
        ], 1, [new("/projects", "disk", "/dev/sde", 50L << 30, 21L << 30), new("/media/photos", "network", "//nas/photos", 3600L << 30, 1200L << 30), new(Home + "/invoices", "windows", @"D:\Invoices", 0, 0)]);
        return made;
    }

    public static SampleManager Empty() => new() { Drives = [new("C:", 214L << 30, 475L << 30), new("D:", 410L << 30, 931L << 30)] };

    public async Task<Pc> Look(CancellationToken stop)
    {
        await Task.Yield();
        if (LookFails is { } wrong) throw wrong;
        return new Pc([.. all.Select(row => row with { Last = LastOf(row.Name) })], Drives, new Proposal([Distro.Ubuntu, Distro.Debian, Distro.CentOS], "maria", newFolder ?? @"C:\Linux", all.Count == 0, Drives.Count > 1 ? folder : @"C:\Backups", Blocked, newFolder is not null, Releases), [.. unfinished.Where(work => work.Now.Kind is "check-backup" or "copy-backup" || work.Now.Kind == "go-back" && all.All(row => row.Linux.Id != work.Linux))]);
    }

    public BackupPlan? PlanOf(string name) => all.First(row => row.Name == name).Plan;
    public Target Named(string name) => Target.Of(all.First(row => row.Name == name).Linux);
    public string NameOf(string id) => all.FirstOrDefault(row => row.Id == id)?.Name ?? "none";
    private LinuxRow Row(Target linux) => all.First(row => row.Linux.Id == linux.Id);
    public Task<LinuxUse> Uses(Target linux, CancellationToken stop) => Task.FromResult(Running.GetValueOrDefault(linux.Name, LinuxUse.None));

    private static readonly Dictionary<Distro, IReadOnlyList<Release>> Releases = new() { [Distro.Ubuntu] = [new("26.04", "26.04 LTS", 2031), new("24.04", "24.04 LTS", 2029, HasTools: false), new("22.04", "22.04 LTS", 2027, HasTools: false)], [Distro.Debian] = [new("13", "13", 2030)], [Distro.CentOS] = [new("10", "10", 2030)] };
    private string folder = @"D:\Linux";
    /// <summary>A drive with backups that is not connected.</summary>
    public string Away = "none";
    public Task SetBackupFolder(string folder) { this.folder = folder; Done.Add("backups to " + folder); return Task.CompletedTask; }

    public Task<IReadOnlyList<Saved>> Backups(Target linux, CancellationToken stop) => Task.FromResult<IReadOnlyList<Saved>>([.. kept.Where(one => one.Linux == linux.Name).OrderByDescending(one => one.Made).Select(Now)]);
    public Task<IReadOnlyList<Saved>> AllBackups(CancellationToken stop) => Task.FromResult<IReadOnlyList<Saved>>([.. kept.Select(Now)]);
    private void Change(string file, Func<Saved, Saved> how) { int at = kept.FindIndex(one => one.File == file); if (at >= 0) kept[at] = how(kept[at]); Tell(); }

    /// <summary>How many backups come to the list when somebody looks in a folder or on all drives. The second look finds nothing new.</summary>
    public int Finds = 1;
    public Task<int> LookIn(string folder)
    {
        for (; Finds > 0; Finds--) Keep("Photos", "Debian 13", Backup(60 + Finds, 14, 20, 1.1) with { File = $@"{folder}\Photos-{Finds}.tar.gz" });
        Tell();
        return Task.FromResult(kept.Count(one => System.IO.Path.GetDirectoryName(one.File) == folder));
    }
    public async Task<int> FindBackups(CancellationToken stop) { int before = kept.Count; await LookIn(@"D:\Old PC"); return kept.Count - before; }
    public Task ShowFile(string file) { Done.Add("show " + file); return Task.CompletedTask; }
    public Task TakeBack(Saved backup) { unfinished.RemoveAll(work => work.Linux == backup.Id); return Task.CompletedTask; }
    public Task Describe(Saved backup, string remark) { Change(backup.File, one => one with { Remark = remark }); Done.Add("note " + remark); return Task.CompletedTask; }
    public Task RemoveBackup(Saved backup) { kept.RemoveAll(one => one.File == backup.File); Done.Add("remove " + backup.File); Tell(); return Task.CompletedTask; }
    public IWork Check(Saved backup) => new SampleWork(this, "check-backup", System.IO.Path.GetFileName(backup.File), backup.Id, "", "", [("read", backup.Bytes, 4)], _ => Change(backup.File, one => one with { Checked = Lang.Now, Problem = "" })) { Failed = Marks(backup) };
    public IWork SaveTo(Saved backup, string folder) => new SampleWork(this, "copy-backup", System.IO.Path.GetFileName(backup.File), backup.Id, folder, "", [("copy", backup.Bytes, 4), ("read", backup.Bytes, 2), ("name", 0, 0.1)], _ =>
        Keep(backup.Linux, backup.System, backup with { File = System.IO.Path.Combine(folder, System.IO.Path.GetFileName(backup.File)), Checked = Lang.Now })) { Failed = Marks(backup) };
    /// <summary>A backup that somebody has read and that is damaged keeps this mark.</summary>
    private Action<Problem> Marks(Saved backup) => cause => { if (cause.Code is Problem.BackupDamaged or Problem.ChecksumUnreadable) Change(backup.File, one => one with { Problem = cause.Code }); };

    /// <summary>The check of a backup was cut off when the PC went off.</summary>
    public SampleManager CheckCut()
    {
        var work = (SampleWork)Check(kept.First(one => one.Linux == "Blog"));
        work.Set("read", StepState.Stopped, 0.4);
        unfinished.Add(work);
        return this;
    }

    public Task<Access> Access(Target linux, CancellationToken stop) => Task.FromResult(linux.Name == "Shop"
        ? new Access([new("maria", 1000, true, AdminRight.Asks, PasswordState.Set, "/bin/bash", ["(ALL : ALL) ALL"]), new("deploy", 1001, false, AdminRight.Some, PasswordState.None, "/bin/sh", ["(root) NOPASSWD: /usr/bin/systemctl restart shop"])],
            [new("/etc/sudoers", "root ALL=(ALL:ALL) ALL"), new("/etc/sudoers", "%sudo ALL=(ALL:ALL) ALL"), new("/etc/sudoers.d/deploy", "deploy ALL=(root) NOPASSWD: /usr/bin/systemctl restart shop")],
            [new("maria", Home + "/.ssh/authorized_keys", true, "ED25519", "SHA256:uW1x0mVd3Yb8q5nJp7Zr2sTk9LcAeHf4GiQoBvCwXyU", "maria@laptop", "", Changed: today.AddDays(-60).AddHours(10), Options: "from=\"192.168.1.*\"")], true, true)
        : new Access([new("maria", 1000, true, AdminRight.Asks, PasswordState.Set, "/bin/bash", [])], [], [], true, true));

    /// <summary>A new Debian comes without Python, which looks for leftover folders.</summary>
    public bool HasPython = true;
    public Task<IReadOnlyList<FolderName>> Names(Target linux, IReadOnlyList<string> also, CancellationToken stop) => !HasPython ? Task.FromException<IReadOnlyList<FolderName>>(new Problem(Problem.ToolMissing, "", ("name", linux.Name), ("tool", "python3"))) : Task.FromResult<IReadOnlyList<FolderName>>(
    [
        .. also.Select(folder => new FolderName(folder, folder == "/projects" ? "used" : "free")),
        new("/media/photos", "files", Count: 214, Size: 1_288_490_188, Owner: "maria"),
        new("/old-data", "left", Removable: true, Owner: "root", Born: new DateTimeOffset(today.AddDays(-47)).ToUnixTimeSeconds()),
        new("/projects2", "left", Sure: true, By: "Projects", Removable: true, Owner: "root", Born: new DateTimeOffset(today.AddDays(-22)).ToUnixTimeSeconds())
    ]);

    public Task<FolderName> FreeName(Target linux, FolderName seen, CancellationToken stop) { Done.Add("free " + seen.Folder); return Task.FromResult(seen with { State = "free", Removable = false }); }
    public Task<long> Download(Distro system, string release, CancellationToken stop) => Task.FromResult(release switch { "24.04" => 348L << 20, "22.04" => 325L << 20, _ => system switch { Distro.Ubuntu => 399L << 20, Distro.Debian => 85L << 20, _ => 685L << 20 } });
    public void Watch(Func<bool> isSeen) { }
    public bool OpensAgain => true;
    public Task TakeBack(Target linux) => Refused is { } why ? Task.FromException(why) : Task.CompletedTask;
    /// <summary>The Linux with this name does not start. Nobody knows it until somebody opens it.</summary>
    public string Breaks { get; set; } = "";
    /// <summary>What a press on Open or on its files gets as an answer, although the list calls it ready still.</summary>
    public Problem? Closed;
    private Task Starts(Target linux)
    {
        if (Closed is not null) return Task.FromException(Closed);
        if (linux.Name != Breaks) return Task.CompletedTask;
        Breaks = "";
        Broken();
        Tell();
        return Task.FromException(all.First(row => row.Name == linux.Name).Cause!);
    }
    public async Task Open(Target linux) { await Starts(linux); Done.Add("open " + linux.Name); }
    /// <summary>It lies in another folder from now on.</summary>
    public void LiesIn(string name, string folder) => Change(Named(name), row => row with { Linux = row.Linux with { Folder = folder } });
    public async Task Start(Target linux) { await Starts(linux); Done.Add("start " + linux.Name); Change(linux, row => row with { Now = RowNow.Running }); }
    public async Task OpenFiles(Target linux, string folder = "") { await Starts(linux); if (Refuses is not null) throw Refuses; Done.Add(("files " + linux.Name + " " + folder).TrimEnd()); }

    public IReadOnlyList<IWork> Unfinished() => unfinished;

    /// <summary>An installation of an earlier start of the app that failed, or that the person stopped.</summary>
    public SampleManager Before(JobState state, Problem? cause = null)
    {
        CutOff();
        ((SampleWork)unfinished[0]).Ended(state, cause);
        return this;
    }

    /// <summary>An installation that was cut off while it created the Linux.</summary>
    public SampleManager CutOff()
    {
        var work = Installing(new Wish(Distro.Ubuntu, "Ubuntu", @"C:\Linux\Ubuntu", "maria", false));
        work.Set("wsl", StepState.Done); work.Set("download", StepState.Done, 1); work.Set("create", StepState.Stopped);
        unfinished.Add(work);
        return this;
    }

    private SampleWork Installing(Wish wish) => new(this, "install", wish.Name, Guid.NewGuid(), wish.Folder, wish.User, [("wsl", 0, 0.1), ("download", HasDownload ? 0 : 399 << 20, HasDownload ? 0.1 : 6), ("create", 0, 2), ("prepare", 0, 1), ("try", 0, 1)], work =>
    {
        var made = Of(wish.Name, wish.Folder);
        bool isFirst = wish.IsFirst || all.All(row => !row.IsMine);
        all.Add(new(made, RowNow.Ready, wish.System switch { Distro.Ubuntu => "Ubuntu 26.04", Distro.Debian => "Debian 13", _ => "CentOS Stream 10" }, 2L << 30, Used: Lang.Now));
        if (isFirst) First(made.Id);
    }) { Left = TimeSpan.FromSeconds(110), AsksPassword = wish.AsksPassword };

    public IWork Install(Wish wish) { Done.Add($"install {wish.System} {wish.Release}"); return Installing(wish); }
    public IWork Backup(Target linux, LinuxUse seen, string remark = "", bool asDisk = false)
    {
        if (asDisk) Done.Add("whole disk of " + linux.Name);
        if (StartsLater && seen.Yes.Split(' ').Length == 3)
        {
            Running[linux.Name] = seen with { Programs = [.. seen.Programs, new("vim notes.txt", "~", "maria", Lang.Now, 1, [], ["4"])] };
            return new SampleWork(this, "backup", linux.Name, linux.Id, linux.Folder, "", [("stop", 0, 0.2), ("save", 4L << 30, 6)], _ => { }) { Refuses = Problem.InUse };
        }
        return Saving(linux, remark);
    }

    public Task LeaveBackup(Target linux)
    {
        int at = all.FindIndex(row => row.Linux.Id == linux.Id);
        all[at] = all[at] with { Asks = BackupQuestion.None };
        Tell();
        return Task.CompletedTask;
    }

    private SampleWork Saving(Target linux, string remark) => new(this, "backup", linux.Name, linux.Id, linux.Folder, "", [("stop", 0, 0.5), ("save", Saves(linux), 6), ("read", Saves(linux), 3)], _ => SavedNow(linux, remark));
    private void SavedNow(Target linux, string remark) { Keep(linux.Name, Row(linux).System, new("", Lang.Now, Saves(linux), remark)); Change(linux, row => row with { Asks = BackupQuestion.None }); }
    private void Change(Target linux, Func<LinuxRow, LinuxRow> how) { int at = all.FindIndex(row => row.Linux.Id == linux.Id); if (at >= 0) all[at] = how(all[at]); Tell(); }
    private long Saves(Target linux) => LastOf(linux.Name)?.Bytes ?? Row(linux).Bytes / 5;
    public IWork GoBack(Target linux, Saved backup, LinuxUse seen) => new SampleWork(this, "go-back", linux.Name, linux.Id, linux.Folder, "", [("look", 0, 0.1), ("check", backup.Bytes, 1), ("stop", 0, 0.5), ("create", 0, 1.5), ("switch", 0, 0.2), ("save", Saves(linux), 3), ("old-remove", 0, 0.3)], _ => SavedNow(linux, "")) { Failed = Marks(backup) };
    // ---- What the other screens ask and order
    public Task<Room> Room(Target linux, CancellationToken stop) => Task.FromResult(new Room(Row(linux).Bytes, 6L << 30, 1L << 30));
    public Task<IBackupFiles> FilesIn(Saved backup, CancellationToken stop) => Task.FromResult<IBackupFiles>(new SampleFiles());
    public bool Comes14 { get; set; }
    public (string Has, string Offered) Parts { get; set; } = ("3.0.4", "3.0.5");
    public Task<IReadOnlyList<Tool>> Tools(Target linux, CancellationToken stop) => Task.FromResult<IReadOnlyList<Tool>>(
        [new("git", "Git", 0, IsThere: true), new("node", "Node.js", 48L << 20, Versions: [new("26", "26 LTS"), new("24", "24 LTS"), new("22", "22 LTS")]), new("python", "Python", 96L << 20, Versions: [new("3.14", "3.14")]), new("podman", "Podman", 210L << 20, Versions: [new("5.4", "5.4")]), new("build", "GCC and make", 260L << 20, Versions: [new("14.2", "14.2")], IsComing: Comes14)]);
    public Task<WindowsPart> Windows(CancellationToken stop) => Task.FromResult(new WindowsPart(Parts.Has, Parts.Offered,
    [
        .. all.Where(row => Running.ContainsKey(row.Name)).Select(row => new Ending(row.Linux, "", Running[row.Name])),
        new(Of("Ubuntu", @"C:\Linux\Ubuntu"), "Docker Desktop", new LinuxUse(true, [], 1, [])), new(Of("docker-desktop", Profile + @"\AppData\Local\Docker\wsl\main"), "Docker Desktop", LinuxUse.None)
    ]));
    public Task<IReadOnlyList<FoundLinux>> Others(CancellationToken stop) => OthersFail is { } why ? Task.FromException<IReadOnlyList<FoundLinux>>(why) : Task.FromResult<IReadOnlyList<FoundLinux>>([.. Found]);
    public Task<FoundLinux> Recognise(string file, CancellationToken stop) => Task.FromResult(Found.FirstOrDefault(one => one.File == file) ?? new(file, System.IO.Path.GetFileName(file), "", default, 0, false, Problem.BackupUnknown));

    public SampleManager WithFound()
    {
        Found.AddRange([new(@"D:\Linux\Shop-20261220.tar.gz", "Shop", "Ubuntu 24.04", today.AddDays(-5).AddHours(20), 1900L << 20, false), new(@"D:\Linux\Test\ext4.vhdx", "Test", "Debian 13", today.AddDays(-9).AddHours(11), 3L << 30, true),
            new(@"D:\Linux\Work-20261220.tar.gz", "Work", "CentOS Stream 10", today.AddDays(-5).AddHours(19), 9800L << 20, false), new(@"D:\Linux\Old-20260301.tar.gz", "Old", "Debian 12", today.AddDays(-299), 700L << 20, false, Problem.BackupDamaged)]);
        return this;
    }

    /// <summary>What lies on the drives beside the systems of the list.</summary>
    public SampleManager WithOthers()
    {
        Found.AddRange([new(@"D:\Linux\Blog-20261130.tar.gz", "Blog", "Ubuntu 24.04", today.AddDays(-25).AddHours(20), 2300L << 20, false), new(@"D:\Old PC\Office\ext4.vhdx", "Office", "Debian 13", today.AddDays(-39).AddHours(11), 6L << 30, true),
            new(@"D:\Linux\Old-20260301.tar.gz", "Old", "Debian 12", today.AddDays(-299), 700L << 20, false, Problem.BackupDamaged)]);
        return this;
    }

    /// <summary>One that belongs to nobody the person knows: a disk that another program left behind.</summary>
    public SampleManager WithForeign()
    {
        Found.Add(new(@"D:\Old PC\Office\ext4.vhdx", "Office", "Debian 13", today.AddDays(-39).AddHours(11), 6L << 30, true, IsForeign: true, Proof: Proof.None));
        return this;
    }

    /// <summary>One Linux and no backup at all.</summary>
    public SampleManager Someone()
    {
        all.Add(new(Of("Ubuntu", @"C:\Linux\Ubuntu", isDefault: true), RowNow.Ready, "Ubuntu 26.04", 2L << 30, Used: today, Asks: BackupQuestion.NoBackup));
        return this;
    }

    /// <summary>One of its own backups lost its description, so nothing says whether it is whole.</summary>
    public SampleManager WithoutSum()
    {
        Keep("Test", "Debian 13", Backup(55, 17, 30, 1.2) with { Proof = Proof.None });
        return this;
    }

    /// <summary>Shop does not start any more.</summary>
    public SampleManager Broken(Problem? cause = null)
    {
        int at = all.FindIndex(row => row.Name == "Shop");
        all[at] = all[at] with { Now = cause?.Code == Problem.FirstGeneration ? RowNow.OldKind : RowNow.Broken, Cause = cause ?? new Problem(Problem.LinuxFailed, "<3>WSL (12 - ) ERROR: CreateProcessCommon:735: execvpe(/bin/sh) failed: No such file or directory") };
        Running.Remove("Shop");
        return this;
    }

    /// <summary>The automatic backup of Shop is being written, until <see cref="Saved"/>.</summary>
    public SampleManager Saving() { Running.Remove("Shop"); return Shop(RowNow.Saving); }
    public SampleManager Saved() { Shop(RowNow.Ready); Tell(); return this; }
    private SampleManager Shop(RowNow now) { int at = all.FindIndex(row => row.Name == "Shop"); all[at] = all[at] with { Now = now }; return this; }

    /// <summary>The automatic backups of Ubuntu go to a USB drive F:, and it isn't connected.</summary>
    public SampleManager OnUsb()
    {
        int at = all.FindIndex(row => row.Name == "Ubuntu");
        all[at] = all[at] with { Plan = all[at].Plan! with { Folder = @"F:\Linux" } };
        return this;
    }

    /// <summary>For two weeks no automatic backup was made.</summary>
    public SampleManager Late(Problem cause)
    {
        int at = all.FindIndex(row => row.Name == "Ubuntu");
        kept.RemoveAll(one => one.Linux == "Ubuntu" && !one.IsForeign);
        Keep("Ubuntu", all[at].System, Backup(12, 20, 0, 4.1));
        all[at] = all[at] with { Plan = all[at].Plan! with { WaitsSince = null, Cause = cause }, Asks = BackupQuestion.Failed };
        return this;
    }

    /// <summary>The drive of Work has another letter today.</summary>
    public SampleManager Moved()
    {
        Drives = [.. Drives, new("F:", 120L << 30, 466L << 30)];
        int at = all.FindIndex(row => row.Name == "Work");
        all[at] = all[at] with { Now = RowNow.DiskMoved, Found = new FoundDisk(@"F:\Linux\Work\ext4.vhdx", 42L << 30, today.AddDays(-1), "id", DiskMatch.Same, "Work") };
        return this;
    }

    private SampleWork Doing(string kind, Target linux, params (string, double, double)[] steps) => new(this, kind, linux.Name, linux.Id, linux.Folder, "maria", steps, _ => Done.Add(kind + " " + linux.Name));
    public IWork Move(Target linux, string folder, LinuxUse seen, bool keepsRights = false) => new SampleWork(this, "move", linux.Name, linux.Id, folder, "", [("copy", Row(linux).Bytes, 6), ("read", Row(linux).Bytes, 3), ("switch", 0, 1), ("remove", 0, 0.5)], _ => Change(linux, row => row with { Linux = row.Linux with { Folder = folder }, Now = RowNow.Ready }));
    public IWork Copy(Target linux, string name, string folder, LinuxUse seen, bool keepsRights = false) => new SampleWork(this, "copy", linux.Name, linux.Id, folder, "maria", [("copy", Row(linux).Bytes, 5), ("add", 0, 1), ("try", 0, 1)], _ => { Done.Add("copy " + linux.Name); Comes(name, folder, Row(linux).System, Row(linux).Bytes); }) { NewName = name };
    /// <summary>Somebody removed it outside the app, for example with wsl --unregister.</summary>
    public void Lose(string name) { all.RemoveAll(row => row.Name == name); Running.Remove(name); Tell(); }
    /// <summary>It goes back to a backup: in the middle no look finds it, and afterwards it has another ID in the same folder.</summary>
    /// <returns>The end of that work.</returns>
    public Action GoesBack(string name)
    {
        int at = all.FindIndex(row => row.Name == name);
        var (was, work) = (all[at], new SampleWork(this, "go-back", name, all[at].Linux.Id, all[at].Linux.Folder, "", [("create", 0, 1)], _ => { }));
        all.RemoveAt(at);
        unfinished.Add(work);
        Tell();
        return () => { unfinished.Remove(work); all.Insert(at, was with { Linux = was.Linux with { Id = Guid.NewGuid() } }); Tell(); };
    }
    private void Comes(string name, string folder, string system, long bytes) => all.Add(new(Of(name, folder), RowNow.Ready, system, bytes, Used: Lang.Now));
    public IWork Beside(Saved backup, string name, string folder) => new SampleWork(this, "restore", name, Guid.NewGuid(), folder, "maria", [("create", 0, 3), ("try", 0, 1)], _ => Comes(name, folder, backup.System, backup.IsDisk ? backup.Bytes : backup.Bytes * 3)) { Failed = Marks(backup) };
    public IWork Shrink(Target linux, bool clean, LinuxUse seen) => Doing("shrink", linux, ("clean", 0, 1), ("shrink", 0, 3));
    public IWork Remove(Target linux, string typed, LinuxUse seen) => new SampleWork(this, "remove", linux.Name, linux.Id, linux.Folder, "", [("look", 0, 0.2), ("remove", 0, 1)], _ => all.RemoveAll(row => row.Linux.Id == linux.Id));
    public IWork TakeOff(Target linux, string typed) => new SampleWork(this, "take-off", linux.Name, linux.Id, linux.Folder, "", [("aside", 0, 0.2), ("remove", 0, 0.5)], _ => all.RemoveAll(row => row.Linux.Id == linux.Id));
    public string TakenTo { get; private set; } = "";
    public IWork TakeOut(Saved backup, IReadOnlyList<string> paths, string folder) { TakenTo = folder; return Taking(backup.Linux, folder, new() { ["files"] = "9", ["renamed"] = "3", ["skipped"] = "1" }); }
    public IWork PutBack(Target linux, Saved backup, IReadOnlyList<string> paths, string name) { TakenTo = name; return Taking(linux.Name, Home + "/" + name, new() { ["files"] = "9", ["renamed"] = "0", ["skipped"] = "0", ["into"] = Home + "/" + name }); }
    private SampleWork Taking(string linux, string folder, Dictionary<string, string> result) => new(this, "take-out", linux, all.FirstOrDefault(row => row.Name == linux)?.Linux.Id ?? Guid.NewGuid(), folder, "maria", [("take", 80L << 20, 3), ("name", 0, 0.1)], _ => Done.Add("take-out " + linux)) { Result = result };
    public IWork Add(FoundLinux found, string name, bool asCopy, string folder = "")
    {
        CameAsCopy = asCopy;
        return new SampleWork(this, found.IsDisk ? asCopy ? "bring-disk" : "add-disk" : "restore", name, Guid.NewGuid(), Goes(found, name, asCopy, folder), "maria", [("copy", found.Bytes, 3), ("add", 0, 1), ("try", 0, 1)], _ => { Found.Remove(found); Comes(name, Goes(found, name, asCopy, folder), found.System, found.Bytes); });
    }
    private static string Goes(FoundLinux found, string name, bool asCopy, string folder) => found.IsDisk && !asCopy ? System.IO.Path.GetDirectoryName(found.File)! : folder.Length > 0 ? folder : @"C:\Linux\" + name;
    public LinuxUpdates Waiting = new(31, 84L << 20, Some.Updates);
    public Task<LinuxUpdates> Updates(Target linux, CancellationToken stop) => Task.FromResult(Waiting);
    public IWork Update(Target linux) { Waiting = new(0, 0, []); return Doing("update", linux, ("load", 100, 3), ("install", 100, 3), ("try", 0, 1)); }
    public IWork AddTools(Target linux, IReadOnlyList<Tool> tools) { Done.Add("add " + string.Join(" ", tools.Select(tool => tool.Chosen.Length > 0 ? $"{tool.Id}={tool.Chosen}" : tool.Id))); return Doing("tools", linux, ("install", 100, 4), ("try", 0, 1)); }
    public IWork Repair(Target linux, Problem cause) => cause.Code == Problem.FirstGeneration ? Doing("convert", linux, ("convert", 0, 1), ("try", 0, 1)) : new SampleWork(this, "repair", linux.Name, linux.Id, linux.Folder, "maria", [("end", 0, 1), ("try", 0, 1)], _ => { Done.Add("repair " + linux.Name); Change(linux, row => row with { Now = RowNow.Ready, Cause = null }); });
    public bool TellsWhenClosed { get; set; }
    public Task TellWhenClosed() { TellsWhenClosed = true; Done.Add("tell in Windows"); return Task.CompletedTask; }
    public Task SetPlan(Target linux, BackupPlan? plan) { int at = all.FindIndex(row => row.Linux.Id == linux.Id); all[at] = all[at] with { Plan = plan }; Tell(); return Task.CompletedTask; }
    public Task Stop(Target linux, LinuxUse seen) { Done.Add("stop " + linux.Name); Running.Remove(linux.Name); Change(linux, row => row with { Now = RowNow.Ready }); return Task.CompletedTask; }
    public Task MakeFirst(Target linux) { Done.Add("first " + linux.Name); First(linux.Id); return Task.CompletedTask; }
    private void First(Guid id)
    {
        for (int at = 0; at < all.Count; at++) all[at] = all[at] with { Linux = all[at].Linux with { IsDefault = all[at].Linux.Id == id } };
        Tell();
    }
    public Task<bool> ChoosePassword(Target linux, string login) { Done.Add("password " + linux.Name); return Task.FromResult(HasPassword); }
    public Task SetAsks(Target linux, string login, bool asks) { if (Refuses is not null) return Task.FromException(Refuses); Done.Add($"asks {asks}"); return Task.CompletedTask; }
    public Task Forget(Target linux, SshKey key) { Done.Add("forget " + key.Comment); return Task.CompletedTask; }
    public bool? Keeps = false;
    public bool? KeepsRunning() => Keeps;
    public Problem? Refuses;
    public Task KeepRunning(bool on) { if (Refuses is not null) return Task.FromException(Refuses); Keeps = on; Done.Add(on ? "keep running" : "end alone"); return Task.CompletedTask; }
    public Task ShutDown(IReadOnlyList<Ending> seen) { Done.Add("shut down"); return Task.CompletedTask; }
    public IWork UpdateWindows(IReadOnlyList<Ending> seen) => new SampleWork(this, "wsl-update", "WSL", Guid.Empty, "", "", [("install", 0, 4), ("try", 0, 1)], _ => { });
    public bool RestartFails { get; set; }
    public Task RestartPc()
    {
        if (RestartFails) return Task.FromException(new Problem(Problem.WindowsFailed, "", ("work", "restart")));
        Done.Add("restart");
        return Task.CompletedTask;
    }

    /// <summary>A search that takes a while, and what it ends with. Nothing leaves the row as it is.</summary>
    public Func<LinuxRow, LinuxRow>? Seeks { get; set; }
    /// <summary>How long it takes. A check that wants to see the search ends it itself, because a busy computer can be slower than any time.</summary>
    public Func<Task> SeekTakes { get; set; } = () => Task.Delay(700);
    public LinuxRow Seek(LinuxRow row)
    {
        if (Seeks is not { } ends || row.Found is not null) return row;
        int at = all.FindIndex(one => one.Id == row.Id);
        all[at] = all[at] with { IsSought = true };
        _ = SeekTakes().ContinueWith(_ => { all[at] = ends(all[at] with { IsSought = false }); Tell(); });
        return all[at];
    }
    public IWork UseDisk(Target linux, FoundDisk disk) => new SampleWork(this, "use-disk", linux.Name, linux.Id, linux.Folder, "", [("look", 0, 1), ("switch", 0, 1)], _ =>
    {
        Done.Add("use " + disk.File);
        Change(linux, row => row with { Now = RowNow.Ready, Found = null, Linux = row.Linux with { Folder = System.IO.Path.GetDirectoryName(disk.File)! } });
    });

    // ---- How WSL is

    public Checked? LastCheck { get; set; }
    /// <summary>What a check finds wrong, by its part. A missing disk and a Linux that doesn't start are found without it.</summary>
    public Dictionary<string, Problem> Ill { get; } = [];
    public string WslVersion { get; set; } = "3.0.5";

    public async Task<Checked> CheckHealth(Target? linux, Action<string> begins, Action<Finding> ends, CancellationToken stop)
    {
        Moves(true);
        try { return await Look(linux, begins, ends, stop); } finally { Moves(false); }
    }

    private async Task<Checked> Look(Target? linux, Action<string> begins, Action<Finding> ends, CancellationToken stop)
    {
        var row = linux is null ? all.FirstOrDefault(one => one.Linux.IsDefault) ?? all.FirstOrDefault(one => one.IsMine) : Row(linux);
        var found = new List<Finding>();
        foreach (string part in Checkup.All)
        {
            var needed = found.FirstOrDefault(one => part is "starts" && one.Id == "wsl" || part is "login" or "internet" or "network" && one.Id == "starts");
            Finding one;
            if (needed is { IsGood: not true } || part == "starts" && row is null) one = new(part, null);
            else if (part == "starts" && row!.Now == RowNow.DiskMissing) one = Wrong(null, new Problem(Problem.DiskMissing, "", ("name", row.Name)));
            else
            {
                begins(part);
                bool isHeld = Hold is { } hold && hold.Step == part;
                if (isHeld) Moves(false);
                try { await Task.Delay(isHeld ? Timeout.Infinite : (int)(400 / Pace), stop); } finally { if (isHeld) Moves(true); }
                var gone = all.Where(one => one.Now == RowNow.DiskMissing).ToArray();
                one = Ill.GetValueOrDefault(part) is { } ill ? Wrong(false, ill)
                    : part == "disks" && gone.Length > 0 ? Wrong(false, new Problem(Problem.DiskMissing, "", ("name", gone[0].Name), ("id", gone[0].Id), ("count", gone.Length.ToString())))
                    : part == "starts" && row!.Cause is { } broken ? Wrong(false, broken)
                    : new(part, true, Facts: new Dictionary<string, string>
                    {
                        ["version"] = WslVersion, ["count"] = all.Count(one => one.IsMine).ToString(), ["folder"] = Drives.MinBy(drive => drive.Free)!.Name + @"\Linux", ["free"] = Drives.Min(drive => drive.Free).ToString(),
                        ["name"] = row?.Name ?? "", ["user"] = "maria", ["mode"] = "nat"
                    });
            }
            found.Add(one);
            ends(one);
            Finding Wrong(bool? isGood, Problem why) => new(part, isGood, why.Code, why.Detail, why.Facts);
        }
        // As in the app, the list says the same as the check.
        if (row is not null && Ill.GetValueOrDefault("starts") is { Code: not Problem.ReadOnly } cause) Change(row.Target, now => now with { Now = RowNow.Broken, Cause = cause });
        LastCheck = new(Lang.Now, row?.Linux.Id ?? Guid.Empty, row?.Name ?? "", found);
        Done.Add("check " + LastCheck.Name);
        Tell();
        return LastCheck;
    }

    /// <summary>One disk that the person deleted with its folder, and one that a program holds open.</summary>
    public List<LostDisk> Lost { get; } =
    [
        new(@"D:\$Recycle.Bin\S-1-5-21\$R7KQ2M\ext4.vhdx", "Photos", today.AddDays(-3).AddHours(16), 21L << 30, true, @"D:\Linux\Photos\ext4.vhdx"),
        new(@"D:\Machines\Server\server.vhdx", "server", today.AddDays(-1).AddHours(9), 64L << 30, false)
    ];
    public async Task<IReadOnlyList<LostDisk>> LostDisks(CancellationToken stop) { Moves(true); try { await Task.Delay(800, stop); return [.. Lost]; } finally { Moves(false); } }
    public Task<IReadOnlyList<LostDisk>> StillLost(IReadOnlyList<LostDisk> seen) => Task.FromResult<IReadOnlyList<LostDisk>>([.. seen.Where(Lost.Contains)]);
    /// <summary>The person restores everything there.</summary>
    public Task OpenBin()
    {
        Done.Add("open the recycle bin");
        foreach (var one in Lost.Where(one => one.IsDeleted)) Found.Add(new(one.From, one.Name, "Debian 13", one.Changed, one.Bytes, true));
        Lost.RemoveAll(one => one.IsDeleted);
        for (int at = 0; at < all.Count; at++) if (all[at].Found is { IsDeleted: true }) all[at] = all[at] with { Now = RowNow.Ready, Found = null };
        Tell();
        return Task.CompletedTask;
    }

    /// <summary>The person deleted the folder of Work.</summary>
    public SampleManager Deleted()
    {
        int at = all.FindIndex(row => row.Name == "Work");
        all[at] = all[at] with { Now = RowNow.DiskMissing, IsDriveAway = false, Found = new FoundDisk(@"D:\$Recycle.Bin\S-1-5-21\$R2WXYZ\ext4.vhdx", 42L << 30, today.AddDays(-1), "id", DiskMatch.Same, "Work", IsDeleted: true, From: @"D:\Linux\Work\ext4.vhdx") };
        return this;
    }

    /// <summary>A check from before, as it ended then.</summary>
    public SampleManager CheckedOn(DateTime day)
    {
        var row = all.First(one => one.Linux.IsDefault);
        var facts = new Dictionary<string, string> { ["version"] = WslVersion, ["count"] = "4", ["folder"] = @"C:\Linux", ["free"] = (61L << 30).ToString(), ["name"] = row.Name, ["user"] = "maria" };
        LastCheck = new(day, row.Linux.Id, row.Name, [.. Checkup.All.Select(part => new Finding(part, true, Facts: facts))]);
        return this;
    }

    internal void Tell() => Changed?.Invoke();
    internal void Forget(IWork work) => unfinished.Remove(work);
}

/// <summary>Work that only passes the time. Each step takes some seconds, and one with an amount says how far it is.</summary>
internal sealed class SampleWork(SampleManager manager, string kind, string name, Guid linux, string folder, string user, (string Id, double Bytes, double Seconds)[] steps, Action<SampleWork> done) : IWork, IHasRelease
{
    public string Release => "26.04 LTS";
    private readonly StepProgress[] now = [.. steps.Select(step => new StepProgress(step.Id, StepState.Waiting, 0, step.Bytes))];

    /// <summary>The code with which the first step is refused.</summary>
    public string Refuses { get; init; } = "";
    public bool GoesOn => false;
    public bool IsRunning { get; private set; }
    public Action<Problem>? Failed { get; init; }
    public Dictionary<string, string>? Result { get; init; }

    public Guid Linux => linux;
    public string Folder => folder;
    public string User => user;
    public TimeSpan? Left { get; init; }
    public long Kept { get; set; }
    public bool AsksPassword { get; init; }
    /// <summary>For a copy and a fresh one, which have another name than the Linux that they come from.</summary>
    public string NewName { get; init; } = "";
    public string Makes => kind is "install" or "restore" or "add-disk" or "bring-disk" ? name : NewName;
    public JobProgress Now { get; private set; } = new("sample", kind, name, JobState.Ready, [.. steps.Select(step => new StepProgress(step.Id, StepState.Waiting, 0, step.Bytes))]);
    public event Action<JobProgress>? Changed;

    public void Set(string id, StepState state, double share = 0)
    {
        int at = Array.FindIndex(steps, step => step.Id == id);
        now[at] = now[at] with { State = state, Done = steps[at].Bytes * share };
        Say(state == StepState.Running ? JobState.Running : Now.State);
    }

    private void Say(JobState state)
    {
        // From here on the new one takes the place of the old, and the work can only be finished.
        Now = Now with { State = state, Steps = [.. now], CanGiveUp = !now.Any(step => step.Id == "switch" && step.State != StepState.Waiting) };
        Changed?.Invoke(Now);
    }

    /// <summary>It waits for something that it can't hurry: "internet", "server", "wsl" or "download". Empty goes on.</summary>
    public void Waits(string what) { Now = Now with { WaitsFor = what }; Changed?.Invoke(Now); }

    /// <summary>It was begun before this start of the app, and it ended like this.</summary>
    public SampleWork Ended(JobState state, Problem? cause = null)
    {
        Now = Now with { State = state, Steps = [.. now], ProblemCode = cause?.Code ?? "", ProblemDetail = cause?.Detail ?? "", Facts = cause?.Facts };
        return this;
    }

    private bool IsHeld(string id, double share) => manager.Hold is var (at, to) && at == id && share >= to;

    public async Task Run(CancellationToken stop)
    {
        manager.Moves(true);
        try { await Go(stop); } finally { manager.Moves(false); }
    }

    private async Task Go(CancellationToken stop)
    {
        foreach (var (id, bytes, seconds) in steps)
        {
            if (now.First(step => step.Id == id).State == StepState.Done) continue;
            Set(id, StepState.Running);
            if (Refuses.Length > 0)
            {
                Set(id, StepState.Failed);
                Now = Now with { ProblemCode = Refuses };
                Say(JobState.Failed);
                return;
            }
            for (double passed = 0; passed < seconds; passed += 0.1)
            {
                if (manager.Fails is var (bad, cause) && bad == id && (passed / seconds >= 0.4 || passed + 0.1 >= seconds))
                {
                    Set(id, StepState.Failed);
                    Failed?.Invoke(cause);
                    Now = Now with { ProblemCode = cause.Code, ProblemDetail = cause.Detail, Facts = cause.Facts };
                    Say(JobState.Failed);
                    return;
                }
                if (IsHeld(id, passed / seconds))
                {
                    manager.Moves(false);
                    (manager.Held, manager.HeldWork) = (id, this);
                    try { while (IsHeld(id, passed / seconds)) await Task.Delay(50, stop); } finally { manager.Moves(true); manager.Held = ""; }
                }
                await Task.Delay((int)(100 / SampleManager.Pace), stop);
                if (bytes > 0) Set(id, StepState.Running, passed / seconds);
            }
            Set(id, StepState.Done, 1);
        }
        done(this);
        Now = Now with { Result = Result };
        Say(JobState.Done);
        manager.Tell();
    }

    public Task GiveUp(CancellationToken stop)
    {
        manager.Forget(this);
        manager.Tell();
        return Task.CompletedTask;
    }
}

/// <summary>A home folder as many have one.</summary>
internal sealed class SampleFiles : IBackupFiles
{
    private static readonly DateTime day = Lang.Now.Date.AddDays(-4);
    public string Home => "/home/maria";
    public string Into => @"D:\Downloads";
    public IReadOnlyList<BackupItem> In(string folder) => folder == Home
        ? [new(Home + "/photos", "photos", true, 1288L << 20, 214, day.AddHours(10)), new(Home + "/scripts", "scripts", true, 96L << 20, 1830, day.AddHours(17)), new(Home + "/invoice.ods", "invoice.ods", false, 48_210, 0, day.AddHours(12)), new(Home + "/notes.txt", "notes.txt", false, 3_120, 0, day.AddHours(18))]
        : [new("/home", "home", true, 1400L << 20, 2050, day), new("/etc", "etc", true, 6L << 20, 1610, day)];
}
