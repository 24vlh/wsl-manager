namespace WslManager.App;

/// <summary>
/// What only somebody who writes programs needs. The window keeps all of it behind one line of the menu, so that nobody else meets it.
/// Every question starts a closed Linux and changes nothing in it.
/// </summary>
public partial interface IManager
{
    /// <summary>The tools that only some developers need, and the two settings of <see cref="Engine.ToolSettings"/>.</summary>
    Task<IReadOnlyList<Tool>> MoreTools(Target linux, CancellationToken stop);
    /// <summary>Bring these to their newest version.</summary>
    IWork UpdateTools(Target linux, IReadOnlyList<Tool> tools);
    /// <summary>The versions in which a tool can be had, the recommended one first. Empty while its maker doesn't answer.</summary>
    Task<IReadOnlyList<ToolVersion>> VersionsOf(Target linux, Tool tool, CancellationToken stop);
    /// <summary>Give a tool that is there another version. No other tool changes.</summary>
    /// <param name="isHeld">Later updates stay on it.</param>
    IWork ChangeTool(Target linux, Tool tool, ToolVersion version, bool isHeld);
    /// <summary>Turn one of the two settings off. <see cref="AddTools"/> turns it on.</summary>
    Task TurnOff(Target linux, string setting);

    Task<IReadOnlyList<SetupPart>> CheckSetup(Target linux, SetupLevel level, CancellationToken stop);
    /// <param name="update">Also bring everything in it up to date.</param>
    IWork SetUp(Target linux, SetupLevel level, bool update);

    Task<GitLogin> Git(Target linux, CancellationToken stop);
    /// <param name="key">The file of a key. Empty signs with nothing, null leaves it as it is.</param>
    Task<GitLogin> SetGit(Target linux, string name, string address, string? key, GitSettings settings);
    /// <summary>The account with which GitHub CLI is signed in. Empty when it is not.</summary>
    Task<string> GitHubAccount(Target linux, CancellationToken stop);
    /// <summary>Opens a window of Linux in which the person signs in. False when nobody did.</summary>
    Task<bool> SignInToGitHub(Target linux);

    Task<IReadOnlyList<WebProject>> Projects(Target linux, CancellationToken stop);
    /// <param name="all">Also Firefox and WebKit, not only Chromium.</param>
    IWork AddBrowserTests(Target linux, string project, bool all);
    Task<AndroidTools> Android(Target linux, CancellationToken stop);
    IWork AddAndroid(Target linux, bool update);
    Task<CodexCheck> CheckCodex(Target linux, CancellationToken stop);
    /// <summary>Every program in a Linux with its version.</summary>
    Task<IReadOnlyList<LinuxProgram>> Programs(Target linux, CancellationToken stop);
}

public sealed partial class Manager
{
    /// <summary>What people call the tools. The script says which version comes.</summary>
    private static readonly Dictionary<string, string> ToolNames = new()
    {
        ["git"] = "Git", ["node"] = "Node.js", ["python"] = "Python", ["podman"] = "Podman", ["build"] = "GCC and make",
        ["terminal"] = "ripgrep, jq, fd, bat", ["pnpm"] = "pnpm", ["typescript"] = "TypeScript", ["angular"] = "Angular CLI", ["nest"] = "Nest CLI", ["browser"] = "Chrome", ["powershell"] = "PowerShell",
        ["gh"] = "GitHub CLI", ["codex"] = "Codex CLI", ["claude"] = "Claude CLI", ["sandbox"] = "Bubblewrap", ["cairo"] = "Cairo", ["prompt"] = "prompt", ["guard"] = "guard"
    };
    internal static string NameOf(string tool) => ToolNames[tool];
    private IReadOnlyList<Tool> Named(Target linux, IReadOnlyList<LinuxTool> tools)
    {
        var coming = works.Values.Where(work => work.IsRunning && work.IsAbout(linux.Id)).SelectMany(work => work.Tools).ToHashSet();
        return [.. tools.Select(tool => new Tool(tool.Id, tool.IsThere ? $"{NameOf(tool.Id)} {tool.Version}".TrimEnd() : NameOf(tool.Id), tool.Bytes, tool.IsThere, [.. tool.Brings.Select(NameOf)],
            tool.IsThere ? null : tool.Versions.Count > 0 ? tool.Versions : tool.Version.Length > 0 ? [new(tool.Version, tool.Version)] : null, !tool.IsThere && coming.Contains(tool.Id)) { Version = tool.IsThere ? tool.Version : "" })];
    }

