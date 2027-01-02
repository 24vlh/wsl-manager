using System.IO;

namespace WslManager.App;

/// <summary>The settings, the logins, the versions of WSL and the small choices of the window, each straight from the engine.</summary>
public sealed partial class Manager
{
    public Task<WslConfig> WslSettings(CancellationToken stop) => Task.Run(engine.Settings, stop);
    public Task SetWslSettings(WslConfig wanted) => Task.Run(() => engine.SetSettings(wanted));
    public Task<LinuxConfig> SettingsOf(Target linux, CancellationToken stop) => Of(linux, () => engine.SettingsOf(linux, stop), stop);
    public Task SetSettingsOf(Target linux, LinuxConfig wanted, LinuxUse seen) => Task.Run(async () => { await engine.SetSettingsOf(linux, wanted, seen, closing.Token).ConfigureAwait(false); Tell(); });
    public Task EditSettingsOf(Target linux) => Task.Run(() => engine.EditSettingsOf(linux, closing.Token));
    public Task OpenByHand(string file) => Task.Run(() => desk.Edit(file));

    public Task AddLogin(Target linux, string name, bool isAdministrator, bool isUsual) => Task.Run(async () => { await engine.AddLogin(linux, name, isAdministrator, isUsual, closing.Token).ConfigureAwait(false); Tell(); });
    public Task RemoveLogin(Target linux, string name, bool withFiles) => Task.Run(async () => { await engine.RemoveLogin(linux, name, withFiles, closing.Token).ConfigureAwait(false); Tell(); });
    public Task MakeUsual(Target linux, string name) => Task.Run(async () => { await engine.MakeUsual(linux, name, closing.Token).ConfigureAwait(false); Tell(); });
    public IWork Rename(Target linux, string name, LinuxUse seen) => Work(engine.Rename(linux, name, seen));

    public string Shell { get => engine.Choice("shell") == "powershell" ? "powershell" : "terminal"; set => engine.SetChoice("shell", value); }
    public bool HasPowerShell => desk.HasPowerShell;
    public Task GetPowerShell() => Task.Run(() => desk.GetPowerShell(closing.Token));
    public async Task OpenIn(Target linux, string folder, string shell)
    {
        string home = await Home(linux).ConfigureAwait(false);
        string place = await Task.Run(() => engine.FolderIn(linux, folder, home, closing.Token)).ConfigureAwait(false);
        desk.Open(linux.Id, place, shell);
        Tell();
    }

    public Task<IReadOnlyList<WslRelease>> WslReleases(CancellationToken stop) => Task.Run(() => engine.WslReleases(stop), stop);
    public IWork InstallWindows(WslRelease release, IReadOnlyList<Ending> seen) => Work(engine.InstallWsl(release, seen));
    public IWork SaveInstaller(WslRelease release, string folder) => Work(engine.SaveInstaller(release, folder));
    public IWork InstallWindowsFrom(string file, IReadOnlyList<Ending> seen) => Work(engine.InstallWsl(file, seen));

    public Task<IReadOnlyList<Need>> Needs(CancellationToken stop) => Task.Run<IReadOnlyList<Need>>(async () =>
    {
        var version = await engine.Wsl.Version(stop).ConfigureAwait(false);
        bool has = engine.Wsl.HasPlatform;
        var drive = desk.Drives.OrderByDescending(one => one.Free).FirstOrDefault();
        return
        [
            new("version", OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) || !OperatingSystem.IsWindows(), false),
            new("virtualization", desk.HasVirtualization, false),
            new("platform", has, true),
            new("wsl", version is not null, true, version?.ToString() ?? ""),
            // Nobody can see it before the part itself is there. And without virtualization it is that what stops it.
            new("boot", !has || !desk.HasVirtualization ? null : engine.Wsl.IsPlatformOn, true),
            new("room", drive is null ? null : drive.Free >= Least, false, drive?.Name ?? "", drive?.Free ?? 0)
        ];
    }, stop);
    /// <summary>An Ubuntu with the developer tools has about that much.</summary>
    private const long Least = 8L << 30;
    public Task TurnOn(IReadOnlyList<Need> needs) => Task.Run(() => engine.TurnOn(closing.Token));

    public IWork Try(Saved backup, string folder) => Work(engine.TryBackup(backup.File, folder, backup.NeedsYes));
    public Task<bool> IsInUse(string disk) => Task.Run(() => engine.IsInUse(disk));
    public Task<IReadOnlyList<SavedDisk>> SavedDisks(Target linux, CancellationToken stop) => Task.Run<IReadOnlyList<SavedDisk>>(() =>
        desk.FolderOf("WSL Disk Manager") is { } folder ? [.. Engine.DisksOf(Path.Combine(folder, "Data", "disks.json"), linux.Id).Select(disk => new SavedDisk(disk.Name, disk.File))] : [], stop);

    public bool LooksForNewer { get => engine.Choice("newer") == "1"; set => engine.SetChoice("newer", value ? "1" : ""); }
}
