using System.IO;
using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>Every backup in one list, also those of a Linux that is gone and those on a drive that is away. A panel beside it says what can be done with one.</summary>
internal sealed class BackupsPage
{
    private readonly MainWindow window;
    private readonly IManager manager;
    private readonly RecordList<Saved> list = new(Lang.Say("saved.list"), one => one.File, one => one.Linux + " " + States.When(one.Made));
    private readonly SearchField search = new(Lang.Say("saved.search"));
    private readonly ListPage page;
    private IReadOnlyList<Saved> all = [];

    public BackupsPage(MainWindow window, IManager manager)
    {
        (this.window, this.manager) = (window, manager);
        list.AddColumn(Lang.Say("saved.of"), _ => new RecordTitle(), (cell, one) => (cell.Title, cell.Mark, cell.Detail) = (one.Linux, one.IsDisk ? Lang.Say("saved.disk") : "", one.System)).SortBy(one => one.Linux).Width = 1.6;
        list.AddColumn(Lang.Say("saved.made"), _ => new RecordTitle(), (cell, one) => (cell.Title, cell.Detail) = (States.When(one.Made), one.Remark)).SortBy(one => one.Made).Width = 2.2;
        var state = list.AddColumn(Lang.Say("saved.state"), _ => new RowState(), (cell, one) =>
        {
            (cell.State, cell.SymbolName, cell.Label, cell.Detail) = States.Proven(one);
            cell.Follow(window.Jobs.Find(one.Id.ToString()));
        });
        state.Width = 2.2;
        // Which one is damaged or away has to be seen before one is chosen, so it goes below the row and not away.
        state.StackBelow = 560;
        var size = list.AddNumber(Lang.Say("list.size"), one => Lang.Say("list.size.words", States.Drive(one.File), Lang.Size(one.Bytes)), muted: true).SortBy(one => one.Bytes);
        size.FitTo("W: 999.9 GB");
        size.HideBelow = 760;
        list.AddMenu(one => Lang.Say("row.more", one.Linux), Menu);
        list.Chosen += one => window.ShowBackup(one);
        list.Empty = new EmptyPage("search", Lang.Say("saved.notfound"));
        search.TextChanged += (_, _) => Draw();
        Folder = new Command(Lang.Say("saved.folder"), LookIn, "folder");
        var drives = new Command(Lang.Say("saved.drives"), Find, "search");
        page = new ListPage(list) { Tools = new Ends(search, new Cluster(drives.Button(Look.Quiet), Folder.Button())) };
    }

    public UIElement Page => page;
    public Command Folder { get; }

    public Saved? Of(string file) => all.FirstOrDefault(one => one.File == file);
    /// <summary>The good ones of one Linux.</summary>
    public int Good(string linux) => all.Count(one => one.Linux.Equals(linux, StringComparison.OrdinalIgnoreCase) && one.Problem.Length == 0);

    /// <summary>What a person can see of some backups. When it is the same as before, nothing has to be drawn again.</summary>
    public static string Seen(IEnumerable<Saved> some) => string.Join('\n', some.Select(one => $"{one.File}\t{one.Made:s}\t{one.Bytes}\t{one.Remark}\t{one.Problem}\t{one.IsAway}\t{one.Checked:s}\t{one.Proof}\t{one.IsForeign}"));
    public string Kept(string linux) => Seen(all.Where(one => one.Linux.Equals(linux, StringComparison.OrdinalIgnoreCase)));

    /// <returns>How many are damaged, for the name of the page.</returns>
    public int Fill(IReadOnlyList<Saved> now)
    {
        all = [.. now.OrderByDescending(one => one.Made)];
        Draw();
        return all.Count(one => one.Problem.Length > 0 && !one.IsAway);
    }

    private void Draw()
    {
        list.SetItems(all.Where(one => search.Finds(one.Linux, one.System, one.Remark, States.When(one.Made), one.File)));
        if (all.Count == 0) page.Show(ListState.Empty, Lang.Say("saved.empty"), Folder);
        else page.Show(ListState.Ready);
        page.Foot = all.Count == 0 ? "" : Lang.Count("saved.foot", all.Count, Lang.Size(all.Sum(one => one.Bytes)));
    }

    private IEnumerable<Command?> Menu(Saved one) => [new(Lang.Say("saved.details"), () => window.ShowBackup(one), "information"), .. BackupPanel.Ways(window, manager, one)];

    private async Task LookIn()
    {
        if (Pick.Folder("backups", Lang.Say("saved.folder.title")) is { } folder) await LookIn(folder);
    }

