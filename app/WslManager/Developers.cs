using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>
/// Everything for people who write programs in a Linux. One line of the menu leads here and nothing else in the window speaks of it.
/// The five usual tools stand first. Each of the other tasks has a panel of its own that leads back to them.
/// </summary>
internal sealed class Developers(MainWindow window, IManager manager)
{
    public Task Show(LinuxRow row)
    {
        var panel = new AskedPanel { Title = Lang.Say("tools.title", row.Name), Detail = row.System };
        return panel.Ask(window, Asked.Linux(row), stop => manager.Tools(row.Target, stop), tools => Usual(row, panel, tools));
    }

    private void Usual(LinuxRow row, AskedPanel panel, IReadOnlyList<Tool> tools)
    {
        var (ticks, add) = Ticks(tools, chosen => Follow(row, manager.AddTools(row.Target, chosen)));
        LineButton To(string glyph, string words, Func<SidePanel, Task> go) => new(new Command(Lang.Say("dev." + words), () => go(panel), glyph), Lang.Say($"dev.{words}.why"));
        panel.Body = new Stack([Words.Body(Lang.Say("tools.lead")), .. tools.Where(tool => tool.IsComing).Select(Coming), .. ticks, .. tools.Where(tool => tool.IsThere).Select(tool => There(row, tool, panel)), Words.Section(Lang.Say("dev.more")),
            To("code", "tools", panel => More(row, tools, panel)), To("checklist", "setup", panel => Setup(row, panel)), To("contents", "programs", panel => Programs(row, panel)),
            Words.Section(Lang.Say("dev.accounts")), To("signature", "git", panel => Git(row, panel)), To("signIn", "github", panel => GitHub(row, panel)), To("agentEndpoint", "codex", panel => Codex(row, panel)),
            Words.Section(Lang.Say("dev.projects")), To("globe", "browsers", panel => BrowserTests(row, panel)), To("phone", "android", panel => Android(row, panel))]);
        // When all five are there, nothing is left to add here.
        add.IsHidden = tools.All(tool => tool.IsThere);
        panel.SetButtons(add.Button(Look.Main));
    }

    private Task Follow(LinuxRow row, IWork work, Command? then = null)
    {
        window.Follow(work, row.System, then ?? new Command(Lang.Say("dev.back"), () => Show(row), "code"));
        return Task.CompletedTask;
    }

    // The person left and came back while work went on. Without this line nobody knows what is being installed.
    private static ProgressStep Coming(Tool tool) => new(tool.Name, Jsy.Desktop.StepState.Running) { Message = Lang.Say("tools.coming") };
    private PanelLine There(LinuxRow row, Tool tool, SidePanel back)
    {
        if (!Engine.HasVersions(tool.Id)) return new("check", tool.Name, Lang.Say("tools.there"));
        var change = new Command(Lang.Say("tool.change"), () => Other(row, tool, back), "renew").Button();
        // Several buttons with the same word stand below each other.
        AutomationProperties.SetName(change, Lang.Say("tool.change.of", Manager.NameOf(tool.Id)));
        return new("check", tool.Name, Lang.Say("tools.there"), change);
    }
    // Without internet nobody can say it, and some tools don't say it at all. "0 B" would be wrong.
    private static string Size(long bytes) => bytes > 0 ? Lang.Size(bytes) : "";

    // One version stands there as text. Several are a choice, and the recommended one is chosen.
    private static object? Version(Tool tool)
    {
        if (tool.Versions is not { Count: > 0 } all) return null;
        if (all.Count == 1) return all[0].Name;
        var choice = new ComboBox { ItemsSource = all, SelectedIndex = 0, DisplayMemberPath = nameof(ToolVersion.Name) };
        AutomationProperties.SetName(choice, Lang.Say("tools.version", tool.Name));
        return choice;
    }

