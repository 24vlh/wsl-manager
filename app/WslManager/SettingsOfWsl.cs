using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>Memory, processors, swap and network for every Linux. An empty field leaves it to WSL.</summary>
internal sealed class WslSettingsPanel : AskedPanel
{
    public WslSettingsPanel() => Title = Lang.Say("wslconf.title");

    public void Fill(MainWindow window, IManager manager, WslConfig now)
    {
        Detail = now.File;
        NumberField Number(string what, int most, string unit, int? value, params object[] facts) => new(Lang.Say("wslconf." + what), what == "swap" ? 0 : 1, most, unit, Lang.Say($"wslconf.{what}.why", facts)) { IsOptional = true, Value = value };
        var memory = Number("memory", now.PcMemory, "GB", now.Memory, now.PcMemory / 2, now.PcMemory);
        var processors = Number("processors", now.PcProcessors, "", now.Processors, now.PcProcessors);
        var swap = Number("swap", 256, "GB", now.Swap, Math.Max(1, now.PcMemory / 8));
        var network = new Picker<string>();
        network.Options = [new("nat", Lang.Say("wslconf.network.nat")), new("mirrored", Lang.Say("wslconf.network.mirrored")), new("none", Lang.Say("wslconf.network.none"))];
        // Somebody can have written a word here that this page doesn't explain, for example "virtioproxy". It stays as it is.
        if (network.Options.All(one => one.Value != now.Network)) network.Options = [.. network.Options, new(now.Network, now.Network)];
        network.Choose(now.Network);
        var net = new Field(Lang.Say("wslconf.network"), network);
        void Explain() => net.Help = network.Chosen!.Value is "nat" or "mirrored" or "none" ? Lang.Say($"wslconf.network.{network.Chosen!.Value}.why") : Lang.Say("wslconf.network.other.why");
        var form = new Form(memory, processors, swap, net);
        form.Changed += Explain;
        Explain();
        WslConfig Wanted() => now with { Memory = (int?)memory.Value, Processors = (int?)processors.Value, Swap = (int?)swap.Value, Network = network.Chosen!.Value };
        Body = new Stack(Words.Body(Lang.Say(now.IsThere ? "wslconf.lead" : "wslconf.lead.none")), form,
            new PanelLine("clock", Lang.Say("wslconf.later"), Lang.Say("wslconf.later.why")),
            now.IsThere ? new PanelLine("restore", Lang.Say("wslconf.before"), now.Before) : null,
            now.IsThere ? new LineButton(new Command(Lang.Say("wslconf.hand"), () => manager.OpenByHand(now.File), "edit"), Lang.Say("wslconf.hand.why")) : null);
        var save = form.Submit(Lang.Say(now.IsThere ? "wslconf.save" : "wslconf.create"), async () => { await manager.SetWslSettings(Wanted()); await window.ShowWslSettings(); });
        var both = form.Submit(Lang.Say("wslconf.off"), async () => { await manager.SetWslSettings(Wanted()); window.ClosePanel(); await WindowsPanel.ShutDown(window, manager, window.Life); }, "shutDown");
        SetButtons(save.Button(), both.Button(Look.Main));
    }
}

/// <summary>What one Linux takes from Windows, and whether services start with it.</summary>
internal sealed class LinuxSettingsPanel : AskedPanel
{
    private readonly LinuxRow row;
    public LinuxSettingsPanel(LinuxRow row) => (this.row, Title, Detail) = (row, Lang.Say("conf.title", row.Name), "/etc/wsl.conf");

