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
    private static Tool Named(LinuxTool tool) => new(tool.Id, $"{ToolNames[tool.Id]} {tool.Version}".TrimEnd(), tool.Bytes, tool.IsThere, [.. tool.Brings.Select(NameOf)]);

    public Task<IReadOnlyList<Tool>> Tools(Target linux, CancellationToken stop) => Of<IReadOnlyList<Tool>>(linux, async () => [.. (await engine.Tools(linux, stop).ConfigureAwait(false)).Select(Named)], stop);
    public Task<IReadOnlyList<Tool>> MoreTools(Target linux, CancellationToken stop) => Of<IReadOnlyList<Tool>>(linux, async () => [.. (await engine.MoreTools(linux, stop).ConfigureAwait(false)).Select(Named)], stop);
    public IWork AddTools(Target linux, IReadOnlyList<Tool> tools) => Work(engine.AddTools(linux, [.. tools.Select(tool => tool.Id)]));
    public IWork UpdateTools(Target linux, IReadOnlyList<Tool> tools) => Work(engine.UpdateTools(linux, [.. tools.Select(tool => tool.Id)]));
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