    /// <summary>A tick box for each tool that is missing, and the button that adds the ticked ones.</summary>
    private static (IReadOnlyList<UIElement> Lines, Command Add) Ticks(IReadOnlyList<Tool> tools, Func<IReadOnlyList<Tool>, Task> go)
    {
        var ticks = tools.Where(tool => !tool.IsThere && !tool.IsComing).Select(tool =>
        {
            string why = Lang.Say("tools." + tool.Id, Size(tool.Bytes)).TrimEnd();
            return (Tick: Choice.Tick(tool.Name, tool.Brings is { Count: > 0 } others ? why + " " + Lang.Say("tools.brings", string.Join(", ", others)) : why), Tool: tool, Version: Version(tool));
        }).ToArray();
        Tool[] Chosen() => [.. ticks.Where(line => line.Tick.IsChecked == true).Select(line => line.Tool with { Chosen = ((line.Version as ComboBox)?.SelectedItem as ToolVersion)?.Id ?? "" })];
        // Only one work at a time changes what is installed.
        bool isBusy = tools.Any(tool => tool.IsComing);
        string Go() => Chosen() is { Length: > 0 } chosen ? Lang.Count(chosen.All(tool => tool.Bytes > 0) ? "tools.go" : "tools.go.unsized", chosen.Length, Size(chosen.Sum(tool => tool.Bytes))) : Lang.Say("tools.go.none");
        var add = new Command(Go(), () => go(Chosen()), "add");
        void Draw() => (add.Words, add.Off) = (Go(), isBusy ? Lang.Say("tools.wait") : Chosen().Length > 0 ? null : Lang.Say("tools.none"));
        foreach (var (tick, _, _) in ticks) { tick.Checked += (_, _) => Draw(); tick.Unchecked += (_, _) => Draw(); }
        Draw();
        return ([.. ticks.Select(line => new PanelLine(line.Tick, line.Version))], add);
    }

    // ---- Another version of a tool that is there

    private Task Other(LinuxRow row, Tool tool, SidePanel back)
    {
        var panel = new AskedPanel { Title = Lang.Say("tool.title", Manager.NameOf(tool.Id)), Detail = Lang.Say("tool.detail", row.Name, tool.Version), Previous = back };
        return panel.Ask(window, Asked.Linux(row), stop => manager.VersionsOf(row.Target, tool, stop), all => Lines(row, tool, panel, all));
    }

    private void Lines(LinuxRow row, Tool tool, AskedPanel panel, IReadOnlyList<ToolVersion> all)
    {
        string name = Manager.NameOf(tool.Id);
        if (all.Count == 0)
        {
            panel.Body = new Stack([new PanelLine("globe", Lang.Say("tool.unknown", name), Lang.Say("tool.unknown.why")) { State = State.Caution }]);
            panel.SetButtons(new Command(Lang.Say("tool.again"), () => Other(row, tool, panel.Previous!), "renew").Button(Look.Main));
            return;
        }
        bool Has(ToolVersion one) => (tool.Version + ".").StartsWith(one.Id + ".", StringComparison.Ordinal);
        var chosen = all.FirstOrDefault(Has) ?? all[0];
        string Says() => Lang.Say(Has(chosen) ? "tool.stay" : "tool.go", chosen.Name);
        var change = new Command(Says(), () => Follow(row, manager.ChangeTool(row.Target, tool, chosen, Manager.IsHeld(tool, chosen.Id, all))), "renew");
        var lines = all.Select(one =>
        {
            string words = string.Join(", ", new[] { one.Name, Has(one) ? Lang.Say("releases.yours") : "", one == all[0] && all.Count > 1 ? Lang.Say("tool.first") : "" }.Where(word => word.Length > 0));
            var line = Choice.Pick("version", words, Manager.IsHeld(tool, one.Id, all) ? Lang.Say("tool.held", one.Name) : Lang.Say("tool.newer"));
            line.IsChecked = one == chosen;
            line.Checked += (_, _) => { chosen = one; change.Words = Says(); };
            return line;
        }).ToArray();
        panel.Body = new Stack([Words.Body(Lang.Say("tool.lead", name)), .. lines, new PanelLine("information", Lang.Say("tool.others"), Lang.Say(tool.Id == "node" ? "tool.others.node" : "tool.others.why"))]);
        panel.SetButtons(change.Button(Look.Main));
    }

    private static AskedPanel Panel(LinuxRow row, string words, SidePanel back) => new() { Title = Lang.Say($"dev.{words}.title", row.Name), Detail = row.System, Previous = back };

    // ---- More tools and the two settings

