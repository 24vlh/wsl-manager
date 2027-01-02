using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>The name of a new Linux in the list, and the folder for its disk. The same fields and rules wherever one is made.</summary>
internal sealed partial class Place
{
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$")] private static partial Regex Allowed { get; }

    private readonly Pc pc;
    private readonly TextBox name = new(), folder;
    // Until the person changes the name, it follows what is made.
    private bool isNamed;

    public Place(Pc pc, string first)
    {
        this.pc = pc;
        folder = new TextBox { Text = pc.Proposal.Folder };
        NameField = new Field(Lang.Say("new.name"), name);
        name.TextChanged += (_, _) => isNamed = name.IsKeyboardFocusWithin || isNamed;
        Take(first);
        Line = new Summary(Lang.Say("new.place"), Where, new Stack(NameField, new PathField(Lang.Say("new.folder"), folder, _ => Pick.Folder("linux", Lang.Say("new.folder").Replace("_", "")))));
    }

    public Field NameField { get; }
    public Summary Line { get; }
    public string Name => name.Text;
    public string Folder => Path.Combine(folder.Text, name.Text);

    /// <summary>"Ubuntu", or "Ubuntu-2" when there is one already.</summary>
    public void Take(string first)
    {
        if (first.Length == 0) { Line?.Refresh(); return; }
        if (!isNamed) name.Text = Enumerable.Range(1, 99).Select(number => number == 1 ? first : $"{first}-{number}").First(free => !IsTaken(free));
        Line?.Refresh();
    }

    public string? Wrong() => name.Text switch
    {
        "" => Lang.Say("new.name.missing"),
        var text when !Allowed.IsMatch(text) => Lang.Say("new.name.wrong"),
        var text when IsTaken(text) => Lang.Say("new.name.taken"),
        _ => null
    };

    private bool IsTaken(string text) => pc.Linux.Any(row => row.Name.Equals(text, StringComparison.OrdinalIgnoreCase));

    private string Where()
    {
        string root = States.Drive(folder.Text);
        var drive = pc.Drives.FirstOrDefault(drive => drive.Name.Equals(root, StringComparison.OrdinalIgnoreCase));
        return drive is null ? Folder : Lang.Say("new.place.words", Folder, drive.Name, Lang.Size(drive.Free));
    }
}

/// <summary>A second Linux from one that is there, or one from a backup. Only its name and place are asked.</summary>
internal sealed class SecondPanel : SidePanel
{
    public SecondPanel(Pc pc, LinuxRow row, Func<string, string, bool, Task> go) : this(pc, row, Rights(), go) { }
    private SecondPanel(Pc pc, LinuxRow row, CheckBox rights, Func<string, string, bool, Task> go) : this(pc, "copy", row.Name, row.System, "", Lang.Say("second.size", Lang.Size(row.Bytes)), [rights, .. CloseFirst.Before(row)], (name, folder) => go(name, folder, rights.IsChecked == true)) { }

    /// <param name="row">The Linux of this backup. Without one it comes back under its own name.</param>
    public SecondPanel(Pc pc, Saved backup, LinuxRow? row, Func<string, string, Task> go) : this(pc, row is null ? "again" : "beside", backup.Linux, backup.System, Lang.When(backup.Made),
        row is null && !backup.IsDisk ? Lang.Say("second.size.more", Lang.Size(backup.Bytes)) : Lang.Say("second.size", Lang.Size(row is null || backup.IsDisk ? backup.Bytes : row.Bytes)), [States.Trust(backup)], go) { }

    /// <summary>Who may open the folder in Windows, for example another account of this PC. Without the tick the new place decides.</summary>
    internal static CheckBox Rights() => Choice.Tick(Lang.Say("rights.keep"), Lang.Say("rights.keep.why"));

    /// <param name="what">"copy", "beside" or "again", the words of this panel.</param>
    private SecondPanel(Pc pc, string what, string name, string system, string when, string size, UIElement?[] more, Func<string, string, Task> go)
    {
        Title = Lang.Say(what + ".title", name, when);
        Detail = system;
        var place = new Place(pc, name);
        var form = new Form(place.Line);
        form.Check(place.NameField, place.Wrong);
        Body = new Stack([Words.Body(Lang.Say(what + ".lead", name)), form, new PanelLine("key", Lang.Say("second.keys"), Lang.Say("second.keys.why")), new PanelLine("physicalDrive", size), .. more]);
        SetButtons(form.Submit(Lang.Say(what + ".go"), () => go(place.Name, place.Folder)).Button(Look.Main));
    }
}