    public void Fill(MainWindow window, IManager manager, LinuxConfig now)
    {
        CheckBox Switch(string what, bool isOn) { var made = Choice.Switch(Lang.Say("conf." + what), Lang.Say($"conf.{what}.why")); made.IsChecked = isOn; return made; }
        var services = Switch("services", now.Services);
        var drives = Switch("drives", now.Drives);
        var programs = Switch("programs", now.Programs);
        var finds = Switch("finds", now.FindsPrograms);
        programs.Checked += (_, _) => finds.IsEnabled = true;
        programs.Unchecked += (_, _) => finds.IsEnabled = false;
        finds.IsEnabled = now.Programs;
        var computer = new TextBox { Text = now.Computer ?? "", MaxLength = 63 };
        var called = new Field(Lang.Say("conf.computer"), computer, Lang.Say("conf.computer.why"));
        var form = new Form(called, services, Words.Section(Lang.Say("conf.windows")), drives, programs, finds);
        string? Called() => computer.Text.Trim() == now.Computer ? null : computer.Text.Trim();
        // The name that it has now can be one from Windows that a person could not write here. It may stay.
        form.Check(called, () => Called() is not { } name || Engine.IsComputerName(name) ? null : Lang.Say("conf.computer.wrong"));
        Body = new Stack(Words.Body(Lang.Say("conf.lead", row.Name)), form, new PanelLine("restore", Lang.Say("wslconf.before"), "/etc/wsl.conf.before"),
            new LineButton(new Command(Lang.Say("wslconf.hand"), () => manager.EditSettingsOf(row.Target), "edit"), Lang.Say("wslconf.hand.why")), CloseFirst.Before(row).FirstOrDefault());
        SetButtons(form.Submit(Lang.Say(row.Now == RowNow.Running ? "conf.save.again" : "conf.save"), async () =>
        {
            var use = await manager.Uses(row.Target, window.Life);
            if (!use.IsFree && !await window.Ask(new ConfirmPanel(Lang.Say("conf.ask", row.Name), Lang.Say("conf.close"), Lang.Say("conf.closes", row.Name)).With(CloseFirst.Lines(row.Name, use)))) return;
            await manager.SetSettingsOf(row.Target, new(services.IsChecked == true, Called(), drives.IsChecked == true, programs.IsChecked == true, finds.IsChecked == true), use);
            window.ShowDetails(row);
        }).Button(Look.Main));
    }
}

/// <summary>Another name for a Linux. Everything of this app that says the old one says the new one afterwards.</summary>
internal sealed class RenamePanel : SidePanel
{
    public RenamePanel(Pc pc, LinuxRow row, int backups, Func<string, Task> go)
    {
        (Title, Detail) = (Lang.Say("rename.title", row.Name), row.System);
        var place = new Place(pc, "");
        (place.NameField.Parent as Panel)?.Children.Remove(place.NameField);
        var form = new Form(place.NameField);
        form.Check(place.NameField, place.Wrong);
        Body = new Stack([Words.Body(Lang.Say("rename.lead")), form, Words.Section(Lang.Say("rename.along")),
            new PanelLine("backup", Lang.Count("rename.backups", backups), Lang.Say("rename.backups.why")),
            row.Plan is not null ? new PanelLine("calendar", Lang.Say("details.plan"), Lang.Say("rename.plan.why")) : null,
            row.Linux.IsDefault ? new PanelLine("setDefault", Lang.Say("rename.first"), Lang.Say("rename.first.why")) : null,
            new PanelLine("physicalDrive", Lang.Say("rename.disks"), Lang.Say("rename.disks.why")),
            Words.Section(Lang.Say("rename.stays")), new PanelLine("folder", row.Linux.Folder, Lang.Say("rename.folder.why")),
            new PanelLine("information", Lang.Say("rename.others"), Lang.Say("rename.others.why")), .. CloseFirst.Before(row)]);
        SetButtons(form.Submit(Lang.Say("rename.go"), () => go(place.Name), "edit").Button(Look.Main));
    }
}

/// <summary>A terminal that begins in one folder of Linux.</summary>
internal sealed class OpenInPanel : SidePanel
{
    public OpenInPanel(LinuxRow row, IManager manager, Func<string, string, Task> go)
    {
        (Title, Detail) = (Lang.Say("openin.title", row.Name), row.System);
        var folder = new TextBox { Text = "~" };
        var where = new PathField(Lang.Say("openin.folder"), folder, _ => Pick.Folder("linux-folder", Lang.Say("openin.pick", row.Name), $@"\\wsl.localhost\{row.Name}")) { Help = Lang.Say("openin.folder.why") };
        var shell = new Picker<string>();
        shell.Options = [new("terminal", "Windows Terminal"), new("powershell", "PowerShell")];
        shell.Choose(manager.Shell);
        var form = new Form(where, new Field(Lang.Say("openin.shell"), shell, Lang.Say("openin.shell.why")));
        Body = new Stack(form);
        SetButtons(form.Submit(Lang.Say("openin.go"), () => go(folder.Text.Trim(), shell.Chosen!.Value), "terminal").Button(Look.Main));
    }
}