    private Task<bool> More(LinuxRow row, IReadOnlyList<Tool> usual, SidePanel back) => More(row, usual, Panel(row, "tools", back));

    private Task<bool> More(LinuxRow row, IReadOnlyList<Tool> usual, AskedPanel panel) => panel.Ask(window, Asked.Linux(row), stop => manager.MoreTools(row.Target, stop), all => Others(row, panel, usual, all));

    private void Others(LinuxRow row, AskedPanel panel, IReadOnlyList<Tool> usual, IReadOnlyList<Tool> all)
    {
        var tools = all.Where(tool => !Engine.ToolSettings.Contains(tool.Id)).ToArray();
        var (ticks, add) = Ticks(tools, chosen => Follow(row, manager.AddTools(row.Target, chosen)));
        Tool[] there = [.. usual.Concat(tools).Where(tool => tool.IsThere)];
        // Those that came with pnpm or from their publisher are not reached by the updates of Linux.
        var update = new Command(Lang.Say("dev.tools.update"), () => Follow(row, manager.UpdateTools(row.Target, there)), "renew") { IsHidden = there.Length == 0 };
        PanelLine Setting(Tool tool) => new(tool.Id == "guard" ? "shield" : "terminal", Lang.Say($"dev.{tool.Id}"), Lang.Say($"dev.{tool.Id}.why"), new Command(Lang.Say(tool.IsThere ? "dev.off" : "dev.on"), async () =>
        {
            if (!tool.IsThere) { await Follow(row, manager.AddTools(row.Target, [tool])); return; }
            await manager.TurnOff(row.Target, tool.Id);
            await More(row, usual, panel);
            panel.Say(window, Outcome.Verified, Lang.Say($"dev.{tool.Id}.off"));
        }).Button());
        panel.Body = new Stack([.. ticks.Count > 0 ? [Words.Body(Lang.Say("dev.tools.lead"))] : (UIElement[])[], .. tools.Where(tool => tool.IsComing).Select(Coming), .. ticks,
            Words.Section(Lang.Say("dev.tools.settings")), .. all.Where(tool => Engine.ToolSettings.Contains(tool.Id)).Select(Setting),
            .. there.Length > 0 ? [Words.Section(Lang.Say("dev.tools.there")), .. tools.Where(tool => tool.IsThere).Select(tool => There(row, tool, panel)), Words.Small(Lang.Say("dev.tools.update.why"))] : (UIElement[])[]]);
        add.IsHidden = ticks.Count == 0;
        panel.SetButtons(update.Button(), add.Button(Look.Main));
    }

    // ---- A complete setup

    private Task Setup(LinuxRow row, SidePanel back)
    {
        var panel = Panel(row, "setup", back);
        var found = new Stack();
        var level = SetupLevel.Core;
        var cards = Enum.GetValues<SetupLevel>().Select(one =>
        {
            string word = one.ToString().ToLowerInvariant();
            var card = Choice.Card("level", one switch { SetupLevel.Linux => "terminal", SetupLevel.Core => "globe", _ => "code" }, Lang.Say("dev.setup." + word), Lang.Say($"dev.setup.{word}.why"));
            card.IsChecked = one == level;
            // What was found belongs to the choice before.
            card.Checked += (_, _) => { level = one; found.Children.Clear(); };
            return card;
        }).ToArray();
        var update = Choice.Tick(Lang.Say("dev.setup.update"), Lang.Say("dev.setup.update.why"));
        var check = new Command(Lang.Say("dev.setup.check"), () =>
        {
            var asked = level;
            return panel.Ask(window, Asked.Linux(row), stop => manager.CheckSetup(row.Target, asked, stop), parts => { if (asked == level) Found(found, parts); });
        }, "inspect");
        var go = new Command(Lang.Say("dev.setup.go"), () => Follow(row, manager.SetUp(row.Target, level, update.IsChecked == true)), "checklist");
        panel.Body = new Stack(Words.Body(Lang.Say("dev.setup.lead")), Choice.Cards(Lang.Say("dev.setup.which"), cards), new PanelLine(update),
            new PanelLine("key", Lang.Say("dev.setup.sudo"), Lang.Say("dev.setup.sudo.why")) { DetailState = State.Caution }, found);
        panel.SetButtons(check.Button(), go.Button(Look.Main));
        panel.Show(window);
        return Task.CompletedTask;
    }

