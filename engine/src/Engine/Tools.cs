using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WslManager;

/// <summary>A tool that a person can add to a Linux.</summary>
/// <param name="Bytes">What is downloaded for it, with everything that it needs. 0 when nobody can say it now.</param>
/// <param name="Version">The one that is there, otherwise the one that would come. Empty when nobody can say it now.</param>
public sealed record LinuxTool(string Id, bool IsThere, long Bytes, string Version = "")
{
    /// <summary>Other tools that are missing too and come along, because this one needs them.</summary>
    public IReadOnlyList<string> Brings { get; init; } = [];
    /// <summary>For a missing one: the versions that can be chosen, the recommended one first. Empty when there is only one or nobody can say it now.</summary>
    public IReadOnlyList<ToolVersion> Versions { get; init; } = [];
}

/// <summary>How much a Linux is set up as a whole. Each one holds what the one before it has.</summary>
public enum SetupLevel { Linux, Core, Full }

/// <summary>One thing that a complete setup looks at.</summary>
/// <param name="Id">One of <see cref="Engine.SetupParts"/>. The words are the app's.</param>
/// <param name="Detail">What Linux said about it, such as a version or what is wrong.</param>
public sealed record SetupPart(string Id, bool IsGood, string Detail);

public sealed partial class Engine
{
    /// <summary>In the order in which a person sees them.</summary>
    public static readonly IReadOnlyList<string> ToolNames = ["git", "node", "python", "podman", "build"];
    /// <summary>What only some developers need. They are asked for by themselves, because looking for their newest versions takes longer.</summary>
    public static readonly IReadOnlyList<string> MoreToolNames = ["terminal", "pnpm", "typescript", "angular", "nest", "browser", "powershell", "gh", "codex", "claude", "sandbox", "cairo"];
    /// <summary>No programs: the Git branch in the prompt, and the block of npm, npx and yarn where pnpm is used. They can be turned off again.</summary>
    public static readonly IReadOnlyList<string> ToolSettings = ["prompt", "guard"];
    private static readonly string[] AllTools = [.. ToolNames, .. MoreToolNames, .. ToolSettings];

    /// <summary>What the script calls the things that it checks, and what the app calls them. "*" stands for the login or a service.</summary>
    internal static readonly (string Said, string Id)[] SetupWords =
    [
        ("* can use sudo without a password", "sudo"), ("* is the default login in wsl.conf", "login"), ("systemd is switched on in wsl.conf", "systemd-on"), ("systemd is running", "systemd"),
        ("* is off, WSL cannot run it", "service"), ("Search path", "path"), ("Prompt with the Git branch", "prompt"), ("Command line tools", "terminal"), ("Git", "git"), ("PowerShell", "powershell"),
        ("Node.js", "node"), ("Corepack", "corepack"), ("pnpm login settings", "pnpm-login"), ("pnpm", "pnpm"), ("TypeScript, Nest and Angular", "frameworks"), ("npm, npx and yarn are switched off", "guard"),
        ("Browser", "browser"), ("Podman", "podman"), ("GitHub CLI", "gh"), ("Python environments and Cairo", "python"), ("Codex and its sandbox", "codex"), ("Claude CLI", "claude")
    ];
    public static readonly IReadOnlyList<string> SetupParts = [.. SetupWords.Select(word => word.Id)];

    /// <summary>The files of the project "wsl" for one system, by their names. This app holds a fixed copy of its release candidate and changes nothing in it.</summary>
    public Func<Distro, IReadOnlyDictionary<string, byte[]>> ToolFiles { get; init; } = system => Embedded(system.ToString().ToLowerInvariant());

    private static Dictionary<string, byte[]> Embedded(string folder)
    {
        string start = $"tools/{folder}/";
        var all = Assembly.GetExecutingAssembly();
        return all.GetManifestResourceNames().Where(name => name.StartsWith(start, StringComparison.Ordinal)).ToDictionary(name => name[start.Length..], name =>
        {
            using var file = all.GetManifestResourceStream(name)!;
            using var bytes = new MemoryStream();
            file.CopyTo(bytes);
            return bytes.ToArray();
        });
    }

    /// <summary>Which tools a Linux has, and what the others would download. Nothing is changed in it. A closed one is started for this.</summary>
    public Task<IReadOnlyList<LinuxTool>> Tools(Target target, CancellationToken stop = default) => Have(target, "--have", ToolNames, stop);

