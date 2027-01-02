using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>One login of a Linux, with everything that was last read about its SSH. An open page keeps the one that it was opened with.</summary>
internal sealed record Here(LinuxRow Row, ISsh Way, Ssh Ssh)
{
    /// <summary>Null while nobody has asked Git yet.</summary>
    public GitAbout? Git { get; set; }
    /// <summary>Null while GitHub was not asked.</summary>
    public GitHubKeys? Hub { get; set; }

    public string Name => Row.Name;
    public string Login => Ssh.Login;
    public string Where => Lang.Say("ssh.where", Name, Login);
    public KeyFile? Key(string name) => Ssh.Keys.FirstOrDefault(key => key.Name == name);
    public SshServer? Server(string name) => Ssh.Servers.FirstOrDefault(one => one.Name == name);
    /// <summary>A site for Git lets nobody in with a window, so it stands with Git and not with the servers.</summary>
    public IEnumerable<SshServer> Servers => Ssh.Servers.Where(one => !Engine.GitSites.ContainsKey(one.Name));
    public IEnumerable<SshServer> Sites => Ssh.Servers.Where(one => Engine.GitSites.ContainsKey(one.Name));
    /// <summary>The entry of GitHub. Without one ssh tries the keys with the usual names, and nobody can say which one GitHub takes.</summary>
    public SshServer? GitHub => Server(SshPage.GitHubSite);
    public bool Signs(string key) => Git is { Signs: true } git && git.Key == key;
    public bool IsSame(Here? other) => other is not null && other.Row.Id == Row.Id && other.Login == Login;
}

/// <summary>A key in the list: a file of this login, or one that SSH Manager brings.</summary>
internal sealed record KeyRow(KeyFile? File, VaultKey? Vault)
{
    public string Name => File?.Name ?? Vault!.Name;
    public string Id => (File is null ? "vault/" : "file/") + Name;
    public bool IsLoaded => File?.IsLoaded ?? Vault!.IsLoaded;
}