    /// <summary>What isn't right stands open, the rest is counted.</summary>
    private static void Found(Stack where, IReadOnlyList<SetupPart> parts)
    {
        static PanelLine Line(SetupPart part) => part.Id.Length == 0 ? new PanelLine("warning", part.Detail)
            : new PanelLine(part.IsGood ? "check" : "warning", part.IsGood ? Lang.Say("dev.part." + part.Id) : Wrong(part.Id), Detail(part)) { DetailState = part.IsGood ? State.Normal : State.Caution };
        // Most parts are things. These four say how something is, so they need the opposite when it isn't.
        static string Wrong(string id) => id switch
        {
            "systemd-on" => Lang.Say("dev.part.systemd-on.wrong"), "systemd" => Lang.Say("dev.part.systemd.wrong"), "service" => Lang.Say("dev.part.service.wrong"), "guard" => Lang.Say("dev.part.guard.wrong"),
            _ => Lang.Say("dev.part." + id)
        };
        // The script names the programs that aren't there after this word.
        static string Detail(SetupPart part) => !part.IsGood && part.Detail.StartsWith("missing ", StringComparison.Ordinal) ? Lang.Say("dev.part.missing", part.Detail[8..].Replace(" ", ", ")) : part.Detail;
        SetupPart[] wrong = [.. parts.Where(part => !part.IsGood)], good = [.. parts.Where(part => part.IsGood)];
        where.Children.Clear();
        where.Children.Add(Words.Section(wrong.Length == 0 ? Lang.Say("dev.setup.good") : Lang.Count("dev.setup.wrong", wrong.Length)));
        foreach (var part in wrong) where.Children.Add(Line(part));
        if (good.Length > 0) where.Children.Add(new Disclosure(Lang.Count("dev.setup.parts", good.Length), Lang.Say("dev.setup.hide"), new Stack([.. good.Select(Line)])));
        // What was asked for stands below the fold of a small window.
        where.BringIntoView();
    }

    // ---- What is installed

    private Task Programs(LinuxRow row, SidePanel back)
    {
        var panel = Panel(row, "programs", back);
        (panel.IsWide, panel.FillsHeight) = (true, true);
        return panel.Ask(window, Asked.Linux(row), stop => manager.Programs(row.Target, stop), all => Installed(panel, all));
    }

    private static void Installed(AskedPanel panel, IReadOnlyList<LinuxProgram> all)
    {
        var search = new SearchField(Lang.Say("dev.programs.search"));
        var chosen = Choice.Tick(Lang.Say("dev.programs.chosen"), Lang.Say("dev.programs.chosen.why"));
        chosen.IsChecked = true;
        var list = new RecordList<LinuxProgram>(Lang.Say("dev.programs"), one => (one.IsNode ? "node " : "") + one.Name, one => one.Name) { Empty = new EmptyPage("search", Lang.Say("dev.programs.none")) };
        list.AddColumn(Lang.Say("dev.programs.name"), one => new RecordTitle("", one.Name, one.About) { Mark = one.IsNode ? "npm" : "" }).SortBy(one => one.Name).Width = 2.2;
        list.AddText(Lang.Say("dev.programs.version"), one => one.Version);
        var size = list.AddNumber(Lang.Say("list.size"), one => Size(one.Bytes), muted: true).SortBy(one => one.Bytes, largestFirst: true);
        size.FitTo("999.9 MB");
        size.HideBelow = 480;
        var count = Words.Small("");
        void Draw()
        {
            LinuxProgram[] shown = [.. all.Where(one => (one.IsChosen || one.IsNode || chosen.IsChecked != true) && search.Finds(one.Name, one.About))];
            list.SetItems(shown);
            count.Text = Lang.Count("dev.programs.count", shown.Length, all.Count);
        }
        search.TextChanged += (_, _) => Draw();
        chosen.Checked += (_, _) => Draw();
        chosen.Unchecked += (_, _) => Draw();
        var top = new Stack(search, new PanelLine(chosen), new Ends(count, new CopyButton(Lang.Say("dev.programs"), () => string.Join("\n", all.Select(one => $"{one.Name}\t{one.Version}")), Lang.Say("dev.programs.copy"))));
        // With very large text the page of the library scrolls all of it together, so the list keeps its rows.
        panel.Body = new ListPage(list) { Tools = top };
        Draw();
    }

