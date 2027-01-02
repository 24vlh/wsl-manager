using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Jsy.Desktop;
using ShownJob = Jsy.Desktop.Job;
using ShownState = Jsy.Desktop.JobState;

namespace WslManager.App;

/// <summary>
/// The window: one list with the answer on top, and a panel for one Linux. On a PC without a Linux one task takes the place of the list,
/// from the choice to the finished system.
/// </summary>
public sealed class MainWindow : AppShell
{
    /// <summary>A row knows whether it is the chosen one, because its button is then the main one of the window.</summary>
    private sealed record Row(LinuxRow Linux, bool HasMain);

    private readonly AppStarted app;
    private readonly IManager manager;
    private readonly ResultHeader answer = new() { IsSmall = true };
    private readonly RecordList<Row> list = new(Lang.Say("list.name"), row => row.Linux.Id, row => row.Linux.Name);
    private readonly SearchField search = new(Lang.Say("app.search"));
    private readonly FilterBar which;
    private readonly ListPage page;
    private readonly LinuxPage start;
    private readonly BackupsPage backups;
    private readonly HealthPage health;
    private readonly Developers developers;
    private readonly AppPage systems, saved, checks;
    private readonly CancellationTokenSource closing = new();
    private readonly Dictionary<string, Command> acts = [];
    private Pc? pc;
    private string chosen = "";
    private string asks = "";
    private Notice? question;
    private LinuxPanel? details;
    private SidePanel? settings;
    private UIElement? form, failed, blocked;
    private volatile bool isSeen = true;
    // The work on the page that takes the place of the list.
    private IWork? installs;
    private bool hasBegun;
    private Task? reading;
    private bool again;
    // The answer stands first. What the app would like to ask stands below it.
    private readonly NoticeBar questions = new();

    public MainWindow(AppStarted app, IManager manager) : base("WSL Manager", BitmapFrame.Create(new Uri("pack://application:,,,/WSL Manager;component/App.ico")))
    {
        (this.app, this.manager) = (app, manager);
        ShownJob.Explain = Problems.Explain;
        AddColumns();
        list.Chosen += row =>
        {
            Choose(row.Linux);
            if (row.Linux.IsMine && Show(Details())) details!.Fill(row.Linux);
            else if (row.Linux is { Now: RowNow.Making, Work: { } work }) ShowWork(work);
            // This one has no details, so those of the row before don't stay beside it.
            else if (!row.Linux.IsMine && Panel is LinuxPanel) ClosePanel();
        };
        list.Activated += row => _ = Act(row.Linux.Id).Run(list);
        // Only a search can find nothing. While the list is read for the first time nobody knows yet what is in it.
        var nothing = new EmptyPage("search", Lang.Say("list.notfound"));
        search.TextChanged += (_, _) =>
        {
            list.Empty = string.IsNullOrWhiteSpace(search.Text) ? null : nothing;
            Draw();
        };

        static bool Runs(LinuxRow row) => row.Now == RowNow.Running;
        which = FilterBar.OneOf(new Filter(Lang.Say("which.all"), () => pc?.Linux.Count ?? 0), new Filter(Lang.Say("which.runs"), () => pc?.Linux.Count(Runs) ?? 0), new Filter(Lang.Say("which.off"), () => pc?.Linux.Count(row => !Runs(row)) ?? 0));
        which.Changed += Draw;

        Command install = null!;
        install = new Command(Lang.Say("app.install"), () =>
        {
            if (pc is null) return;
            var fresh = new NewLinux(pc, Download, wish => { ClosePanel(); Install(manager.Install(wish)); }).Panel();
            fresh.Closed += (_, _) => install.Off = null;
            if (Open(fresh)) install.Off = Lang.Say("app.install.open");
        }, "add", "Ctrl+N");
        var add = new Command(Lang.Say("app.add"), () => ShowAdd(), "importFile");
        var off = new Command(Lang.Say("app.off"), () => WindowsPanel.ShutDown(this, manager, closing.Token), "shutDown");
        var windows = new Command(Lang.Say("app.windows"), ShowWindows, "laptop");
        developers = new Developers(this, manager);
        page = new ListPage(new Stack(answer, questions, list)) { Tools = new Ends(new Cluster(search, which), new Cluster(add.Button(Look.Quiet), install.Button(), new MenuButton(Lang.Say("app.more"), () => [off, windows]))) };
        start = new LinuxPage(page);
        var linux = systems = AddPage("Linux", () => start);
        linux.HelpSubject = "start";
        linux.Refresh = new Command(Lang.Say("app.refresh"), () => Read());
        linux.Commands.Add(install);
        linux.Commands.Add(add);
        linux.Commands.Add(off);
        linux.Commands.Add(windows);
        backups = new BackupsPage(this, manager);
        saved = AddPage(Lang.Say("saved.page"), () => backups.Page);
        saved.HelpSubject = "backup";
        saved.Refresh = new Command(Lang.Say("app.refresh"), () => Read());

        health = new HealthPage(this, manager, closing.Token);
        checks = AddPage(Lang.Say("health.page"), () => health.Page);
        checks.HelpSubject = "trouble";
        checks.Refresh = health.Now;
        ssh = new SshPage(this, manager, closing.Token);
        keys = AddPage("SSH", () => ssh.Page);
        keys.HelpSubject = "ssh";
        keys.Refresh = ssh.Now;
        start.Changed += OfferPages;

        Help = () => new HelpSubjects(app.Options.From);
        Command[] general =
        [
            new(Lang.Say("app.settings"), () => { Open(settings ??= Settings()); keysLine!.Detail = ssh.Known; }, "adjustments", "Ctrl+,"),
            new(Lang.Say("app.help"), () => ShowHelp(), "help", "F1")
        ];
        Header.SetCommands(general);
        foreach (var command in general) Commands.Add(command);

        void LookAgain() => Dispatcher.InvokeAsync(Read);
        manager.Changed += LookAgain;
        PageChanged += RenewPanel;
        Closed += (_, _) => manager.Changed -= LookAgain;
        StateChanged += (_, _) => isSeen = WindowState != WindowState.Minimized;
        manager.Watch(() => isSeen);
        Jobs.StateChanged += Draw;
        Closed += (_, _) => closing.Cancel();
        // A pressed message of Windows leads to its Linux, as soon as the list is there.
        leads = app.Destination;
        app.DestinationAsked += place => { leads = place; Lead(); };
        // The first answer comes before the window shows its first picture, or the window says that it is looking.
        answer.Run();
        _ = Read();
    }