    internal async Task LookIn(string folder)
    {
        int count = -1;
        await Problems.Try(async () => count = await manager.LookIn(folder));
        if (count >= 0) window.Tell(count > 0 ? Outcome.Verified : Outcome.Information, count > 0 ? Lang.Count("saved.folder.found", count, folder) : Lang.Say("saved.folder.none", folder));
    }

    private async Task Find()
    {
        int count = await manager.FindBackups(default);
        window.Tell(count > 0 ? Outcome.Verified : Outcome.Information, count > 0 ? Lang.Count("saved.drives.found", count) : Lang.Say("saved.drives.none"));
    }
}

/// <summary>One backup: what is known about it, how to use it, and how to check, describe, keep or remove it.</summary>
internal sealed class BackupPanel : SidePanel
{
    private readonly MainWindow window;
    private readonly IManager manager;
    private readonly RowState state = new();
    public Saved Backup { get; private set; }

    public BackupPanel(MainWindow window, IManager manager, Saved backup)
    {
        (this.window, this.manager, Backup) = (window, manager, backup);
        Status = state;
        Fill(backup);
    }

    /// <summary>What is known now. The page stays as it is while nothing changed, so that nobody loses their place.</summary>
    public void Fill(Saved now)
    {
        if (Body is not null && now with { Without = null } == Backup with { Without = null }) return;
        Backup = now;
        (Title, Detail) = (now.Linux, Named(now));
        (state.State, state.SymbolName, state.Label, state.Detail) = States.Proven(now);
        var row = window.Named(now.Linux);
        string? away = now.IsAway ? Lang.Say("details.away.why", States.Drive(now.File)) : null;
        LineButton Line(Command command, string detail) { command.Off = away ?? command.Off; return new LineButton(command, detail); }
        // Nothing comes out of a damaged one. A new check can say that it is good after all, for example after a drive with a loose cable.
        LineButton Use(Command command, string detail) { command.Off = now.Problem == Problem.BackupDamaged ? Lang.Say("problem.backup-damaged") : null; return Line(command, detail); }

        List<UIElement> lines = [];
        if (States.Trust(now) is { } word) lines.Add(word);
        lines.Add(Words.Section(Lang.Say("saved.use")));
        if (!now.IsDisk && row is not null) lines.Add(Use(new Command(Lang.Say("details.back"), () => CloseFirst.GoBack(window, manager, row, now), "restore"), Lang.Say("saved.back.why", now.Linux)));
        if (!now.IsDisk) lines.Add(Use(new Command(Lang.Say("details.takeout"), () => window.ShowFiles(row, now), "exportFile"), Lang.Say("saved.takeout.why")));
        lines.Add(Use(new Command(Lang.Say(row is null ? "saved.again" : "details.beside"), () => window.ShowBeside(row, now), "clone"), Lang.Say(row is null ? "saved.again.why" : "saved.beside.why", now.Linux)));
        lines.Add(Words.Section(Lang.Say("saved.keep")));
        lines.Add(Line(Check(window, manager, now), Lang.Say(now.Proof == Proof.None ? "saved.check.none" : "saved.check.why", Lang.Size(now.Bytes))));
        if (!now.IsDisk && now.Problem.Length == 0) lines.Add(Line(new Command(Lang.Say("try.open"), () => window.ShowTry(now), "testAccess"), Lang.Say("try.open.why")));
        lines.Add(Line(Note(window, manager, now), now.Remark.Length > 0 ? now.Remark : Lang.Say("saved.note.none")));
        lines.Add(Line(Save(window, manager, now), Lang.Say("saved.save.why")));
        lines.Add(Line(Show(manager, now), now.File));
        if (now.Without is { Count: > 0 } without) lines.Add(new PanelLine("physicalDrive", Lang.Say("save.without", string.Join(", ", without)), Lang.Say("save.without.why")) { State = State.Caution });
        Body = new Stack([.. lines]);
        var remove = Remove(window, manager, now);
        remove.Off = away;
        SetButtons(remove.Button());
    }

    /// <summary>"Backup of 24 December at 20:00, Ubuntu 24.04", as it stands under the name.</summary>
    public static string Named(Saved one) => one.System.Length > 0 ? Lang.Say("saved.named", Lang.When(one.Made), one.System) : Lang.Say("saved.named.only", Lang.When(one.Made));