    /// <summary>Who takes the newest gets each newer one later, too. Another choice is kept. A line of Node.js is always kept, because its source is one of that line alone.</summary>
    private static Dictionary<string, string> Kept(IReadOnlyList<Tool> tools) => tools.Where(tool => tool.Chosen.Length > 0 && IsHeld(tool, tool.Chosen, tool.Versions)).ToDictionary(tool => tool.Id, tool => tool.Chosen);

    internal static bool IsHeld(Tool tool, string version, IReadOnlyList<ToolVersion>? all) => tool.Id == "node" || version != all?[0].Id;

    public Task<IReadOnlyList<Tool>> Tools(Target linux, CancellationToken stop) => Of<IReadOnlyList<Tool>>(linux, async () => Named(linux, await engine.Tools(linux, stop).ConfigureAwait(false)), stop);
    public Task<IReadOnlyList<Tool>> MoreTools(Target linux, CancellationToken stop) => Of<IReadOnlyList<Tool>>(linux, async () => Named(linux, await engine.MoreTools(linux, stop).ConfigureAwait(false)), stop);
    public IWork AddTools(Target linux, IReadOnlyList<Tool> tools) => Work(engine.AddTools(linux, [.. tools.Select(tool => tool.Id)], Kept(tools)));
    public IWork UpdateTools(Target linux, IReadOnlyList<Tool> tools) => Work(engine.UpdateTools(linux, [.. tools.Select(tool => tool.Id)]));
    public Task<IReadOnlyList<ToolVersion>> VersionsOf(Target linux, Tool tool, CancellationToken stop) => Of(linux, () => engine.VersionsOf(linux, tool.Id, stop), stop);
    public IWork ChangeTool(Target linux, Tool tool, ToolVersion version, bool isHeld) => Work(engine.ChangeTool(linux, tool.Id, version.Id, isHeld));
    public Task TurnOff(Target linux, string setting) => Of(linux, async () => { await engine.TurnOff(linux, setting, closing.Token).ConfigureAwait(false); return true; }, closing.Token);

    public Task<IReadOnlyList<SetupPart>> CheckSetup(Target linux, SetupLevel level, CancellationToken stop) => Of(linux, () => engine.CheckSetup(linux, level, stop), stop);
    public IWork SetUp(Target linux, SetupLevel level, bool update) => Work(engine.SetUp(linux, level, update));

    public Task<GitLogin> Git(Target linux, CancellationToken stop) => Of(linux, () => engine.Git(linux, stop), stop);
    public Task<GitLogin> SetGit(Target linux, string name, string address, string? key, GitSettings settings) => Of(linux, () => engine.SetGit(linux, name, address, key, settings, closing.Token), closing.Token);
    public Task<string> GitHubAccount(Target linux, CancellationToken stop) => Of(linux, () => engine.GitHubAccount(linux, stop), stop);
    public Task<bool> SignInToGitHub(Target linux) => Of(linux, () => engine.SignInToGitHub(linux, closing.Token), closing.Token);

    public Task<IReadOnlyList<WebProject>> Projects(Target linux, CancellationToken stop) => Of(linux, () => engine.Projects(linux, stop), stop);
    public IWork AddBrowserTests(Target linux, string project, bool all) => Work(engine.AddBrowserTests(linux, project, all));
    public Task<AndroidTools> Android(Target linux, CancellationToken stop) => Of(linux, () => engine.Android(linux, stop), stop);
    public IWork AddAndroid(Target linux, bool update) => Work(engine.AddAndroid(linux, update));
    public Task<CodexCheck> CheckCodex(Target linux, CancellationToken stop) => Of(linux, () => engine.CheckCodex(linux, stop), stop);
    public Task<IReadOnlyList<LinuxProgram>> Programs(Target linux, CancellationToken stop) => Of(linux, () => engine.Programs(linux, stop), stop);
}
