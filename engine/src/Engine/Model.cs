namespace WslManager;

/// <summary>One Linux as Windows has it in its list. It is known by its ID, its name and its folder together.</summary>
public sealed record Linux(Guid Id, string Name, string Folder, bool IsDefault = false, LinuxState State = LinuxState.Ready, string DiskFile = "ext4.vhdx", int Uid = 0, string System = "", string Release = "", int Generation = 2)
{
    public string Disk => Path.Combine(Folder, DiskFile);
}

/// <summary>What Windows says about an entry. Everything but Ready is half of something.</summary>
public enum LinuxState { Unknown, Ready, Installing, Removing, Converting, Exporting, Compacting }

/// <summary>The Linux that the person said yes to. Before a step stops, renames or removes it, all three have to be the same still.</summary>
public sealed record Target(Guid Id, string Name, string Folder)
{
    public static Target Of(Linux linux) => new(linux.Id, linux.Name, linux.Folder);
}

/// <summary>
/// Why something did not work, as data. The code is stable and the interface has the words for it. Facts are values such as a drive or an amount.
/// Detail is the exact message of Windows or Linux.
/// </summary>
public sealed class Problem(string code, string detail = "", params (string Name, string Value)[] facts) : Exception(code + (detail.Length > 0 ? ": " + detail : ""))
{
    public string Code { get; } = code;
    public string Detail { get; } = detail;
    public IReadOnlyDictionary<string, string> Facts { get; } = facts.ToDictionary(fact => fact.Name, fact => fact.Value);

    /// <summary>The same with the Linux that it is about.</summary>
    public Problem About(string name) => new(Code, Detail, [.. Facts.Select(fact => (fact.Key, fact.Value)), ("name", name)]);

    // Codes. Each one has a way out, which ENGINE.md names.
    public const string NotLinux = "not-linux", NeedsLinux = "needs-linux", NoWsl = "no-wsl", OldWsl = "old-wsl", RestartNeeded = "restart-needed", PermissionDeclined = "permission-declined",
        NameTaken = "name-taken", NameWrong = "name-wrong", FolderUsed = "folder-used", NoSpace = "no-space", DriveGone = "drive-gone",
        NoInternet = "no-internet", ServerRefused = "server-refused", NotSecure = "not-secure", ImageDamaged = "image-damaged", BackupDamaged = "backup-damaged", BackupUnknown = "backup-unknown", CopyDamaged = "copy-damaged",
        TargetChanged = "target-changed", TargetBusy = "target-busy", DiskMissing = "disk-missing", DiskInUse = "disk-in-use", DiskDamaged = "disk-damaged", FirstGeneration = "first-generation", OtherFiles = "other-files",
        StoppedOutside = "stopped-outside", NoAnswer = "no-answer", ToolMissing = "tool-missing", PasswordMissing = "password-missing", InUse = "in-use", ChangedMeanwhile = "changed-meanwhile", BelongsTo = "belongs-to", SshRefused = "ssh-refused", LinuxFailed = "linux-failed", WindowsFailed = "windows-failed", NotProved = "not-proved", PlanBroken = "plan-broken", NoTask = "no-task", OnList = "on-list", OtherAccount = "other-account", NoTools = "no-tools", ToolsBusy = "tools-busy", LinuxFull = "linux-full", SettingsForeign = "settings-foreign", NoUpdates = "no-updates",
        NeedsLogin = "needs-login", SubstituteNetwork = "substitute-network", ChecksumUnreadable = "checksum-unreadable", NotTrusted = "not-trusted", BackupThere = "backup-there", BackupDiffers = "backup-differs", NotInstaller = "not-installer", NoFolder = "no-folder", AccessRefused = "access-refused", ReadOnly = "read-only";
}

public enum StepState { Waiting, Running, Done, Failed, Stopped }
public enum JobState { Ready, Running, Done, Stopped, Failed, GivingUp, GivenUp }

/// <summary>How far one step is. Total is 0 while nobody can know it. IsAbout says that the whole is an estimate.</summary>
public sealed record StepProgress(string Id, StepState State, double Done = 0, double Total = 0, bool IsAbout = false, double Seconds = 0);

/// <summary>Everything that an interface shows about a job. A new one comes with every change, at most ten a second.</summary>
/// <param name="Facts">Of the problem that ended it.</param>
/// <param name="Result">What a person has to know about a job that is done, beside that it is done. "left" is a folder in which something had to stay.</param>
public sealed record JobProgress(string Job, string Kind, string Name, JobState State, IReadOnlyList<StepProgress> Steps, string WaitsFor = "", bool CanStop = true, bool CanGiveUp = true, string ProblemCode = "", string ProblemDetail = "", IReadOnlyDictionary<string, string>? Facts = null, IReadOnlyDictionary<string, string>? Result = null);

/// <summary>The three systems. Each one is a file of its publisher that Windows installs, with its address and its SHA-256.</summary>
public enum Distro { Ubuntu, CentOS, Debian }