    /// <summary>Everything that keeps a backup in order, for the menu of its row.</summary>
    public static IEnumerable<Command?> Ways(MainWindow window, IManager manager, Saved one)
    {
        Command?[] all = [Check(window, manager, one), Note(window, manager, one), Save(window, manager, one), Show(manager, one), null, Remove(window, manager, one)];
        if (one.IsAway) foreach (var command in all) command?.Off = Lang.Say("details.away.why", States.Drive(one.File));
        return all;
    }

    private static Command Check(MainWindow window, IManager manager, Saved one) => new(Lang.Say("saved.check"), async () =>
    {
        await manager.TakeBack(one);
        window.Follow(manager.Check(one), Of(one), Back(window, one));
    }, "backupVerified");

    private static Command Note(MainWindow window, IManager manager, Saved one) => new(Lang.Say("saved.note"), () => { window.Open(new NotePanel(one, async words =>
    {
        await manager.Describe(one, words);
        window.ShowBackup(one with { Remark = words });
    })); }, "edit");

    private static Command Save(MainWindow window, IManager manager, Saved one) => new(Lang.Say("saved.save"), () => { window.Open(new SaveToPanel(one, async folder =>
    {
        await manager.TakeBack(one);
        window.Follow(manager.SaveTo(one, folder), Of(one), Back(window, one));
    })); }, "copy");

    private static Command Show(IManager manager, Saved one) => new(Lang.Say("saved.show"), () => manager.ShowFile(one.File), "openFolder");

    /// <summary>One file goes for good. When it is the last of its Linux, the question says what that means, and for a Linux that is gone the name has to be typed.</summary>
    private static Command Remove(MainWindow window, IManager manager, Saved one) => new(Lang.Say("saved.remove"), async () =>
    {
        bool isThere = window.Named(one.Linux) is not null;
        int others = window.GoodBackups(one.Linux) - (one.Problem.Length == 0 ? 1 : 0);
        var question = new ConfirmPanel(Lang.Say("saved.remove.ask", one.Linux, Lang.When(one.Made)), Lang.Say("saved.remove.go"), Lang.Say(others > 0 ? "saved.remove.why" : isThere ? "saved.remove.last" : "saved.remove.all", one.Linux))
            .Goes(Lang.Say("saved.remove.goes", one.File, Lang.Size(one.Bytes)))
            .Stays([.. others > 0 ? [Lang.Count("saved.remove.others", others, one.Linux)] : (string[])[], .. isThere ? [Lang.Say("saved.remove.linux", one.Linux)] : (string[])[]]);
        if (others == 0 && !isThere) question.Type(one.Linux);
        if (!await window.Ask(question)) return;
        await manager.TakeBack(one);
        await Problems.Try(async () =>
        {
            await manager.RemoveBackup(one);
            window.Removed(one);
            window.Tell(Outcome.Verified, Lang.Say("saved.remove.done", one.Linux, Lang.When(one.Made)));
        });
    }, "delete") { IsDanger = true };

    private static string Of(Saved one) => one.Linux + ", " + Lang.When(one.Made);
    private static Command Back(MainWindow window, Saved one) => new(Lang.Say("saved.details"), () => window.ShowBackup(one), "information");
}

/// <summary>The note of one backup. A person finds it by these words later.</summary>
internal sealed class NotePanel : SidePanel
{
    public NotePanel(Saved backup, Func<string, Task> save)
    {
        (Title, Detail) = (Lang.Say("note.title", backup.Linux), BackupPanel.Named(backup));
        var words = new TextBox { Text = backup.Remark, MaxLength = Engine.LongestRemark };
        var form = new Form(new Field(Lang.Say("note.field"), words, Lang.Say("note.help")));
        Body = form;
        SetButtons(form.Submit(Lang.Say("note.go"), () => save(words.Text.Trim())).Button(Look.Main));
    }
}

/// <summary>A second file of one backup in another folder, for example on a stick.</summary>
internal sealed class SaveToPanel : SidePanel
{
    public SaveToPanel(Saved backup, Func<string, Task> save)
    {
        (Title, Detail) = (Lang.Say("saveto.title", backup.Linux), BackupPanel.Named(backup));
        var folder = new PathField(Lang.Say("saveto.folder"), PathMode.Folder, "backups-elsewhere") { MayBeNew = true, IsWritten = true, Needs = backup.Bytes, Help = Lang.Say("saveto.help", Lang.Size(backup.Bytes)) };
        var form = new Form(folder);
        Body = new Stack(Words.Body(Lang.Say("saveto.lead")), form);
        SetButtons(form.Submit(Lang.Say("saveto.go"), () => save(folder.Value), "copy").Button(Look.Main));
    }
}
