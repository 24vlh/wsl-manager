using System.Security.Cryptography;
using System.Text;

namespace WslManager.App;

/// <summary>How one Linux is now, as far as it decides what the person can do with it.</summary>
/// <remarks>Making: work makes it just now, or was cut off while it did. Nobody can open it yet.</remarks>
/// <summary>Saving: its automatic backup is being written, and WSL starts it again only afterwards.</summary>
public enum RowNow { Ready, Running, Saving, DiskMissing, DiskMoved, Broken, OldKind, BelongsToOther, Making }

/// <summary>A backup of one Linux. Without names the folders on other disks that it does not hold.</summary>
/// <param name="Linux">The Linux that it was made of. It may be gone.</param>
/// <param name="Number">Of the file. What has the same name later is another backup.</param>
/// <param name="Proof">Where the checksum comes from with which it is compared.</param>
/// <param name="IsForeign">Another program made it.</param>
/// <param name="Checked">When it was read to its end last and was as on its first day.</param>
/// <param name="IsDisk">A whole disk and no archive.</param>
/// <param name="IsAway">Its drive is not connected. It is named from the last look.</param>
/// <param name="Problem">What was wrong with it when it was last read. Empty while nothing is known against it.</param>
/// <param name="Damaged">When that was seen.</param>
/// <param name="Expected">How large it was on its first day. 0 when nobody noted it.</param>
public sealed record Saved(string File, DateTime Made, long Bytes, string Remark = "", IReadOnlyList<string>? Without = null, string Problem = "", bool IsAway = false,
    string Linux = "", string System = "", string Number = "", Proof Proof = Proof.Own, bool IsForeign = false, DateTime? Checked = null, bool IsDisk = false, DateTime? Damaged = null, long Expected = 0)
{
    /// <summary>Before it is used the window says a word, and going on after that is the yes. The engine refuses it without one.</summary>
    public bool NeedsYes => IsForeign || Proof == Proof.None && !IsDisk;
    /// <summary>Under this ID the progress of work on this file is found.</summary>
    public Guid Id => IdOf(File);
    public static Guid IdOf(string file) => new(SHA256.HashData(Encoding.UTF8.GetBytes(file.ToUpperInvariant())).AsSpan(0, 16));
}

/// <summary>The backups that are made by themselves, on one day of the week or every day. WaitsSince is set while one is due and the Linux is in use.</summary>
/// <param name="Keep">How many of the automatic ones stay. What the person made, or what was saved before a change, is never counted or removed.</param>
/// <param name="Made">How many of its own it has now. When fewer should stay, the oldest of them go.</param>
/// <param name="Cause">Why the last try made none. It tries again every hour.</param>
public sealed record BackupPlan(string Folder, DayOfWeek? Day, int Keep, DateTime? WaitsSince = null, int Made = 0, Problem? Cause = null)
{
    /// <summary>What the app proposes: every Sunday, and the newest three stay.</summary>
    public static BackupPlan Usual(string folder) => new(folder, DayOfWeek.Sunday, 3);

    /// <summary>The day of the next one. Today is over once it is made, and for a new plan it has not counted.</summary>
    public DateTime Next(DateTime today) => today.Date.AddDays(Day is { } day ? ((int)day - (int)today.DayOfWeek + 6) % 7 + 1 : 1);
}

/// <summary>What takes the room of one Linux on the drive. Empty was given back by Linux and not yet by its disk file. Packages can be downloaded again.</summary>
public sealed record Room(long Disk, long Empty, long Packages);

/// <summary>A disk or a backup on the drives of this PC that no Linux of the list has. Problem is the code why it can't be used. IsForeign is one that this app didn't make. Account is the other account of this PC that the disk belongs to.</summary>
public sealed record FoundLinux(string File, string Name, string System, DateTime Made, long Bytes, bool IsDisk, string Problem = "", bool IsForeign = false, Proof Proof = Proof.Own, string Account = "", bool IsKept = false)
{
    /// <summary>It can't be used where it lies.</summary>
    public bool IsOnlyCopied => !IsDisk || Account.Length > 0 || IsKept;
    /// <summary>As for <see cref="Saved.NeedsYes"/>.</summary>
    public bool NeedsYes => IsForeign || Proof == Proof.None && !IsDisk;
}

