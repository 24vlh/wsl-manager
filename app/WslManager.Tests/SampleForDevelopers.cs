using WslManager.App;

namespace WslManager.App.Tests;

/// <summary>What the stand-in says about tools, setups, Git and projects, and about the newer orders of the window. Everything in it is invented.</summary>
public sealed partial class SampleManager
{
    private string? newFolder;
    private readonly Dictionary<Guid, string> backFolders = [];
    public Task SetNewFolder(string? folder) { newFolder = folder; Done.Add("new ones in " + (folder ?? "any")); Tell(); return Task.CompletedTask; }
    public string? BackFolder(Target linux) => backFolders.GetValueOrDefault(linux.Id);
    public Task SetBackFolder(Target linux, string? folder)
    {
        if (folder is null) backFolders.Remove(linux.Id); else backFolders[linux.Id] = folder;
        Done.Add($"{linux.Name} goes back in {folder ?? "its place"}");
        return Task.CompletedTask;
    }

    /// <summary>Nothing runs in any Linux when this is empty.</summary>
    public Task<IReadOnlyList<Ending>> Ends(CancellationToken stop) => Task.FromResult<IReadOnlyList<Ending>>([.. all.Where(row => Running.ContainsKey(row.Name)).Select(row => new Ending(row.Linux, "", Running[row.Name]))]);
    public IWork RenewNetwork(IReadOnlyList<Ending> seen) => new SampleWork(this, "wsl-network", "WSL", Guid.Empty, "", "", [("renew", 0, 3), ("try", 0, 1)], _ => Done.Add("renew the network"));
    public IWork RepairWindows(IReadOnlyList<Ending> seen) => new SampleWork(this, "wsl-repair", "WSL", Guid.Empty, "", "", [("install", 0, 3), ("try", 0, 1)], _ => Done.Add("repair WSL")) { Result = RepairWaits ? new() { ["restart"] = "1" } : null };
    /// <summary>Some files of WSL are in use, so Windows needs a restart for them.</summary>
    public bool RepairWaits;
    public AppRelease? Newest { get; set; } = new("1.0.1", true);
    public Task<AppRelease?> NewestApp(CancellationToken stop) => Task.FromResult(Newest);

    public Task<LinuxData> DataOf(Target linux, CancellationToken stop) => Task.FromResult(new LinuxData("maria", 1000, "/home/maria", "100000:65536",
        [new("photos", true, 1288L << 20, true), new("shop", true, 640L << 20, true), new(".config", true, 22L << 20, true), new(".ssh", true, 12L << 10, true), new(".bashrc", false, 4L << 10, true), new("notes.txt", false, 8L << 10, true), new(".cache", true, 2400L << 20, false), new(".npm", true, 910L << 20, false)],
        [new("shop_database", 310L << 20, Home + "/.local/share/containers/storage/volumes/shop_database/_data", new Dictionary<string, string>())], ["backup-nas"], 2));
    /// <summary>What came along with the last one: its files and volumes.</summary>
    public LinuxData? Taken { get; private set; }
    public IWork Rebuild(Target linux, Wish wish, LinuxData data, LinuxUse seen) => new SampleWork(this, "rebuild", linux.Name, linux.Id, wish.Folder, data.User,
        [("wsl", 0, 0.1), ("stop", 0, 0.3), ("save", Saves(linux), 3), ("start", 0, 0.2), ("read", Saves(linux), 2), ("name", 0, 0.1), ("download", 399L << 20, 2), ("create", 0, 1), ("prepare", 0, 0.5), ("bring", 1900L << 20, 3), .. data.Volumes.Count > 0 ? [("podman", 100, 1), ("volumes", 310L << 20, 1)] : ((string, double, double)[])[], ("try", 0, 0.5)],
        _ => { Taken = data; SavedNow(linux, "Before a new Linux beside it"); Comes(wish.Name, wish.Folder, Some.System(wish.System), 6L << 30); }) { AsksPassword = wish.AsksPassword, NewName = wish.Name, Result = new() { ["files"] = "8412", ["skipped"] = "2" } };