    private void AddColumns()
    {
        list.AddColumn(Lang.Say("list.linux"), _ => new RecordTitle(), (cell, row) => (cell.Title, cell.Mark, cell.Detail) = (row.Linux.Name, row.Linux.Linux.IsDefault ? Lang.Say("list.default") : "", row.Linux.System)).SortBy(row => row.Linux.Name).Width = 1.6;
        list.AddColumn(Lang.Say("list.now"), row => new StateCell(new Command(Lang.Say("list.now"), async () =>
        {
            if (Find(row.Linux.Id) is not { } now) return;
            Choose(now);
            if (now.Now == RowNow.Running) await Stop(now); else await Starts(now, () => manager.Start(now.Target));
        })), (cell, row) =>
        {
            (cell.State.State, cell.State.SymbolName, cell.State.Label, cell.State.Detail) = States.Now(row.Linux);
            var job = Jobs.Find(row.Linux.WorkId);
            cell.State.Follow(job);
            cell.Show(row.Linux, job);
        }).Width = 1.9;
        var backup = list.AddColumn(Lang.Say("list.backup"), _ => new RowState(), (cell, row) =>
        {
            (cell.State, cell.SymbolName, cell.Label, cell.Detail) = States.Backup(row.Linux);
            cell.DetailState = row.Linux.Plan?.Cause is null ? State.Normal : State.Caution;
            cell.Visibility = row.Linux.IsMine ? Visibility.Visible : Visibility.Hidden;
        });
        backup.SortBy(row => row.Linux.Last?.Made ?? DateTime.MinValue).Width = 1.9;
        backup.HideBelow = 640;
        // The whole path, also a long one: it goes on in the next line after a backslash.
        var place = list.AddColumn(Lang.Say("list.place"), _ => new TextBlock { TextWrapping = TextWrapping.Wrap }, (cell, row) =>
        {
            cell.SetResourceReference(StyleProperty, "SmallText");
            cell.Text = row.Linux.Linux.Folder.Replace("\\", "\uFEFF\\\u200B");
            AutomationProperties.SetName(cell, row.Linux.Linux.Folder);
        });
        place.SortBy(row => row.Linux.Linux.Folder).Width = 2.6;
        place.HideBelow = 760;
        var size = list.AddNumber(Lang.Say("list.size"), row => Lang.Size(row.Linux.Bytes), muted: true).SortBy(row => row.Linux.Bytes);
        size.FitTo("999.9 GB");
        size.HideBelow = 760;
        // The signs stand at the same place in every row. A Linux that needs the person has the one button with words in their place.
        var act = list.AddColumn("", row => new ActCell(Act(row.Linux.Id),
            new Command(Lang.Say("do.backup.row", row.Linux.Name), () => { if (Find(row.Linux.Id) is { } now) { Choose(now); CloseFirst.BeginBackup(this, manager, now); } }, "backup"),
            new Command(Lang.Say("ssh.row", row.Linux.Name), () => Find(row.Linux.Id) is { } now ? ShowSsh(now) : Task.CompletedTask, "key")), (cell, row) =>
        {
            var command = Act(row.Linux.Id);
            (command.Words, command.IsHidden, command.Off) = (States.Act(row.Linux), !row.Linux.IsMine, WhyClosed(row.Linux));
            cell.Show(row.Linux, row.HasMain, row.Linux.Now == RowNow.Making ? WhyClosed(row.Linux) ?? Lang.Say("now.making") : null);
        });
        act.Key = "act";
        act.FitTo([.. States.Acts.Select(words => new Command(Lang.Say(words), () => { }).Button(Look.Main)), new StackPanel { Width = 118 }]);
        list.AddMenu(row => Lang.Say("row.more", row.Linux.Name), row => Menu(row.Linux));
    }

    private readonly SshPage ssh;
    private readonly AppPage keys;
    private SettingLine? keysLine;
    /// <summary>The keys of this Linux. It starts for them when it is stopped.</summary>
    internal Task ShowSsh(LinuxRow row)
    {
        Choose(row);
        Page = keys;
        return Starts(row, () => ssh.Open(row));
    }

    private LinuxRow? Find(string id) => pc?.Linux.FirstOrDefault(row => row.Id == id);

    /// <summary>What the person most likely wants from this Linux now. The words are in the row.</summary>
    internal Command Act(string id)
    {
        if (acts.TryGetValue(id, out var known)) return known;
        return acts[id] = new Command(States.Act(Find(id)!), async () =>
        {
            if (Find(id) is not { IsMine: true } row) return;
            Choose(row);
            if (row.Now == RowNow.DiskMissing) Open(new MissingPanel(this, manager, manager.Seek(row), pc!));
            else if (row.Now is RowNow.Broken or RowNow.OldKind) ShowCause(row);
            else if (row.Now == RowNow.DiskMoved) await Order(row, () => manager.UseDisk(row.Target, row.Found!));
            else await Starts(row, () => manager.Open(row.Target));
        }, "terminal");
    }
    private void ShowCause(LinuxRow row) => Open(new CausePanel(row, row.Cause!, () => Order(row, () => manager.Repair(row.Target, row.Cause!)), () => CloseFirst.GoBack(this, manager, row, row.Last!)));

    /// <summary>
    /// Something that needs this Linux to start. When it does not start the list says so by then, and the reason opens with what helps.
    /// An error of its own would say the same a second time, and it would still stand there after the repair.
    /// </summary>
    internal async Task Starts(LinuxRow linux, Func<Task> go)
    {
        try { await go(); }
        catch (Problem)
        {
            await Read();
            if (Find(linux.Id) is not { Now: RowNow.Broken or RowNow.OldKind } row) throw;
            Choose(row);
            ShowCause(row);
        }
    }