/// <summary>A disk that no Linux of the list has and that can't be used as it is. From is where a deleted one was. It is empty when Windows doesn't say it.</summary>
public sealed record LostDisk(string File, string Name, DateTime Changed, long Bytes, bool IsDeleted, string From = "", bool IsDamaged = false);

/// <summary>A tool that can be added to a Linux. The words are the app's, by the ID.</summary>
/// <param name="Name">What people call it. One that is there has its version in it.</param>
/// <param name="Brings">The names of others that come along, because it needs them.</param>
/// <param name="Versions">The versions that can be installed, the recommended one first. With one the person has no choice, and the line says which it is.</param>
/// <param name="IsComing">Work that runs on this Linux installs it now.</param>
public sealed record Tool(string Id, string Name, long Bytes, bool IsThere = false, IReadOnlyList<string>? Brings = null, IReadOnlyList<ToolVersion>? Versions = null, bool IsComing = false)
{
    /// <summary>The version that the person chose. Empty for a tool that has only one.</summary>
    public string Chosen { get; init; } = "";
    /// <summary>The version of one that is there.</summary>
    public string Version { get; init; } = "";
}

/// <summary>Work that installs a system and knows which version it is.</summary>
public interface IHasRelease { string Release { get; } }

/// <summary>A version of a system that can be installed.</summary>
/// <param name="Name">What a person calls it, for example "26.04 LTS".</param>
/// <param name="Until">The year in which its free updates end.</param>
/// <param name="HasTools">The developer tools can be added to it.</param>
public sealed record Release(string Id, string Name, int Until, bool HasTools = true);

/// <summary>The part of Windows that runs Linux. Newer is empty when there is nothing newer, and null while nobody can say it. Ends is everything that closes when it is updated or shut down.</summary>
public sealed record WindowsPart(string Version, string? Newer, IReadOnlyList<Ending> Ends);

/// <summary>The files in one backup.</summary>
public interface IBackupFiles
{
    string Home { get; }
    /// <summary>Where the copies go when the person chooses nothing else: the folder for downloads of Windows.</summary>
    string Into { get; }
    IReadOnlyList<BackupItem> In(string folder);
}

/// <summary>One Linux in the list, with everything that its row shows. Found is where its disk turned up.</summary>
/// <param name="Found">Where its disk is, when it is not in its place. It can be in the recycle bin.</param>
/// <param name="Work">Work on it that is not finished, whether it runs now or ended before.</param>
/// <param name="IsSought">The app looks for its disk on all drives now, so nobody can say yet that it is nowhere.</param>
public sealed record LinuxRow(Linux Linux, RowNow Now, string System, long Bytes, Saved? Last = null, BackupPlan? Plan = null, DateTime? Used = null, string Owner = "", FoundDisk? Found = null, BackupQuestion Asks = BackupQuestion.None, Problem? Cause = null, IWork? Work = null, bool IsDriveAway = false, bool IsSought = false)
{
    public string Id => Linux.Id.ToString();
    public string Name => Linux.Name;
    public Target Target => Target.Of(Linux);
    public bool IsMine => Now is not (RowNow.BelongsToOther or RowNow.Making);
    /// <summary>Under this ID the progress of its work is found. After going back the Linux itself has another one.</summary>
    public string WorkId => (Work?.Linux ?? Linux.Id).ToString();
    /// <summary>The app can't work with it before the person has done something.</summary>
    public bool NeedsYou => Now is RowNow.DiskMissing or RowNow.DiskMoved or RowNow.Broken or RowNow.OldKind;
}

public sealed record PcDrive(string Name, long Free, long Bytes);

