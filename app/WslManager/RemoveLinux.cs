using System.IO;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>Removing a Linux for good: a yes to exactly what goes and what stays, and then its name.</summary>
internal static class RemoveLinux
{
    public static async Task Start(MainWindow window, IManager manager, LinuxRow row)
    {
        // Without its disk only the entry can go. The disk comes back with its drive.
        if (row.NeedsYou) { await TakeOff(window, manager, row); return; }
        var backups = await manager.Backups(row.Target, default);
        var saved = await manager.SavedDisks(row.Target, default);
        var wrong = await CloseFirst.Run(window, manager, row, async use =>
        {
            var first = new ConfirmPanel(Lang.Say("remove.title", row.Name), Lang.Say("remove.next"), Lang.Say(!row.IsMine ? "remove.other" : backups.Count > 0 ? "remove.message" : "remove.message.last", row.Name, row.Owner), danger: false)
                .Goes(Lang.Say("remove.goes", row.Name, Lang.Size(row.Bytes), States.Drive(row.Linux.Folder)))
                .Stays([.. backups.Count > 0 ? [Lang.Count("remove.stays", backups.Count, Path.GetDirectoryName(backups[0].File)!, row.Name)] : (string[])[], .. use.Disks.Where(disk => disk.Kind == "disk").Select(disk => Lang.Say("remove.disk", disk.Folder)), .. saved.Select(disk => Lang.Say("remove.saved", disk.Name, disk.File, row.Name)), .. window.HasOthers(row) ? [Lang.Say("remove.others")] : (string[])[]]);
            if (row.IsMine) first.Backup(backups.Count > 0 ? States.When(backups[0].Made) : Lang.Say("remove.nobackup"), backups.Count > 0 ? State.Normal : State.Caution);
            // Whoever sees the date and wants a newer one makes it here, and comes back to this question from its result.
            if (row.IsMine) first.With(new Cluster(new Command(Lang.Say("do.backup"), () => { CloseFirst.BeginBackup(window, manager, row, next: new Command(Lang.Say("remove.again", row.Name), () => Start(window, manager, row), "delete")); }, "backup").Button()));
            if (!use.IsFree) first.With(CloseFirst.Lines(row.Name, use));
            return await window.Ask(first) && await window.Ask(new ConfirmPanel(Lang.Say("remove.name", row.Name), Lang.Say("remove.go", row.Name), backups.Count > 0 ? Lang.Say("remove.last", row.Name, Lang.When(backups[0].Made)) : Lang.Say("remove.last.none", row.Name)).Type(row.Name));
        }, use => manager.Remove(row.Target, row.Name, use));
        if (wrong?.Code == Problem.OtherFiles)
            window.Open(OtherFiles(row, wrong, () => { MainWindow.ShowFolder(row.Linux.Folder); return Task.CompletedTask; }, () => Start(window, manager, row)));
    }

    private static async Task TakeOff(MainWindow window, IManager manager, LinuxRow row)
    {
        // Nothing is lost, so the button isn't red. But whoever types the name has not agreed with Enter yet.
        if (await window.Ask(new ConfirmPanel(Lang.Say("takeoff.title", row.Name), Lang.Say("takeoff.go"), Lang.Say("takeoff.message", States.Drive(row.Linux.Folder)), danger: false) { IsDeliberate = true }
            .Goes(Lang.Say("takeoff.goes", row.Name)).Stays(Lang.Say("takeoff.stays", row.Linux.Folder), Lang.Say("takeoff.backups")).Type(row.Name)))
            await window.Order(row, () => manager.TakeOff(row.Target, row.Name));
    }

    /// <summary>Windows would delete everything in the folder, also what the person put there. So nothing was removed.</summary>
    private static SidePanel OtherFiles(LinuxRow row, Problem problem, Func<Task> open, Func<Task> again)
    {
        string[] files = problem.Facts.GetValueOrDefault("files", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var panel = new SidePanel { Title = Lang.Say("otherfiles.title", row.Name), Detail = row.Linux.Folder, Body = new Stack([Words.Body(Lang.Say("otherfiles.why")), .. files.Select(file => new PanelLine("file", file))]) };
        panel.SetButtons(new Command(Lang.Say("otherfiles.again"), again).Button(), new Command(Lang.Say("otherfiles.open"), open, "openFolder").Button(Look.Main));
        return panel;
    }
}
