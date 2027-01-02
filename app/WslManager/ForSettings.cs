namespace WslManager.App;

/// <summary>Something that Windows needs for Linux.</summary>
/// <param name="IsGood">Null when nobody can look.</param>
/// <param name="CanTurnOn">The app can do it. Otherwise only the person can.</param>
/// <param name="Free">The room on the drive that Detail names.</param>
public sealed record Need(string Id, bool? IsGood, bool CanTurnOn, string Detail = "", long Free = 0);

/// <summary>A disk that WSL Disk Manager keeps for a Linux.</summary>
public sealed record SavedDisk(string Name, string File);

public partial interface IManager
{
    Task<WslConfig> WslSettings(CancellationToken stop) => throw new NotSupportedException();
    Task SetWslSettings(WslConfig wanted) => throw new NotSupportedException();
    Task<LinuxConfig> SettingsOf(Target linux, CancellationToken stop) => throw new NotSupportedException();
    Task SetSettingsOf(Target linux, LinuxConfig wanted, LinuxUse seen) => throw new NotSupportedException();
    /// <summary>The file of one Linux, in an editor of this Linux.</summary>
    Task EditSettingsOf(Target linux) => throw new NotSupportedException();
    Task OpenByHand(string file) => throw new NotSupportedException();

    Task AddLogin(Target linux, string name, bool isAdministrator, bool isUsual) => throw new NotSupportedException();
    Task RemoveLogin(Target linux, string name, bool withFiles) => throw new NotSupportedException();
    Task MakeUsual(Target linux, string name) => throw new NotSupportedException();
    IWork Rename(Target linux, string name, LinuxUse seen) => throw new NotSupportedException();

    /// <summary>"terminal" for Windows Terminal, or "powershell".</summary>
    string Shell { get => "terminal"; set { } }
    bool HasPowerShell => true;
    Task GetPowerShell() => throw new NotSupportedException();
    Task OpenIn(Target linux, string folder, string shell) => throw new NotSupportedException();

    Task<IReadOnlyList<WslRelease>> WslReleases(CancellationToken stop) => throw new NotSupportedException();
    IWork InstallWindows(WslRelease release, IReadOnlyList<Ending> seen) => throw new NotSupportedException();
    IWork SaveInstaller(WslRelease release, string folder) => throw new NotSupportedException();
    IWork InstallWindowsFrom(string file, IReadOnlyList<Ending> seen) => throw new NotSupportedException();
    Task<IReadOnlyList<Need>> Needs(CancellationToken stop) => throw new NotSupportedException();
    Task TurnOn(IReadOnlyList<Need> needs) => throw new NotSupportedException();

    IWork Try(Saved backup, string folder) => throw new NotSupportedException();
    Task<bool> IsInUse(string disk) => Task.FromResult(false);
    Task<IReadOnlyList<SavedDisk>> SavedDisks(Target linux, CancellationToken stop) => Task.FromResult<IReadOnlyList<SavedDisk>>([]);

    /// <summary>The app asks GitHub at each start whether there is a newer version. Off until the person turns it on.</summary>
    bool LooksForNewer { get => false; set { } }
}