/// <summary>What the app proposes for a new Linux, so that one press is enough. NeedsWindows says that Windows has to be changed first.</summary>
/// <param name="Blocked">What only the person can change before Linux can run here, for example "virtualization". Empty when nothing is in the way.</param>
/// <param name="BackupFolder">On another drive than Linux, unless the PC has only one.</param>
/// <param name="IsChosen">The person chose this folder in the settings. Otherwise the app proposes one each time.</param>
public sealed record Proposal(IReadOnlyList<Distro> Systems, string User, string Folder, bool NeedsWindows, string BackupFolder, string Blocked = "", bool IsChosen = false, IReadOnlyDictionary<Distro, IReadOnlyList<Release>>? Releases = null);

/// <summary>Everything that the first page shows, read at one moment.</summary>
/// <param name="Loose">Unfinished work that no row shows, for example the check of a backup.</param>
public sealed record Pc(IReadOnlyList<LinuxRow> Linux, IReadOnlyList<PcDrive> Drives, Proposal Proposal, IReadOnlyList<IWork>? Loose = null)
{
    /// <summary>No Linux is ready yet, perhaps the first one is being made.</summary>
    public bool IsEmpty => Linux.All(row => row.Now == RowNow.Making);
}

/// <summary>What the person chose for a new Linux.</summary>
/// <param name="IsFirst">It becomes the default. The first Linux of a PC becomes it without a word.</param>
public sealed record Wish(Distro System, string Name, string Folder, string User, bool AsksPassword, bool IsFirst = false, string Release = "");

/// <summary>
/// Work of the engine: its present state, every change and the way to go on after a stop. It keeps its own note on the disk,
/// so the same work is there again after the app or the PC went off.
/// </summary>
public interface IWork
{
    Guid Linux { get; }

    /// <summary>Where it puts the Linux or the files, and the login that it is for. The words of the steps name both.</summary>
    string Folder { get; }
    string User { get; }
    /// <summary>The name of the Linux that it makes. Empty when it makes none.</summary>
    string Makes { get; }
    /// <summary>The person wants a password, and chooses it when the installation is finished.</summary>
    bool AsksPassword { get; }
    JobProgress Now { get; }
    /// <summary>It waited for the restart of Windows when the app started. The person said yes to it before, so it goes on without a press.</summary>
    bool GoesOn { get; }
    bool IsRunning { get; }
    event Action<JobProgress>? Changed;

    /// <summary>About how long until everything is finished, not only the present step. Null while nobody can say.</summary>
    TimeSpan? Left { get; }
    /// <summary>How large the unfinished file is that it keeps for going on. 0 while it runs, and when it keeps none.</summary>
    long Kept { get; }
    Task Run(CancellationToken stop);
    Task GiveUp(CancellationToken stop);
}

/// <summary>
/// All that the window asks and orders. The engine answers it in the finished app, a stand-in with invented data in the tests.
/// Each call that closes a Linux takes what the person saw running in it. Anything else that runs is a refusal with the code in-use.
/// </summary>
public partial interface IManager
{
    /// <summary>Something changed on the PC: a drive came, a Linux started. The window then looks again.</summary>
    event Action? Changed;
    /// <summary>Look for such changes from now on, and for backups that are due.</summary>
    /// <param name="isSeen">The window can be seen. Otherwise nobody needs to know.</param>
    void Watch(Func<bool> isSeen);
    /// <summary>False when Windows can't open the app after the restart, because its folder lies too deep.</summary>
    bool OpensAgain { get; }