    /// <summary>Everything that can be done with one Linux. Whatever the person presses is about this one, so its row is the chosen one from then on.</summary>
    private IEnumerable<Command?> Menu(LinuxRow row)
    {
        Command Do(string words, Func<Task> go, string glyph, string keys = "") => new(Lang.Say(words, row.Name), () => { Choose(row); return go(); }, glyph, keys);
        Command Show(string words, Action go, string glyph) => Do(words, () => { go(); return Task.CompletedTask; }, glyph);
        Command Remove(string words, bool isDanger) => new(Lang.Say(words, row.Name), () => { Choose(row); return RemoveLinux.Start(this, manager, row); }, "delete", "Delete") { IsDanger = isDanger };

        // What starts this Linux can't work while it is kept closed, for example during its automatic backup. So it says why before the press, as Open does.
        Command Runs(Command command) { command.Off = WhyClosed(row); return command; }

        if (row.Now == RowNow.Making) return [];
        if (!row.IsMine) return [Remove("do.remove", true)];
        if (row.NeedsYou) return [Show("do.details", () => ShowDetails(row), "information"), null, Remove("missing.takeoff", false)];
        var first = Do("do.first", () => MakeFirst(row), "setDefault");
        first.IsHidden = row.Linux.IsDefault;
        var stop = row.Now == RowNow.Running ? Do("do.stop", () => Stop(row), "stop") : Do("do.start", () => Starts(row, () => manager.Start(row.Target)), "start");
        return
        [
            Show("do.details", () => ShowDetails(row), "information"),
            Runs(Do("do.files", () => Starts(row, () => manager.OpenFiles(row.Target)), "openFolder")),
            Runs(Show("do.openin", () => Open(new OpenInPanel(row, manager, (folder, shell) => Starts(row, () => manager.OpenIn(row.Target, folder, shell)))), "openTerminal")),
            Show("do.backup.note", () => CloseFirst.BeginBackup(this, manager, row, asksNote: true), "backup"),
            null,
            Show("do.rename", () => ShowRename(row), "edit"),
            Show("do.copy", () => ShowCopy(row), "clone"),
            Do("do.rebuild", () => ShowRebuild(row), "addComputer"),
            Show("do.move", () => ShowMove(row), "remap"),
            Do("do.check", () => ShowHealth(row), "inspect"),
            Runs(Do("do.tools", () => ShowTools(row), "code")),
            Runs(Do("do.names", () => ShowNames(row), "folder")),
            null, first, Runs(stop), Remove("do.remove", true)
        ];
    }

    internal void ShowDetails(LinuxRow row)
    {
        if (!Open(Details())) return;
        // The list marks the Linux whose details are open, also when a message of Windows led here.
        Choose(row);
        details!.Fill(row);
    }

    private LinuxPanel Details()
    {
        if (details is not null) return details;
        details = new LinuxPanel(this, manager);
        // Behind another page or a question they miss every look at the PC.
        details.IsVisibleChanged += (_, _) => { if (details.IsVisible) Dispatcher.InvokeAsync(RenewDetails); };
        return details;
    }

