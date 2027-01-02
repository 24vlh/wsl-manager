using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace WslManager.Tests;

/// <summary>What the engine does inside of the three real systems: Checks --systems CACHE [SYSTEM] [--online]</summary>
internal static class Systems
{
    private const string Home = "/home/alex";
    private const string Word = "Trial-1234";

    public static async Task<int> Run(string cache, string only, bool isOnline)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        int wrong = 0;
        var boxes = new Boxes(Environment.GetEnvironmentVariable("BOXES_HOME") ?? throw new Exception("Start this with systems.sh. It takes everything away at the end."), isOnline);
        // The files of the publishers stay in the cache, as in the app. The systems of an earlier run are gone, and so is their work.
        if (Directory.Exists(Path.Combine(cache, "data", "Jobs"))) Directory.Delete(Path.Combine(cache, "data", "Jobs"), true);
        // In place of the script of "wsl": it shows that its files arrive whole, that it runs as root for the right login, and that it can't eat the script around it.
        string stand = """
            . "$(dirname "$0")/system.sh"; cat
            event() { printf '{"step":"%s","state":"%s","amount":%s,"total":100,"code":"","message":"%s"}\n' "$1" "$2" "$3" "$4"; }
            echo '{"step":"git","state":"missing","message":"cut \ off'
            case " $* " in
              *" --have "*) event git there 0 "$(id -un) $USED"; event node missing 48000000 "$*" ;;
              *" --verify "*) event git ok 0 x ;;
              *" --stop "*) ;;
              *) event tools progress 50 half; echo noise; [ "$(stat -c %a "$(dirname "$0")")" = 700 ] || exit 1; exit 10 ;;
            esac
            """;
        var files = new Dictionary<string, byte[]> { ["bootstrap-wsl.sh"] = Encoding.UTF8.GetBytes(stand.Replace("\r\n", "\n") + "\n"), ["system.sh"] = [] };
        var engine = isOnline ? new Engine(Path.Combine(cache, "data"), boxes) : new Engine(Path.Combine(cache, "data"), boxes) { ToolFiles = system => new Dictionary<string, byte[]>(files) { ["system.sh"] = Encoding.UTF8.GetBytes($"SYSTEM_ID={(system switch { Distro.Ubuntu => "ubuntu:26.04", Distro.Debian => "debian:13", _ => "centos:10" })}\nUSED='Grüße $1'\n") } };
        // With the internet each system is there three times, because most of the time goes with waiting for servers.
        var all = Enum.GetValues<Distro>()
            .SelectMany(system => isOnline ? (List<(Distro, string)>)[(system, ""), (system, "more tools"), (system, "chosen versions")] : [.. Images.Releases(system).Select((one, at) => (system, at == 0 ? "" : one.Id))])
            .Where(one => $"{one.Item1}, {one.Item2}".Contains(only, StringComparison.OrdinalIgnoreCase)).ToArray();
        // The boxes of one system begin together and need the same download. The engine lets the others wait for the first.
        await Parallel.ForEachAsync(all, new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (one, _) =>
        {
            var (system, what) = one;
            var said = new List<string>();
            void Is(string what, bool right, object? seen = null) { said.Add($"  {(right ? "good " : "WRONG")}  {what}{(right || seen is null ? "" : $"\n         {seen}")}"); if (!right) Interlocked.Increment(ref wrong); }
            var clock = Stopwatch.StartNew();
            try { await (what switch { "more tools" => More(engine, boxes, system, Is), "chosen versions" => Chosen(engine, boxes, system, Is), _ => isOnline ? Online(engine, boxes, system, Is) : One(engine, boxes, system, what, Is) }); }
            catch (Exception error) { Is("this system came to its end", false, error); }
            lock (boxes) Console.WriteLine($"{system}{(what.Length > 0 ? ", " + what : "")}, {clock.Elapsed.TotalSeconds:0} s\n{string.Join("\n", said)}");
        });
        return wrong;
    }

    /// <summary>What comes from the internet: the developer tools with the scripts of "wsl", and the updates of each system.</summary>
    private static async Task Online(Engine engine, Boxes boxes, Distro system, Action<string, bool, object?> Is)
    {
        string name = system.ToString();
        async Task Done(Job job)
        {
            double last = 0;
            bool isBack = false;
            job.Changed += now => { if (now.Steps.FirstOrDefault(step => step.State == StepState.Running) is { Total: > 0 } step) { isBack |= step.Done < last && step.Done > 0; last = step.Done; } };
            await engine.Run(job);
            Is($"{job.Note.Kind}: {string.Join(", ", job.Progress().Steps.Select(step => $"{step.Id} {step.Seconds:0.0}"))} s", job.Note.State == JobState.Done, $"{job.Note.ProblemCode} {job.Note.ProblemDetail}");
            if (job.Note.Kind == "tools") Is("its bar never goes back", !isBack, last);
            if (job.Note.State != JobState.Done) await engine.GiveUp(job);
        }
        await Done(engine.Install(system, name, Path.Combine(boxes.Root, name), "alex", AdminRight.Asks));
        var linux = Target.Of(boxes.Named(name));
        string Rules() => boxes.Say(linux.Id, "root", "cat /etc/wsl.conf /etc/passwd /etc/shadow /etc/sudoers /etc/sudoers.d/* | sha256sum", [], default).GetAwaiter().GetResult();
        string List(IReadOnlyList<LinuxTool> all) => string.Join(", ", all.Select(tool => $"{tool.Id} {tool.Version} {(tool.IsThere ? "is there" : $"{tool.Bytes / 1e6:0.0} MB")}"));
        string rules = Rules();
        var before = await engine.Tools(linux);
        Is("it names what is there and what the others download: " + List(before), before.Count == Engine.ToolNames.Count && before.All(tool => tool.IsThere || tool.Bytes > 0 && tool.Version.Length > 0), null);
        await Done(engine.AddTools(linux, ["git"]));
        var after = await engine.Tools(linux);
        Is("only Git came: " + List(after), after.All(tool => tool.IsThere == (tool.Id == "git" || before.Single(one => one.Id == tool.Id).IsThere)), null);
        await Done(engine.AddTools(linux, Engine.ToolNames));
        after = await engine.Tools(linux);
        Is("all are there: " + List(after), after.All(tool => tool.IsThere && tool.Version.Length > 0), null);
        Is("logins, passwords, rights and wsl.conf are as before", Rules() == rules, null);
        await Done(engine.AddTools(linux, ["node", "build"]));
        var waits = await engine.Updates(linux);
        Is($"{waits.Count} updates wait, {waits.Bytes / 1e6:0.0} MB", waits.Count > 0, waits);
        Is("each one has its versions: " + string.Join(", ", waits.Programs.Take(3)), waits.Programs.Count == waits.Count && waits.Programs.All(one => one.New.Length > 0 && one.New != one.Old) && waits.Programs.Count(one => one.Old.Length > 0) > waits.Count / 2, string.Join("\n", waits.Programs.Where(one => one.New.Length == 0 || one.New == one.Old)));
        await Done(engine.Update(linux));
        Is("then nothing waits", (await engine.Updates(linux)).Count == 0, null);
    }

    /// <summary>Each tool in an older version that its maker offers, and the newest line of Node.js with it. An update must not leave the line.</summary>
    private static async Task Chosen(Engine engine, Boxes boxes, Distro system, Action<string, bool, object?> Is)
    {
        string name = system + "-chosen";
        async Task Done(Job job)
        {
            await engine.Run(job);
            Is($"{job.Note.Kind}: {string.Join(", ", job.Progress().Steps.Select(step => $"{step.Id} {step.Seconds:0.0}"))} s", job.Note.State == JobState.Done, $"{job.Note.ProblemCode} {job.Note.ProblemDetail}");
            if (job.Note.State != JobState.Done) throw new Exception(job.Note.Kind);
        }
        async Task<string> As(Target linux, string user, string script) { try { return (await boxes.Say(linux.Id, user, script, [], default)).Trim(); } catch (Problem problem) { return "exit " + problem.Facts.GetValueOrDefault("exit") + " " + problem.Detail; } }
        await Done(engine.Install(system, name, Path.Combine(boxes.Root, name), "alex", AdminRight.Free));
        var linux = Target.Of(boxes.Named(name));
        LinuxTool[] offered = [.. (await engine.Tools(linux)).Concat(await engine.MoreTools(linux)).Where(tool => tool.Versions.Count > 0)];
        Is("its makers offer: " + string.Join("; ", offered.Select(tool => $"{tool.Id} {string.Join(", ", tool.Versions.Select(one => one.Name))}")), offered.Length == Versions.Tools.Count && offered.Count(tool => tool.Versions.Count > 1) >= Versions.Tools.Count - 1, null);
        // The oldest line of Node.js in one system, the newest in the others.
        var chosen = offered.ToDictionary(tool => tool.Id, tool => (tool.Id == "node" && system != Distro.Debian ? tool.Versions[0] : tool.Versions[^1]).Id);
        async Task<string> There()
        {
            var all = (await engine.Tools(linux)).Concat(await engine.MoreTools(linux)).Where(tool => chosen.ContainsKey(tool.Id)).ToArray();
            return string.Join(", ", all.Where(tool => !tool.IsThere || !(tool.Version + ".").StartsWith(chosen[tool.Id] + ".", StringComparison.Ordinal)).Select(tool => $"{tool.Id} {tool.Version}, chosen {chosen[tool.Id]}"));
        }
        await Done(engine.AddTools(linux, [.. chosen.Keys], chosen));
        string said = await There();
        Is("each one is there in its version: " + string.Join(", ", chosen.Select(one => $"{one.Key} {one.Value}")), said.Length == 0, said);
        string works = await As(linux, "alex", ". /etc/profile; cd; node --version; pnpm --version; tsc --version; NG_CLI_ANALYTICS=false ng version 2>&1 | grep -i 'angular cli\\|require'; nest --version; codex --version; pwsh --version; gh --version | head -1; claude --version");
        Is("the login can start them: " + works.Replace("\n", " / "), works.Split('\n').Length == 9 && works.Contains("v" + chosen["node"] + ".") && !works.Contains("require", StringComparison.OrdinalIgnoreCase), null);
        // Angular calls a Node.js that is younger than itself unsupported, although its package allows it. So it has to work.
        string project = await As(linux, "alex", ". /etc/profile; cd; NG_CLI_ANALYTICS=false ng new shop --defaults --skip-install --skip-git >ng.log 2>&1 && test -f shop/angular.json && echo made || tail -5 ng.log");
        Is("Angular makes a project with this Node.js", project == "made", project);
        await Done(engine.UpdateTools(linux, [.. chosen.Keys]));
        said = await There();
        Is("after an update of the tools each one is on its line", said.Length == 0, said);
        await Done(engine.Update(linux));
        said = await There();
        Is("after an update of the system, too", said.Length == 0, said);
        Is("and then nothing waits", (await engine.Updates(linux)).Count == 0, string.Join("\n", (await engine.Updates(linux)).Programs));
        await Done(engine.SetUp(linux, SetupLevel.Core, update: true));
        said = await There();
        Is("after the complete setup, too", said.Length == 0, said);
        Is("the note can be read by everybody and written by root", await As(linux, "alex", "stat -c '%a %U' /etc/wsl-manager-versions") == "644 root", await As(linux, "alex", "cat /etc/wsl-manager-versions"));
    }

    /// <summary>The rest for developers: every other tool, the settings, a complete setup, Git with a signature, Android, the browsers for a project, and a new Linux with the volumes of an old one.</summary>
    private static async Task More(Engine engine, Boxes boxes, Distro system, Action<string, bool, object?> Is)
    {
        string name = system + "-more", folder = Path.Combine(boxes.Root, name);
        async Task Done(Job job)
        {
            await engine.Run(job);
            Is($"{job.Note.Kind}: {string.Join(", ", job.Progress().Steps.Select(step => $"{step.Id} {step.Seconds:0.0}"))} s", job.Note.State == JobState.Done, $"{job.Note.ProblemCode} {job.Note.ProblemDetail}");
            if (job.Note.State == JobState.Done) return;
            if (job.Note.Kind is "install" or "rebuild") throw new Exception(job.Note.Kind);
            // What comes after it says more than that this one is still open.
            await engine.GiveUp(job);
        }
        async Task<string> As(Target linux, string user, string script, params string[] values) { try { return (await boxes.Say(linux.Id, user, script, values, default)).Trim(); } catch (Problem problem) { return "exit " + problem.Facts.GetValueOrDefault("exit") + " " + problem.Detail; } }
        string List(IReadOnlyList<LinuxTool> all) => string.Join(", ", all.Select(tool => $"{tool.Id} {tool.Version} {(tool.IsThere ? "is there" : $"{tool.Bytes / 1e6:0.0} MB{(tool.Brings.Count > 0 ? " with " + string.Join("+", tool.Brings) : "")}")}"));
        await Done(engine.Install(system, name, folder, "alex", AdminRight.Free));
        var linux = Target.Of(boxes.Named(name));
        var before = await engine.MoreTools(linux);
        Is("it names the other tools: " + List(before), before.Count == Engine.MoreToolNames.Count + Engine.ToolSettings.Count && before.Single(tool => tool.Id == "codex").Brings.Contains("node"), null);
        await Done(engine.AddTools(linux, Engine.MoreToolNames));
        var after = await engine.MoreTools(linux);
        Is("all are there: " + List(after), after.All(tool => tool.IsThere == !Engine.ToolSettings.Contains(tool.Id)), null);
        await Done(engine.AddTools(linux, Engine.ToolSettings));
        Is("the settings are on", (await engine.MoreTools(linux)).All(tool => tool.IsThere), null);
        foreach (string setting in Engine.ToolSettings) await engine.TurnOff(linux, setting);
        Is("and off again, the tools stay", List(await engine.MoreTools(linux)) == List(after), List(await engine.MoreTools(linux)));
        await Done(engine.UpdateTools(linux, ["pnpm", "typescript", "gh"]));
        var codex = await engine.CheckCodex(linux);
        // Nobody is signed in, so Codex itself may say that something is wrong. But it was just added, so it has to be found.
        Is("the Codex that was just added is found: " + codex.Problem, codex.Said.Length > 0 && !(codex.Problem + codex.Said).Contains("not on PATH"), codex.Said);
        Is("nobody is signed in to GitHub", await engine.GitHubAccount(linux) == "", null);

        await Done(engine.AddTools(linux, ["git"]));
        await As(linux, "alex", "mkdir -p -m 700 ~/.ssh; ssh-keygen -q -t ed25519 -N '' -C trial -f ~/.ssh/id_ed25519");
        var git = await engine.Git(linux);
        Is("Git has no name yet, and there is a key", git is { Version.Length: > 2, Name: "", Signs: false, Keys: [{ File: Home + "/.ssh/id_ed25519" }] }, git + " " + string.Join(", ", git.Keys));
        if (git.Keys.Count > 0)
        {
            git = await engine.SetGit(linux, "Maria Popescu", "maria@example.org", git.Keys[0].File, GitSettings.Usual);
            Is("it signs with it", git.Signs && git.IsUsual && await As(linux, "alex", "cd \"$(mktemp -d)\"; git init -q; git commit -q --allow-empty -m trial; git branch --show-current; git log -1 --format='%an %ae %G?'") == "main\nMaria Popescu maria@example.org G", git + "\n" + await As(linux, "alex", "cd \"$(mktemp -d)\"; git init -q; git commit --allow-empty -m trial; git log -1 --format='%an %ae %G?'"));
            await As(linux, "root", "command -v gpg >/dev/null || { command -v apt-get >/dev/null && apt-get install -y gnupg || dnf install -y gnupg2; } >/dev/null 2>&1");
            await As(linux, "alex", "gpg --batch --quiet --passphrase '' --quick-generate-key 'Maria: Trial <maria@example.org>' ed25519 sign never 2>&1");
            git = await engine.Git(linux);
            Is("a key of GnuPG is there too: " + string.Join(", ", git.Keys), git.Keys is [_, { About: "Maria: Trial <maria@example.org>", Fingerprint.Length: 40 }], null);
            git = await engine.SetGit(linux, "Maria", "maria@example.org", git.Keys[^1].File, GitSettings.Clear);
            string signed = await As(linux, "alex", "cd \"$(mktemp -d)\"; git init -q; git commit -q --allow-empty -m trial; git log -1 --format='%G?'; git config core.autocrlf");
            Is("it signs with that one, and compares more clearly", git is { Signs: true, HasKey: true, IsClear: true } && signed is "U\ninput" or "G\ninput", git + "\n" + signed);
            git = await engine.SetGit(linux, "Maria", "maria@example.org", "");
            Is("and with nothing again", git is { Name: "Maria", Signs: false }, git);
        }
        await As(linux, "alex", "mkdir ~/shop; cd ~/shop; echo '{ \"name\": \"shop\", \"private\": true }' >package.json; pnpm add -D @playwright/test playwright >/dev/null 2>&1");
        Is("the project says that it uses Playwright", await engine.Projects(linux) is [{ Playwright: "@playwright/test playwright" }], string.Join(", ", await engine.Projects(linux)));
        await Done(engine.AddBrowserTests(linux, Home + "/shop"));

        await Done(engine.SetUp(linux, SetupLevel.Core));
        var parts = await engine.CheckSetup(linux, SetupLevel.Core);
        // A box runs no systemd.
        Is($"the setup is complete, {parts.Count} parts: " + string.Join(", ", parts.Select(part => $"{part.Id}{(part.IsGood ? "" : "!")} {part.Detail}")), parts.All(part => part.Id.Length > 0 && (part.IsGood || part.Id == "systemd")), null);

        await Done(engine.AddAndroid(linux));
        Is("Android is there", (await engine.Android(linux)).IsThere, await engine.Android(linux));

        // Podman in a box has fewer numbers for its containers than in WSL, so here it gets those that are there. Boxes does the same for the new one.
        await Done(engine.AddTools(linux, ["podman"]));
        await As(linux, "root", Boxes.FewNumbers + "sed -i 's/^alex:.*/alex:30000:20000/' /etc/subuid /etc/subgid");
        string made = await As(linux, "alex", "podman volume create --label use=shop data >/dev/null && podman unshare sh -c 'cd \"$1\"; echo row >rows; chown 999:999 rows; echo own >own' - \"$(podman volume inspect --format '{{.Mountpoint}}' data)\" && echo made");
        var data = await engine.DataOf(linux);
        Is("the volume is named with its label", data.Volumes is [{ Name: "data" } volume] && volume.Labels.GetValueOrDefault("use") == "shop", made + "\n" + string.Join(", ", data.Volumes));
        await Done(engine.Rebuild(linux, system, name + "-2", folder + "-2", Path.Combine(boxes.Root, "Backups"), data with { Items = [.. data.Items.Where(item => item.Name is ".gitconfig" or ".ssh")] }, AdminRight.Free));
        linux = Target.Of(boxes.Named(name + "-2"));
        string brought = await As(linux, "alex", "podman volume inspect --format '{{.Labels.use}}' data; podman unshare sh -c 'cd \"$1\"; stat -c \"%u:%g %n\" rows own; cat rows' - \"$(podman volume inspect --format '{{.Mountpoint}}' data)\"; git config --global user.name; grep alex /etc/subuid");
        Is("the volume is in the new one, with the same owners for its containers", brought.StartsWith("shop\n999:999 rows\n0:0 own\nrow\n"), brought);
        foreach (string gone in (string[])[name, name + "-2"]) await Done(engine.Remove(Target.Of(boxes.Named(gone)), gone));
    }

    private static async Task One(Engine engine, Boxes boxes, Distro system, string release, Action<string, bool, object?> Is)
    {
        string name = system + release, folder = Path.Combine(boxes.Root, name);
        async Task Done(Job job) { await engine.Run(job); Is($"{job.Note.Kind}: {string.Join(", ", job.Progress().Steps.Select(step => $"{step.Id} {step.Seconds:0.0}"))} s", job.Note.State == JobState.Done, $"{job.Note.ProblemCode} {job.Note.ProblemDetail}"); if (job.Note.State != JobState.Done) { await engine.GiveUp(job); throw new Exception("Without it nothing else can be tried."); } }
        await Done(engine.Install(system, name, folder, "alex", AdminRight.Free, release: release));
        var linux = Target.Of(boxes.Named(name));
        async Task<string> As(string user, string script, params string[] values) { try { return (await boxes.Say(linux.Id, user, script, values, default)).Trim(); } catch (Problem problem) { return "exit " + problem.Facts.GetValueOrDefault("exit") + " " + problem.Detail; } }
        async Task<Login> Alex() => (await engine.Access(linux)).Logins.Single(login => login.Name == "alex");
        async Task<string> Refused(Func<Task> work) { try { await work(); return "not refused"; } catch (Problem problem) { return problem.Code; } }

        // The login and its right
        var access = await engine.Access(linux);
        Is("one login that administers freely and has no password", access.Logins.Single(login => login.IsDefault) is { Name: "alex", Uid: 1000, Right: AdminRight.Free, Password: PasswordState.None } && access.Logins.Count == 2, string.Join("\n", access.Logins));
        Is("sudo asks for nothing", await As("", "sudo -n id -un") == "root", await As("", "sudo -n id -un"));
        await As("root", "true");
        await engine.Wsl.Say(linux.Id, "root", Engine.Script("first.sh"), ["alex", "free"], default);
        Is("the first script runs again and leaves nothing half", await As("root", "ls -A /etc/sudoers.d /etc | grep -c '\\.new$'; true") == "0", null);
        Is("asking needs a password first", await Refused(() => engine.SetRight(linux, "alex", AdminRight.Asks)) == Problem.PasswordMissing, null);
        Is("it has the program for passwords", access.CanChoosePassword, null);
        boxes.Typed[linux.Id] = $"{Word}\nsomething else\n";
        Is("two different entries are no password", !await engine.ChoosePassword(linux, "alex") && (await Alex()).Password == PasswordState.None, null);
        boxes.Typed[linux.Id] = $"{Word}\n{Word}\n";
        bool isChosen = await engine.ChoosePassword(linux, "alex");
        string answered = boxes.Answered[linux.Id];
        Is("a password is chosen in the window", isChosen && (await Alex()).Password == PasswordState.Set, answered + "\n" + await As("root", Engine.Script("access.sh")));
        await As("root", "printf 'alex ALL=(ALL) NOPASSWD: ALL\\n' >/etc/sudoers.d/50-other; chmod 440 /etc/sudoers.d/50-other");
        Is("asking counts also beside the free rule of somebody else", (await engine.SetRight(linux, "alex", AdminRight.Asks)).Logins.Single(login => login.Name == "alex").Right == AdminRight.Asks, null);
        Is("sudo does not work without the password", await As("", "sudo -n id -un 2>/dev/null || echo refused") == "refused", null);
        // The first time sudo can say more than the answer, on its other output. Whoever reads both together takes a right password for a refused one.
        async Task<(string Out, string Wrong, double Seconds)> Sudo(string word)
        {
            var time = Stopwatch.StartNew();
            string both = await As("", "echo \"$1\" | { sudo -S -k -p '' id -un 2>&1 1>&3 | sed 's/^/2: /'; } 3>&1", word);
            string[] lines = both.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            return (string.Join(" ", lines.Where(line => !line.StartsWith("2:"))), string.Join(" ", lines.Where(line => line.StartsWith("2:")).Select(line => line[2..].Trim())), time.Elapsed.TotalSeconds);
        }
        var first = await Sudo(Word); var second = await Sudo(Word); var refused = await Sudo("wrong");
        Is($"sudo works with it: {first.Seconds:0.0} s and beside it [{first.Wrong}], again {second.Seconds:0.0} s and [{second.Wrong}]", first.Out == "root" && second.Out == "root", $"{first}\n{second}");
        Is($"sudo refuses a wrong one after {refused.Seconds:0.0} s: [{refused.Wrong}]", refused.Out.Length == 0 && refused.Wrong.Length > 0, refused);
        Is("the rule of somebody else is as before", await As("root", "cat /etc/sudoers.d/50-other") == "alex ALL=(ALL) NOPASSWD: ALL", null);
        Is("and free again", (await engine.SetRight(linux, "alex", AdminRight.Free)).Logins.Single(login => login.Name == "alex").Right == AdminRight.Free && await As("", "sudo -n id -un") == "root", null);

        // SSH keys, made here for this test
        string keys = Directory.CreateDirectory(Path.Combine(boxes.Root, name + "-keys")).FullName;
        foreach (var (file, how) in ((string, string[])[])[("plain", ["-t", "ed25519", "-N", ""]), ("locked", ["-t", "ed25519", "-N", Word]), ("rsa", ["-t", "rsa", "-b", "2048", "-m", "PEM", "-N", ""]), ("rsa-locked", ["-t", "rsa", "-b", "2048", "-m", "PEM", "-N", Word])])
        {
            using var made = Process.Start(new ProcessStartInfo("ssh-keygen", [.. how, "-q", "-C", file + " key", "-f", Path.Combine(keys, file)]))!;
            await made.WaitForExitAsync();
            await As("alex", "umask 077; mkdir -p ~/.ssh; printf '%s\\n' \"$1\" >~/.ssh/$3; printf '%s\\n' \"$2\" >~/.ssh/$3.pub", File.ReadAllText(Path.Combine(keys, file)).TrimEnd(), File.ReadAllText(Path.Combine(keys, file + ".pub")).TrimEnd(), file);
        }
        await As("alex", "umask 077; { echo '# mine'; cat ~/.ssh/plain.pub; printf 'from=\"10.0.0.1\" '; cat ~/.ssh/rsa.pub; } >~/.ssh/authorized_keys; echo note >~/.ssh/config");
        access = await engine.Access(linux);
        Is("the private keys and whether they have a passphrase", string.Join(" ", access.Keys.Where(key => !key.OpensThis).Select(key => $"{Path.GetFileName(key.File)}:{key.IsLocked}")) == "locked:True plain:False rsa:False rsa-locked:True", string.Join("\n", access.Keys));
        using (var asks = Process.Start(new ProcessStartInfo("ssh-keygen", ["-lf", Path.Combine(keys, "rsa.pub")]) { RedirectStandardOutput = true })!)
            Is("the keys that open it, with the fingerprint that ssh-keygen says", access.Keys.Where(key => key.OpensThis).ToArray() is [{ Comment: "plain key", Options: "" }, { Comment: "rsa key", Options: "from=\"10.0.0.1\"" } rsa] && (await asks.StandardOutput.ReadToEndAsync()).Contains(rsa.Fingerprint + " "), string.Join("\n", access.Keys));
        string raw = await boxes.Say(linux.Id, "root", Engine.Script("access.sh"), [], default), hash = await As("root", "sed -n 's/^alex:\\([^:]*\\):.*/\\1/p' /etc/shadow");
        Is("no hash and no private key leaves Linux", hash.Length > 20 && !raw.Contains(hash) && !raw.Contains("PRIVATE") && !raw.Contains(File.ReadAllLines(Path.Combine(keys, "plain"))[2]), null);
        await engine.Forget(linux, access.Keys.First(key => key.OpensThis));
        Is("one key that opened it is gone, the other line, the remark and the rights are as before", await As("alex", "cat ~/.ssh/authorized_keys | cut -c1-15; stat -c '%a %U' ~/.ssh/authorized_keys") == "# mine\nfrom=\"10.0.0.1\"\n600 alex", await As("alex", "cat ~/.ssh/authorized_keys; stat -c '%a %U' ~/.ssh/authorized_keys"));
        Is("a key that is gone is not taken back twice", await Refused(() => engine.Forget(linux, access.Keys.First(key => key.OpensThis))) == Problem.TargetChanged, null);
        await engine.Forget(linux, access.Keys.Single(key => key.File.EndsWith("/locked")));
        Is("one private key is gone with its public half, nothing else", await As("alex", "ls ~/.ssh | tr '\\n' ' '") == "authorized_keys config plain plain.pub rsa rsa-locked rsa-locked.pub rsa.pub", await As("alex", "ls ~/.ssh"));

        // What runs in it. A box has no windows of WSL, so a program with the name of its helper stands for one.
        await As("root", "cp \"$(command -v bash)\" '/tmp/Relay(7)'; mkdir -p /srv/shop; cd /srv/shop; printf 'sleep 300\\n' >/srv/shop/serve.sh; ('/tmp/Relay(7)' -c 'bash /srv/shop/serve.sh; true' >/dev/null 2>&1 &)");
        var use = await engine.Uses(linux);
        Is("what runs in it has its name and its folder", use.Programs is [{ Name: "bash serve.sh", Folder: "/srv/shop", Login: "root", Count: 1 } one] && Math.Abs((DateTime.UtcNow - one.Since).TotalSeconds) < 60, string.Join("\n", use.Programs) + "\n" + await As("root", Engine.Script("uses.sh")));
        await As("root", "kill $(sed -n 's/^\\([0-9]*\\) (Relay(7)).*/\\1/p' /proc/[0-9]*/stat 2>/dev/null) $(sed -n 's/^\\([0-9]*\\) (sleep).*/\\1/p' /proc/[0-9]*/stat 2>/dev/null); rm -r '/tmp/Relay(7)' /srv/shop; sleep 1; true");
        Is("and nothing runs any more", (await engine.Uses(linux)).IsFree, string.Join("\n", (await engine.Uses(linux)).Programs));

        // Names of folders
        await As("root", "mkdir -p /old-disk /old-files; echo mine >/old-files/a");
        string names;
        try { names = string.Join(" ", (await engine.Names(linux, ["/old-files"])).Select(one => $"{one.Folder}:{one.State}")); } catch (Problem problem) { names = problem.Code + " " + problem.Detail; }
        bool hasPython = await As("root", "command -v python3 || echo none") != "none";
        Is(hasPython ? "names of folders" : "names of folders: it says that Python is missing", hasPython ? names.Contains("/old-disk:left") && names.Contains("/old-files:files") : names.StartsWith(Problem.ToolMissing), names);

        // A copy whose login was only a number in the list of Windows
        await As("root", "cp /etc/wsl.conf /root/wsl.conf; printf '[boot]\\nsystemd=true\\n' >/etc/wsl.conf");
        Is("the number from Windows becomes the login", await As("root", Engine.Script("login.sh"), "#1000") == "ready 1000 alex" && await As("root", "cat /etc/wsl.conf") == "[boot]\nsystemd=true\n\n[user]\ndefault=alex", await As("root", "cat /etc/wsl.conf"));
        Is("a login that Linux names itself wins over the number", await As("root", Engine.Script("login.sh"), "#0") == "ready 1000 alex", null);
        Is("a number that nobody has is a problem", (await As("root", "printf '' >/etc/wsl.conf; " + Engine.Script("login.sh"), "#4242")).StartsWith("exit 3"), null);
        // Who opens it, when Windows decides and when Linux names somebody
        string usual = Engine.Script("usual.sh");
        Is("a number that nobody has is a login that is gone", await As("root", usual, "4242") == "root\ngone 4242", await As("root", usual, "4242"));
        Is("one that is there is not, and neither is root", await As("root", usual, "1000") == "root" && await As("root", usual, "0") == "root", null);
        await As("root", "printf '[user]\ndefault = nobodyhere\n' >/etc/wsl.conf");
        Is("a name that nobody has is gone too", await As("root", usual, "1000") == "root\ngone nobodyhere", await As("root", usual, "1000"));
        await As("root", "mv /root/wsl.conf /etc/wsl.conf");
        Is("the usual login opens it", await As("", usual, "1000") == "alex", await As("", usual, "1000"));
        await As("root", "for d in /var/cache/apt/archives /var/cache/dnf/x/packages /var/cache/libdnf5/x/packages; do mkdir -p $d; echo old >$d/old.deb; echo old >$d/old.rpm; done");
        // The scripts for the tools are made for the newest version of each system.
        if (release.Length > 0) Is("it has no tools for this version, and says so", await Refused(() => engine.Tools(linux)) == Problem.NoTools, null);
        else
        {
            var tools = await engine.Tools(linux);
            Is("the script for tools runs as root for the login, with its files whole", tools is [{ Id: "git", IsThere: true, Version: "root Grüße $1" }, { Id: "node", IsThere: false, Bytes: 48_000_000, Version: "--have --user=alex --events" }], string.Join("\n", tools));
            var adds = engine.AddTools(linux, ["git"]);
            await engine.Run(adds);
            Is("its end has a name", adds.Note is { State: JobState.Failed, ProblemCode: Problem.NoInternet }, adds.Note.State + " " + adds.Note.ProblemCode + " " + adds.Note.ProblemDetail);
            Is("nothing of it stays in Linux", await As("root", "ls -d /run/wsl-manager.* 2>/dev/null; true") == "", null);
            await engine.GiveUp(adds);
        }
        string ended = "";
        try { await engine.Updater(linux.Id, "stop", (_, _) => { }, default); } catch (Problem problem) { ended = $"{problem.Code}: {problem.Detail}"; }
        Is("the script for updates reaches its last line", ended == "", ended);
        string looked = "nothing";
        try { await engine.Updates(linux); } catch (Problem problem) { looked = $"{problem.Code}: {problem.Detail}"; }
        Is("a look for updates says that there is no internet", looked.StartsWith(Problem.NoInternet), looked);
        string room = await As("root", Engine.Script("room.sh"));
        long Says(string word) => long.TryParse(room.Split('\n').FirstOrDefault(line => line.StartsWith(word + "\t"))?.Split('\t')[1], out long bytes) ? bytes : -1;
        Is("it says what its files take and what can be loaded again", room.EndsWith("ready") && Says("used") > 50_000_000 && Says("packages") is >= 6 * 512 and < 2_000_000_000, room);
        Is("loaded packages are deleted", (await As("root", Engine.Script("clean.sh"))).EndsWith("ready") && await As("root", "ls /var/cache/apt/archives/old.deb 2>/dev/null; true") == (system == Distro.CentOS ? "/var/cache/apt/archives/old.deb" : ""), await As("root", "find /var/cache -name 'old.*'"));

        // A backup and a Linux from it
        await As("alex", "echo good >~/note; mkdir -p ~/work/fixed; cd ~/work; echo text >'Grüße și ă.txt'; echo mine >secret; chmod 600 secret; ln secret also; ln -s ../note link; echo a >fixed/a; chmod 500 fixed; head -c 300000000 /dev/zero >large; sync");
        await Done(engine.Backup(linux, Path.Combine(boxes.Root, "Backups"), "trial"));
        string backup = Directory.GetFiles(Path.Combine(boxes.Root, "Backups"), name + "-*.tar.gz").Single();
        Is("the backup knows its login and system", Description.Read(backup + ".json") is { User: "alex", Release.Length: > 3 }, File.ReadAllText(backup + ".json"));
        var back = engine.PutBack(linux, backup, ["home/alex/work", "etc/shadow"], "From backup");
        await Done(back);
        // systems.sh gives this program less memory than the large file has. So it can only have gone back in parts.
        long most = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        Is("a large file goes back without being kept in memory", back.Note.State == JobState.Done && most < 300_000_000, $"{back.Note.State} {back.Note.ProblemDetail}, {most / 1e6:0} MB");
        string put = await As("", "export LC_ALL=C.UTF-8; cd ~/'From backup'; stat -c '%a %U %h %n' work/* .; cat 'work/Grüße și ă.txt' work/link; stat -c %s work/large; stat -c '%U' shadow; ls -A ~ | grep -c unfinished; true");
        Is("single files are back in its home with their names, rights and links", put == "644 alex 1 work/Grüße și ă.txt\n600 alex 2 work/also\n500 alex 2 work/fixed\n644 alex 1 work/large\n777 alex 1 work/link\n600 alex 2 work/secret\n700 alex 3 .\ntext\ncat: work/link: No such file or directory\n300000000\nalex\n0" || put == "644 alex 1 work/Grüße și ă.txt\n600 alex 2 work/also\n500 alex 2 work/fixed\n644 alex 1 work/large\n777 alex 1 work/link\n600 alex 2 work/secret\n700 alex 3 .\ntext\n300000000\nalex\n0", put);
        string early = ".wsl-manager-trial.unfinished";
        await As("", Engine.Script("put.sh"), "begin", early);
        Is("an unfinished folder goes, also when its folders forbid it", await As("", "cd ~; mkdir -p \"$1/x/y\"; echo a >\"$1/x/y/z\"; chmod 500 \"$1/x/y\" \"$1/x\"; ls -A | grep -c unfinished", early) == "1" && await As("", Engine.Script("put.sh"), "end", early) == "ready" && await As("", "ls -A ~ | grep -c unfinished; true") == "0", await As("", "ls -A ~"));
        await As("", "chmod -R u+w ~/'From backup'; rm -r ~/'From backup'");
        var before = await engine.Access(linux);
        await Done(engine.Restore(backup, name + "-2", folder + "-2"));
        linux = Target.Of(boxes.Named(name + "-2"));
        var after = await engine.Access(linux);
        Is("the restored one has the same note, logins, rights and keys", await As("", "cat ~/note") == "good" && after.Keys.SequenceEqual(before.Keys) && after.Rules.SequenceEqual(before.Rules) && string.Join(",", after.Logins.Select(login => login with { Rules = [] })) == string.Join(",", before.Logins.Select(login => login with { Rules = [] })), $"{after}\n{before}");
        File.Delete(backup);

        // What it has: programs, projects and the data of its login
        var programs = await engine.Programs(linux);
        Is($"it names its {programs.Count} programs", programs.Count > 50 && programs.Single(one => one.Name == "bash") is { Version.Length: > 2, Bytes: > 100_000, About.Length: > 5, IsNode: false } && programs.All(one => one.Version.Length > 0), string.Join("\n", programs.Take(5)));
        Is($"and {programs.Count(one => one.IsChosen)} of them somebody chose", programs.Count(one => one.IsChosen) is > 0 and var chosen && chosen < programs.Count, null);
        await As("root", "mkdir -p /data/site/node_modules/x /mnt/c/far; echo '{ \"name\": \"x\" }' >/data/site/node_modules/x/package.json; echo '{}' >/data/site/package.json; echo '{}' >/mnt/c/far/package.json; chmod -R a+rX /data");
        await As("alex", "mkdir -p ~/shop ~/.cache/y; printf '{\\n  \"name\": \"@me/shop\",\\n  \"devDependencies\": { \"@playwright/test\": \"1\", \"playwright\": \"1\" }\\n}\\n' >~/shop/package.json; echo '{}' >~/.cache/y/package.json");
        string bare = "";
        try { await engine.Projects(linux); } catch (Problem problem) when (problem.Code == Problem.ToolMissing) { bare = $"{problem.Facts["tool"]}"; }
        Is("without Node.js it names pnpm before anything is installed", bare == "pnpm", bare);
        // Two that only have to be there. The real ones come with --online.
        await As("root", "for tool in node pnpm; do printf '#!/bin/sh\\n' >/usr/local/bin/$tool; chmod 755 /usr/local/bin/$tool; done");
        var projects = await engine.Projects(linux);
        await As("root", "rm /usr/local/bin/node /usr/local/bin/pnpm");
        Is("it finds the projects of its login", projects is [{ Folder: "/data/site", Name: "", Playwright: "" }, { Folder: Home + "/shop", Name: "@me/shop", Playwright: "@playwright/test playwright" }], string.Join("\n", projects));
        // The image of Ubuntu brings Git along.
        Is("nobody has a name in Git yet", await engine.Git(linux) is { Name: "" } git && (git.Version == "") == (await As("root", "command -v git || true") == ""), null);
        await As("alex", "mkdir -p ~/.local/share/containers/storage/overlay; head -c 5000000 /dev/zero >~/.local/share/containers/storage/overlay/image; echo mine >>~/.bashrc; mkdir -p ~/.config/app; echo '1' >~/.config/app/set; printf x >~/$(printf 'odd\\nname'); ln -s /etc/passwd ~/.link");
        var data = await engine.DataOf(linux);
        HomeItem? Item(string item) => data.Items.SingleOrDefault(one => one.Name == item);
        Is("it says what its login has, without the images of Podman", data is { User: "alex", Uid: 1000, Home: "/home/alex", Unnamed: 1, Volumes: [] } && Item("work") is { IsFolder: true, IsUsual: true, Bytes: >= 300_000_000 } && Item(".local") is { Bytes: < 1_000_000 } && Item(".cache") is { IsUsual: false } && Item(".link") is { IsFolder: false }, data.Range + "\n" + string.Join("\n", data.Items));
        await Done(engine.Rebuild(linux, system, name + "-3", folder + "-3", Path.Combine(boxes.Root, "Backups"), data with { Items = [.. data.Items.Where(item => item.IsUsual)] }, AdminRight.Asks));
        var old = linux;
        linux = Target.Of(boxes.Named(name + "-3"));
        put = await As("", "export LC_ALL=C.UTF-8; cd; stat -c '%a %U %h %n' work/* .ssh .ssh/rsa .config/app/set; tail -n 1 .bashrc; readlink .link; [ -e .cache ] || echo none; [ -e .local/share/containers ] || echo none; cat note; id -un");
        Is("the new one has the data of the login where it was, and not what was left out", put == "644 alex 1 work/Grüße și ă.txt\n600 alex 2 work/also\n500 alex 2 work/fixed\n644 alex 1 work/large\n777 alex 1 work/link\n600 alex 2 work/secret\n700 alex 2 .ssh\n600 alex 1 .ssh/rsa\n644 alex 1 .config/app/set\nmine\n/etc/passwd\nnone\nnone\ngood\nalex", put);
        Is("the login has to choose a password in it, and the old one is as before", (await Alex()) is { Right: AdminRight.Asks } && (await engine.Programs(old)).Count == programs.Count, string.Join("\n", (await engine.Access(linux)).Logins));
        foreach (string gone in (string[])[name, name + "-2", name + "-3"]) await Done(engine.Remove(Target.Of(boxes.Named(gone)), gone));
    }
}