    Task<Pc> Look(CancellationToken stop);
    Task<LinuxUse> Uses(Target linux, CancellationToken stop);
    Task<IReadOnlyList<Saved>> Backups(Target linux, CancellationToken stop);
    /// <summary>Every backup that is known, also those of a Linux that is gone and those on a drive that is away.</summary>
    Task<IReadOnlyList<Saved>> AllBackups(CancellationToken stop);
    /// <summary>Look at a folder with backups from now on. The answer is how many are in it.</summary>
    Task<int> LookIn(string folder);
    /// <summary>Look for backups on all drives. The answer is how many came to the list.</summary>
    Task<int> FindBackups(CancellationToken stop);
    /// <summary>Show a file in Windows Explorer.</summary>
    Task ShowFile(string file);
    /// <summary>A check or a copy of this backup that ended before it was done is taken back, so that something else can begin with it.</summary>
    Task TakeBack(Saved backup);
    /// <summary>Read it to its end and compare it with its checksum.</summary>
    IWork Check(Saved backup);
    /// <summary>A second file of it in another folder.</summary>
    IWork SaveTo(Saved backup, string folder);
    Task Describe(Saved backup, string remark);
    /// <summary>Delete this one file for good.</summary>
    Task RemoveBackup(Saved backup);
    Task<Access> Access(Target linux, CancellationToken stop);
    /// <param name="also">Folders that the person named. They are always in the answer, also when nothing of a disk is there.</param>
    Task<IReadOnlyList<FolderName>> Names(Target linux, IReadOnlyList<string> also, CancellationToken stop);
    Task<FolderName> FreeName(Target linux, FolderName seen, CancellationToken stop);

    Task<Room> Room(Target linux, CancellationToken stop);
    Task<IBackupFiles> FilesIn(Saved backup, CancellationToken stop);
    Task<IReadOnlyList<Tool>> Tools(Target linux, CancellationToken stop);
    Task<WindowsPart> Windows(CancellationToken stop);
    /// <summary>Disks and backups on all drives that no Linux of the list has.</summary>
    Task<IReadOnlyList<FoundLinux>> Others(CancellationToken stop);
    /// <summary>Disks on all drives that can be a Linux and that can't be used as they are. It walks over all of them, so it can take minutes.</summary>
    Task<IReadOnlyList<LostDisk>> LostDisks(CancellationToken stop);
    /// <summary>Those of them that are still where they were found. It looks at no other place, so it is quick.</summary>
    Task<IReadOnlyList<LostDisk>> StillLost(IReadOnlyList<LostDisk> seen);
    /// <summary>The recycle bin of Windows. Only there a file goes back to its place.</summary>
    Task OpenBin();
    /// <summary>What the last check of WSL found. Null before the first one.</summary>
    Checked? LastCheck { get; }
    /// <summary>Look at WSL part by part. It changes nothing, and it starts one Linux for it.</summary>
    /// <param name="linux">The one to start. Null takes the default.</param>
    Task<Checked> CheckHealth(Target? linux, Action<string> begins, Action<Finding> ends, CancellationToken stop);
    /// <summary>What a file holds that the person chose. When it can't be used, the answer says why.</summary>
    Task<FoundLinux> Recognise(string file, CancellationToken stop);

    /// <summary>How much an installation of this system downloads. 0 while nobody can say it, for example without internet.</summary>
    /// <param name="release">One of <see cref="Proposal.Releases"/>. Empty is the recommended one.</param>
    Task<long> Download(Distro system, string release, CancellationToken stop);

    Task Open(Target linux);
    /// <param name="folder">Empty opens the folder of the person.</param>
    Task OpenFiles(Target linux, string folder = "");

