using System.Globalization;
using System.Text.RegularExpressions;

namespace WslManager;

/// <summary>A program that ends when its Linux is stopped. The same one in the same folder is one line with its count.</summary>
/// <param name="Name">What the person calls it, such as "node server.js", or the name of a service.</param>
/// <param name="Folder">Where it works. Empty for a service.</param>
/// <param name="Ports">Where it waits for connections.</param>
/// <param name="Keys">Each process with the moment of its start. A yes counts for these and for no later ones.</param>
public sealed record RunningProgram(string Name, string Folder, string Login, DateTime Since, int Count, IReadOnlyList<int> Ports, IReadOnlyList<string> Keys);

/// <summary>A folder in a Linux that does not lie on its own disk, so a backup of this Linux does not hold it.</summary>
/// <param name="Kind">"disk" for a disk that is connected, "network", or "windows" for a folder of Windows in an unusual place.</param>
public sealed record OtherDisk(string Folder, string Kind, string Source, long Bytes = 0, long Free = 0);

/// <summary>What a Linux is used for at this moment.</summary>
/// <param name="Terminals">Open windows in which nothing runs.</param>
public sealed record LinuxUse(bool Runs, IReadOnlyList<RunningProgram> Programs, int Terminals, IReadOnlyList<OtherDisk> Disks)
{
    public static readonly LinuxUse None = new(false, [], 0, []);
    /// <summary>It runs and can't say what runs in it: it hangs, or no program can start in it. It may be a lot, so the person is told just that.</summary>
    public static LinuxUse Unknown(Problem why) => new(true, [], 0, []) { Silent = why };
    /// <summary>Why it says nothing. Where nobody can be asked, this is the answer.</summary>
    public Problem? Silent { get; private init; }
    public bool IsKnown => Silent is null;
    /// <summary>The person started it here, and it stays open without a window. That alone is no use of it: a backup may stop it and then starts it again.</summary>
    public bool IsHeld { get; init; }
    /// <summary>Nobody notices when it is stopped now.</summary>
    public bool IsFree => IsKnown && Programs.Count == 0 && Terminals == 0;
    /// <summary>The yes of the person to exactly these programs. When nobody could name them it counts for whatever runs.</summary>
    public string Yes => IsKnown ? string.Join(' ', Programs.SelectMany(program => program.Keys)) : Anything;
    internal const string Anything = "*";
}

/// <summary>One Linux that ends together with WSL.</summary>
public sealed record Ending(Linux Linux, string Owner, LinuxUse Use);

public sealed partial class Engine
{
    /// <summary>What runs in a Linux and which other disks it has. One that is stopped is never started for it. What is seen of its disks is remembered.</summary>
    public async Task<LinuxUse> Uses(Target target, CancellationToken stop = default)
    {
        var linux = Known(target, isAnyone: true);
        if (!(await Wsl.Running(stop).ConfigureAwait(false)).Contains(linux.Id)) return LinuxUse.None with { Disks = OtherDisks(linux.Id) };
        return await UseOf(linux, stop).ConfigureAwait(false);
    }

    /// <summary>The same for one that runs. Nobody asks inside of a Linux that belongs to another program: that program itself is what runs there.</summary>
    internal async Task<LinuxUse> UseOf(Linux linux, CancellationToken stop)
    {
        if (Owner(linux) is { Length: > 0 } owner) return new LinuxUse(true, [new RunningProgram(owner, "", "", default, 1, [], [owner.Replace(' ', '-')])], 0, []);
        string said;
        try { said = await Ask(linux.Id, "root", Script("uses.sh"), [], stop, ShortPatience).ConfigureAwait(false); }
        catch (Problem problem) when (problem.Code is Problem.LinuxFailed or Problem.WindowsFailed or Problem.NoAnswer or Problem.TargetBusy) { return LinuxUse.Unknown(problem) with { Disks = OtherDisks(linux.Id) }; }
        var use = Use.Read(said);
        Remember(linux.Id, use.Disks);
        return use;
    }

