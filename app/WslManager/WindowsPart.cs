using System.Windows;
using System.Windows.Automation;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>The part of Windows that runs every Linux. An update and shutting it down end all of them at once, so everything that ends is named, over all of them.</summary>
internal sealed class WindowsPanel : AskedPanel
{
    public WindowsPanel() => Title = Lang.Say("windows.title");

    public void Fill(MainWindow window, IManager manager, WindowsPart part)
    {
        Detail = Lang.Say("windows.version", part.Version);
        bool isNew = part.Newer is { Length: > 0 };
        List<UIElement> lines = [Words.Body(Lang.Say(part.Newer is null ? "windows.unseen" : isNew ? "windows.newer" : "windows.newest", part.Newer ?? ""))];
        var busy = part.Ends.Where(ending => !ending.Use.IsFree).ToArray();
        lines.Add(Words.Section(Lang.Say("windows.ends")));
        lines.Add(Words.Small(Lang.Say(busy.Length > 0 ? "windows.ends.why" : "windows.ends.none")));
        lines.AddRange(busy.Select(Line));
        lines.Add(Words.Section(Lang.Say("windows.more")));
        lines.Add(new LineButton(new Command(Lang.Say("releases.open"), () => window.ShowReleases(this, part), "download"), Lang.Say("releases.open.why")));
        lines.Add(new LineButton(new Command(Lang.Say("needs.open"), () => window.ShowNeeds(this), "checklist"), Lang.Say("needs.open.why")));
        lines.Add(new LineButton(new Command(Lang.Say("windows.repair"), () => window.ShowRepair(this), "maintenance"), Lang.Say("windows.repair.why")));
        Body = new Stack([.. lines]);
        var off = new Command(Lang.Say(busy.Length > 0 ? "windows.off.close" : "windows.off"), () => { window.ClosePanel(); return manager.ShutDown(part.Ends); }, "stop") { IsDanger = busy.Length > 0 };
        var update = new Command(Lang.Say(busy.Length > 0 ? "windows.update.close" : "windows.update"), () => window.Follow(manager.UpdateWindows(part.Ends)), "renew") { IsHidden = !isNew, IsDanger = busy.Length > 0 };
        ((Stack)Body).Children.Insert(0, Occupied(window, off, update));
        // One of them stands out: the update while there is one. It is red when it closes programs.
        var first = busy.Length > 0 ? Look.Danger : Look.Main;
        SetButtons(off.Button(isNew ? Look.Usual : first), update.Button(first));
    }

    /// <summary>Work that runs would break when WSL goes off. The page says so before, and its buttons come back by themselves when that work has ended.</summary>
    public static PanelLine Occupied(MainWindow window, params Command[] commands)
    {
        var line = new PanelLine("clock", Lang.Say("windows.occupied.title"), "") { DetailState = State.Caution };
        void Draw()
        {
            string? why = window.WhyOccupied();
            foreach (var command in commands) command.Off = why;
            line.Detail = why ?? "";
            line.Visibility = why is null ? Visibility.Collapsed : Visibility.Visible;
        }
        void Look() => window.Dispatcher.Invoke(Draw);
        line.Loaded += (_, _) => { window.Drawn += Look; Draw(); };
        line.Unloaded += (_, _) => { window.Drawn -= Look; };
        Draw();
        return line;
    }

    /// <summary>One Linux that closes, with what runs in it. One of another program says whose it is.</summary>
    public static PanelLine Line(Ending ending)
    {
        string[] what = [.. ending.Use.Programs.Select(program => program.Count > 1 ? $"{program.Name} ×{program.Count}" : program.Name), .. ending.Use.Terminals > 0 ? [Lang.Count("windows.open", ending.Use.Terminals)] : (string[])[]];
        string name = ending.Owner.Length > 0 && !ending.Linux.Name.Equals(ending.Owner, StringComparison.OrdinalIgnoreCase) ? $"{ending.Linux.Name} ({ending.Owner})" : ending.Linux.Name;
        return new PanelLine("terminal", name, ending.Use.IsKnown ? string.Join(", ", what) : Lang.Say("windows.unknown", ending.Linux.Name));
    }