/// <summary>A new login in one Linux. Its password is typed in Linux itself, never in this app.</summary>
internal sealed class LoginPanel : SidePanel
{
    public LoginPanel(LinuxRow row, Func<string, bool, bool, Task> go)
    {
        (Title, Detail) = (Lang.Say("login.title", row.Name), row.System);
        var name = new TextBox { MaxLength = 32 };
        var field = new Field(Lang.Say("login.name"), name, Lang.Say("login.name.why"));
        var may = Choice.Tick(Lang.Say("login.may"), Lang.Say("login.may.why"));
        var usual = Choice.Tick(Lang.Say("login.usual"), Lang.Say("login.usual.why", row.Name));
        var form = new Form(field, may, usual);
        form.Check(field, () => NewLinux.Login.IsMatch(name.Text) ? null : Lang.Say(name.Text.Length == 0 ? "login.name.missing" : "login.name.wrong"));
        Body = new Stack(form, new PanelLine("lock", Lang.Say("login.password"), Lang.Say("login.password.why")), new PanelLine("folder", Lang.Say("login.home"), Lang.Say("login.home.why")));
        SetButtons(form.Submit(Lang.Say("login.go"), () => go(name.Text, may.IsChecked == true, usual.IsChecked == true), "add").Button(Look.Main));
    }

    /// <summary>Its files go only when the person ticks it.</summary>
    public static ConfirmPanel Remove(LinuxRow row, string login, CheckBox files) => new ConfirmPanel(Lang.Say("login.remove.ask", login, row.Name), Lang.Say("login.remove.go"), Lang.Say("login.remove.why"))
        .Goes(Lang.Say("login.remove.goes", login)).Stays(Lang.Say("login.remove.stays", "/home/" + login), Lang.Say("login.remove.keys")).With(files);
    public static CheckBox Files(string login) => Choice.Tick(Lang.Say("login.remove.files", "/home/" + login), Lang.Say("login.remove.files.why"));
}

/// <summary>Another version of WSL, from Microsoft or from a file that is there already.</summary>
internal sealed class ReleasesPanel : AskedPanel
{
    public ReleasesPanel(SidePanel from) => (Title, Previous) = (Lang.Say("releases.title"), from);

    public void Fill(MainWindow window, IManager manager, WindowsPart part, IReadOnlyList<WslRelease> all)
    {
        string has = string.Join('.', part.Version.Split('.').Take(3));
        Detail = Lang.Say("windows.version", part.Version);
        var busy = part.Ends.Where(ending => !ending.Use.IsFree).ToArray();
        var chosen = all.FirstOrDefault(one => !one.IsPreview) ?? all[0];
        var newest = chosen;
        Command install = null!, save = null!;
        var old = new PanelLine("warning", Lang.Say("releases.old.title"), Lang.Say("releases.old.why")) { State = State.Caution };
        var buttons = all.Select(one =>
        {
            string[] marks = [one.Version == has ? Lang.Say("releases.yours") : "", one.IsPreview ? Lang.Say("releases.preview") : one == newest ? Lang.Say("releases.newest") : "", one.IsTooOld ? Lang.Say("releases.old") : ""];
            var made = Choice.Pick("release", string.Join(", ", marks.Where(mark => mark.Length > 0).Prepend(one.Version)), Lang.Say("releases.day", Lang.Date(one.Day), Lang.Size(one.Bytes)));
            made.Checked += (_, _) => { chosen = one; Draw(); };
            return (One: one, Made: made);
        }).ToArray();
        void Draw()
        {
            (install.Words, save.Words) = (Lang.Say(chosen.Version == has ? "releases.again" : "releases.go", chosen.Version), Lang.Say("releases.save", chosen.Version));
            old.Visibility = chosen.IsTooOld ? Visibility.Visible : Visibility.Collapsed;
        }
        install = new Command(Lang.Say("releases.go", ""), () => window.Follow(manager.InstallWindows(chosen, part.Ends)), "download") { IsDanger = busy.Length > 0 };
        save = new Command(Lang.Say("releases.save", ""), () => { if (Pick.Folder("installers", Lang.Say("releases.save.where")) is { } folder) window.Follow(manager.SaveInstaller(chosen, folder)); }, "save");
        var file = new Command(Lang.Say("releases.file"), async () =>
        {
            // Windows reads the whole file for its signature. The window goes on meanwhile.
            if (Pick.File("installers", new FileKind(Lang.Say("releases.file.kind"), ".msi")) is { } picked) window.Follow(await Task.Run(() => manager.InstallWindowsFrom(picked, part.Ends)));
        }, "file");
        buttons.First(one => one.One == newest).Made.IsChecked = true;
        Draw();
        Body = new Stack([WindowsPanel.Occupied(window, install, file), Words.Body(Lang.Say("releases.lead")), Choice.Group(Lang.Say("releases.which"), [.. buttons.Select(one => one.Made)]), old,
            .. busy.Length > 0 ? [Words.Section(Lang.Say("wslrepair.ends")), Words.Small(Lang.Say("windows.ends.why")), .. busy.Select(WindowsPanel.Line)] : Array.Empty<UIElement>(),
            new LineButton(save, Lang.Say("releases.save.why")), new LineButton(file, Lang.Say("releases.file.why"))]);
        SetButtons(install.Button(busy.Length > 0 ? Look.Danger : Look.Main));
    }
}