    // ---- Tools

    public Dictionary<string, bool> Settings { get; } = new() { ["prompt"] = true, ["guard"] = false };
    /// <summary>Tools of the second list that are there.</summary>
    public HashSet<string> Has { get; } = ["pnpm", "typescript"];
    private static readonly (string Id, string Name, long Megabytes, string[] Brings)[] more =
    [
        ("terminal", "ripgrep, jq, fd, bat", 14, []), ("pnpm", "pnpm", 0, ["Node.js"]), ("typescript", "TypeScript", 0, ["Node.js", "pnpm"]), ("angular", "Angular CLI", 0, ["Node.js", "pnpm"]), ("nest", "Nest CLI", 0, ["Node.js", "pnpm"]),
        ("browser", "Chrome", 121, []), ("powershell", "PowerShell", 74, []), ("gh", "GitHub CLI", 16, []), ("codex", "Codex CLI", 0, ["Node.js", "pnpm", "Bubblewrap"]), ("claude", "Claude CLI", 61, []), ("sandbox", "Bubblewrap", 1, []), ("cairo", "Cairo", 2, [])
    ];
    private static readonly Dictionary<string, string[]> versions = new() { ["pnpm"] = ["11.9", "10.34"], ["TypeScript"] = ["6.2", "6.1", "5.9"], ["Angular CLI"] = ["22.4", "21.2", "20.3"], ["Nest CLI"] = ["12.1", "11.0"], ["PowerShell"] = ["7.7", "7.6 LTS", "7.4 LTS"], ["GitHub CLI"] = ["2.99", "2.98", "2.97"], ["Codex CLI"] = ["0.98", "0.97"], ["Claude CLI"] = ["2.9", "2.8"], ["Bubblewrap"] = ["0.12"], ["Cairo"] = ["1.18"], ["Chrome"] = ["147"] };
    public Task<IReadOnlyList<Tool>> MoreTools(Target linux, CancellationToken stop) => Task.FromResult<IReadOnlyList<Tool>>(
        [.. more.Select(tool => new Tool(tool.Id, tool.Name, tool.Megabytes << 20, Has.Contains(tool.Id), tool.Brings, versions.GetValueOrDefault(tool.Name)?.Select(one => new ToolVersion(one.Split(' ')[0], one)).ToArray()) { Version = Has.Contains(tool.Id) && versions.TryGetValue(tool.Name, out string[]? has) ? has[1] + ".3" : "" }), .. Settings.Select(one => new Tool(one.Key, one.Key, 0, one.Value))]);
    public IWork UpdateTools(Target linux, IReadOnlyList<Tool> tools) { Done.Add("newer " + string.Join(" ", tools.Select(tool => tool.Id))); return Doing("tools", linux, ("install", 100, 3), ("try", 0, 1)); }
    public Task<IReadOnlyList<ToolVersion>> VersionsOf(Target linux, Tool tool, CancellationToken stop) => Task.FromResult<IReadOnlyList<ToolVersion>>([.. (tool.Id == "node" ? ["26 LTS", "24 LTS", "22 LTS"] : versions.GetValueOrDefault(more.FirstOrDefault(one => one.Id == tool.Id).Name ?? "") ?? []).Select(one => new ToolVersion(one.Split(' ')[0], one))]);
    public IWork ChangeTool(Target linux, Tool tool, ToolVersion version, bool isHeld) { Done.Add($"{tool.Id} becomes {version.Id}{(isHeld ? " and stays" : "")}"); return Doing("tool", linux, ("install", 100, 3), ("try", 0, 1)); }
    public Task TurnOff(Target linux, string setting) { Settings[setting] = false; Done.Add("turn off " + setting); return Task.CompletedTask; }
    public Task<IReadOnlyList<LinuxProgram>> Programs(Target linux, CancellationToken stop) => Task.FromResult<IReadOnlyList<LinuxProgram>>(Some.Programs);