    /// <summary>Shut down everything from the menu of the page. Nothing is asked while nothing is open. What begins after the answer was not in the question, so it comes again.</summary>
    public static async Task ShutDown(MainWindow window, IManager manager, CancellationToken stop)
    {
        while (true)
        {
            var ends = await manager.Ends(stop);
            if (ends.Count == 0) { window.Tell(Outcome.Information, Lang.Say("off.nothing")); return; }
            var busy = ends.Where(ending => !ending.Use.IsFree).ToArray();
            if (busy.Length > 0 && !await window.Ask(new ConfirmPanel(Lang.Say("off.ask"), Lang.Say("windows.off.close"), Lang.Say("off.closes")).With(new Stack([Words.Section(Lang.Say("close.title")), Words.Small(Lang.Say("close.lost")), .. busy.Select(Line)])))) return;
            try { await manager.ShutDown(ends); }
            catch (Problem problem) when (problem.Code == Problem.InUse) { continue; }
            window.Tell(Outcome.Verified, Lang.Say("off.done"));
            return;
        }
    }
}

/// <summary>WSL that doesn't work any more is put back as it was installed, in the same version. No Linux loses a file.</summary>
internal sealed class RepairPanel : AskedPanel
{
    public RepairPanel() => (Title, Detail) = (Lang.Say("wslrepair.title"), Lang.Say("windows.title"));

    public void Fill(MainWindow window, IManager manager, IReadOnlyList<Ending> ends)
    {
        bool closes = ends.Any(ending => !ending.Use.IsFree);
        var repair = new Command(Lang.Say(closes ? "wslrepair.go.close" : "wslrepair.go"), () => window.Follow(manager.RepairWindows(ends)), "maintenance") { IsDanger = closes };
        Body = new Stack([WindowsPanel.Occupied(window, repair), Words.Body(Lang.Say("wslrepair.lead")), new PanelLine("check", Lang.Say("wslrepair.stays"), Lang.Say("wslrepair.stays.why")), new PanelLine("shield", Lang.Say("wslrepair.asks"), Lang.Say("wslrepair.asks.why")),
            .. Closes(ends)]);
        SetButtons(repair.Button(closes ? Look.Danger : Look.Main));
    }

    /// <summary>What closes with WSL, each Linux with its programs.</summary>
    public static IEnumerable<UIElement> Closes(IReadOnlyList<Ending> ends)
    {
        var busy = ends.Where(ending => !ending.Use.IsFree).ToArray();
        return [Words.Section(Lang.Say("wslrepair.ends")), Words.Small(Lang.Say(busy.Length > 0 ? "windows.ends.why" : "wslrepair.ends.none")), .. busy.Select(WindowsPanel.Line)];
    }
}

/// <summary>Linux runs on the substitute network of WSL. Windows starts its own service for that network again, and it says beforehand that this does not always help.</summary>
internal sealed class NetworkPanel : AskedPanel
{
    public NetworkPanel() => (Title, Detail) = (Lang.Say("wslnet.title"), Lang.Say("windows.title"));

    public void Fill(MainWindow window, IManager manager, IReadOnlyList<Ending> ends)
    {
        bool closes = ends.Any(ending => !ending.Use.IsFree);
        var repair = new Command(Lang.Say(closes ? "wslrepair.go.close" : "wslnet.go"), () => window.Follow(manager.RenewNetwork(ends)), "maintenance") { IsDanger = closes };
        Body = new Stack([WindowsPanel.Occupied(window, repair), Words.Body(Lang.Say("wslnet.lead")), new PanelLine("check", Lang.Say("wslrepair.stays"), Lang.Say("wslnet.stays.why")), new PanelLine("shield", Lang.Say("wslrepair.asks"), Lang.Say("wslnet.asks.why")),
            new PanelLine("wired", Lang.Say("wslnet.others"), Lang.Say("wslnet.others.why")), new PanelLine("information", Lang.Say("wslnet.perhaps"), Lang.Say("wslnet.perhaps.why")), .. RepairPanel.Closes(ends)]);
        SetButtons(repair.Button(closes ? Look.Danger : Look.Main));
    }
}