/// <summary>
/// The page SSH: keys, servers, tunnels and Git of one login of one Linux. Opening the page starts nothing: a Linux that is stopped has a button for it.
/// No passphrase is kept in here. It goes from its field straight into the order.
/// </summary>
internal sealed partial class SshPage
{
    internal const string GitHubSite = "github.com";
    private readonly MainWindow window;
    private readonly IManager manager;
    private readonly CancellationToken closing;
    private readonly ContentControl place = new() { Focusable = false };
    private readonly Picker<string> who = new("") { MinWidth = 250, MaxWidth = 340, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Cluster buttons;
    private readonly ResultHeader answer = new() { IsSmall = true };
    private readonly RecordList<KeyRow> keys;
    private readonly RecordList<SshServer> servers;
    private readonly RecordList<SshTunnel> tunnels;
    private readonly TextBlock noServers, noTunnels;
    private readonly Command loadAll, unloadAll;
    private readonly Stack git = new();
    private readonly Stack all;
    /// <summary>The people of each Linux that was looked at, for the choice on top.</summary>
    private readonly Dictionary<string, IReadOnlyList<string>> logins = [];
    private Pc? pc;
    private (string Linux, string Login) shown = ("", "");
    private Here? here;
    private CancellationTokenSource? asking;
    private bool isFilling, hasFailed;

    public UIElement Page { get; }
    public Command Now { get; }

    public SshPage(MainWindow window, IManager manager, CancellationToken closing)
    {
        (this.window, this.manager, this.closing) = (window, manager, closing);
        AutomationProperties.SetName(who, Lang.Say("ssh.who"));
        who.Changed += one => { if (!isFilling && one.Value.Split('/') is [var linux, var login] && Row(linux) is { } row) _ = Read(row, login, false); };
        Now = new Command(Lang.Say("ssh.again"), () => Row(shown.Linux) is { } row ? Read(row, shown.Login, false) : Task.CompletedTask, "refresh");

        keys = new(Lang.Say("ssh.keys.list"), key => key.Id, key => key.Name);
        keys.AddColumn(Lang.Say("ssh.key"), _ => new RecordTitle(), (cell, key) => (cell.Glyph, cell.Title, cell.Detail) = (key.File is null ? "vault" : "key", key.Name, key.File is { } file ? Kind(file.Type, file.Bits) : Lang.Say("ssh.key.vault"))).Width = 1.5;
        var state = keys.AddColumn(Lang.Say("ssh.now"), _ => new RowState(), (cell, key) => (cell.State, cell.Label, cell.Detail) = StateOf(key));
        // A very narrow list needs its room for the name of a key.
        (state.Width, state.StackBelow) = (1.5, 420);
        var starts = keys.AddText(Lang.Say("ssh.key.starts"), key => key.File is { } file ? Opening(file) : Lang.Say("ssh.opens.vault"));
        (starts.Width, starts.StackBelow) = (1.4, 560);
        var uses = keys.AddText(Lang.Say("ssh.key.uses"), key => key.File is { } file && here is { } now && Uses(now, file.Name) is { Count: > 0 } some ? string.Join(", ", some.Select(one => one.Short)) : Lang.Say(key.File is null ? "ssh.key.uses.vault" : "ssh.key.uses.none"));
        (uses.Width, uses.StackBelow) = (1.7, 820);
        string repair = Lang.Say("ssh.key.repair"), unload = Lang.Say("ssh.key.unload"), load = Lang.Say("ssh.key.load"), openIt = Lang.Say("ssh.key.open");
        keys.AddStep(key => key.File is not { } file ? key.IsLoaded ? null : new NextStep(openIt, OpenManager)
            : file.IsBroken ? new NextStep(repair, () => Repair(here!, file)) : new NextStep(file.IsLoaded ? unload : load, () => file.IsLoaded ? Unload(here!, file) : Load(here!, file)), repair, unload, load, openIt).StackBelow = 340;
        keys.AddMenu(key => Lang.Say("ssh.more", key.Name), key => key.File is { } file ? Menu(file) : [new Command(openIt, OpenManager, "vault")]);
        keys.Activated += key => { if (key.File is { } file) { if (file.IsBroken) Repair(here!, file); else Show(here!, file); } };

        servers = new(Lang.Say("ssh.servers"), one => one.Name, one => one.Name);
        servers.AddColumn(Lang.Say("ssh.server"), _ => new RecordTitle { Glyph = "server" }, (cell, one) => (cell.Title, cell.Detail) = (one.Name, one.IsManagers ? $"{Address(one)}, {Lang.Say("ssh.server.managers")}" : Address(one))).Width = 2;
        var access = servers.AddColumn(Lang.Say("ssh.access"), _ => new RowState(), (cell, one) => (cell.State, cell.Label, cell.Detail) = StateOf(one));
        (access.Width, access.StackBelow) = (1.8, 420);
        var with = servers.AddText(Lang.Say("ssh.key"), one => one.Key.Length > 0 ? one.Key : Lang.Say("ssh.key.none"));
        (with.Width, with.StackBelow) = (1.1, 820);
        servers.AddActions(new RowAction<SshServer>("testAccess", Lang.Say("ssh.server.test"), one => Test(here!, one)), new RowAction<SshServer>("terminal", Lang.Say("ssh.server.open"), one => here!.Way.OpenServer(one.Name)));
        servers.AddMenu(one => Lang.Say("ssh.more", one.Name), Menu);
        servers.Activated += one => Show(here!, one);

        tunnels = new(Lang.Say("ssh.tunnels"), one => one.Number.ToString(Lang.Culture), one => one.Name);
        tunnels.AddColumn(Lang.Say("ssh.tunnel"), _ => new RecordTitle { Glyph = "connection" }, (cell, one) => (cell.Title, cell.Detail) = (one.Name, Way(one))).Width = 2;
        var runs = tunnels.AddColumn(Lang.Say("ssh.now"), _ => new RowState(), (cell, one) => (cell.State, cell.Label, cell.Detail) = (Running(one).State, Running(one).Words, Starting(one)));
        (runs.Width, runs.StackBelow) = (1.8, 420);
        var through = tunnels.AddText(Lang.Say("ssh.through"), one => one.Server);
        (through.Width, through.StackBelow) = (1.1, 820);
        string stop = Lang.Say("ssh.tunnel.stop"), start = Lang.Say("ssh.tunnel.start");
        tunnels.AddStep(one => new NextStep(one.Now == TunnelNow.Stopped ? start : stop, () => one.Now == TunnelNow.Stopped ? Start(here!, one) : Stop(here!, one)), stop, start).StackBelow = 340;
        tunnels.AddMenu(one => Lang.Say("ssh.more", one.Name), Menu);
        tunnels.Activated += one => Show(here!, one);

        loadAll = new(Lang.Say("ssh.keys.load"), () => LoadAll(here!));
        unloadAll = new(Lang.Say("ssh.keys.unload"), async () => { var now = here!; await now.Way.UnloadKeys(); await Renew(now); });
        noServers = Words.Small(Lang.Say("ssh.servers.none"));
        noTunnels = Words.Small(Lang.Say("ssh.tunnels.none"));
        all = new Stack(answer,
            Head(Lang.Say("ssh.keys"), loadAll, unloadAll), keys,
            Head(Lang.Say("ssh.servers"), new Command(Lang.Say("ssh.server.add"), () => Edit(here!, (SshServer?)null), "add")), servers, noServers,
            Head(Lang.Say("ssh.tunnels"), new Command(Lang.Say("ssh.tunnel.add"), () => Edit(here!, (SshTunnel?)null), "add")), tunnels, noTunnels,
            Words.Section(Lang.Say("ssh.git.title")), git);

        buttons = new Cluster(new Command(Lang.Say("ssh.bring.go"), () => Bring(here!), "importFile").Button(Look.Quiet), new Command(Lang.Say("ssh.new.open"), () => Create(here!), "generateKey").Button(),
            new MenuButton(Lang.Say("ssh.more.page"), () => (IEnumerable<Command?>)
            [
                new Command(Lang.Say("ssh.guide.open"), () => Guide(here!), "checklist"), new Command(Lang.Say("ssh.site.open"), () => Site(here!), "globe"),
                new Command(Lang.Say("ssh.folder"), () => manager.OpenFiles(here!.Row.Target, here.Ssh.Home + "/.ssh"), "openFolder"), Now
            ]));
        Page = new ContentPage(place) { Tools = new Ends(who, buttons) };
        place.IsVisibleChanged += (_, _) => { if (place.IsVisible) window.Dispatcher.InvokeAsync(Begin); };
    }

    private static Ends Head(string title, params Command[] commands) => new(Words.Section(title), new Cluster([.. commands.Select(command => command.Button(Look.Quiet))]));

    private LinuxRow? Row(string id) => pc?.Linux.FirstOrDefault(row => row.Id == id && row is { IsMine: true, NeedsYou: false });

    // ---- What is shown

    /// <summary>The list of this PC was read again.</summary>
    public void Fill(Pc pc)
    {
        this.pc = pc;
        // While it is stopped nothing of it is known, and after a start it can be different.
        if (here is not null && Row(here.Row.Id) is not { Now: RowNow.Running }) here = null;
        FillWho();
        if (place.IsVisible) Begin();
    }

    private void Begin()
    {
        if (pc is null) return;
        var row = Row(shown.Linux) ?? pc.Linux.Where(row => row is { IsMine: true, NeedsYou: false }).OrderByDescending(row => row.Linux.IsDefault).ThenByDescending(row => row.Now == RowNow.Running).FirstOrDefault();
        if (row is null) { Put(new EmptyPage("key", Lang.Say("ssh.nothing"), Lang.Say("ssh.nothing.why"))); return; }
        if (shown.Linux != row.Id) shown = (row.Id, "");
        if (here is null && asking is null && !(hasFailed && row.Now == RowNow.Running)) _ = Read(row, shown.Login, false);
    }

    /// <summary>Open the page with this Linux. It starts for it, because the person pressed on exactly this one.</summary>
    public Task Open(LinuxRow row) => Read(row, shown.Linux == row.Id ? shown.Login : "", true);

    private async Task Read(LinuxRow row, string login, bool starts)
    {
        asking?.Cancel();
        if (here is not null && (here.Row.Id != row.Id || login.Length > 0 && here.Login != login)) { here = null; Close(); }
        (shown, hasFailed) = ((row.Id, login), false);
        FillWho();
        if (!starts && row.Now != RowNow.Running) { asking = null; Stopped(row); return; }
        using var mine = asking = CancellationTokenSource.CreateLinkedTokenSource(closing);
        try
        {
            var question = Ask(row, login, mine.Token);
            _ = question.ContinueWith(late => late.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            if (here is null && await Task.WhenAny(question, Task.Delay(AskedPanel.Blink, mine.Token)) != question && !mine.IsCancellationRequested)
            {
                var waits = new EmptyPage("key", "SSH", Lang.Say("asked.linux.why")) { IsRunning = true };
                Put(waits);
                waits.Title = Lang.Say("asked.linux", row.Name);
            }
            var ssh = await question.WaitAsync(mine.Token);
            if (mine.IsCancellationRequested) return;
            var now = new Here(Row(row.Id) ?? row, manager.Ssh(row.Target, ssh.Login), ssh) { Git = here?.Git, Hub = here?.Hub };
            (shown, logins[row.Id]) = ((row.Id, ssh.Login), ssh.Logins);
            Take(now);
            await Ask(now, mine.Token);
        }
        catch (Exception) when (mine.IsCancellationRequested) { }
        catch (Exception error) when (here is null)
        {
            window.Note($"SSH got no answer: {error}");
            hasFailed = true;
            string? words = Problems.Explain(error);
            var why = new EmptyPage("warning", "SSH", words ?? Lang.Say("asked.failed.why"), new Command(Lang.Say("asked.again"), () => Read(row, login, starts), "refresh").Button(Jsy.Desktop.Look.Main)) { Details = words is null ? error.Message : (error as Problem)?.Detail ?? "" };
            Put(why);
            why.Title = Lang.Say("asked.failed");
        }
        finally { if (asking == mine) asking = null; }
    }

    /// <summary>A Linux that only answers a question closes again after seconds, and its loaded keys go with it. So it is started as in the list, and runs until somebody stops it.</summary>
    private async Task<Ssh> Ask(LinuxRow row, string login, CancellationToken stop)
    {
        if (row.Now != RowNow.Running) await manager.Start(row.Target);
        return await manager.Ssh(row.Target, login).Look(stop);
    }

    /// <summary>What takes longer, because it looks through the projects and asks GitHub. The page is there meanwhile.</summary>
    private async Task Ask(Here now, CancellationToken stop)
    {
        if (!now.Ssh.HasGit) return;
        try
        {
            now.Git = await now.Way.Git("", stop);
            if (now.IsSame(here)) { here!.Git = now.Git; Draw(); }
            now.Hub = await now.Way.GitHub(stop);
            if (now.IsSame(here)) { here!.Hub = now.Hub; Draw(); }
        }
        catch (Problem problem) { window.Note($"Git of {now.Name} got no answer: {problem}"); }
    }

    /// <summary>Read everything again after an order.</summary>
    /// <param name="git">Git or GitHub changed too.</param>
    private async Task<Here> Renew(Here old, bool git = false)
    {
        var ssh = await old.Way.Look(closing);
        var now = new Here(old.Row, old.Way, ssh) { Git = old.Git, Hub = old.Hub };
        if (git && ssh.HasGit) { now.Git = await now.Way.Git("", closing); now.Hub = await now.Way.GitHub(closing); }
        if (here is null || now.IsSame(here)) Take(now);
        return now;
    }

    private void Take(Here now)
    {
        here = now;
        FillWho();
        Draw();
    }

    private void Put(UIElement content)
    {
        place.Content = content;
        buttons.Visibility = content == all ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FillWho()
    {
        isFilling = true;
        who.Options = [.. (pc?.Linux ?? []).Where(row => row is { IsMine: true, NeedsYou: false }).SelectMany(row =>
        {
            bool isHere = here?.Row.Id == row.Id;
            string login = shown.Linux == row.Id ? shown.Login : "";
            string[] people = logins.TryGetValue(row.Id, out var known) ? [.. known.OrderByDescending(one => one == login)] : [login];
            return people.Select((one, place) => new Option<string>($"{row.Id}/{one}", one.Length > 0 ? $"{row.Name}, {one}" : row.Name)
            {
                Glyph = "terminal",
                Detail = isHere && one == here!.Login ? row.System + ". " + Loaded(here) : place > 0 || isHere ? Lang.Say("ssh.who.other", row.Name)
                    : row.Now == RowNow.Running ? row.System : Lang.Say("ssh.who.stopped", row.System)
            });
        })];
        who.Choose($"{shown.Linux}/{shown.Login}");
        isFilling = false;
    }

    private void Stopped(LinuxRow row) => Put(new EmptyPage("key", Lang.Say("ssh.stopped", row.Name), Lang.Say("ssh.stopped.why"),
        new Command(Lang.Say("ssh.stopped.go", row.Name), () => window.Starts(row, () => Read(row, shown.Login, true)), "start").Button(Jsy.Desktop.Look.Main)));

    /// <summary>In one sentence, also for the details of a Linux.</summary>
    internal static string Loaded(Ssh ssh)
    {
        int count = ssh.Keys.Count + ssh.Vault.Count, loaded = ssh.Keys.Count(key => key.IsLoaded) + ssh.Vault.Count(key => key.IsLoaded);
        return count == 0 ? Lang.Say("ssh.loaded.none") : Lang.Count("ssh.loaded", count, loaded);
    }
    private static string Loaded(Here here) => Loaded(here.Ssh);

    /// <summary>The same with what goes through these keys.</summary>
    internal static string Summary(Ssh ssh)
    {
        int others = ssh.Servers.Count(one => !Engine.GitSites.ContainsKey(one.Name));
        return Loaded(ssh) + (others + ssh.Tunnels.Count == 0 ? "" : ". " + Lang.Count("ssh.summary.servers", others) + ", " + Lang.Count("ssh.summary.tunnels", ssh.Tunnels.Count));
    }

    /// <summary>For the settings, without a question: what the page knows already.</summary>
    internal string Known => here is null ? Lang.Say("ssh.settings.why") : $"{here.Name}: {Loaded(here)}";

    private void Draw()
    {
        if (here is not { } now) return;
        var ssh = now.Ssh;
        KeyRow[] rows = [.. ssh.Keys.Select(key => new KeyRow(key, null)).OrderByDescending(key => key.File!.IsBroken), .. ssh.Vault.Select(key => new KeyRow(null, key))];
        if (rows.Length == 0 && !now.Servers.Any()) { Put(Empty(now)); return; }
        keys.SetItems(rows);
        servers.SetItems(now.Servers);
        tunnels.SetItems(ssh.Tunnels);
        (servers.Visibility, noServers.Visibility) = now.Servers.Any() ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
        (tunnels.Visibility, noTunnels.Visibility) = ssh.Tunnels.Count > 0 ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
        loadAll.Off = ssh.Keys.Any(CanLoad) ? null : Lang.Say("ssh.keys.load.none");
        unloadAll.Off = ssh.Keys.Any(key => key.IsLoaded) ? null : Lang.Say("ssh.keys.unload.none");
        string loaded = Loaded(now) + ".";
        if (ssh.Keys.FirstOrDefault(key => key.IsBroken) is { } broken) answer.Show(Answer.NeedsYou, $"{loaded} {Lang.Say("ssh.answer.broken", broken.Name)}");
        else if (ssh.Keys.FirstOrDefault(key => key.HasTrouble) is { } trouble) answer.Show(Answer.NeedsYou, $"{loaded} {Lang.Say("ssh.answer.trouble", trouble.Name)}");
        else answer.Show(Answer.Yes, loaded);
        git.Children.Clear();
        foreach (var line in GitLines(now)) git.Children.Add(line);
        Put(all);
    }

    private UIElement Empty(Here now) => new Stack(
        new PanelLine("key", Lang.Say("ssh.empty", now.Name), Lang.Say("ssh.empty.why", now.Login)) { IsBoxed = true },
        new ActionCards(
            new LineButton(new Command(Lang.Say("ssh.guide.card"), () => Guide(now), "checklist"), Lang.Say("ssh.guide.card.why")),
            new LineButton(new Command(Lang.Say("ssh.new"), () => Create(now), "generateKey"), Lang.Say("ssh.new.card.why")),
            new LineButton(new Command(Lang.Say("ssh.bring.card"), () => Bring(now), "importFile"), Lang.Say("ssh.bring.card.why"))),
        now.Ssh.IsThere ? null : new PanelLine("download", Lang.Say("ssh.empty.openssh"), Lang.Say("ssh.empty.openssh.why", now.Name, now.Login)),
        now.Ssh.HasManager ? null : new PanelLine("vault", Lang.Say("ssh.empty.manager"), Lang.Say("ssh.empty.manager.why", now.Name)));

    private Task OpenManager()
    {
        if (!manager.OpenSshManager()) Command.Tell(Outcome.Warning, Lang.Say("ssh.manager.none"));
        return Task.CompletedTask;
    }

    // ---- What every page beside the lists needs

    private static SidePanel Panel(string title, string detail, SidePanel? back, params UIElement?[] parts) => new() { Title = title, Detail = detail, Previous = back, Body = new Stack(parts), HelpSubject = "ssh" };
    private static void Buttons(SidePanel panel, params FrameworkElement?[] buttons) => panel.SetButtons([.. buttons.OfType<FrameworkElement>()]);
    private void Close() { if (window.Panel is { HelpSubject: "ssh" }) window.ClosePanel(); }
    private Task Show(SidePanel panel) { window.Open(panel); return Task.CompletedTask; }
    /// <summary>Close what is open beside the list and say above it how it ended.</summary>
    private void Ends(string words, Outcome outcome = Outcome.Verified, Command? action = null) { Close(); Command.Tell(outcome, words, action); }

    private static LineButton Leads(string glyph, string title, string detail, Func<Task> go, State? state = null) { var line = States.Leads(glyph, title, detail, go); line.DetailState = state; return line; }

    internal static string Reason(Exception error) => error is Problem { Code: Problem.SshRefused } problem ? problem.Facts.GetValueOrDefault("reason", "") : "";

    /// <summary>An order with what stands in this field. When it is not the passphrase of the key, the field says so and the page stays.</summary>
    private static async Task<bool> With(SecretField? field, Func<string, Task> order)
    {
        using var secret = field?.Read();
        try { await order(secret?.ToText() ?? ""); return true; }
        catch (Problem problem) when (field is not null && Reason(problem) == "passphrase-wrong")
        {
            field.Wrong(Lang.Say("ssh.passphrase.wrong"));
            return false;
        }
    }

    private static Picker<string> KeyPicker(Here here, string chosen, bool canBeNone = false)
    {
        var pick = new Picker<string>(Lang.Say("ssh.key.pick"))
        {
            Options = [.. here.Ssh.Keys.Where(key => !key.IsBroken).Select(key => new Option<string>(key.Name, key.Name) { Glyph = "key", Detail = key.IsLoaded ? Lang.Say("ssh.key.loaded") : Opening(key) }),
                .. canBeNone ? (Option<string>[])[new("", Lang.Say("ssh.key.none")) { Glyph = "lock", Detail = Lang.Say("ssh.key.none.why") }] : []]
        };
        pick.Choose(chosen);
        return pick;
    }

    /// <summary>The key that a new thing most likely wants: one that is loaded, otherwise the first.</summary>
    private static string Likely(Here here) => (here.Ssh.Keys.Where(key => !key.IsBroken).OrderByDescending(key => key.Name == here.GitHub?.Key).ThenByDescending(key => key.IsLoaded).FirstOrDefault())?.Name ?? "";

    private static string When(DateTime time) => Lang.When(time.ToLocalTime());
    private static T Checked<T>(T choice) where T : System.Windows.Controls.Primitives.ToggleButton { choice.IsChecked = true; return choice; }
    private static bool Is(System.Windows.Controls.Primitives.ToggleButton? choice) => choice?.IsChecked == true;
    private static void Hear(Action changed, params System.Windows.Controls.Primitives.ToggleButton[] choices) { foreach (var one in choices) { one.Checked += (_, _) => changed(); one.Unchecked += (_, _) => changed(); } }
}