    /// <summary>The same Linux as the last look knows it. After going back it has another ID in Windows, and keeps its name and its folder.</summary>
    private LinuxRow? Again(LinuxRow known) => Find(known.Id) ?? pc?.Linux.FirstOrDefault(row => row.IsMine
        && row.Name.Equals(known.Name, StringComparison.OrdinalIgnoreCase) && row.Linux.Folder.Equals(known.Linux.Folder, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Open details stay with their own Linux, and the list marks the same one. When it is gone, for example because somebody removed it with wsl --unregister, they close and say so.
    /// They never become those of another one.
    /// </summary>
    private void RenewDetails()
    {
        if (pc is null || details is not { Of: { } known } panel || Panel != panel) return;
        if (Again(known) is { IsMine: true } its)
        {
            Choose(its);
            panel.Fill(its);
        }
        // While it goes back to a backup there is a moment in which Windows doesn't have it.
        else if (pc.Loose?.Any(work => work.Linux == known.Linux.Id) != true)
        {
            ClosePanel();
            Tell(Outcome.Information, Lang.Say("details.gone", known.Name));
        }
    }

    /// <summary>Everything that this window still waits for ends with it.</summary>
    internal CancellationToken Life => closing.Token;

    /// <summary>A line for whoever looks for the cause later.</summary>
    internal void Note(string line) => app.Data.Log(line);

    // A page that shows already is given along where it only has to be read again.

    internal Task<bool> ShowNames(LinuxRow row, NamesPanel? open = null)
    {
        var panel = open ?? new NamesPanel(this, manager, row);
        return panel.Ask(this, Asked.Linux(row), stop => Developers.Unless(manager.Names(row.Target, [], stop)), names => Fill(panel, row, names, []));
    }

    /// <param name="names">Null when Python is missing, which looks for these folders. A new Debian comes without it.</param>
    /// <param name="also">Folders that the person named.</param>
    internal void Fill(NamesPanel panel, LinuxRow row, IReadOnlyList<FolderName>? names, IReadOnlyList<string> also)
    {
        panel.Detail = names is null ? row.System : "";
        if (names is not null) panel.Fill(names, also);
        else developers.Missing(row, panel, "python", new Command(Lang.Say("do.names"), () => ShowNames(row), "folder"));
    }

    // ---- The panels of one Linux

    /// <summary>Start work and show it beside the list. Closing the panel stops nothing, the row goes on showing it.</summary>
    /// <param name="others">Leads to the other backups, for work that ends because its backup is damaged.</param>
    internal ShownJob Follow(IWork work, string detail = "", Command? next = null, Func<Task>? others = null, UIElement? besides = null)
    {
        var job = Work.Show(work, others);
        string id = work.Linux.ToString();
        job.Changed += () =>
        {
            // Only when it changes: a job tells its progress many times a second.
            bool closes = (job.IsActive || job.State == ShownState.Waiting) && Work.Closes(work);
            if (closes ? !closed.Add(id) : !closed.Remove(id)) return;
            foreach (var row in pc?.Linux.Where(row => row.Id == id || row.Work == work) ?? []) Act(row.Id).Off = WhyClosed(row);
            details?.Hold();
        };
        Jobs.Start(job);
        Open(new WorkPanel(work, job, manager.RestartPc, () => Discard(work, job), detail, next ?? Then(work), besides));
        return job;
    }

    /// <summary>What the person does with a Linux that was just made: choose the password that they asked for, or open it. Null when the work makes none.</summary>
    private Command? Then(IWork work)
    {
        if (work.Makes.Length == 0) return null;
        async Task<LinuxRow?> Its() => (await manager.Look(closing.Token)).Linux.FirstOrDefault(row => row.IsMine && row.Name == work.Makes);
        return work.AsksPassword
            ? new Command(Lang.Say("password.open", work.Makes), async () =>
            {
                if (await Its() is not { } made) return;
                await manager.ChoosePassword(made.Target, work.User);
                // It says whether there is a password now, and has the button for another try.
                await ShowAccess(made);
            }, "terminal")
            : new Command(Lang.Say("ready.open", work.Makes), async () => { if (await Its() is { } made) await manager.Open(made.Target); }, "terminal");
    }

    /// <summary>The same for work on a Linux that was perhaps worked on before. What an earlier stop or failure left behind goes first.</summary>
    internal async Task Order(LinuxRow row, Func<IWork> work)
    {
        await manager.TakeBack(row.Target);
        Follow(work(), row.System);
    }

    /// <summary>Work of which only its row is in sight. One that ended is begun again only when the person says so.</summary>
    private void ShowWork(IWork work)
    {
        if (Jobs.Find(work.Linux.ToString()) is { } job) Open(new WorkPanel(work, job, manager.RestartPc, () => Discard(work, job), next: Then(work)));
        else if (work.Now.Kind == "install") Install(work);
        else { job = Work.Show(work); Jobs.Add(job); Open(new WorkPanel(work, job, manager.RestartPc, () => Discard(work, job), next: Then(work))); }
    }

    /// <summary>The person doesn't want to go on with this work. What it kept for that goes, and its page with it.</summary>
    private async Task Discard(IWork work, ShownJob job)
    {
        await work.GiveUp(default);
        Jobs.Remove(job);
        if ((Panel as WorkPanel)?.Work == work) ClosePanel();
    }

    private void GoOn(IWork work)
    {
        if (work.Now.Kind == "install") { if (Jobs.Find(work.Linux.ToString()) is { } old) Jobs.Remove(old); Install(work); }
        else Follow(work);
    }

    private readonly HashSet<string> closed = [];

    /// <summary>Why WSL can't be shut down, updated or repaired now: work in this window needs it, or an automatic backup is being written. Null when nothing is in the way.</summary>
    internal string? WhyOccupied() => pc?.Linux.FirstOrDefault(row => row.Now == RowNow.Saving) is { } saving ? Lang.Say("windows.occupied.saves", saving.Name)
        : Jobs.Active.FirstOrDefault() is { } job ? Lang.Say("windows.occupied", job.Title) : null;
    /// <summary>The list was drawn again after a look.</summary>
    internal event Action? Drawn;

    /// <summary>Why this Linux can't be opened now. Null when it can.</summary>
    /// <summary>After going back another one stands in the row, and the work was ordered for the one before.</summary>
    internal string? WhyClosed(LinuxRow row) => row.Now == RowNow.Saving ? Lang.Say("problem.target-busy.saves", row.Name) : closed.Contains(row.Id) || row.Work is { } work && closed.Contains(work.Linux.ToString()) ? Lang.Say("act.busy", row.Name) : null;
    internal bool HasOthers(LinuxRow row) => pc!.Linux.Any(one => one.Id != row.Id && one.IsMine);
    internal string BackupFolder(LinuxRow row) => row.Plan?.Folder ?? pc!.Proposal.BackupFolder;

    internal void ShowPlan(LinuxRow row) => Open(new PlanPanel(pc!, row, manager.TellsWhenClosed, async (plan, tells) =>
    {
        await manager.SetPlan(row.Target, plan);
        if (tells) await manager.TellWhenClosed();
        ShowDetails(row with { Plan = plan });
    }));
    internal Task<bool> ShowRoom(LinuxRow row)
    {
        var panel = new RoomPanel(row);
        return panel.Ask(this, Asked.Linux(row), stop => manager.Room(row.Target, stop), room => panel.Fill(room, clean => CloseFirst.Quiet(this, manager, row, "room", use => manager.Shrink(row.Target, clean, use))));
    }
    internal Task<bool> ShowUpdates(LinuxRow row)
    {
        var panel = new UpdatesPanel(row);
        return panel.Ask(this, Asked.Linux(row), stop => manager.Updates(row.Target, stop), waiting => panel.Fill(waiting, () => { Follow(manager.Update(row.Target), row.System); return Task.CompletedTask; }));
    }
    internal Task<bool> ShowAccess(LinuxRow row, AccessPanel? open = null)
    {
        var panel = open ?? new AccessPanel(this, manager, row);
        return panel.Ask(this, Asked.Linux(row), stop => manager.Access(row.Target, stop), panel.Fill);
    }
    /// <param name="row">Null when the Linux of this backup is gone. Its files then go to Windows.</param>
    internal Task<bool> ShowFiles(LinuxRow? row, Saved backup)
    {
        var panel = new FilesPanel(row, backup);
        return panel.Ask(this, Asked.Backup, stop => manager.FilesIn(backup, stop), files => panel.Fill(files, (paths, folder, intoLinux) =>
        {
            var into = intoLinux ? row : null;
            var work = into is null ? manager.TakeOut(backup, paths, folder) : manager.PutBack(into.Target, backup, paths, folder);
            Follow(work, backup.System, new Command(Lang.Say("files.open"), () => { if (into is not null) return manager.OpenFiles(into.Target, work.Folder); ShowFolder(folder); return Task.CompletedTask; }, "openFolder"), Others(row));
            return Task.CompletedTask;
        }));
    }
    /// <summary>To the other backups: those of this Linux, or all of them when it is gone.</summary>
    internal Func<Task> Others(LinuxRow? row) => () => { if (row is null) Page = saved; else ShowDetails(Find(row.Id) ?? row); return Task.CompletedTask; };
    internal void ShowBeside(LinuxRow? row, Saved backup) => Open(new SecondPanel(pc!, backup, row, (name, folder) => { Follow(manager.Beside(backup, name, folder), backup.System, others: Others(row)); return Task.CompletedTask; }));
    internal void ShowBackup(Saved backup) => Open(new BackupPanel(this, manager, backups.Of(backup.File) ?? backup));
    /// <summary>The Linux of this name that belongs to the person. Null when it is gone.</summary>
    internal LinuxRow? Named(string name) => pc?.Linux.FirstOrDefault(row => row.IsMine && row.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    internal string KeptOf(string linux) => backups.Kept(linux);
    internal int GoodBackups(string linux) => backups.Good(linux);
    internal void Removed(Saved backup) { if (Panel is BackupPanel panel && panel.Backup.File == backup.File) ClosePanel(); }

    private void ShowCopy(LinuxRow row) => Open(new SecondPanel(pc!, row, (name, folder, keepsRights) => CloseFirst.Quiet(this, manager, row, "copy", use => manager.Copy(row.Target, name, folder, use, keepsRights))));
    private void ShowRename(LinuxRow row) => Open(new RenamePanel(pc!, row, backups.Good(row.Name), name => CloseFirst.Quiet(this, manager, row, "rename", use => manager.Rename(row.Target, name, use))));
    private void ShowMove(LinuxRow row) => Open(new MovePanel(pc!, row, (folder, keepsRights) => CloseFirst.Quiet(this, manager, row, "move", use => manager.Move(row.Target, folder, use, keepsRights))));
    internal Task ShowTools(LinuxRow row) => developers.Show(row);
    private Task<bool> ShowRebuild(LinuxRow row)
    {
        var panel = new RebuildPanel(row);
        return panel.Ask(this, Asked.Linux(row), stop => manager.DataOf(row.Target, stop), data => panel.Fill(pc!, data, Download, (wish, chosen) => CloseFirst.Quiet(this, manager, row, "rebuild", use => manager.Rebuild(row.Target, wish, chosen, use))));
    }

    private Task ShowHealth(LinuxRow row)
    {
        Page = checks;
        return health.Check(row);
    }
    private Task ShowLost()
    {
        ClosePanel();
        Page = checks;
        return health.LookForDisks();
    }

    /// <param name="file">What the person chose. It stands on top.</param>
    internal Task<bool> ShowAdd(string file = "", AddPanel? open = null)
    {
        var panel = open ?? new AddPanel();
        return panel.Ask(this, Asked.Drives, async stop => (Others: await manager.Others(stop), Chosen: file.Length > 0 ? await manager.Recognise(file, stop) : null), found => panel.Fill(pc!, found.Others, found.Chosen,
            async (one, name, asCopy, folder) => { if (asCopy && one.IsDisk && await manager.IsInUse(one.File) && !await CloseForCopy(one)) return; Follow(manager.Add(one, name, asCopy, folder), one.System, others: () => ShowAdd()); },
            () => Pick.File("linux", Files) is { } chosen ? ShowAdd(chosen, panel) : Task.CompletedTask, ShowLost));
    }
    /// <summary>A disk in use can't be copied whole. Shutting WSL down frees it, and the person sees before what ends.</summary>
    private async Task<bool> CloseForCopy(FoundLinux one)
    {
        var ends = await manager.Ends(closing.Token);
        var busy = ends.Where(ending => !ending.Use.IsFree).ToArray();
        if (!await Ask(new ConfirmPanel(Lang.Say("busy.ask", one.Name), Lang.Say("busy.go"), Lang.Say("busy.why", one.File), danger: busy.Length > 0).With(new Stack([.. busy.Length > 0 ? [Words.Section(Lang.Say("close.title")), Words.Small(Lang.Say("close.lost")), .. busy.Select(WindowsPanel.Line)] : (UIElement[])[], new PanelLine("play", Lang.Say("busy.after"), Lang.Say("busy.after.why"))])))) return false;
        await manager.ShutDown(ends);
        return true;
    }
    internal Task<bool> ShowWslSettings()
    {
        var panel = new WslSettingsPanel();
        return panel.Ask(this, Asked.Windows, manager.WslSettings, now => panel.Fill(this, manager, now));
    }
    internal Task<bool> ShowSettingsOf(LinuxRow row)
    {
        var panel = new LinuxSettingsPanel(row);
        return panel.Ask(this, Asked.Linux(row), stop => manager.SettingsOf(row.Target, stop), now => panel.Fill(this, manager, now));
    }
    internal Task<bool> ShowReleases(SidePanel from, WindowsPart part)
    {
        var panel = new ReleasesPanel(from);
        return panel.Ask(this, Asked.Windows, manager.WslReleases, all => panel.Fill(this, manager, part, all));
    }
    internal Task<bool> ShowNeeds(SidePanel? from = null)
    {
        var panel = new NeedsPanel(from);
        return panel.Ask(this, Asked.Windows, manager.Needs, all => panel.Fill(this, manager, all));
    }
    internal void ShowTry(Saved backup)
    {
        long needs = (Named(backup.Linux)?.Bytes ?? backup.Bytes * 3) + (1L << 30);
        string drive = pc!.Drives.MaxBy(one => one.Free)!.Name;
        Open(new TryPanel(backup, drive + @"\Linux", needs, folder => { Follow(manager.Try(backup, folder), backup.System, new Command(Lang.Say("saved.details"), () => ShowBackup(backup), "information")); return Task.CompletedTask; }));
    }
    internal Task<bool> ShowWindows()
    {
        var panel = new WindowsPanel();
        return panel.Ask(this, Asked.Windows, manager.Windows, part => panel.Fill(this, manager, part));
    }
    internal Task<bool> ShowRepair(SidePanel? from = null)
    {
        var panel = new RepairPanel { Previous = from };
        return panel.Ask(this, Asked.Windows, manager.Ends, ends => panel.Fill(this, manager, ends));
    }
    internal Task<bool> ShowNetwork()
    {
        var panel = new NetworkPanel();
        return panel.Ask(this, Asked.Windows, manager.Ends, ends => panel.Fill(this, manager, ends));
    }
    internal Task ChooseDisk(LinuxRow row)
    {
        if (Pick.File("linux", new FileKind(Lang.Say("kind.disk"), ".vhdx")) is { } file) return Order(row, () => manager.UseDisk(row.Target, new FoundDisk(file, 0, default, "", DiskMatch.Perhaps)));
        return Task.CompletedTask;
    }

    private static FileKind Files => new(Lang.Say("kind.any"), ".vhdx", ".gz", ".tar", ".xz", ".zst", ".wsl");
    internal static void ShowFolder(string folder) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });

    private async Task MakeFirst(LinuxRow row)
    {
        var before = pc!.Linux.FirstOrDefault(one => one.Linux.IsDefault);
        await manager.MakeFirst(row.Target);
        Tell(Outcome.Verified, Lang.Say("first.done", row.Name), before is null ? null : new Command(Lang.Say("do.undo"), () => manager.MakeFirst(before.Target)));
    }

    private async Task Stop(LinuxRow row)
    {
        var use = await manager.Uses(row.Target, closing.Token);
        if (use.IsFree || await Ask(new ConfirmPanel(Lang.Say("stop.ask", row.Name), Lang.Say("stop.close"), Lang.Say("stop.closes")).With(CloseFirst.Lines(row.Name, use)))) await manager.Stop(row.Target, use);
    }

    private void Choose(LinuxRow row)
    {
        if (chosen == row.Id) return;
        chosen = row.Id;
        Draw();
        list.ChosenId = chosen;
    }

    /// <summary>One look at a time. What changes meanwhile needs another one, so an old answer never comes after a newer one.</summary>
    private Task Read()
    {
        if (reading is not { IsCompleted: false }) return reading = Looks();
        again = true;
        return reading;
        async Task Looks() { do { again = false; await LookOnce(); } while (again && !closing.IsCancellationRequested); }
    }

    /// <summary>The panel beside the page shows what was so when it opened. The shell keeps the one of another page aside, so this runs again when its page comes back.</summary>
    private void RenewPanel()
    {
        if (pc is null) return;
        if (Panel is BackupPanel shows && backups.Of(shows.Backup.File) is { } fresh) shows.Fill(fresh);
        RenewDetails();
        // It says that it notices the disk by itself.
        if (Panel is not MissingPanel lost) return;
        var its = Find(lost.Of);
        if (its is not { Now: RowNow.DiskMissing }) ClosePanel();
        else if (!lost.Holds(its, pc)) Open(new MissingPanel(this, manager, its, pc));
        if (its is { Now: RowNow.Ready or RowNow.Running or RowNow.Saving }) Tell(Outcome.Verified, Lang.Say("missing.back", its.Name));
    }

    private async Task LookOnce()
    {
        IReadOnlyList<Saved> all;
        try { (pc, all) = (await manager.Look(closing.Token), await manager.AllBackups(closing.Token)); }
        catch (OperationCanceledException) { return; }
        catch (Problem problem)
        {
            // What was seen before may be wrong by now, so nothing of it stays. A form or an installation keeps its place.
            if (start.First is null || start.First == failed)
                start.First = failed = new EmptyPage("warning", Lang.Say("list.unread"), Lang.Say("list.unread.why"), new Command(Lang.Say("app.refresh"), Read, "refresh").Button(Look.Main)) { Details = problem.Detail };
            return;
        }
        if (start.First == failed) start.First = failed = null;
        int damaged = backups.Fill(all);
        saved.Count = damaged > 0 ? damaged.ToString(Lang.Culture) : "";
        int wrong = health.Fill(pc);
        ssh.Fill(pc);
        checks.Count = wrong > 0 ? wrong.ToString(Lang.Culture) : "";
        RenewPanel();
        if ((chosen.Length == 0 || Find(chosen) is null) && !(Panel is LinuxPanel { Of.Id: var open } && open == chosen)) chosen = (Sorted().FirstOrDefault(row => row.NeedsYou) ?? pc.Linux.Where(row => row.IsMine).MaxBy(row => row.Used))?.Id ?? "";
        Draw();
        list.ChosenId = chosen;
        // What stood in the way is gone, so its page makes room for the form.
        if (start.First is not null && start.First == blocked && pc.Proposal.Blocked.Length == 0) start.First = null;
        // A form that is open keeps what was typed. It only goes when a Linux came from somewhere else.
        if (start.First is null) Begin();
        else if (start.First == form && !pc.IsEmpty) start.First = null;
        OfferPages();
        Lead();
        if (hasBegun) return;
        hasBegun = true;
        if (manager.LooksForNewer) _ = TellNewer();
        // The person said yes to these before Windows restarted.
        foreach (var work in manager.Unfinished().Where(work => work.GoesOn && work != installs)) GoOn(work);
    }

    private string leads = "";
    private void Lead()
    {
        if (pc is null || !leads.StartsWith(Answers.Place, StringComparison.Ordinal)) return;
        string id = leads[Answers.Place.Length..];
        leads = "";
        if (pc.Linux.FirstOrDefault(row => row.IsMine && row.Linux.Id.ToString() == id) is not { } linux) return;
        Page = systems;
        ShowDetails(linux);
    }

    /// <summary>One task at a time: before the first Linux there is nothing to choose between, so the other pages wait. While another one is installed, they stay.</summary>
    private void OfferPages()
    {
        bool waits = start.First is not null && pc?.IsEmpty != false;
        if (waits) Page = systems;
        saved.IsHidden = checks.IsHidden = keys.IsHidden = waits;
    }

    /// <summary>The person thinks that it is on now. When it isn't, they hear that somebody looked.</summary>
    private async Task CheckAgain()
    {
        await Read();
        if (start.First is not null && start.First == blocked) Tell(Outcome.Warning, Lang.Say("blocked.still"));
    }

    private Task<long> Download(Distro system, string release) => manager.Download(system, release, closing.Token);

    /// <summary>A PC without a Linux has one task. An installation that was cut off goes on in the same place.</summary>
    private void Begin()
    {
        if (!pc!.IsEmpty) return;
        if (manager.Unfinished().FirstOrDefault(work => work.Now.Kind == "install") is { } work) Install(work);
        // Another one is being made, and its row shows it.
        else if (pc.Linux.Count > 0) return;
        else if (pc.Proposal.Blocked.Length > 0) start.First = form = blocked = FirstPages.Blocked(pc.Proposal.Blocked, CheckAgain);
        else _ = Fresh(isAsked: false);
    }

    /// <summary>The form for the first Linux, or everything that was found from before.</summary>
    /// <param name="isAsked">The person wants a new one, although others were found.</param>
    private async Task Fresh(bool isAsked)
    {
        IReadOnlyList<FoundLinux> found = [];
        EmptyPage? waits = null;
        // What can't be searched is not offered. The form for a new one comes in any case, because nothing else is on the page.
        try
        {
            if (!isAsked)
            {
                var search = manager.Others(closing.Token);
                // A slow drive takes some seconds, and an empty list would say that nothing is there.
                if (await Task.WhenAny(search, Task.Delay(AskedPanel.Blink, closing.Token)) != search && start.First is null && pc!.IsEmpty)
                {
                    start.First = form = waits = new EmptyPage("search", systems.Name, Lang.Say("asked.drives.why")) { IsRunning = true };
                    // A screen reader says a heading that changes, not one that is new.
                    waits.Title = Lang.Say("asked.drives");
                }
                found = await search;
            }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception error) when (error is Problem or IOException or UnauthorizedAccessException) { app.Data.Log("The search for an earlier Linux ended with a problem: " + error); }
        if (start.First != waits && !isAsked) return;
        start.First = form = found.Count > 0
            ? FirstPages.Found(found, all => { start.First = null; foreach (var one in all) Follow(manager.Add(one, one.Name, one.IsOnlyCopied), one.System); }, () => Fresh(isAsked: true))
            : new NewLinux(pc!, Download, wish => Install(manager.Install(wish)), () => ShowAdd()).Page();
    }

    private void Install(IWork work)
    {
        installs = work;
        Page = systems;
        void Ready() => start.First = InstallPage.Ready(this, work, pc!.Proposal.BackupFolder, manager, () => start.First = null);
        async Task<bool> Password() => (await manager.Look(closing.Token)).Linux.FirstOrDefault(row => row.Name == work.Now.Name) is { } made && await manager.ChoosePassword(made.Target, work.User);
        var place = InstallPage.Make(this, work, pc!.IsEmpty, () => { if (work.AsksPassword) start.First = FirstPages.Password(work.Now.Name, work.User, Password, Ready); else Ready(); },
            () => start.First = FirstPages.Restart(work.Now.Name, manager.OpensAgain, manager.RestartPc, () => Close()), async job =>
        {
            Jobs.Remove(job);
            start.First = null;
            await Read();
        });
        start.First = place.Page;
        if (place.Job.State == ShownState.Waiting) Jobs.Start(place.Job);
        else Jobs.Add(place.Job);
    }

    // What needs the person stands first, then the ones that were used last.
    private IEnumerable<LinuxRow> Sorted() => pc!.Linux.OrderByDescending(row => row.NeedsYou).ThenByDescending(row => row.IsMine).ThenBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase);