/// <summary>Another drive for the disk of a Linux. Only drives with enough room can be chosen, the others say how much is missing.</summary>
internal sealed class MovePanel : SidePanel
{
    public MovePanel(Pc pc, LinuxRow row, Func<string, bool, Task> go)
    {
        var rights = SecondPanel.Rights();
        (Title, Detail) = (Lang.Say("move.title", row.Name), Lang.Say("move.now", Lang.Size(row.Bytes), row.Linux.Folder));
        string from = States.Drive(row.Linux.Folder), chosen = "";
        var move = new Command(Lang.Say("move.go.none"), () => go(Path.Combine(chosen + @"\", "Linux", row.Name), rights.IsChecked == true), "remap") { Off = Lang.Say("move.none") };
        var cards = pc.Drives.Where(drive => !drive.Name.Equals(from, StringComparison.OrdinalIgnoreCase)).OrderByDescending(drive => drive.Free).Select(drive =>
        {
            bool fits = drive.Free > row.Bytes + (2L << 30);
            bool hasBackups = drive.Name.Equals(States.Drive(row.Plan?.Folder ?? row.Last?.File ?? ""), StringComparison.OrdinalIgnoreCase);
            var card = Choice.Card("drive", "physicalDrive", drive.Name, fits ? Lang.Say(hasBackups ? "move.free.backups" : "move.free", Lang.Size(drive.Free), row.Name) : Lang.Say("move.full", Lang.Size(drive.Free), Lang.Size(row.Bytes + (2L << 30))));
            card.IsEnabled = fits;
            card.Checked += (_, _) => (chosen, move.Words, move.Off) = (drive.Name, Lang.Say("move.go", drive.Name), null);
            return card;
        }).ToArray();
        if (cards.FirstOrDefault(card => card.IsEnabled) is { } best) best.IsChecked = true;
        Body = new Stack([Words.Body(Lang.Say("move.lead", row.Name)), cards.Length == 0 ? new PanelLine("usbDrive", Lang.Say("move.one"), Lang.Say("move.one.why")) : Choice.Cards(Lang.Say("move.where"), cards), rights, .. CloseFirst.Before(row)]);
        SetButtons(move.Button(Look.Main));
    }
}

/// <summary>What takes the room on the drive, and what of it can be given back to Windows.</summary>
internal sealed class RoomPanel : AskedPanel
{
    private readonly LinuxRow row;

    public RoomPanel(LinuxRow row) => (this.row, Title, Detail) = (row, Lang.Say("room.title", row.Name), row.System);

    public void Fill(Room room, Func<bool, Task> go)
    {
        Detail = Lang.Say("room.now", Lang.Size(room.Disk), States.Drive(row.Linux.Folder));
        var clean = Choice.Tick(Lang.Say("room.clean", Lang.Size(room.Packages)), Lang.Say("room.clean.why"));
        clean.IsChecked = true;
        long Back() => room.Empty + (clean.IsChecked == true ? room.Packages : 0);
        string Go() => Lang.Say("room.go", Lang.Size(Back()));
        var free = new Command(Go(), () => go(clean.IsChecked == true), "freeSpace");
        // The whole bar is the disk of this Linux, and the stripes are what goes back to Windows. A full bar is no warning here.
        var meter = new Meter { WarnAt = 2 };
        void Draw()
        {
            long back = Back();
            (meter.Share, meter.More) = (1, -(double)back / room.Disk);
            meter.Text = Lang.Say("room.after", Lang.Size(room.Disk - back), Lang.Size(room.Disk));
            free.Words = Go();
        }
        clean.Checked += (_, _) => Draw();
        clean.Unchecked += (_, _) => Draw();
        Body = new Stack([meter, new PanelLine("file", Lang.Say("room.files", Lang.Size(room.Disk - room.Empty - room.Packages)), Lang.Say("room.files.why")),
            new PanelLine("freeSpace", Lang.Say("room.empty", Lang.Size(room.Empty)), Lang.Say("room.empty.why")), new PanelLine(clean), Words.Small(Lang.Say("room.time")), .. CloseFirst.Before(row)]);
        SetButtons(free.Button(Look.Main));
        Draw();
    }
}

/// <summary>What is newer for the programs inside a Linux. Nobody has to close anything for it.</summary>
internal sealed class UpdatesPanel : AskedPanel
{
    private readonly LinuxRow row;

    public UpdatesPanel(LinuxRow row) => (this.row, Title, Detail) = (row, Lang.Say("updates.title", row.Name), row.System);

    public void Fill(LinuxUpdates waiting, Func<Task> go)
    {
        if (waiting.Count == 0)
        {
            Body = new PanelLine("check", Lang.Say("updates.none"), Lang.Say("updates.none.why")) { State = State.Active };
            return;
        }
        // One program in each line, with the version that it has and the one that comes. Whoever wants to know it opens it.
        var each = new RecordList<ProgramUpdate>(Lang.Say("updates.each"), one => one.Name, one => one.Name) { IsSmall = true, MaxRows = 12 };
        each.AddText(Lang.Say("updates.each.name"), one => one.Name).Width = 1.4;
        each.AddText(Lang.Say("updates.each.old"), one => one.Old.Length > 0 ? one.Old : Lang.Say("updates.each.new"), muted: true);
        each.AddText(Lang.Say("updates.each.next"), one => one.New);
        each.SetItems(waiting.Programs);
        UIElement? list = waiting.Programs.Count > 0 ? new Disclosure(Lang.Count("updates.show", waiting.Programs.Count), Lang.Say("updates.hide"), each) : null;
        Body = new Stack(Words.Body(Lang.Say("updates.lead")), list, new PanelLine("restore", Lang.Say("updates.back"), row.Last is { } last ? Lang.Say("updates.back.last", Lang.When(last.Made)) : Lang.Say("updates.back.none", row.Name)));
        SetButtons(new Command(Lang.Count(waiting.Bytes > 0 ? "updates.go" : "updates.go.there", waiting.Count, Lang.Size(waiting.Bytes)), go, "download").Button(Look.Main));
    }
}

/// <summary>Backups by themselves: where to, how often, and how many of them stay. What the person made is never removed by it.</summary>
internal sealed class PlanPanel : SidePanel
{
    /// <param name="tells">Windows says it already when this fails while the app is closed.</param>
    /// <param name="set">The plan, or null to turn it off, and whether Windows should say it from now on.</param>
    public PlanPanel(Pc pc, LinuxRow row, bool tells, Func<BackupPlan?, bool, Task> set)
    {
        Title = Lang.Say("plan.title", row.Name);
        var now = row.Plan ?? BackupPlan.Usual(pc.Proposal.BackupFolder);
        bool isOn = row.Plan is not null;
        Status = new RowState
        {
            State = isOn ? State.Active : State.Inactive, SymbolName = isOn ? null : "pause", Label = Lang.Say(isOn ? "plan.is.on" : "plan.is.off"),
            Detail = now.Cause is { } cause ? States.Late(cause, "answer.late", row.Name) : now.WaitsSince is null ? "" : Lang.Say("backup.waits", row.Name), DetailState = now.Cause is null ? State.Normal : State.Caution
        };
        var folder = isOn && !pc.Drives.Any(drive => drive.Name.Equals(States.Drive(now.Folder), StringComparison.OrdinalIgnoreCase)) ? Away(now.Folder) : new PathField(Lang.Say("plan.folder"), PathMode.Folder, "backups") { Value = now.Folder, MayBeNew = true, IsWritten = true };
        if (States.Drive(now.Folder) == States.Drive(row.Linux.Folder)) folder.Help = Lang.Say("plan.same");
        var often = new Picker<int>();
        often.Options = [new(-1, Lang.Say("plan.daily")), .. Enumerable.Range(1, 7).Select(day => new Option<int>(day % 7, Lang.Say("plan.weekly", Lang.Culture.DateTimeFormat.GetDayName((DayOfWeek)(day % 7)))))];
        often.Choose(now.Day is { } on ? (int)on : -1);
        var keep = new NumberField(Lang.Say("plan.keep"), 1, 30, Lang.Say("plan.keep.unit"), Lang.Say("plan.keep.why")) { Value = now.Keep };
        var day = new Field(Lang.Say("plan.often"), often);
        // Nobody looks into the app while everything seems to work, so this is ticked. Turning it off later is in Settings.
        var says = Choice.Tick(Lang.Say("plan.tells"), Lang.Say("plan.tells.why"));
        says.IsChecked = true;
        var fields = tells ? new Form(folder, day, keep) : new Form(folder, day, keep, says);
        BackupPlan Chosen() => now with { Folder = folder.Value, Day = often.Chosen!.Value == -1 ? null : (DayOfWeek)often.Chosen.Value, Cause = null };
        // One that is due already is told above.
        void Next() => day.Help = isOn && (now.Cause is not null || now.WaitsSince is not null) ? "" : Lang.Say("plan.next", Lang.Culture.DateTimeFormat.GetDayName(Chosen().Next(Lang.Now.Date).DayOfWeek), Lang.Date(Chosen().Next(Lang.Now.Date)));
        fields.Changed += Next;
        Next();
        // What goes for good is said before the yes.
        fields.Changed += () => keep.Help = keep.Value is { } most && now.Made > most ? Lang.Count("plan.keep.fewer", now.Made - (int)most) : Lang.Say("plan.keep.why");
        Body = new Stack(Words.Body(Lang.Say("plan.lead", row.Name)), fields);
        var save = fields.Submit(Lang.Say(isOn ? "plan.go" : "plan.turn.on"), () => set(Chosen() with { Keep = (int)keep.Value! }, !tells && says.IsChecked == true)).Button(Look.Main);
        SetButtons(isOn ? [new Command(Lang.Say("plan.turn.off"), () => set(null, false)).Button(), save] : [save]);
    }

    /// <summary>The stick with the backups is in a drawer. The day and the number can change all the same, so only the form of the path counts here, and the engine says the rest.</summary>
    private static PathField Away(string now)
    {
        var where = new TextBox { Text = now };
        var folder = new PathField(Lang.Say("plan.folder"), where, before => Pick.Folder("backups", Lang.Say("plan.folder").Replace("_", ""), before));
        where.TextChanged += (_, _) => folder.Error = Path.IsPathFullyQualified(where.Text.Trim()) ? "" : Lang.Say("plan.folder.wrong");
        return folder;
    }
}
