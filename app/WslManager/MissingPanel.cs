using System.Windows;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>A Linux whose disk is not in its place. The app searches every drive by itself, so only what the person can do stands here.</summary>
internal sealed class MissingPanel : SidePanel
{
    /// <summary>The Linux that it is about.</summary>
    public string Of { get; }
    private readonly (bool, bool, bool) facts;
    private static (bool IsDeleted, bool IsSought, bool IsThere) Facts(LinuxRow row, Pc pc) => (row.Found is { IsDeleted: true }, row.IsSought, pc.Drives.Any(one => one.Name.Equals(States.Drive(row.Linux.Folder), StringComparison.OrdinalIgnoreCase)));

    /// <summary>What it says is still so.</summary>
    public bool Holds(LinuxRow row, Pc now) => facts == Facts(row, now);

    public MissingPanel(MainWindow window, IManager manager, LinuxRow row, Pc pc)
    {
        string drive = States.Drive(row.Linux.Folder);
        (Of, facts) = (row.Id, Facts(row, pc));
        bool isThere = pc.Drives.Any(one => one.Name.Equals(drive, StringComparison.OrdinalIgnoreCase));
        (Title, Detail) = (row.Name, row.System);
        var state = new RowState();
        (state.State, state.SymbolName, state.Label, _) = States.Now(row);
        Status = state;

        LineButton Leads(string glyph, string what, string detail, Func<Task> go) => States.Leads(glyph, Lang.Say("missing." + what, row.Name), detail, go);
        bool isDeleted = row.Found is { IsDeleted: true };
        List<UIElement> ways = [Words.Body(isDeleted ? Lang.Say("missing.bin", row.Name, States.Drive(row.Found!.File)) : Lang.Say((isThere ? "missing.gone" : "missing.was") + (row.IsSought ? ".yet" : ""), row.Linux.Folder, drive))];
        if (row.IsSought) ways.Add(new PanelLine("search", Lang.Say("missing.look"), Lang.Say("missing.look.why"), new RowState { IsRunning = true, Label = Lang.Say("missing.looking") }) { IsBoxed = true });
        if (isDeleted) ways.Add(Leads("delete", "bin.open", Lang.Say("missing.bin.why", row.Name), manager.OpenBin));
        else if (!isThere)
            ways.Add(new PanelLine("usbDrive", Lang.Say("missing.connect", drive), Lang.Say("missing.connect.why", row.Name), new RowState { IsRunning = true, Label = Lang.Say("missing.waiting") }) { IsBoxed = true });
        ways.Add(Leads("file", "choose", Lang.Say("missing.choose.why"), () => window.ChooseDisk(row)));
        if (row.Last is { } last) ways.Add(Leads("restore", "backup", Lang.Say("missing.backup.why", States.When(last.Made)), () => { window.ShowBeside(row, last); return Task.CompletedTask; }));
        ways.Add(Leads("delete", "takeoff", Lang.Say("missing.takeoff.why"), () => RemoveLinux.Start(window, manager, row)));
        Body = new Stack([.. ways]);
    }
}