    private void Draw()
    {
        if (pc is null) return;
        list.SetItems(Sorted().Where(row => search.Finds(row.Name, row.System) && (!which.IsFiltering || which.Filters[1].IsOn == (row.Now == RowNow.Running))).Select(row => new Row(row, row.Id == chosen)));
        which.Refresh();
        page.Foot = string.Join("     ", pc.Drives.Select(drive => Lang.Say("list.free", drive.Name, Lang.Size(drive.Free))));
        if (pc.Linux.Count > 0) Answers.Fill(answer, pc);
        if (Answers.Cut(pc, work => (Panel as WorkPanel)?.Work == work || start.First is not null && installs == work) is { } cut) Ask(cut);
        else Ask(Answers.Question(pc));
        if (details is { Of: { } known } panel && Panel == panel && Again(known) is { IsMine: true } shown) panel.Fill(shown);
        Drawn?.Invoke();
    }

    /// <summary>One question at a time. The same one stays as it is, so that it isn't read out again with every look.</summary>
    private void Ask(string which, Func<Notice>? make)
    {
        if (asks == which) return;
        asks = which;
        if (question is not null) questions.Remove(question);
        question = make?.Invoke();
        if (question is not null) questions.Add(question);
    }

    private void Ask(IWork cut) => Ask($"{cut.Linux} {cut.Now.State} {cut.Now.ProblemCode}", () => Answers.Ask(cut, new Command(Lang.Say("answer.goon"), () => GoOn(cut)),
        cut.Now.CanGiveUp && cut.Now.Kind != "install" ? new Command(Lang.Say("answer.leave"), () => cut.GiveUp(default)) : null));