    // ---- Git and the accounts

    /// <summary>A tool that this panel needs and that is missing, with the button that adds it. It fills the panel in place of what was asked for.</summary>
    /// <param name="then">Where it leads when the tool is there. Without it, back to the developer tools.</param>
    internal void Missing(LinuxRow row, SidePanel panel, string tool, Command? then = null)
    {
        string name = Manager.NameOf(tool);
        panel.Body = new Stack(new PanelLine("information", Lang.Say("dev.missing", name, row.Name), Lang.Say("dev.missing.why")));
        panel.SetButtons(new Command(Lang.Say("dev.missing.go", name), () => Follow(row, manager.AddTools(row.Target, [new Tool(tool, name, 0)]), then), "add").Button(Look.Main));
    }

    /// <summary>What only a tool can say. Null when it isn't there, which is an answer too.</summary>
    internal static async Task<T?> Unless<T>(Task<T> asked) where T : class
    {
        try { return await asked; }
        catch (Problem problem) when (problem.Code == Problem.ToolMissing) { return null; }
    }

    private const string AsItIs = "=";

    private Task<bool> Git(LinuxRow row, SidePanel back) => Git(row, Panel(row, "git", back));

    private Task<bool> Git(LinuxRow row, AskedPanel panel) => panel.Ask(window, Asked.Linux(row), stop => manager.Git(row.Target, stop), git => Known(row, panel, git));

    private void Known(LinuxRow row, AskedPanel panel, GitLogin git)
    {
        if (git.Version.Length == 0) { Missing(row, panel, "git"); return; }
        TextBox name = new() { Text = git.Name }, address = new() { Text = git.Address };
        Field called = new(Lang.Say("dev.git.name"), name, Lang.Say("dev.git.name.help")), mail = new(Lang.Say("dev.git.address"), address, Lang.Say("dev.git.address.help"));
        var key = new Picker<string>();
        // It signs in a way that this app does not offer, or with a key that is not in the usual folder. That can stay.
        bool isOther = git.Signs && git.Keys.All(one => one.File != git.Key);
        key.Options = [new("", Lang.Say("dev.git.unsigned")), .. isOther ? [new Option<string>(AsItIs, Lang.Say("dev.git.asis")) { Detail = git.Key, State = git.HasKey || git.Format != "ssh" ? State.Normal : State.Caution, StateWords = git.HasKey || git.Format != "ssh" ? "" : Lang.Say("dev.git.gone") }] : (Option<string>[])[],
            .. git.Keys.Select(one => new Option<string>(one.File, one.About.Length > 0 ? one.About : Path.GetFileName(one.File)) { Glyph = "key", Detail = one.Fingerprint })];
        key.Choose(isOther ? AsItIs : git.Signs ? git.Key : "");
        var signs = new Field(Lang.Say("dev.git.key"), key, Lang.Say(git.Keys.Count > 0 ? "dev.git.key.help" : "dev.git.key.none"));
        var usual = Choice.Tick(Lang.Say("dev.git.usual"), Lang.Say("dev.git.usual.why"));
        usual.IsChecked = true;
        var clear = Choice.Tick(Lang.Say("dev.git.clear"), Lang.Say("dev.git.clear.why"));
        var form = new Form(called, mail, signs, States.Leads("key", Lang.Say("ssh.dev.keys", row.Name), Lang.Say("ssh.dev.keys.why"), () => window.ShowSsh(row)), git.IsUsual ? null : usual, git.IsClear ? null : clear);
        form.Check(called, () => name.Text.Trim().Length > 0 ? null : Lang.Say("dev.git.name.missing"));
        form.Check(mail, () => address.Text.Trim() is { Length: > 2 } text && text.IndexOf('@') is > 0 and var at && at < text.Length - 1 && !text.Any(char.IsWhiteSpace) ? null : Lang.Say("dev.git.address.wrong"));
        var save = form.Submit(Lang.Say("dev.git.go"), async () =>
        {
            var now = await manager.SetGit(row.Target, name.Text.Trim(), address.Text.Trim(), key.Chosen?.Value is AsItIs or null ? null : key.Chosen.Value,
                clear.IsChecked == true ? GitSettings.Clear : !git.IsUsual && usual.IsChecked == true ? GitSettings.Usual : GitSettings.AsTheyAre);
            await Git(row, panel);
            panel.Say(window, Outcome.Verified, Lang.Say(now.Signs ? "dev.git.done.signed" : "dev.git.done", now.Name, now.Address));
        });
        panel.Body = new Stack(Words.Body(Lang.Say("dev.git.lead", git.Version)), form, git.IsUsual ? new PanelLine("check", Lang.Say("dev.git.usual"), Lang.Say("dev.git.usual.is")) : null, git.IsClear ? new PanelLine("check", Lang.Say("dev.git.clear"), Lang.Say("dev.git.clear.is")) : null);
        panel.SetButtons(save.Button(Look.Main));
    }

