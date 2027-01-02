using WslManager.App;

namespace WslManager.App.Tests;

/// <summary>What the stand-in says about the settings of WSL and of one Linux, the needs of Windows, and trying a backup. Everything in it is invented.</summary>
public sealed partial class SampleManager
{
    public WslConfig Config = new(Profile + @"\.wslconfig", true, 12, 8, null, "nat", 32, 16, Profile + @"\.wslconfig.before");
    public Task<WslConfig> WslSettings(CancellationToken stop) => Task.FromResult(Config);
    public Task SetWslSettings(WslConfig wanted) { Config = wanted with { IsThere = true }; Done.Add("WSL settings"); return Task.CompletedTask; }
    public Task<LinuxConfig> SettingsOf(Target linux, CancellationToken stop) => Task.FromResult(new LinuxConfig(true, linux.Name.ToLowerInvariant(), true, true, false));
    public Task SetSettingsOf(Target linux, LinuxConfig wanted, LinuxUse seen) { Done.Add("settings of " + linux.Name); return Task.CompletedTask; }
    public Task EditSettingsOf(Target linux) { Done.Add("edit " + linux.Name); return Task.CompletedTask; }
    public Task OpenByHand(string file) { Done.Add("open " + file); return Task.CompletedTask; }

    public Task AddLogin(Target linux, string name, bool isAdministrator, bool isUsual) { Done.Add("login " + name); return Task.CompletedTask; }
    public Task RemoveLogin(Target linux, string name, bool withFiles) { Done.Add($"no login {name}{(withFiles ? " and files" : "")}"); return Task.CompletedTask; }
    public Task MakeUsual(Target linux, string name) { Done.Add("usual " + name); return Task.CompletedTask; }
    public IWork Rename(Target linux, string name, LinuxUse seen) => new SampleWork(this, "rename", linux.Name, linux.Id, linux.Folder, "", [("switch", 0, 1)], _ => Done.Add("rename " + linux.Name));

    public string Shell { get; set; } = "terminal";
    public bool HasPowerShell { get; set; } = true;
    public Task GetPowerShell() { HasPowerShell = true; Done.Add("get PowerShell"); return Task.CompletedTask; }
    public Task OpenIn(Target linux, string folder, string shell) { Done.Add($"open {linux.Name} in {folder} with {shell}"); return Task.CompletedTask; }

    public Task<IReadOnlyList<WslRelease>> WslReleases(CancellationToken stop) => Task.FromResult<IReadOnlyList<WslRelease>>(
        [new("3.1.0", today.AddDays(-4), 354L << 20, true), new("3.0.6", today.AddDays(-12), 351L << 20), new("3.0.5", today.AddDays(-51), 351L << 20), new("3.0.3", today.AddDays(-76), 350L << 20), new("3.0.1", today.AddDays(-96), 350L << 20)]);
    public IWork InstallWindows(WslRelease release, IReadOnlyList<Ending> seen) { Done.Add("install WSL " + release.Version); return UpdateWindows([]); }
    public IWork SaveInstaller(WslRelease release, string folder)
    {
        Done.Add($"save WSL {release.Version} in {folder}");
        return new SampleWork(this, "wsl-save", "WSL " + release.Version, Guid.Empty, "", "", [("download", 0, 9), ("save", 0, 2)], _ => { });
    }
    public IWork InstallWindowsFrom(string file, IReadOnlyList<Ending> seen) { Done.Add("install WSL from " + file); return UpdateWindows([]); }
    public IReadOnlyList<Need> Needed = [new("version", true, false), new("virtualization", true, false), new("platform", false, true), new("wsl", true, true, "3.0.5"), new("boot", null, true), new("room", true, false, "C:", 61L << 30)];
    public Task<IReadOnlyList<Need>> Needs(CancellationToken stop) => Task.FromResult(Needed);
    public Task TurnOn(IReadOnlyList<Need> needs) { Done.Add("turn on " + string.Join(" ", needs.Select(one => one.Id))); return Task.CompletedTask; }

    public IWork Try(Saved backup, string folder) => new SampleWork(this, "try-backup", backup.Linux, backup.Id, folder, "", [("create", backup.Bytes, 3), ("compare", 100, 3), ("remove", 0, 0.5)], _ => Done.Add("tried " + backup.Linux)) { Result = new() { ["same"] = "48210" } };
    public string Busy = "";
    public Task<bool> IsInUse(string disk) => Task.FromResult(disk == Busy);
    public List<SavedDisk> OfDiskManager { get; } = [];
    public Task<IReadOnlyList<SavedDisk>> SavedDisks(Target linux, CancellationToken stop) => Task.FromResult<IReadOnlyList<SavedDisk>>(linux.Name == "Shop" ? OfDiskManager : []);
    public bool LooksForNewer { get; set; }
}