    private void Ask(LinuxRow? row) => Ask(row is null ? "" : row.Id + row.Asks, row is null ? null : () => Answers.Ask(row,
            Answers.IsAboutPlan(row) ? new Command(Lang.Say("answer.plan"), () => { Choose(row); ShowPlan(row); }, "calendar")
                : new Command(Lang.Say("answer.backup", row.Name), () => { Choose(row); CloseFirst.BeginBackup(this, manager, row); }, "backup"),
            new Command(Lang.Say("answer.leave"), () => manager.LeaveBackup(row.Target))));

    /// <summary>The switch for all Linux systems. It is not one of this app but of WSL, so the scripts and other programs show the same.</summary>
    private SettingLine Runs()
    {
        // A file that this app can't read or may not change: the line says why, and the switch goes back.
        bool? Now() { try { return manager.KeepsRunning(); } catch (Problem) { return null; } }
        SettingLine line = null!;
        line = SettingLine.Switch("play", Lang.Say("settings.runs"), Lang.Say("settings.runs.why"), () => Now() == true, async on =>
        {
            try { await manager.KeepRunning(on); }
            catch (Problem problem) { throw new WorkFailed(problem, Problems.Say(problem)); }
        });
        line.Later = Lang.Say("settings.runs.later");
        line.IsByHand = Now() is null;
        line.Changed += () => line.IsByHand = Now() is null;
        return line;
    }