    /// <summary>Work that a crash or a restart cut off.</summary>
    IReadOnlyList<IWork> Unfinished();
    /// <summary>Work on this Linux that ended before it was done is taken back, so that another one can begin. Only half results go, nothing of the person. When it can only be finished, that is the problem.</summary>
    Task TakeBack(Target linux);
    IWork Install(Wish wish);
    /// <summary>In this folder every new Linux gets one of its own. Null lets the app propose one each time.</summary>
    Task SetNewFolder(string? folder);
    /// <summary>To the folder of its automatic backups, or else to the one for all backups.</summary>
    /// <param name="remark">The note of the person.</param>
    IWork Backup(Target linux, LinuxUse seen, string remark = "", bool asDisk = false);
    /// <summary>The folder for backups that have none of their own. The ones that are made stay where they are.</summary>
    Task SetBackupFolder(string folder);
    /// <summary>The person does not want to be asked about the backups of this Linux again.</summary>
    Task LeaveBackup(Target linux);
    IWork GoBack(Target linux, Saved backup, LinuxUse seen);
    /// <summary>The folder in which this Linux gets a new one when it goes back to a backup. Null puts it beside the present one.</summary>
    string? BackFolder(Target linux);
    Task SetBackFolder(Target linux, string? folder);
    /// <summary>Looks on all drives once more for a disk that is missing, because it can have come to one that was searched before. It gives the row as it is from now on.</summary>
    LinuxRow Seek(LinuxRow row);
    IWork UseDisk(Target linux, FoundDisk disk);
    IWork Move(Target linux, string folder, LinuxUse seen, bool keepsRights = false);
    IWork Copy(Target linux, string name, string folder, LinuxUse seen, bool keepsRights = false);
    IWork Beside(Saved backup, string name, string folder);
    /// <summary>What the login of a Linux has in its home folder and in its Podman volumes.</summary>
    Task<LinuxData> DataOf(Target linux, CancellationToken stop);
    /// <summary>A new Linux beside this one, with the data that the person chose. This one is saved first and stays as it is.</summary>
    IWork Rebuild(Target linux, Wish wish, LinuxData data, LinuxUse seen);
    IWork Shrink(Target linux, bool clean, LinuxUse seen);
    /// <param name="typed">The name as the person typed it.</param>
    IWork Remove(Target linux, string typed, LinuxUse seen);
    IWork TakeOff(Target linux, string typed);
    /// <summary>Copy files from a backup into a new folder of Windows.</summary>
    IWork TakeOut(Saved backup, IReadOnlyList<string> paths, string folder);
    /// <summary>Copy files from a backup into a new folder in the home of the Linux. When the name is taken, a number comes behind it, and the folder of the work says where they are.</summary>
    IWork PutBack(Target linux, Saved backup, IReadOnlyList<string> paths, string name);
    /// <param name="folder">For its disk. Empty takes the usual place. A disk that is used where it lies needs none.</param>
    IWork Add(FoundLinux found, string name, bool asCopy, string folder = "");
    IWork AddTools(Target linux, IReadOnlyList<Tool> tools);
    /// <summary>What waits inside a Linux. It asks the servers of that Linux, so it needs the internet and takes some seconds.</summary>
    Task<LinuxUpdates> Updates(Target linux, CancellationToken stop);
    IWork Update(Target linux);
    IWork Repair(Target linux, Problem cause);

    /// <summary>Windows says it when automatic backups fail for days, also while this app is closed.</summary>
    bool TellsWhenClosed { get; }
    Task TellWhenClosed();
    Task SetPlan(Target linux, BackupPlan? plan);
    /// <summary>Start it without a window. It runs until somebody stops it, also after this app is closed.</summary>
    Task Start(Target linux);
    Task Stop(Target linux, LinuxUse seen);
    Task MakeFirst(Target linux);
    /// <summary>Opens a window of Linux in which the person types the password twice. False when nothing was changed.</summary>
    Task<bool> ChoosePassword(Target linux, string login);
    Task SetAsks(Target linux, string login, bool asks);
    Task Forget(Target linux, SshKey key);

    /// <summary>Whether Linux keeps running when nobody uses it. Null when somebody wrote other times into the settings of WSL by hand.</summary>
    bool? KeepsRunning();
    /// <summary>Counts from the next start of WSL.</summary>
    Task KeepRunning(bool on);

    /// <summary>Everything that closes with WSL. It asks nobody outside this PC.</summary>
    Task<IReadOnlyList<Ending>> Ends(CancellationToken stop);
    Task ShutDown(IReadOnlyList<Ending> seen);
    /// <summary>Windows puts its part for Linux back as it was installed, in the version that it has. Every Linux keeps its files.</summary>
    IWork RepairWindows(IReadOnlyList<Ending> seen);
    /// <summary>Windows starts its service for the network of WSL again, when Linux runs on the substitute. Every Linux keeps its files.</summary>
    IWork RenewNetwork(IReadOnlyList<Ending> seen);
    IWork UpdateWindows(IReadOnlyList<Ending> seen);
    Task RestartPc();

    /// <summary>The version of this app that its publisher shows. Null when there is none yet. It is asked for only when the person presses the button.</summary>
    Task<AppRelease?> NewestApp(CancellationToken stop);
}