    // ---- A complete setup

    /// <summary>What a check finds wrong, and what Linux says about it.</summary>
    public Dictionary<string, string> Misses { get; } = new() { ["pnpm"] = "missing pnpm", ["browser"] = "missing google-chrome" };
    public Task<IReadOnlyList<SetupPart>> CheckSetup(Target linux, SetupLevel level, CancellationToken stop) => Task.FromResult<IReadOnlyList<SetupPart>>(
        [.. Engine.SetupParts.Where(part => (part != "service" || Misses.ContainsKey(part)) && level switch { SetupLevel.Linux => part is "sudo" or "login" or "systemd-on" or "systemd" or "path" or "prompt", SetupLevel.Core => part is not ("podman" or "gh" or "python" or "codex" or "claude"), _ => true })
            .Select(part => new SetupPart(part, !Misses.ContainsKey(part), Misses.GetValueOrDefault(part) ?? Some.Versions.GetValueOrDefault(part, "")))]);
    public IWork SetUp(Target linux, SetupLevel level, bool update) => new SampleWork(this, "setup", linux.Name, linux.Id, linux.Folder, "maria", [("install", 100, 4), ("try", 0, 1)], _ => { Misses.Clear(); Done.Add($"set up {level}{(update ? " and update" : "")}"); }) { Result = new() { ["again"] = "again" } };

    // ---- Git, GitHub and Codex

    public GitLogin Login { get; set; } = new("2.53.0", "Maria Pop", "maria@example.com", false, "", "", false, false, false, [new(Home + "/.ssh/id_ed25519", "SHA256:uW1x0mVd3Yb8q5nJp7Zr2sTk9LcAeHf4GiQoBvCwXyU", "maria@shop"), new("gpg:4F1C9A7730B2E685", "7D20B6E19C4385FA0B6E21D34F1C9A7730B2E685", "Maria Pop <maria@example.com>")]);
    public Task<GitLogin> Git(Target linux, CancellationToken stop) => Task.FromResult(Login);
    public Task<GitLogin> SetGit(Target linux, string name, string address, string? key, GitSettings settings)
    {
        Login = Login with { Name = name, Address = address, Signs = key is null ? Login.Signs : key.Length > 0, Format = key is { } one && one.StartsWith("gpg:") ? "" : "ssh", Key = key ?? Login.Key, HasKey = (key ?? Login.Key).Length > 0, IsUsual = settings != GitSettings.AsTheyAre || Login.IsUsual, IsClear = settings == GitSettings.Clear || Login.IsClear };
        Done.Add($"git {name} {address} {key ?? "same"}{(settings == GitSettings.AsTheyAre ? "" : " " + settings.ToString().ToLowerInvariant())}");
        return Task.FromResult(Login);
    }
    /// <summary>Null while GitHub CLI is missing.</summary>
    public string? Account { get; set; } = "";
    public bool SignsIn { get; set; } = true;
    public Task<string> GitHubAccount(Target linux, CancellationToken stop) => Account is { } name ? Task.FromResult(name) : Task.FromException<string>(new Problem(Problem.ToolMissing, "", ("name", linux.Name), ("tool", "gh")));
    public Task<bool> SignInToGitHub(Target linux) { if (SignsIn) Account = "maria-pop"; Done.Add("sign in to GitHub"); return Task.FromResult(SignsIn); }
    public CodexCheck Codex { get; set; } = new("", "codex-cli 0.151.0\nsandbox: ok");
    public Task<CodexCheck> CheckCodex(Target linux, CancellationToken stop) { Done.Add("try Codex"); return Task.FromResult(Codex); }

    // ---- Projects