    /// <summary>Where a backup goes that has no folder of its own.</summary>
    private SettingLine Backups()
    {
        string Words() => Lang.Say("settings.backups.why", pc?.Proposal.BackupFolder ?? "");
        SettingLine line = null!;
        return line = new SettingLine("backup", Lang.Say("settings.backups"), Words(), new Command(Lang.Say("settings.backups.go"), async () =>
        {
            if (Pick.Folder("backups", Lang.Say("settings.backups"), pc?.Proposal.BackupFolder ?? "") is not { } folder) return;
            await manager.SetBackupFolder(folder);
            await Read();
            line.Detail = Words();
        }).Button());
    }

    /// <summary>Where a new Linux goes. Without a choice the app proposes a folder each time, because the room on the drives changes.</summary>
    private SettingLine NewFolder()
    {
        string Words() => Lang.Say(pc?.Proposal.IsChosen == true ? "settings.new.chosen" : "settings.new.why", pc?.Proposal.Folder ?? "");
        SettingLine line = null!;
        async Task Set(string? folder)
        {
            await manager.SetNewFolder(folder);
            await Read();
            Draw();
        }
        Command free = null!;
        free = new Command(Lang.Say("settings.new.free"), () => Set(null));
        void Draw() => (line.Detail, free.IsHidden) = (Words(), pc?.Proposal.IsChosen != true);
        line = new SettingLine("newFolder", Lang.Say("settings.new"), Words(), new Cluster(free.Button(Look.Quiet), new Command(Lang.Say("settings.backups.go"),
            () => Pick.Folder("linux", Lang.Say("settings.new"), pc?.Proposal.Folder ?? "") is { } folder ? Set(folder) : Task.CompletedTask).Button()));
        Draw();
        return line;
    }