    private Task<bool> GitHub(LinuxRow row, SidePanel back) => GitHub(row, Panel(row, "github", back));

    private Task<bool> GitHub(LinuxRow row, AskedPanel panel) => panel.Ask(window, Asked.Linux(row), stop => Unless(manager.GitHubAccount(row.Target, stop)), account => SignedIn(row, panel, account));

    private void SignedIn(LinuxRow row, AskedPanel panel, string? account)
    {
        if (account is null) { Missing(row, panel, "gh"); return; }
        var sign = new Command(Lang.Say(account.Length > 0 ? "dev.github.other" : "dev.github.go"), async () =>
        {
            bool isIn = await manager.SignInToGitHub(row.Target);
            await GitHub(row, panel);
            panel.Say(window, isIn ? Outcome.Verified : Outcome.Warning, Lang.Say(isIn ? "dev.github.done" : "dev.github.not"));
        }, "signIn");
        var steps = new Instructions().Add(Lang.Say("dev.github.1"), Lang.Say("dev.github.1.why")).Add(Lang.Say("dev.github.2"), Lang.Say("dev.github.2.why")).Add(Lang.Say("dev.github.3"), Lang.Say("dev.github.3.why"));
        // Somebody who is signed in must not read the steps as something left to do.
        panel.Body = new Stack([new PanelLine(account.Length > 0 ? "check" : "profile", account.Length > 0 ? Lang.Say("dev.github.as", account) : Lang.Say("dev.github.nobody"), Lang.Say(account.Length > 0 ? "dev.github.as.why" : "dev.github.nobody.why")),
            .. account.Length > 0 ? new UIElement[] { Words.Section(Lang.Say("dev.github.steps")) } : [], steps]);
        panel.SetButtons(sign.Button(account.Length > 0 ? Look.Usual : Look.Main));
    }

    private Task<bool> Codex(LinuxRow row, SidePanel back) => Codex(row, Panel(row, "codex", back));

    private Task<bool> Codex(LinuxRow row, AskedPanel panel) => panel.Ask(window, Asked.Linux(row), stop => Unless(manager.CheckCodex(row.Target, stop)), check => Tried(row, panel, check));

    private void Tried(LinuxRow row, AskedPanel panel, CodexCheck? check)
    {
        if (check is null) { Missing(row, panel, "codex"); return; }
        List<UIElement> lines = [new PanelLine(check.IsGood ? "check" : "warning", Lang.Say(check.IsGood ? "dev.codex.good" : "dev.codex.wrong"), check.IsGood ? Lang.Say("dev.codex.good.why") : check.Problem) { DetailState = check.IsGood ? State.Normal : State.Caution }];
        if (!check.IsGood) lines.Add(Words.Small(Lang.Say("dev.codex.sign")));
        if (check.Said.Length > 0)
        {
            var exact = new OutputText { Height = 180 };
            AutomationProperties.SetName(exact, Lang.Say("cause.exact"));
            foreach (string text in check.Said.Split('\n')) exact.AddLine(text);
            lines.Add(new Disclosure(Lang.Say("cause.show"), Lang.Say("cause.hide"), exact));
        }
        panel.Body = new Stack([.. lines]);
        panel.SetButtons(new Command(Lang.Say("dev.codex.again"), () => Codex(row, panel), "refresh").Button());
    }

