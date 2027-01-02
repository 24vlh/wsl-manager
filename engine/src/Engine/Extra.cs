using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WslManager;

/// <summary>The tools of Android in a Linux.</summary>
/// <param name="Platform">The version of Android for which they build.</param>
public sealed record AndroidTools(bool IsThere, string Folder, string Platform, string BuildTools);

/// <summary>A folder of the login with a project for Node.js.</summary>
/// <param name="Playwright">What it uses of Playwright. Empty when it uses nothing of it yet.</param>
public sealed record WebProject(string Folder, string Name, string Playwright);

/// <summary>What Codex and its sandbox say about themselves.</summary>
/// <param name="Problem">What is wrong, in the words of Linux. Empty when all is well.</param>
public sealed record CodexCheck(string Problem, string Said) { public bool IsGood => Problem.Length == 0; }

/// <summary>A key of the login with both of its halves, so Git can sign with it.</summary>
/// <param name="File">Its file for one of SSH. For one of GnuPG "gpg:" and its number.</param>
public sealed record SigningKey(string File, string Fingerprint, string About);

/// <summary>What Git knows about the login.</summary>
/// <param name="Version">Of Git. Empty when it is not installed.</param>
/// <param name="Key">With what it signs, as in <see cref="SigningKey.File"/>. Empty when it signs with nothing.</param>
/// <param name="HasKey">Whether this key is there.</param>
/// <param name="IsUsual">Whether the usual settings for a new project and for fetching changes are set.</param>
/// <param name="IsClear">Whether the settings for clearer comparisons and conflicts are set as well.</param>
public sealed record GitLogin(string Version, string Name, string Address, bool Signs, string Format, string Key, bool HasKey, bool IsUsual, bool IsClear, IReadOnlyList<SigningKey> Keys);

/// <summary>Which settings Git gets beside the name. Clear includes the usual ones.</summary>
public enum GitSettings { AsTheyAre, Usual, Clear }

/// <summary>A program in a Linux.</summary>
/// <param name="Bytes">0 when nobody says it.</param>
/// <param name="IsChosen">Somebody installed it by itself. The others came along because something needs them, or with the system.</param>
/// <param name="IsNode">It was added with pnpm or npm for everybody, so the updates of Linux do not reach it.</param>
public sealed record LinuxProgram(string Name, string Version, long Bytes, string About, bool IsChosen, bool IsNode);

/// <summary>More for developers: Android, browser tests, Codex, Git, and which programs a Linux has. The scripts of "wsl" do the work.</summary>
public sealed partial class Engine
{
    /// <summary>The files of one more folder of "wsl": "git" or "tooling".</summary>
    public Func<string, IReadOnlyDictionary<string, byte[]>> ExtraFiles { get; init; } = Embedded;

    internal const string AndroidScript = "wsl-android-sdk.sh", BrowserScript = "wsl-test-tooling.sh", CodexScript = "codex-wsl-doctor.sh", GitScript = "git-config-defaults.sh", SignScript = "git-signing-setup.sh";

    /// <summary>Run one script of "wsl" and give back what it said. What ended it is a problem that the person understands.</summary>
    /// <param name="user">Empty is the login of this Linux.</param>
    internal async Task<string> Extra(Guid id, string user, string script, string[] words, CancellationToken stop, Action<string>? hears = null)
    {
        var said = new List<string>();
        string end = "", about = "";
        await Talk(id, user, Packed(ExtraFiles(script.StartsWith("git-", StringComparison.Ordinal) ? "git" : "tooling"), "extra.sh"), [script, .. words], line =>
        {
            if (line.StartsWith("line ", StringComparison.Ordinal)) { said.Add(line[5..]); hears?.Invoke(line[5..]); }
            else if (line.StartsWith("said ", StringComparison.Ordinal)) about = line[5..].Trim();
            else if (line.StartsWith("ended ", StringComparison.Ordinal)) end = line[6..].Trim();
        }, stop).ConfigureAwait(false);
        if (end == "3") throw OtherSystem().Match(about) is { Success: true } other ? new Problem(Problem.NoTools, about, ("system", other.Groups[2].Value), ("systems", other.Groups[1].Value)) : new Problem(Problem.NoTools, about, ("system", about), ("systems", ""));
        Ended(end, about);
        return string.Join('\n', said);
    }