    /// <summary>The same for the tools that only some developers need, and for the two settings.</summary>
    public Task<IReadOnlyList<LinuxTool>> MoreTools(Target target, CancellationToken stop = default)
    {
        string[] names = [.. MoreToolNames, .. ToolSettings];
        return Have(target, "--have=" + string.Join(',', names), names, stop);
    }

    private async Task<IReadOnlyList<LinuxTool>> Have(Target target, string word, IReadOnlyList<string> names, CancellationToken stop)
    {
        var linux = Known(target);
        var found = new Dictionary<string, LinuxTool>();
        var system = await Tool(linux.Id, [word], said =>
        {
            if (said.State is "there" or "missing" && names.Contains(said.Step))
                found[said.Step] = new(said.Step, said.State == "there", Math.Max(0, said.Amount), said.Message) { Brings = said.State == "there" ? [] : said.Code.Split(',', StringSplitOptions.RemoveEmptyEntries) };
        }, stop).ConfigureAwait(false);
        if (found.Count == 0) throw new Problem(Problem.LinuxFailed, "It named no tool");
        // Each maker is asked at the same time, and only for what is missing. Who does not answer soon is left out.
        using var soon = CancellationTokenSource.CreateLinkedTokenSource(stop);
        soon.CancelAfter(VersionPatience);
        var all = names.Where(found.ContainsKey).Select(async name =>
        {
            var tool = found[name];
            if (tool.IsThere) return tool;
            try { return tool with { Versions = await versions.Of(name, system, soon.Token).WaitAsync(soon.Token).ConfigureAwait(false) }; }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested) { return tool; }
        });
        return await Task.WhenAll(all).ConfigureAwait(false);
    }

    /// <summary>How long the page of the tools waits for what their makers say about versions.</summary>
    public TimeSpan VersionPatience { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>The scripts for the tools are made for one version of each system. The others can be installed, but get no tools from here.</summary>
    public bool HasTools(Distro system, string release) => Made(ToolFiles(system), "ID") == $"{system.ToString().ToLowerInvariant()}:{release}";

    /// <summary>Add tools to a Linux, or turn a setting on. What is there already stays as it is.</summary>
    /// <param name="chosen">The versions that a person chose, by the tool: <see cref="ToolVersion.Id"/>. Each later update stays on them. A tool without one takes the newest.</param>
    public Job AddTools(Target target, IReadOnlyList<string> tools, IReadOnlyDictionary<string, string>? chosen = null)
    {
        foreach (var (tool, version) in chosen ?? new Dictionary<string, string>())
            if (!tools.Contains(tool) || !Versions.Tools.Contains(tool) || !VersionId().IsMatch(version)) throw new ArgumentException($"No such version: {tool} {version}", nameof(chosen));
        return Tools(target, tools, "", chosen);
    }

    /// <summary>Bring tools to their newest version. One that is missing comes too.</summary>
    public Job UpdateTools(Target target, IReadOnlyList<string> tools) => Tools(target, tools, "1");

    /// <summary>The versions in which a tool can be had, the recommended one first. Empty for a tool that has only one, and while its maker doesn't answer.</summary>
    public async Task<IReadOnlyList<ToolVersion>> VersionsOf(Target target, string tool, CancellationToken stop = default)
    {
        string called = (await Ask(Known(target).Id, "", ". /etc/os-release; echo \"$ID\"", [], stop).ConfigureAwait(false)).Trim();
        if (!Enum.TryParse<Distro>(called, true, out var system)) throw new Problem(Problem.NoTools, called, ("system", called), ("systems", string.Join(", ", Enum.GetNames<Distro>())));
        using var soon = CancellationTokenSource.CreateLinkedTokenSource(stop);
        soon.CancelAfter(VersionPatience);
        try { return await versions.Of(tool, system, soon.Token).WaitAsync(soon.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { return []; }
    }

    /// <summary>Whether a person can choose the version of this tool.</summary>
    public static bool HasVersions(string tool) => Versions.Tools.Contains(tool);

    /// <summary>Give a tool that is there another version, a newer or an older one. What it needs and every other tool stay as they are.</summary>
    /// <param name="version">One of <see cref="VersionsOf"/>, by its ID.</param>
    /// <param name="isHeld">Each later update stays on this line. Otherwise it is only the version of today, and updates go on to every newer one.</param>
    public Job ChangeTool(Target target, string tool, string version, bool isHeld)
    {
        if (!HasVersions(tool) || !VersionId().IsMatch(version)) throw new ArgumentException($"No such version: {tool} {version}", nameof(version));
        return Add("tool", [.. Of(Known(target)), ("tools", tool), ("versions", $"{tool}={version}"), ("held", isHeld ? "1" : "")]);
    }

    private Job Tools(Target target, IReadOnlyList<string> tools, string update, IReadOnlyDictionary<string, string>? chosen = null)
    {
        if (tools.Count == 0 || tools.Except(AllTools).Any()) throw new ArgumentException("No such tool: " + string.Join(", ", tools), nameof(tools));
        return Add("tools", [.. Of(Known(target)), ("tools", string.Join(',', AllTools.Intersect(tools))), ("update", update),
            // Of each one that is added, so a choice from before doesn't count for a tool that the person now takes as it comes.
            ("versions", update.Length > 0 ? "" : string.Join(',', AllTools.Intersect(tools).Where(Versions.Tools.Contains).Select(tool => $"{tool}={chosen?.GetValueOrDefault(tool)}")))]);
    }

    [GeneratedRegex(@"^[0-9]{1,6}(\.[0-9]{1,6}){0,2}\z")] private static partial Regex VersionId();

    /// <summary>Turn one of the two settings off again.</summary>
    public async Task TurnOff(Target target, string setting, CancellationToken stop = default)
    {
        if (!ToolSettings.Contains(setting)) throw new ArgumentException("No such setting: " + setting, nameof(setting));
        var linux = Known(target);
        NotBusy(linux.Id.ToString(), linux.Name);
        await Tool(linux.Id, ["--remove=" + setting], _ => { }, stop).ConfigureAwait(false);
    }

    /// <summary>Set a Linux up as a whole, repair what is missing in such a setup, or bring it up to date. Its login may then administer without a password.</summary>
    public Job SetUp(Target target, SetupLevel level, bool update = false) => Add("setup", [.. Of(Known(target)), ("level", level.ToString().ToLowerInvariant()), ("update", update ? "1" : "")]);

    /// <summary>What such a setup has and what is wrong in it. Nothing is changed.</summary>
    public async Task<IReadOnlyList<SetupPart>> CheckSetup(Target target, SetupLevel level, CancellationToken stop = default)
    {
        var found = new List<SetupPart>();
        try
        {
            await Tool(Known(target).Id, ["--access=" + level.ToString().ToLowerInvariant(), "--verify"], said =>
            {
                if (said.State is "ok" or "wrong") found.Add(Part(said.Message, said.State == "ok"));
            }, stop).ConfigureAwait(false);
        }
        // What is wrong stands in the list. Everything else that ends it is a problem.
        catch (Problem problem) when (problem.Code == Problem.NotProved && found.Any(part => !part.IsGood)) { }
        return found.Count > 0 ? found : throw new Problem(Problem.LinuxFailed, "It checked nothing");
    }

    internal static SetupPart Part(string said, bool isGood)
    {
        foreach (var (words, id) in SetupWords)
        {
            string rest = words.StartsWith('*') ? words[1..] : words;
            int at = words.StartsWith('*') ? said.IndexOf(rest, StringComparison.Ordinal) : said.StartsWith(rest, StringComparison.Ordinal) ? 0 : -1;
            if (at < 0 || said.Length > at + rest.Length && said[at + rest.Length] != ':') continue;
            string detail = said.Length > at + rest.Length ? said[(at + rest.Length + 1)..].Trim() : "";
            return new SetupPart(id, isGood, words.StartsWith('*') ? string.Join(": ", new[] { said[..at], detail }.Where(text => text.Length > 0)) : detail);
        }
        return new SetupPart("", isGood, said);
    }

    /// <summary>One line of what the script says about its work.</summary>
    internal sealed record ToolSaid(string Step, string State, long Amount, long Total, string Code, string Message);

    /// <summary>Run the script of "wsl" with these words. Everything that it can end with is a problem that the person understands.</summary>
    /// <returns>Which system it is.</returns>
    internal async Task<Distro> Tool(Guid id, string[] words, Action<ToolSaid> hears, CancellationToken stop)
    {
        // The login decides nothing here but whose the tools of a person are, so it is the one that opens this Linux.
        string[] who = (await Ask(id, "", "id -un; . /etc/os-release; echo \"$ID:${VERSION_ID:-}\"; echo \"${PRETTY_NAME:-$ID}\"; cat /etc/wsl-manager-versions 2>/dev/null || true", [], stop).ConfigureAwait(false)).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (who is not [var user, var system, var called, .. var held]) throw new Problem(Problem.LinuxFailed, "It doesn't say its system");
        if (user == "root" && words[0].StartsWith("--access=", StringComparison.Ordinal)) throw new Problem(Problem.NeedsLogin);
        // The scripts are made for one version of each system. Another one has other names for the same things.
        var (own, files) = Enum.GetValues<Distro>().Select(one => (one, ToolFiles(one))).FirstOrDefault(one => Made(one.Item2, "ID") == system);
        if (files is null) throw new Problem(Problem.NoTools, system, ("system", called), ("systems", string.Join(", ", Enum.GetValues<Distro>().Select(one => Made(ToolFiles(one), "NAME")).Where(one => one.Length > 0).Distinct())));
        files = Held(files, held);
        ToolSaid? last = null;
        List<string> wrong = [], said = [];
        string end = "";
        void Line(string line)
        {
            if (line.StartsWith("ended ", StringComparison.Ordinal)) end = line[6..];
            else if (line.StartsWith("said ", StringComparison.Ordinal)) said.Add(line[5..]);
            if (!line.StartsWith('{')) return;
            JsonDocument read;
            // The lines only tell how far it is. Whether it worked, the end says, so one that can't be read changes nothing.
            try { read = JsonDocument.Parse(line); } catch (JsonException) { return; }
            using var one = read;
            string Text(string name) => one.RootElement.TryGetProperty(name, out var value) ? value.ToString() : "";
            long Number(string name) => long.TryParse(Text(name), CultureInfo.InvariantCulture, out long number) ? number : 0;
            last = new(Text("step"), Text("state"), Number("amount"), Number("total"), Text("code"), Text("message"));
            if (last.State == "wrong") wrong.Add(last.Message);
            hears(last);
        }
        await Talk(id, "root", Packed(files, "tools.sh"), [.. words, "--user=" + user], Line, stop).ConfigureAwait(false);
        Ended(end, wrong.Count > 0 ? string.Join("\n", wrong) : string.Join("\n", [last?.Message ?? "", .. said]).Trim());
        return own;
    }

    /// <summary>
    /// The files with the versions that were chosen for this Linux, as hold.sh noted them. Without a note they go as they are.
    /// The scripts of "wsl" know only the newest version. So their order to pnpm gets the line here, and versions.sh stands behind what is different about the system and gives the other tools their source.
    /// </summary>
    internal static IReadOnlyDictionary<string, byte[]> Held(IReadOnlyDictionary<string, byte[]> files, IReadOnlyList<string> note)
    {
        var lines = note.Select(line => line.Split('=')).Where(line => line.Length == 2 && Versions.Tools.Contains(line[0]) && VersionId().IsMatch(line[1])).ToDictionary(line => line[0], line => line[1]);
        if (lines.Count == 0) return files;
        string script = Encoding.UTF8.GetString(files["bootstrap-wsl.sh"]);
        foreach (var (tool, name) in Versions.AtNpm)
            if (lines.TryGetValue(tool, out string? line))
                script = tool == "pnpm"
                    // Corepack remembers the version for each login, and one that never had any takes the newest. With a Node.js that has no Corepack any more, "pnpm" answers before a version was ordered, so its number counts.
                    ? script.Replace("! pnpm --version >/dev/null 2>&1", $"[[ $(pnpm --version 2>/dev/null). != {line}.* || $(su - \"$user\" -c 'COREPACK_ENABLE_DOWNLOAD_PROMPT=0 pnpm --version' 2>/dev/null). != {line}.* ]]").Replace("! $update || run_node su - \"$user\"", "run_node su - \"$user\"").Replace("pnpm@latest", "pnpm@" + line)
                    : Regex.Replace(script, $@"(?m)^( *run_node pnpm add -g (?:\S+ )*){Regex.Escape(name)}(?= |\r?$)", $"$1{name}@{line}");
        // One that is there in another line counts as missing. So it is changed, and what it needs stays.
        script = script.Replace("if ! $update && tool_version \"$tool\" >/dev/null 2>&1; then say", "if ! $update && tool_version \"$tool\" >/dev/null 2>&1 && in_line \"$tool\"; then say");
        script = script.Replace("pnpm add -g \"${node_packages[$tool]}\"", "pnpm add -g \"${node_packages[$tool]}${lines[$tool]:+@${lines[$tool]}}\"");
        string system = Encoding.UTF8.GetString(files["system.sh"]) + $"\ndeclare -A lines=({string.Join(' ', lines.Select(line => $"[{line.Key}]={line.Value}"))})\n" + Text("versions.sh");
        return new Dictionary<string, byte[]>(files) { ["bootstrap-wsl.sh"] = Encoding.UTF8.GetBytes(script), ["system.sh"] = Encoding.UTF8.GetBytes(system) };
    }

    /// <summary>For which system the files are, as they say themselves: "ID" as Linux says it, and "NAME" for a person.</summary>
    private static string Made(IReadOnlyDictionary<string, byte[]> files, string what) =>
        files.TryGetValue("system.sh", out var text) && Regex.Match(Encoding.UTF8.GetString(text), $"^SYSTEM_{what}='?([^'\n]+)'?$", RegexOptions.Multiline) is { Success: true } found ? found.Groups[1].Value : "";

    /// <summary>The files as text in the script itself, so nothing of them has to be on a drive of Windows.</summary>
    private static string Packed(IReadOnlyDictionary<string, byte[]> files, string runner)
    {
        var text = new StringBuilder(Text("common.sh")).Append("files() {\n");
        var all = files.OrderBy(file => file.Key, StringComparer.Ordinal).ToArray();
        foreach (var (name, bytes) in all)
        {
            if (name.Any(sign => !char.IsAsciiLetterOrDigit(sign) && sign is not ('.' or '-' or '_'))) throw new InvalidOperationException("The name of a file: " + name);
            text.Append($"base64 -d >'{name}' <<'END'\n{Convert.ToBase64String(bytes, Base64FormattingOptions.InsertLineBreaks).Replace("\r\n", "\n")}\nEND\n");
        }
        text.Append("cat >sums <<'END'\n");
        foreach (var (name, bytes) in all) text.Append($"{Convert.ToHexStringLower(SHA256.HashData(bytes))}  {name}\n");
        return text.Append("END\n}\n").Append(Text(runner)).ToString();
    }

    /// <summary>So long a script that tells about its work may say nothing. A large package takes minutes to unpack.</summary>
    public TimeSpan WorkPatience { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>Like <see cref="Ask"/>, for a script that works for long and says how far it is. The time counts anew with every line.</summary>
    internal async Task Talk(Guid id, string user, string script, IReadOnlyList<string> values, Action<string> line, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(WorkPatience);
        try { await Wsl.Say(id, user, script, values, limit.Token, text => { limit.CancelAfter(WorkPatience); line(text); }).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new Problem(Problem.NoAnswer, "", ("seconds", WorkPatience.TotalSeconds.ToString("0", CultureInfo.InvariantCulture))); }
    }
}

/// <summary>
/// Developer tools for a Linux, or its complete setup. The script of "wsl" repairs what is missing when it runs again, so after a crash it simply does.
/// An installation that is cut off in the middle of a package leaves Linux in disorder. So a stop asks the script to end after its step and waits for that.
/// </summary>
internal sealed class AddTools(Engine engine, Note note) : LinuxJob(engine, note)
{
    private bool IsWhole => Note.Kind == "setup";
    private bool IsChange => Note.Kind == "tool";
    private string What => IsWhole ? "--access=" + this["level"] : "--tools=" + this["tools"];

    protected override IReadOnlyList<Step> Make() =>
    [
        new("install", async stop =>
        {
            Same(Old);
            // One from before may still work, because Linux doesn't end with this app.
            await Quiet().ConfigureAwait(false);
            if (IsChange && this["asked"].Length == 0)
            {
                // Node.js can take its Corepack along when it goes, and pnpm with that. So what stands on it is looked at afterwards.
                string held = await Engine.Ask(Old.Id, "root", "cat /etc/wsl-manager-versions 2>/dev/null || true", [], stop).ConfigureAwait(false);
                Learn("before", held.Split('\n').FirstOrDefault(line => line.StartsWith(this["tools"] + "=", StringComparison.Ordinal))?.Trim() ?? this["tools"] + "=");
                if (this["tools"] == "node") Learn("with", string.Join(',', await There(Versions.AtNpm.Keys, stop).ConfigureAwait(false)));
                Learn("asked", "1");
            }
            if (this["versions"].Length > 0) await Hold(this["versions"].Split(','), stop).ConfigureAwait(false);
            var asked = stop.Register(() => _ = Quiet());
            try
            {
                // It counts each tool from 0 to 100, one after the other. A complete setup also names its steps.
                int all = this["tools"].Split(',').Length, before = 0;
                long last = 0;
                await Engine.Tool(Old.Id, this["update"] == "1" ? [What, "--update"] : [What], said =>
                {
                    if (IsWhole && said.State == "start") { (all, before, last) = ((int)said.Total, (int)said.Amount - 1, 100); Report("install", before * 100, all * 100); return; }
                    if (said.State != "progress") return;
                    if (IsWhole) { Report("install", before * 100 + said.Amount, all * 100); return; }
                    if (said.Amount < last && before < all - 1) before++;
                    last = said.Amount;
                    Report("install", before * 100 + said.Amount, all * 100);
                }, CancellationToken.None).ConfigureAwait(false);
                if (this["with"].Length > 0) await Engine.Tool(Old.Id, ["--tools=" + this["with"]], _ => { }, CancellationToken.None).ConfigureAwait(false);
            }
            finally { await asked.DisposeAsync().ConfigureAwait(false); }
            stop.ThrowIfCancellationRequested();
            Learn("installed", "1");
        }, _ => Task.FromResult(this["installed"] == "1")),
        new("try", async stop =>
        {
            // The settings of WSL count from the next start of this Linux, so until then a check would call them wrong. The script has checked everything else at its end.
            if (IsWhole) Learn("again", (await Engine.Ask(Old.Id, "root", "[ -d /run/systemd/system ] || echo again", [], stop).ConfigureAwait(false)).Trim());
            else
            {
                await Engine.Tool(Old.Id, [this["with"].Length > 0 ? $"{What},{this["with"]}" : What, "--verify"], _ => { }, stop).ConfigureAwait(false);
                await Chosen(stop).ConfigureAwait(false);
                // The line was needed to bring this version. Without it the next update goes on to the newest.
                if (IsChange && this["held"].Length == 0) await Hold([this["tools"] + "="], stop).ConfigureAwait(false);
            }
            Learn("tried", "1");
        }, _ => Task.FromResult(this["tried"] == "1"))
    ];

    private Task Hold(IReadOnlyList<string> lines, CancellationToken stop) => Engine.Ask(Old.Id, "root", Engine.Script("hold.sh"), lines, stop);

    private async Task<IReadOnlyList<string>> There(IEnumerable<string> tools, CancellationToken stop)
    {
        List<string> there = [];
        await Engine.Tool(Old.Id, ["--have=" + string.Join(',', tools)], said => { if (said.State == "there") there.Add(said.Step); }, stop).ConfigureAwait(false);
        return there;
    }

    /// <summary>A tool that works can still be another version than the one that the person chose.</summary>
    private async Task Chosen(CancellationToken stop)
    {
        var chosen = this["versions"].Split(',').Select(one => one.Split('=')).Where(one => one.Length == 2 && one[1].Length > 0).ToDictionary(one => one[0], one => one[1]);
        if (chosen.Count == 0) return;
        List<string> wrong = [];
        await Engine.Tool(Old.Id, ["--have=" + string.Join(',', chosen.Keys)], said =>
        {
            if (said.State is "there" or "missing" && chosen.TryGetValue(said.Step, out string? line) && !(said.State == "there" && (said.Message + ".").StartsWith(line + ".", StringComparison.Ordinal)))
                wrong.Add($"{said.Step} {said.Message}, chosen {line}");
        }, stop).ConfigureAwait(false);
        if (wrong.Count > 0) throw new Problem(Problem.NotProved, string.Join("\n", wrong));
    }

    protected override IReadOnlyList<string> Tells => ["again"];

    /// <summary>End what works in this Linux after its step. When nothing does, that is well too.</summary>
    private async Task Quiet()
    {
        try { await Engine.Tool(Old.Id, ["--stop"], _ => { }, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception error) when (error is Problem or OperationCanceledException) { }
    }

    /// <summary>What was added stays. It is complete in itself, and a person can go on with it. Only a version that didn't come is no longer wanted, or the next update would bring it after all.</summary>
    protected override async Task Undo(CancellationToken stop)
    {
        if (!IsChange || this["before"].Length == 0 || ById("id") is null) return;
        try { await Chosen(stop).ConfigureAwait(false); }
        catch (Problem)
        {
            try { await Hold([this["before"]], stop).ConfigureAwait(false); }
            // A Linux that doesn't start can't be told. Whoever repairs it needs this job out of the way.
            catch (Problem problem) when (problem.Code is Problem.LinuxFailed or Problem.NoAnswer or Problem.DiskMissing) { }
        }
    }
}