    // ---- Projects

    /// <summary>What a project needs beside its test browser. Only the person changes a project.</summary>
    private const string AddPlaywright = "pnpm add -D @playwright/test playwright";

    private Task<bool> BrowserTests(LinuxRow row, SidePanel back)
    {
        var panel = Panel(row, "browsers", back);
        return panel.Ask(window, Asked.Linux(row), stop => Unless(manager.Projects(row.Target, stop)), projects =>
        {
            // Without them the installation would fail at its end. Afterwards the way leads back here.
            if (projects is null) Missing(row, panel, "pnpm", new Command(Lang.Say("dev.browsers"), () => BrowserTests(row, back), "globe"));
            else Browsers(row, panel, projects);
        });
    }

    private void Browsers(LinuxRow row, AskedPanel panel, IReadOnlyList<WebProject> projects)
    {
        var folder = new TextBox { Text = projects.Count > 0 ? projects[0].Folder : "" };
        var typed = new Field(Lang.Say("dev.browsers.folder"), folder, Lang.Say("dev.browsers.folder.help"));
        var pick = new Picker<string>(Lang.Say("dev.browsers.pick")) { Options = [.. projects.Select(one => new Option<string>(one.Folder, one.Name.Length > 0 ? one.Name : Path.GetFileName(one.Folder)) { Glyph = "folder", Detail = one.Folder })] };
        if (projects.Count > 0) pick.Choose(projects[0].Folder);
        pick.Changed += one => folder.Text = one.Value;
        var all = Choice.Tick(Lang.Say("dev.browsers.all"), Lang.Say("dev.browsers.all.why"));
        // It is the project that uses Playwright, and nothing in a project is changed from here.
        var without = new Stack(new PanelLine("information", Lang.Say("dev.browsers.without"), Lang.Say("dev.browsers.without.why")), new Fact(Lang.Say("dev.browsers.command"), AddPlaywright) { CanCopy = true });
        void Draw() => without.Visibility = projects.FirstOrDefault(one => one.Folder == folder.Text.Trim()) is { Playwright.Length: 0 } ? Visibility.Visible : Visibility.Collapsed;
        folder.TextChanged += (_, _) => Draw();
        Draw();
        var form = new Form(projects.Count > 0 ? new Field(Lang.Say("dev.browsers.project"), pick) : null, typed, all);
        form.Check(typed, () => folder.Text.Trim() is ['/', _, ..] ? null : Lang.Say("names.other.wrong"));
        var go = form.Submit(Lang.Say("dev.browsers.go"), () => Follow(row, manager.AddBrowserTests(row.Target, folder.Text.Trim().TrimEnd('/'), all.IsChecked == true)), "add");
        panel.Body = new Stack(Words.Body(Lang.Say(projects.Count > 0 ? "dev.browsers.lead" : "dev.browsers.none")), form, without);
        panel.SetButtons(go.Button(Look.Main));
    }

    private Task<bool> Android(LinuxRow row, SidePanel back)
    {
        var panel = Panel(row, "android", back);
        return panel.Ask(window, Asked.Linux(row), stop => manager.Android(row.Target, stop), there => Android(row, panel, there));
    }

    private void Android(LinuxRow row, AskedPanel panel, AndroidTools there)
    {
        panel.Body = there.IsThere
            ? new Stack(new PanelLine("check", Lang.Say("dev.android.there"), Lang.Say("dev.android.there.why")),
                new Fact(Lang.Say("dev.android.folder"), there.Folder) { CanCopy = true }, new FactGrid(new Fact(Lang.Say("dev.android.platform"), there.Platform), new Fact(Lang.Say("dev.android.build"), there.BuildTools)))
            : new Stack(Words.Body(Lang.Say("dev.android.lead")), new PanelLine("information", Lang.Say("dev.android.licence"), Lang.Say("dev.android.licence.why")));
        panel.SetButtons(new Command(Lang.Say(there.IsThere ? "dev.android.update" : "dev.android.go"), () => Follow(row, manager.AddAndroid(row.Target, there.IsThere)), there.IsThere ? "renew" : "add").Button(there.IsThere ? Look.Usual : Look.Main));
    }
}