    /// <summary>Whether the tools of Android are in a Linux, and which ones the app would add.</summary>
    public async Task<AndroidTools> Android(Target target, CancellationToken stop = default)
    {
        string said = await Extra(Known(target).Id, "root", AndroidScript, ["--status"], stop).ConfigureAwait(false);
        string Of(string name) => Regex.Match(said, $"^{name}: (.*)$", RegexOptions.Multiline).Groups[1].Value.Trim();
        return new(Of("complete") == "yes", Of("sdk_root"), Of("compile_sdk"), Of("build_tools"));
    }

    /// <summary>Add the tools of Android, or bring them to the version that this app knows. The person has accepted the licences of Google for it.</summary>
    public Job AddAndroid(Target target, bool update = false) => Add("android", [.. Of(Known(target)), ("update", update ? "1" : "")]);

    /// <summary>The projects for Node.js that the login of a Linux can read, in its home folder and in folders of its own at the top.</summary>
    public async Task<IReadOnlyList<WebProject>> Projects(Target target, CancellationToken stop = default)
    {
        await NeedNode(Known(target), stop).ConfigureAwait(false);
        return [.. (await Short(target, "", Script("projects.sh"), [], stop).ConfigureAwait(false)).Split('\n').Select(line => line.Split('\t')).Where(line => line is ["project", _, _, _]).Select(line => new WebProject(line[1], line[2], line[3])).OrderBy(one => one.Folder, StringComparer.Ordinal)];
    }

    /// <summary>The same places as in extra.sh.</summary>
    internal const string NodeScript = "PATH=/usr/local/bin:/usr/local/share/pnpm/bin:$PATH\nfor tool in node pnpm; do command -v \"$tool\" >/dev/null || { echo missing; break; }; done\n";

    /// <summary>A project for browser tests needs Node.js and pnpm. That is said before minutes of installing, not after them. Who adds pnpm with this app gets Node.js with it.</summary>
    internal async Task NeedNode(Linux linux, CancellationToken stop)
    {
        if ((await Ask(linux.Id, "root", NodeScript, [], stop).ConfigureAwait(false)).Trim() == "missing") throw new Problem(Problem.ToolMissing, "", ("name", linux.Name), ("tool", "pnpm"));
    }

    /// <summary>A browser for tests with its libraries, and in a project that uses Playwright also the browsers that Playwright wants.</summary>
    /// <param name="project">Its folder in Linux.</param>
    /// <param name="all">Also Firefox and WebKit, not only Chromium.</param>
    public Job AddBrowserTests(Target target, string project, bool all = false)
    {
        if (!project.StartsWith('/') || project.Any(char.IsControl)) throw new Problem(Problem.NameWrong, "", ("folder", project));
        return Add("browser-tests", [.. Of(Known(target)), ("project", project), ("browsers", all ? "all" : "chromium")]);
    }

    /// <summary>Try Codex and its sandbox. Codex itself says something is wrong as long as nobody signed in.</summary>
    public async Task<CodexCheck> CheckCodex(Target target, CancellationToken stop = default)
    {
        var said = new List<string>();
        try { await Extra(Known(target).Id, "", CodexScript, ["--verify"], stop, said.Add).ConfigureAwait(false); return new("", string.Join('\n', said)); }
        catch (Problem problem) when (problem.Code is Problem.LinuxFailed or Problem.NoInternet or Problem.ServerRefused && said.Count > 0) { return new(problem.Detail, string.Join('\n', said)); }
    }

    /// <summary>The name of the account with which GitHub CLI is signed in. Empty when it is not.</summary>
    public async Task<string> GitHubAccount(Target target, CancellationToken stop = default)
    {
        // It writes some of it as an error, and ends with one when nobody is signed in.
        string said = await Short(target, "", "if command -v gh >/dev/null; then gh auth status --hostname github.com 2>&1 || true; else echo missing; fi\n", [], stop).ConfigureAwait(false);
        if (said.Trim() == "missing") throw new Problem(Problem.ToolMissing, "", ("name", target.Name), ("tool", "gh"));
        return Account().Match(said) is { Success: true } account ? account.Groups[1].Value : "";
    }