    /// <summary>
    /// Stop a Linux, unless something runs in it to which the person has not said yes.
    /// </summary>
    /// <param name="yes">See <see cref="LinuxUse.Yes"/>. Null when nobody was asked, and then an open window is enough to leave it alone.</param>
    /// <returns>What ran in it, when that was looked at.</returns>
    internal async Task<LinuxUse?> Close(Linux now, string? yes, CancellationToken stop)
    {
        LinuxUse? use = null;
        if (yes != LinuxUse.Anything && (await Wsl.Running(stop).ConfigureAwait(false)).Contains(now.Id))
        {
            use = await UseOf(now, stop).ConfigureAwait(false);
            if (use.Silent is { } why && yes is null) throw why;
            string[] known = (yes ?? "").Split(' ');
            var fresh = use.Programs.Where(program => program.Keys.Except(known).Any()).ToList();
            if (!use.IsKnown || fresh.Count > 0 || yes is null && use.Terminals > 0)
                throw new Problem(Problem.InUse, "", ("name", now.Name), ("programs", string.Join("\n", fresh.Select(program => program.Name))), ("terminals", use.Terminals.ToString()));
        }
        await Wsl.Stop(now.Name, stop).ConfigureAwait(false);
        return use;
    }

    /// <summary>Stop a Linux now. What was started since the person saw what runs keeps it open.</summary>
    public Task Stop(Target target, LinuxUse seen, CancellationToken stop = default) => Close(Known(target), seen.Yes, stop);

    /// <summary>Start it without a window. It runs until somebody stops it.</summary>
    public async Task Start(Target target, CancellationToken stop = default)
    {
        await Home(target, stop).ConfigureAwait(false);
        await Hold(Known(target), stop).ConfigureAwait(false);
    }

    /// <summary>One is enough, also when it is pressed twice.</summary>
    internal async Task Hold(Linux linux, CancellationToken stop) { if (!(await UseOf(linux, stop).ConfigureAwait(false)).IsHeld) await Wsl.Hold(linux.Id, stop).ConfigureAwait(false); }

    /// <summary>The one that opens when somebody names none.</summary>
    public Task MakeDefault(Target target, CancellationToken stop = default) => Wsl.MakeDefault(Known(target).Name, stop);

    /// <summary>Start it when it does not run, and say where its login has its files. One that does not start says why.</summary>
    public async Task<string> Home(Target target, CancellationToken stop = default) => (await Ask(Known(target).Id, "", "printf %s \"$HOME\"", [], stop).ConfigureAwait(false)).Trim();

    /// <summary>Everything that ends when WSL is updated or shut down: each Linux that runs, also those of other programs.</summary>
    public async Task<IReadOnlyList<Ending>> EndsWithWsl(CancellationToken stop = default)
    {
        var running = await Wsl.Running(stop).ConfigureAwait(false);
        return await Task.WhenAll(Wsl.List().Where(linux => running.Contains(linux.Id)).Select(async linux =>
        {
            string owner = Owner(linux);
            // One that hangs is just the reason why somebody shuts WSL down. It is named all the same.
            try { return new Ending(linux, owner, await UseOf(linux, stop).ConfigureAwait(false)); }
            catch (Problem problem) { return new Ending(linux, owner, LinuxUse.Unknown(problem)); }
        })).ConfigureAwait(false);
    }