/// <summary>A Linux that does not start: the one cause that was found, and one button for it. The exact words of Linux come on request.</summary>
internal sealed class CausePanel : SidePanel
{
    public CausePanel(LinuxRow row, Problem cause, Func<Task> solve, Func<Task> back)
    {
        (Title, Detail) = (row.Name, row.System);
        var state = new RowState();
        (state.State, state.SymbolName, state.Label, _) = States.Now(row);
        Status = state;
        List<UIElement> lines = [Words.Body(Lang.Say("cause." + cause.Code, row.Name, States.Drive(row.Linux.Folder)))];
        // Nobody can promise that for a damaged disk.
        if (cause.Code != Problem.DiskDamaged) lines.Add(Words.Body(Lang.Say("cause.safe")));
        if (row.Last is { } last)
        {
            lines.Add(States.Leads("restore", Lang.Say("cause.back"), Lang.Say("missing.backup.why", States.When(last.Made)), back));
        }
        if (cause.Detail.Length > 0)
        {
            var exact = new OutputText { Height = 140 };
            AutomationProperties.SetName(exact, Lang.Say("cause.exact"));
            foreach (string text in cause.Detail.Split('\n')) exact.AddLine(text);
            lines.Add(new Disclosure(Lang.Say("cause.show"), Lang.Say("cause.hide"), exact));
        }
        Body = new Stack([.. lines]);
        SetButtons(new Command(Lang.Say("cause." + cause.Code + ".go"), solve).Button(Look.Main));
    }
}

/// <summary>Something that is there already becomes a Linux of the list: a disk where it lies or as a copy, or a backup.</summary>
internal sealed class AddPanel : AskedPanel
{
    public AddPanel() => Title = Lang.Say("add.title");

    /// <param name="chosen">The file that the person chose, with what it holds. It stands on top with its buttons.</param>
    public void Fill(Pc pc, IReadOnlyList<FoundLinux> all, FoundLinux? chosen, Func<FoundLinux, string, bool, string, Task> add, Func<Task> choose, Func<Task> lost)
    {
        // Its name and folder can be changed before. A disk that is used where it lies takes only the name.
        UIElement Ways(FoundLinux one, Look first)
        {
            var place = new Place(pc, one.Name);
            var form = new Form(place.Line);
            form.Check(place.NameField, place.Wrong);
            var copy = form.Submit(Lang.Say(one.IsDisk ? "add.copy" : "add.backup"), () => add(one, place.Name, true, place.Folder), "restore");
            var here = form.Submit(Lang.Say("add.here"), () => add(one, place.Name, false, ""), "connection");
            // What a copy or a restore will do stands in a box of its own, and its place and its button belong to it.
            var box = new PanelLine("restore", Lang.Say(one.IsDisk ? "add.copy.title" : "add.backup.title"), one.Account.Length > 0 ? Lang.Say("add.account.why", one.Account) : Lang.Say(one.IsDisk ? "add.copy.why" : "add.backup.why", Lang.Size(one.Bytes))) { IsBoxed = true };
            // It may be in use there, so it is only read. The engine refuses the other way too.
            return !one.IsOnlyCopied
                ? new Stack(States.Trust(one), Words.Body(Lang.Say("add.here.why")), new Cluster(here.Button(first)), box, form, new Cluster(copy.Button(Look.Usual)))
                : new Stack(States.Trust(one), box, form, new Cluster(copy.Button(first)));
        }

        List<UIElement> lines = [];
        if (chosen is { Problem.Length: > 0 }) lines.Add(States.Unusable(chosen));
        else if (chosen is not null) lines.AddRange([new PanelLine(chosen.IsDisk ? "physicalDrive" : "backup", chosen.Name, States.About(chosen)) { IsBoxed = true }, Ways(chosen, Look.Main)]);
        var others = all.Where(one => one.File != chosen?.File).ToArray();
        if (others.Length > 0 || chosen is null) lines.Add(Words.Body(Lang.Say(others.Length == 0 ? "add.nothing" : "add.lead")));
        lines.AddRange(others.Select(one => one.Problem.Length > 0 ? (UIElement)States.Unusable(one)
            : new LineDisclosure(one.IsDisk ? "physicalDrive" : "backup", one.Name, States.About(one), Ways(one, Look.Usual))));
        lines.Add(States.Leads("file", Lang.Say("add.choose"), Lang.Say("add.choose.why"), choose));
        lines.Add(States.Leads("search", Lang.Say("add.lost"), Lang.Say("add.lost.why"), lost));
        Body = new Stack([.. lines]);
    }
}