    /// <summary>Sign in to GitHub in a window of Linux. GitHub shows a page, and there the person types the code from the window. The engine sees neither.</summary>
    /// <returns>Whether it is signed in now.</returns>
    public async Task<bool> SignInToGitHub(Target target, CancellationToken stop = default)
    {
        var linux = Known(target);
        NotBusy(linux.Id.ToString(), linux.Name);
        // Linux has no browser of its own here, so the one of Windows opens. When it does not, the window shows the address.
        return await Wsl.Type(linux.Id, "", ["env", "GH_BROWSER=/mnt/c/Windows/explorer.exe", "gh", "auth", "login", "--hostname", "github.com", "--git-protocol", "https", "--web"], stop).ConfigureAwait(false)
            && (await GitHubAccount(target, stop).ConfigureAwait(false)).Length > 0;
    }

    private const string OfGpg = "gpg:";

    /// <summary>What Git knows about the login of a Linux.</summary>
    public async Task<GitLogin> Git(Target target, CancellationToken stop = default)
    {
        string[][] lines = [.. (await Short(target, "", Script("git.sh"), ["look"], stop).ConfigureAwait(false)).Split('\n').Select(line => line.Split('\t'))];
        string Is(string word) => lines.FirstOrDefault(line => line.Length == 3 && line[0] == "is" && line[1] == word)?[2].Trim() ?? "";
        IReadOnlyList<SigningKey> keys = [.. lines.Where(line => line is ["key", _, _, _]).Select(line => new SigningKey(line[1], line[2], line[3]))];
        string key = Is("user.signingkey"), format = Is("gpg.format");
        // Git takes the number of a key of GnuPG in several lengths, up to its whole fingerprint.
        var gpg = format is "" or "openpgp" && key.Length > 0 ? keys.FirstOrDefault(one => one.File.StartsWith(OfGpg) && one.Fingerprint.EndsWith(key.Replace("0x", "").TrimEnd('!'), StringComparison.OrdinalIgnoreCase)) : null;
        return new(lines.FirstOrDefault(line => line is ["git", _])?[1] ?? "", Is("user.name"), Is("user.email"), Is("commit.gpgsign") == "true", format, gpg?.File ?? key, gpg is not null || lines.Any(line => line is ["there"]),
            Is("pull.rebase") == "true" && Is("init.defaultbranch") == "main", Is("merge.conflictstyle") == "zdiff3" && Is("diff.algorithm") == "histogram" && Is("core.autocrlf") == "input", keys);
    }

    /// <summary>Set the name and the address that every commit of this login carries, and with what it is signed.</summary>
    /// <param name="key">One of <see cref="GitLogin.Keys"/>. Empty signs with nothing, and null leaves it as it is.</param>
    /// <param name="settings">Usual: a new project begins with the branch "main", and what others changed comes before the own changes. Clear: also comparisons and conflicts that say more, and the line ends of Linux.</param>
    public async Task<GitLogin> SetGit(Target target, string name, string address, string? key, GitSettings settings = GitSettings.AsTheyAre, CancellationToken stop = default)
    {
        (name, address) = (name.Trim(), address.Trim());
        if (name.Length == 0 || name.Any(char.IsControl) || name.IndexOfAny(['<', '>']) >= 0) throw new Problem(Problem.NameWrong, "", ("name", name));
        if (!Address().IsMatch(address)) throw new Problem(Problem.NameWrong, "", ("address", address));
        var before = await Git(target, stop).ConfigureAwait(false);
        if (before.Version.Length == 0) throw new Problem(Problem.ToolMissing, "", ("name", target.Name), ("tool", "git"));
        if (key is { Length: > 0 } && before.Keys.All(one => one.File != key)) throw new Problem(Problem.TargetChanged, "", ("file", key), ("now", "gone"));
        if (settings != GitSettings.AsTheyAre) await Extra(target.Id, "", GitScript, [settings == GitSettings.Clear ? "--advanced-defaults" : "--defaults", "--name=" + name, "--email=" + address], stop).ConfigureAwait(false);
        else await Short(target, "", Script("git.sh"), ["name", name, address], stop).ConfigureAwait(false);
        if (key is not null) await Extra(target.Id, "", SignScript, [key.Length == 0 ? "--none" : key.StartsWith(OfGpg) ? "--gpg-key=" + key[OfGpg.Length..] : "--ssh-key=" + key], stop).ConfigureAwait(false);
        var after = await Git(target, stop).ConfigureAwait(false);
        return after.Name == name && after.Address == address && (key is null || after.Signs == key.Length > 0 && (key.Length == 0 || after.Key == key)) ? after : throw new Problem(Problem.NotProved, "", ("name", target.Name));
    }