    /// <summary>The one question that the app asks by itself, and only when the person turned it on. It says no fact about the PC.</summary>
    private async Task TellNewer()
    {
        try
        {
            if (await manager.NewestApp(closing.Token) is not { IsNewer: true } newer) return;
            Notice line = null!;
            line = new Notice
            {
                Outcome = Outcome.Information, Message = Lang.Say("newer.is", newer.Version, Manager.Version),
                Action = new Command(Lang.Say("newer.see"), () => Outside.Web(Published + "/releases"), "open").Button(), OtherAction = new Command(Lang.Say("newer.later"), () => questions.Remove(line)).Button(Look.Quiet)
            };
            questions.Add(line);
        }
        catch (Exception error) when (error is Problem or OperationCanceledException) { }
    }

    private SettingLine[] Terminal()
    {
        var which = SettingLine.Choose("terminal", Lang.Say("settings.shell"), Lang.Say("settings.shell.why"), () => manager.Shell, value => manager.Shell = value, "terminal", ("terminal", "Windows Terminal"), ("powershell", "PowerShell"));
        return manager.HasPowerShell ? [which] : [which, new SettingLine("download", Lang.Say("settings.powershell"), Lang.Say("settings.powershell.why"), new Command(Lang.Say("settings.powershell.go"), () => manager.GetPowerShell()).Button())];
    }

    private const string Published = "https://github.com/24vlh/wsl-manager";

    /// <summary>Nothing of this happens by itself. Each button asks or opens one thing, when the person presses it.</summary>
    private SettingLine[] Publisher()
    {
        SettingLine Web(string glyph, string title, string address) => new(glyph, Lang.Say(title), Lang.Say(title + ".why"), new Command(Lang.Say("settings.web"), () => Outside.Web(address), "open").Button());
        SettingLine look = null!;
        look = new SettingLine("search", Lang.Say("settings.newest"), Lang.Say("settings.newest.why", Manager.Version), new Command(Lang.Say("settings.newest.go"), async () =>
            look.Detail = await manager.NewestApp(closing.Token) switch
            {
                null => Lang.Say("settings.newest.none", Manager.Version),
                { IsNewer: true } newer => Lang.Say("settings.newest.newer", newer.Version, Manager.Version),
                _ => Lang.Say("settings.newest.same", Manager.Version)
            }).Button());
        return
        [
            look, SettingLine.Switch("notifications", Lang.Say("settings.tellnew"), Lang.Say("settings.tellnew.why"), () => manager.LooksForNewer, on => manager.LooksForNewer = on), Web("download", "settings.releases", Published + "/releases"),
            Web("contents", "settings.manual", Published + "#readme"),
            Web("message", "settings.issue", Published + "/issues")
        ];
    }

    /// <summary>A file for whoever helps: beside the versions the state of each Linux and what went wrong last, as facts and never with the content of a file.</summary>
    private SupportFile Support()
    {
        var file = new SupportFile(app);
        file.Add("linux.txt", () => string.Join("\n", pc?.Linux.Select(row => string.Join(", ", new[]
        {
            row.System.Length > 0 ? $"{row.Name}: {row.System}" : row.Name, string.Concat(row.Now.ToString().Select((sign, at) => at > 0 && char.IsUpper(sign) ? " " + char.ToLowerInvariant(sign) : sign.ToString())), FormattableString.Invariant($"{row.Bytes / 1e9:0.0} GB in {row.Linux.Folder}"),
            row.Last is { } last ? $"last backup {last.Made:yyyy-MM-dd HH:mm}" : "no backup", row.Plan is { } plan ? $"automatic to {plan.Folder}, {plan.Day?.ToString() ?? "daily"}, {plan.Keep} stay{(plan.Cause is { } late ? ", failed: " + late.Code : "")}" : "",
            row.Cause is { } cause ? $"problem: {cause.Code} {cause.Detail}" : ""
        }.Where(fact => fact.Length > 0))) ?? []));
        return file;
    }

    private SidePanel Settings() => new()
    {
        Title = Lang.Say("app.settings"),
        Body = new SettingsPage(app)
            .Add(Lang.Say("settings.screen"), SettingsPage.Look(app), SettingsPage.Accent(app), SettingsPage.TextSize(app), SettingsPage.Compact(app), SettingsPage.LanguageChoice(app))
            .Add("SSH", keysLine = new SettingLine("key", Lang.Say("ssh.keys.list"), ssh.Known, new Command(Lang.Say("ssh.manage"), () => { Page = keys; ClosePanel(); }).Button()))
            .Add(Lang.Say("settings.linux"), [new SettingLine("laptop", Lang.Say("windows.title"), Lang.Say("settings.update.why"), new Command(Lang.Say("settings.update"), ShowWindows).Button()), new SettingLine("memory", Lang.Say("settings.wslconf"), Lang.Say("settings.wslconf.why"), new Command(Lang.Say("settings.wslconf.go"), ShowWslSettings).Button()), Runs(), .. Terminal(), NewFolder(), Backups(), SettingsPage.Messages(app, Lang.Say("settings.tells"))])
            .Add(Lang.Say("settings.app"), [.. Publisher(), new SettingLine("report", Lang.Say("settings.report"), Lang.Say("settings.report.why"), new Command(Lang.Say("settings.report.go"), () => { Support().Open(this); }).Button()),
                SettingsPage.Kept(app), SettingsPage.About(app)])
    };
}