/// <summary>Everything that Windows needs for Linux, one line each, and a button for what the app can turn on.</summary>
internal sealed class NeedsPanel : AskedPanel
{
    public NeedsPanel(SidePanel? from) => (Title, Detail, Previous) = (Lang.Say("needs.title"), Lang.Say("windows.title"), from);

    public void Fill(MainWindow window, IManager manager, IReadOnlyList<Need> all)
    {
        var off = all.Where(one => one is { IsGood: false, CanTurnOn: true }).ToArray();
        int wrong = all.Count(one => one.IsGood == false);
        UIElement Line(Need one) => new PanelLine(one.IsGood == true ? "check" : one.IsGood == false ? "warning" : "help", Lang.Say("needs." + one.Id),
            one.Free > 0 ? Lang.Say(one.IsGood == true ? "needs.room.on" : "needs.room.off", one.Detail, Lang.Size(one.Free)) : one.Detail.Length > 0 ? one.Detail : Lang.Say($"needs.{one.Id}.{(one.IsGood == false ? "off" : one.IsGood == true ? "on" : "unknown")}"),
            one is { IsGood: false, CanTurnOn: true } ? new Command(Lang.Say("needs.on"), () => manager.TurnOn([one]), "shield").Button() : null) { State = one.IsGood == true ? State.Active : one.IsGood == false ? State.Caution : State.Normal };
        Body = new Stack([Words.Body(wrong == 0 ? Lang.Say("needs.good") : Lang.Count("needs.lead", wrong)), .. all.Select(Line), off.Length > 0 ? Words.Small(Lang.Say("needs.asks")) : null]);
        var again = new Command(Lang.Say("needs.again"), () => window.ShowNeeds(Previous), "refresh");
        SetButtons(off.Length > 0 ? [again.Button(), new Command(Lang.Count("needs.go", off.Length), () => manager.TurnOn(off), "shield").Button(Look.Main)] : [again.Button()]);
    }
}

/// <summary>A backup is proven only when it came back once. This does it without touching the Linux that it was made of.</summary>
internal sealed class TryPanel : SidePanel
{
    public TryPanel(Saved backup, string folder, long needs, Func<string, Task> go)
    {
        (Title, Detail) = (Lang.Say("try.title"), BackupPanel.Named(backup));
        var place = new PathField(Lang.Say("try.folder"), PathMode.Folder, "trial") { Value = folder, MayBeNew = true, IsWritten = true, Needs = needs, Help = Lang.Say("try.folder.why", Lang.Size(needs)) };
        var form = new Form(place);
        Body = new Stack(Words.Body(Lang.Say("try.lead")), new PanelLine("restore", Lang.Say("try.one"), Lang.Say("try.one.why")), new PanelLine("compare", Lang.Say("try.two"), Lang.Say("try.two.why")), new PanelLine("delete", Lang.Say("try.three"), Lang.Say("try.three.why")), States.Trust(backup), form, new PanelLine("shield", Lang.Say("try.safe", backup.Linux), Lang.Say("try.safe.why")));
        SetButtons(form.Submit(Lang.Say("try.go"), () => go(place.Value), "backupVerified").Button(Look.Main));
    }
}