    public List<WebProject> Web { get; } = [new(Home + "/shop", "shop", "1.58.0"), new(Home + "/blog", "blog", "")];
    /// <summary>Whether Node.js and pnpm are in every Linux. A project for browser tests needs both.</summary>
    public bool HasNode = true;
    public Task<IReadOnlyList<WebProject>> Projects(Target linux, CancellationToken stop) => !HasNode ? Task.FromException<IReadOnlyList<WebProject>>(new Problem(Problem.ToolMissing, "", ("name", linux.Name), ("tool", "pnpm"))) : Task.FromResult<IReadOnlyList<WebProject>>([.. Web]);
    public IWork AddBrowserTests(Target linux, string project, bool all) { Done.Add($"browsers for {project}{(all ? ", all" : "")}"); return Doing("browser-tests", linux, ("install", 100, 3), ("try", 0, 1)); }
    public AndroidTools Sdk { get; set; } = new(false, "", "", "");
    public Task<AndroidTools> Android(Target linux, CancellationToken stop) => Task.FromResult(Sdk);
    public IWork AddAndroid(Target linux, bool update) => new SampleWork(this, "android", linux.Name, linux.Id, linux.Folder, "maria", [("install", 100, 4), ("try", 0, 1)], _ => { Sdk = new(true, Home + "/Android/Sdk", "36", "36.1.0"); Done.Add(update ? "newer Android" : "add Android"); });
}

/// <summary>Longer invented lists.</summary>
internal static class Some
{
    public static string System(Distro system) => system switch { Distro.Ubuntu => "Ubuntu 26.04", Distro.Debian => "Debian 13", _ => "CentOS Stream 10" };

    public static readonly ProgramUpdate[] Updates =
    [
        new("base-files", "13ubuntu10.2", "13ubuntu10.3"), new("bash", "5.2.21-2", "5.2.21-2.1"), new("ca-certificates", "20240203", "20260601"), new("curl", "8.5.0-2.10", "8.5.0-2.12"), new("git", "2.43.0-1.5", "2.43.0-1.7"), new("libc6", "2.39-0.8", "2.39-0.9"),
        new("libssl3t64", "3.0.13-0.7", "3.0.13-0.9"), new("linux-base", "", "4.5-9.1"), new("openssh-client", "9.6p1-3.13", "9.6p1-3.16"), new("openssl", "3.0.13-0.7", "3.0.13-0.9"), new("python3.12", "3.12.3-1.9", "3.12.3-1.12"), new("systemd", "255.4-1.10", "255.4-1.14"),
        .. Enumerable.Range(1, 19).Select(number => new ProgramUpdate($"libexample{number}", $"1.{number}.0", $"1.{number}.1"))
    ];

    public static readonly LinuxProgram[] Programs =
    [
        new("git", "2.43.0-1.7", 22L << 20, "fast, scalable, distributed revision control system", true, false), new("curl", "8.5.0-2.12", 530L << 10, "command line tool for transferring data with URL syntax", true, false), new("podman", "4.9.3", 41L << 20, "tool to manage containers and pods", true, false),
        new("nodejs", "24.12.0", 118L << 20, "Node.js event-based server-side JavaScript engine", true, false), new("postgresql-16", "16.11", 44L << 20, "The World's Most Advanced Open Source Relational Database", true, false), new("typescript", "6.2.0", 0, "", true, true), new("vim", "9.1.0016", 4L << 20, "Vi IMproved - enhanced vi editor", true, false),
        .. Enumerable.Range(1, 420).Select(number => new LinuxProgram($"libexample{number}", $"1.{number}.1", number * 7000L, "shared library", false, false))
    ];

    public static readonly Dictionary<string, string> Versions = new() { ["git"] = "2.53.0", ["node"] = "24.12.0", ["powershell"] = "7.7.1", ["podman"] = "6.2.0", ["gh"] = "2.99.0", ["corepack"] = "0.36.0", ["claude"] = "2.4.1", ["python"] = "3.14.1" };
}