    /// <summary>Other programs keep a Linux of their own in the list of Windows. Their name, or nothing when it is one of the person.</summary>
    public static string Owner(Linux linux)
    {
        string name = linux.Name.ToLowerInvariant();
        string[] folder = linux.Folder.Split('\\', '/');
        bool Has(params string[] parts) => Enumerable.Range(0, Math.Max(0, folder.Length - parts.Length + 1)).Any(at => parts.Select((part, i) => string.Equals(folder[at + i], part, StringComparison.OrdinalIgnoreCase)).All(same => same));
        if (name is "docker-desktop" or "docker-desktop-data" || Has("Docker", "wsl")) return "Docker Desktop";
        if (name is "rancher-desktop" or "rancher-desktop-data" || Has("rancher-desktop", "distro") || Has("rancher-desktop", "distro-data")) return "Rancher Desktop";
        if (name.StartsWith("podman-machine-", StringComparison.Ordinal) || name == "podman-net-usermode" || Has("containers", "podman", "machine")) return "Podman";
        if (name == "nvidia-workbench") return "NVIDIA AI Workbench";
        return "";
    }
}

/// <summary>Turns the facts of uses.sh into what a person calls their programs.</summary>
internal static partial class Use
{
    private sealed record Process(int Pid, int Parent, string Command, long Start, bool HasTerminal)
    {
        public string Group = "", Call = "", Script = "", Folder = "", Login = "";
        public bool IsInline;
        public List<int> Ports = [];
        public string Name
        {
            get
            {
                // Some programs write a whole sentence there. A path ends at its file, and a shell of a session begins with a hyphen.
                string name = (Call.StartsWith('/') ? Call.Split(' ')[0].Split('/')[^1] : Call).TrimStart('-');
                return name.Length == 0 ? Command : name.Length > 40 ? name[..40] : name;
            }
        }
    }

    private static readonly HashSet<string> Shells = ["bash", "sh", "dash", "zsh", "fish", "ksh", "nu", "pwsh"];
    // They only carry another program. That one has the name that the person knows.
    private static readonly HashSet<string> Carriers = ["sudo", "su", "doas", "login", "sshd", "sshd-session", "timeout", "nohup", "setsid", "env", "script", "tmux", "screen", "SCREEN", "systemd-run", "SessionLeader"];
    // They serve a session and hold no work. WSL ends a Linux in which only they are left.
    private static readonly HashSet<string> Helpers = ["ssh-agent", "gpg-agent", "scdaemon", "dbus-daemon", "dbus-launch", "dbus-broker", "dbus-broker-launch", "dconf-service", "catatonit", "podman"];
    // Parts of the system that wait for connections all the time.
    private static readonly HashSet<string> Quiet = ["ssh", "sshd", "systemd-resolved", "cups", "rpcbind", "avahi-daemon"];
    private static readonly (string Folder, string Name)[] Known = [(".vscode-server", "Visual Studio Code"), (".vscode-remote", "Visual Studio Code"), (".cursor-server", "Cursor"), (".windsurf-server", "Windsurf"), ("JetBrains", "JetBrains"), (".claude", "Claude")];