    /// <summary>Every program in a Linux with its version. It asks no server and changes nothing.</summary>
    public async Task<IReadOnlyList<LinuxProgram>> Programs(Target target, CancellationToken stop = default)
    {
        string[][] lines = [.. (await Short(target, "root", Script("programs.sh"), [], stop).ConfigureAwait(false)).Split('\n').Select(line => line.Split('\t'))];
        if (lines.All(line => line[0] != "ready")) throw new Problem(Problem.LinuxFailed, "It named no program");
        return [.. lines.Where(line => line.Length >= 6 && line[0] is "program" or "node").Select(line => new LinuxProgram(line[2], line[3], long.TryParse(line[4], CultureInfo.InvariantCulture, out long bytes) ? bytes : 0, line[5], line[1] == "1", line[0] == "node")).OrderBy(one => one.Name, StringComparer.OrdinalIgnoreCase)];
    }

    [GeneratedRegex(@"^Supported here: (.*?)(?: or newer)?\. Found (.*?)\.?$")] private static partial Regex OtherSystem();
    [GeneratedRegex(@"Logged in to github\.com (?:account|as) (\S+)")] private static partial Regex Account();
    [GeneratedRegex(@"^[^\s@<>]+@[^\s@<>]+\z")] private static partial Regex Address();
}

/// <summary>
/// The tools of Android, or a browser for the tests of a project. The script takes back what it began when it is stopped or cut off, and does what is missing when it runs again.
/// </summary>
internal sealed partial class AddExtra(Engine engine, Note note) : LinuxJob(engine, note)
{
    private bool IsAndroid => Note.Kind == "android";
    private string Script => IsAndroid ? Engine.AndroidScript : Engine.BrowserScript;
    private string[] About => IsAndroid ? [] : ["--project-dir=" + this["project"], "--browsers=" + this["browsers"]];

    protected override IReadOnlyList<Step> Make() =>
    [
        new("install", async stop =>
        {
            var now = Same(Old);
            if (!IsAndroid) await Engine.NeedNode(now, stop).ConfigureAwait(false);
            await Quiet().ConfigureAwait(false);
            var asked = stop.Register(() => _ = Quiet());
            try
            {
                await Engine.Extra(Old.Id, "root", Script, ["--install", .. this["update"] == "1" ? ["--update"] : Array.Empty<string>(), .. About], CancellationToken.None, line =>
                {
                    // Several downloads come one after the other, and each one counts from the beginning. So it is only about this one.
                    if (Percent().Match(line) is { Success: true } far) Report("install", long.Parse(far.Groups[1].Value, CultureInfo.InvariantCulture), 100);
                }).ConfigureAwait(false);
            }
            finally { await asked.DisposeAsync().ConfigureAwait(false); }
            stop.ThrowIfCancellationRequested();
            Learn("installed", "1");
        }, _ => Task.FromResult(this["installed"] == "1")),
        new("try", async stop =>
        {
            // As the login, because it is the one that works with them.
            await Engine.Extra(Old.Id, "", Script, ["--verify", .. About], stop).ConfigureAwait(false);
            Learn("tried", "1");
        }, _ => Task.FromResult(this["tried"] == "1"))
    ];

    private async Task Quiet()
    {
        try { await Engine.Extra(Old.Id, "root", "stop", [], CancellationToken.None).ConfigureAwait(false); }
        catch (Exception error) when (error is Problem or OperationCanceledException) { }
    }

    /// <summary>What was added stays. It is complete in itself.</summary>
    protected override Task Undo(CancellationToken stop) => Task.CompletedTask;

    [GeneratedRegex(@"(?:^|\s)(\d{1,3})%(?:\s|$)")] private static partial Regex Percent();
}
