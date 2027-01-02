using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>One Linux: its files, its backups with the ways back, and what belongs to it. The list stays beside it.</summary>
internal sealed class LinuxPanel : SidePanel
{
    private readonly MainWindow window;
    private readonly IManager manager;
    private readonly RowState state = new();
    private readonly StackPanel backups = new(), without = new(), disks = new();
    private readonly TextBlock how = Words.Small(Lang.Say("details.backups.why"));
    private readonly LineButton files, plan, room, updates, access, ssh, own;
    private readonly Fact disk = new(Lang.Say("facts.disk")) { CanCopy = true }, kind = new(Lang.Say("facts.kind")), login = new(Lang.Say("facts.login")), origin = new(Lang.Say("facts.origin"));
    private readonly PanelLine back;
    private readonly Command open, save, beside;
    private LinuxRow? row;
    private int asked;
    // The backups as the last look knew them, and those that stand in the panel.
    private string known = "", drawn = "";

    public LinuxPanel(MainWindow window, IManager manager)
    {
        (this.window, this.manager) = (window, manager);
        files = States.Leads("openFolder", Lang.Say("do.files"), Lang.Say("details.files.why"), () => window.Starts(row!, () => manager.OpenFiles(row!.Target)));
        room = States.Leads("freeSpace", Lang.Say("details.room"), "", () => window.ShowRoom(row!));
        updates = States.Leads("download", Lang.Say("details.updates"), Lang.Say("details.updates.why"), () => window.ShowUpdates(row!));
        access = States.Leads("key", Lang.Say("details.access"), "", () => window.ShowAccess(row!));
        own = States.Leads("adjustments", Lang.Say("details.conf"), Lang.Say("details.conf.why"), () => window.ShowSettingsOf(row!));
        plan = States.Leads("calendar", Lang.Say("details.plan"), "", () => { window.ShowPlan(row!); return Task.CompletedTask; });
        open = new Command(Lang.Say("do.open"), () => window.Starts(row!, () => manager.Open(row!.Target)), "terminal");
        save = new Command(Lang.Say("do.backup"), () => CloseFirst.BeginBackup(window, manager, row!), "backup");
        // Where the disk of this Linux goes when it goes back to a backup. Almost nobody needs it, so it stands with the facts.
        var other = new Command(Lang.Say("facts.back.change"), () => Pick.Folder("linux", Lang.Say("facts.back"), manager.BackFolder(row!.Target) ?? row.Linux.Folder) is { } folder ? SetBack(folder) : Task.CompletedTask);
        beside = new Command(Lang.Say("facts.back.beside"), () => SetBack(null));
        back = new PanelLine("restore", Lang.Say("facts.back"), "", new Cluster(other.Button(), beside.Button(Look.Quiet)));
        var facts = new Disclosure(Lang.Say("facts.show"), Lang.Say("facts.hide"), new Stack(new FactGrid(origin, kind, login), back, disks));
        Status = state;
        ssh = States.Leads("key", Lang.Say("ssh.details"), "", () => window.ShowSsh(row!));
        Body = new Stack(disk, files, ssh, Words.Section(Lang.Say("details.backups")), plan, how, backups, without, Words.Section(Lang.Say("details.more")), updates, room, access, own, facts);
        SetCommands(save, open);
    }

    /// <summary>The Linux that these details are about, whatever is chosen in the list. Null before the first one.</summary>
    public LinuxRow? Of => row;

    public void Fill(LinuxRow linux)
    {
        // A note, a check or a removal changes a backup and not the row, so both are compared.
        bool isOther = row?.Id != linux.Id;
        string now = window.KeptOf(linux.Name);
        if (!isOther && row == linux && known == now) return;
        (row, known) = (linux, now);
        (Title, Detail) = (linux.Name, linux.Linux.IsDefault ? Lang.Say("details.default", linux.System) : linux.System);
        (state.State, state.SymbolName, state.Label, state.Detail) = States.Now(linux);
        open.IsHidden = linux.NeedsYou;
        Hold();
        room.Detail = Lang.Say("details.room.words", Lang.Size(linux.Bytes), States.Drive(linux.Linux.Folder));
        plan.Detail = Plan();
        (disk.Value, kind.Value, origin.Value) = (linux.Linux.Disk, Lang.Say("facts.kind.words", linux.Linux.Generation), string.Join(" ", new[] { linux.Linux.System, linux.Linux.Release }.Where(word => word.Length > 0)) is { Length: > 0 } from ? from : linux.System);
        DrawBack();
        if (isOther) Clear();
        _ = Read(linux);
    }

    /// <summary>Work that needs this Linux closed has begun or ended.</summary>
    public void Hold()
    {
        open.Off = row is null ? null : window.WhyClosed(row);
        // Linux has to start for its files too, so they say the same reason.
        (files.IsEnabled, files.Detail) = (open.Off is null, open.Off ?? Lang.Say("details.files.why"));
    }

    private void Clear()
    {
        how.Visibility = Visibility.Collapsed;
        drawn = "";
        backups.Children.Clear();
        without.Children.Clear();
        access.Detail = "";
        login.Value = Lang.Say("facts.login.number", row!.Linux.Uid);
        disks.Children.Clear();
    }