    public static LinuxUse Read(string said)
    {
        var lines = said.Split('\n').Select(line => line.Split('\t')).ToList();
        if (lines.All(line => line[0] != "ready")) throw new Problem(Problem.LinuxFailed, said.Length > 400 ? said[^400..] : said);
        IEnumerable<string[]> All(string kind, int parts) => lines.Where(line => line[0] == kind && line.Length >= parts);
        static int Number(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 0;

        var all = All("stat", 2).Select(line => Stat(string.Join('\t', line[1..]))).OfType<Process>().DistinctBy(process => process.Pid).ToDictionary(process => process.Pid);
        void Put(string kind, int parts, Action<Process, string[]> put) { foreach (string[] line in All(kind, parts)) if (all.GetValueOrDefault(Number(line[1])) is { } process) put(process, line); }
        Put("group", 3, (process, line) => process.Group = line[2]);
        Put("call", 3, (process, line) => process.Call = line[2]);
        Put("script", 3, (process, line) => process.Script = line[2]);
        Put("inline", 2, (process, _) => process.IsInline = true);
        Put("in", 4, (process, line) => (process.Login, process.Folder) = (line[2], line[3].EndsWith(" (deleted)", StringComparison.Ordinal) ? "" : line[3]));
        Put("port", 3, (process, line) => process.Ports.Add(int.Parse(line[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture)));

        var children = all.Values.ToLookup(process => process.Parent);
        long boot = All("boot", 2).Select(line => long.Parse(line[1], CultureInfo.InvariantCulture)).FirstOrDefault();
        DateTime Since(Process process) => DateTimeOffset.FromUnixTimeSeconds(boot + process.Start / 100).UtcDateTime;
        static string Key(Process process) => $"{process.Pid}.{process.Start}";
        IEnumerable<Process> Above(Process process) { for (var one = all.GetValueOrDefault(process.Parent); one is not null; one = all.GetValueOrDefault(one.Parent)) yield return one; }

        // This question itself, with everything that it has started.
        int me = All("me", 2).Select(line => Number(line[1])).FirstOrDefault();
        bool IsAsking(Process process) => process.Pid == me || Above(process).Any(one => one.Pid == me);
        static bool IsWsl(Process process) => process.Command.StartsWith("Relay(", StringComparison.Ordinal) || process.Command.StartsWith("init-systemd", StringComparison.Ordinal) || process.Command is "init" or "init-watcher" or "plan9" or "SessionLeader" || process.Pid == 1;
        // What keeps a Linux open that was started here. Nobody has to hear about it.
        var stays = All("stays", 2).Select(line => Number(line[1])).ToHashSet();
        bool IsStay(Process process) => stays.Contains(process.Pid) || Above(process).Any(one => stays.Contains(one.Pid));
        // A service has its name from systemd. Everything that was started in a window, or by hand, belongs to none.
        static string Service(Process process) => ServiceName().Match(process.Group) is { Success: true } name ? name.Groups[1].Value : "";
        bool IsOfPerson(Process process) => !IsWsl(process) && !IsAsking(process) && !IsStay(process) && !Helpers.Contains(process.Name) && !Helpers.Contains(process.Command) && Service(process).Length == 0 && !process.Group.EndsWith("/init.scope", StringComparison.Ordinal)
            // Without systemd all are in one group. Then what came through a window counts, and what waits for connections.
            && (process.Group is not ("" or "/") || process.Ports.Count > 0 || Above(process).Any(one => one.Command.StartsWith("Relay(", StringComparison.Ordinal)));
        bool Carries(Process process) => Carriers.Contains(process.Command) || process.Command.StartsWith("tmux", StringComparison.Ordinal) || Shells.Contains(process.Name) && process.Script.Length == 0 && (!process.IsInline || children[process.Pid].Any());

        var people = all.Values.Where(IsOfPerson).ToList();
        var work = people.Where(process => !Carries(process) && !Above(process).Any(one => IsOfPerson(one) && !Carries(one))).ToList();
        // WSL opens a session of its own for the login, with a shell that nobody sees.
        int terminals = people.Count(process => Shells.Contains(process.Name) && Carries(process) && process.HasTerminal && !children[process.Pid].Any() && Above(process).FirstOrDefault()?.Command != "login");

        var programs = work.Select(process => (Name: Name(process), process.Folder, process.Login, Process: process, Ports: PortsOf(process)))
            .GroupBy(one => (one.Name, one.Folder, one.Login))
            .Select(same => new RunningProgram(same.Key.Name, same.Key.Folder, same.Key.Login, same.Min(one => Since(one.Process)), same.Count(), [.. same.SelectMany(one => one.Ports).Distinct().Order()], [.. same.Select(one => Key(one.Process))]))
            .Concat(all.Values.Where(process => Service(process).Length > 0 && !Quiet.Contains(Service(process))).GroupBy(Service).Where(unit => unit.Any(process => process.Ports.Count > 0))
                .Select(unit => new RunningProgram(unit.Key, "", "", unit.Min(Since), 1, [.. unit.SelectMany(process => process.Ports).Distinct().Order()], [Key(unit.MinBy(process => (process.Start, process.Pid))!)])));
        return new LinuxUse(true, [.. programs.OrderBy(program => program.Since)], terminals, Disks(lines)) { IsHeld = stays.Overlaps(all.Keys) };

        IEnumerable<int> PortsOf(Process process) => process.Ports.Concat(children[process.Pid].SelectMany(PortsOf));
    }

    private static string Name(Process process)
    {
        foreach (var (folder, name) in Known)
            if (process.Call.Split('/').Contains(folder) || process.Folder.Split('/').Contains(folder)) return name;
        return process.Script.Length > 0 && process.Script != process.Name ? $"{process.Name} {process.Script}" : process.Name;
    }

    /// <summary>One line of /proc/PID/stat. The name stands in brackets and can hold some itself. A process that has ended already is left out.</summary>
    private static Process? Stat(string line)
    {
        int from = line.IndexOf('('), to = line.LastIndexOf(')');
        if (from < 1 || to < from) return null;
        string[] rest = line[(to + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return rest.Length > 19 && rest[0] is not ("Z" or "X") ? new Process(int.Parse(line[..from], CultureInfo.InvariantCulture), int.Parse(rest[1], CultureInfo.InvariantCulture), line[(from + 1)..to], long.Parse(rest[19], CultureInfo.InvariantCulture), rest[4] != "0") : null;
    }

    // Folders in which WSL keeps parts of its own, and the usual places of the drives of Windows.
    [GeneratedRegex(@"^(/|/init|/(usr|lib|proc|sys|dev|run|tmp/\.X11-unix|snap|boot|mnt/wslg?|mnt/[a-z]|var/lib/(docker|containerd|containers|snapd))(/.*)?)$")] private static partial Regex OwnPlace();
    [GeneratedRegex(@"/([^/]+)\.service(/|$)(?!.*\.(service|scope)(/|$))")] private static partial Regex ServiceName();

    private static IReadOnlyList<OtherDisk> Disks(List<string[]> lines)
    {
        static string Text(string word) => Regex.Replace(word, @"\\([0-7]{3})", code => ((char)Convert.ToInt32(code.Groups[1].Value, 8)).ToString());
        var mounts = lines.Where(line => line[0] == "mount").Select(line => string.Join('\t', line[1..]).Split(' ')).Where(part => part.Length > 9)
            .Select(part => (Device: part[2], Folder: Text(part[4]), Kind: part[Array.IndexOf(part, "-") + 1], Source: Text(part[Array.IndexOf(part, "-") + 2]))).ToList();
        string root = mounts.LastOrDefault(mount => mount.Folder == "/").Device ?? "";
        var room = lines.Where(line => line[0] == "room" && line.Length > 3).ToLookup(line => Regex.Match(line[3], @"\d+%\s+(.*)$").Groups[1].Value);
        long Amount(string folder, int part) => room[folder].Select(line => long.TryParse(line[part], out long bytes) ? bytes : 0).FirstOrDefault();
        return [.. mounts.Where(mount => mount.Device != root && !OwnPlace().IsMatch(mount.Folder)).Select(mount => (mount, kind: mount.Kind switch
            {
                "ext4" or "ext3" or "ext2" or "xfs" or "btrfs" or "f2fs" or "ntfs3" or "vfat" or "exfat" or "zfs" => "disk",
                "nfs" or "nfs4" or "cifs" or "smb3" or "fuse.sshfs" or "ceph" => "network",
                "9p" or "drvfs" or "virtiofs" => "windows",
                _ => ""
            })).Where(one => one.kind.Length > 0).GroupBy(one => one.mount.Folder).Select(same => same.Last())
            .Select(one => new OtherDisk(one.mount.Folder, one.kind, one.mount.Source, Amount(one.mount.Folder, 1), Amount(one.mount.Folder, 2))).OrderBy(disk => disk.Folder, StringComparer.Ordinal)];
    }
}