    private async Task SetBack(string? folder)
    {
        await manager.SetBackFolder(row!.Target, folder);
        DrawBack();
    }

    private void DrawBack()
    {
        string? folder = manager.BackFolder(row!.Target);
        back.Detail = folder is null ? Lang.Say("facts.back.why") : Lang.Say("facts.back.in", folder);
        beside.IsHidden = folder is null;
    }

    /// <summary>A folder of this Linux that lies elsewhere: on another disk, in the network or in Windows.</summary>
    private static PanelLine Line(OtherDisk one) => new(one.Kind switch { "network" => "wired", "windows" => "laptop", _ => "physicalDrive" }, one.Folder,
        Lang.Say("facts.disk." + one.Kind, one.Source) + (one.Bytes > 0 ? ". " + Lang.Say("facts.disk.room", Lang.Size(one.Free), Lang.Size(one.Bytes)) : ""));

    /// <summary>What takes a moment to know. An answer for a Linux that is no longer shown does not count.</summary>
    private async Task Read(LinuxRow linux)
    {
        int mine = ++asked;
        IReadOnlyList<Saved> saved;
        LinuxUse use;
        Access? who = null;
        try
        {
            saved = await manager.Backups(linux.Target, default);
            use = await manager.Uses(linux.Target, default);
            // Only Linux itself knows its logins. Looking at it starts nothing, so one that is closed says them when somebody asks.
            if (use.Runs) who = await manager.Access(linux.Target, default);
        }
        // It went away or hangs. The list says so with the next look.
        catch (Problem) { return; }
        if (mine != asked) return;
        // The line that the person unfolded stays open while nothing about the backups changes.
        if (BackupsPage.Seen(saved) is { } seen && seen != drawn)
        {
            drawn = seen;
            backups.Children.Clear();
            foreach (var backup in saved) backups.Children.Add(Line(backup));
        }
        how.Visibility = saved.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        string others = string.Join(", ", use.Disks.Where(disk => disk.Kind == "disk").Select(disk => disk.Folder));
        without.Children.Clear();
        if (others.Length > 0) without.Children.Add(new PanelLine("physicalDrive", Lang.Say("details.without", others), Lang.Say("details.without.why")) { State = State.Caution });
        disks.Children.Clear();
        if (use.Disks.Count > 0)
        {
            disks.Children.Add(Words.Section(Lang.Say("facts.disks")));
            foreach (var one in use.Disks) disks.Children.Add(Line(one));
        }
        if (!use.Runs) ssh.Detail = Lang.Say("ssh.settings.why");
        else _ = ReadSsh(linux, mine);
        if (who?.Logins.FirstOrDefault(one => one.IsDefault) is { } usual) login.Value = usual.Name;
        if (who is null) { access.Detail = Lang.Say("details.access.closed", linux.Name); return; }
        int keys = who.Keys.Count(key => key.OpensThis);
        string logins = string.Join(", ", who.Logins.Select(login => login.Name));
        access.Detail = keys == 0 ? logins : Lang.Say("details.access.words", logins, Lang.Count("details.access.keys", keys));
    }

    private async Task ReadSsh(LinuxRow linux, int mine)
    {
        try
        {
            var read = await manager.Ssh(linux.Target).Look(window.Life);
            if (mine == asked) ssh.Detail = SshPage.Summary(read);
        }
        catch (Exception error) when (error is Problem or OperationCanceledException) { }
    }

    private string Plan() => row?.Plan is { } made ? Lang.Say("details.plan.words", made.Day is { } day ? Lang.Culture.DateTimeFormat.GetDayName(day) : Lang.Say("details.plan.day"), made.Folder, made.Keep) : Lang.Say("details.plan.none");

    /// <summary>One backup in a line. What can be done with it unfolds below.</summary>
    private LineDisclosure Line(Saved backup)
    {
        // Perhaps only its drive had a loose contact. Everything that uses it checks it first, so nobody is kept from trying.
        bool isDamaged = backup.Problem.Length > 0;
        string detail = backup.IsAway ? Lang.Say("details.away", States.Drive(backup.File)) : isDamaged ? Lang.Say("details.damaged") : backup.Remark;
        var back = new Command(Lang.Say("details.back"), () => CloseFirst.GoBack(window, manager, row!, backup), "restore");
        var take = new Command(Lang.Say("details.takeout"), () => window.ShowFiles(row!, backup), "exportFile");
        var beside = new Command(Lang.Say("details.beside"), () => window.ShowBeside(row!, backup), "clone");
        var more = new Command(Lang.Say("details.one"), () => window.ShowBackup(backup), "information");
        if (backup.IsAway) back.Off = take.Off = beside.Off = Lang.Say("details.away.why", States.Drive(backup.File));
        return new LineDisclosure("backup", States.When(backup.Made), detail, new Cluster(backup.IsDisk ? [beside.Button(), more.Button(Look.Quiet)] : [back.Button(), take.Button(Look.Quiet), beside.Button(Look.Quiet), more.Button(Look.Quiet)]), Lang.Size(backup.Bytes)) { DetailState = backup.IsAway || isDamaged ? State.Caution : null };
    }
}
