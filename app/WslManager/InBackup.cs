using System.IO;
using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>Look through a backup and copy what is needed to a new folder, in the Linux itself or in Windows. Nothing that is there is replaced, and the backup stays as it is.</summary>
internal sealed class FilesPanel : AskedPanel
{
    private readonly LinuxRow? row;
    private readonly Saved backup;

    /// <param name="row">Null when the Linux of this backup is gone.</param>
    public FilesPanel(LinuxRow? row, Saved backup)
    {
        (this.row, this.backup, IsWide, FillsHeight) = (row, backup, true, true);
        (Title, Detail) = (Lang.Say("files.title"), Lang.Say("files.from", backup.Linux, Lang.When(backup.Made)));
    }

    /// <param name="go">What was ticked, the new folder, and whether that is in the Linux. There it is only a name.</param>
    public void Fill(IBackupFiles files, Func<IReadOnlyList<string>, string, bool, Task> go)
    {
        string owner = Path.GetFileName(files.Home);
        ContentPicker Picker(string root) => new(Lang.Say(root == files.Home ? "files.of" : "files.whole", owner), root, (at, _) => Task.FromResult<IReadOnlyList<ContentEntry>>(
            [.. files.In(at).Select(item => new ContentEntry(item.Path, item.Name, item.IsFolder, item.Bytes, item.Changed, item.Files))])) { CanTick = true };
        // Almost always it is something of the person. The rest of the system is one press away.
        var picker = Picker(files.Home);
        // The person misses something in the Linux, so that is where it goes at first. One that doesn't start can take nothing.
        string inside = $"{Lang.Say("files.inside")} {backup.Made:yyyy-MM-dd}";
        var intoLinux = Choice.Pick("where", Lang.Say("files.to.linux", backup.Linux), Lang.Say("files.to.linux.why", inside));
        var intoWindows = Choice.Pick("where", Lang.Say("files.to.windows"), Lang.Say("files.to.windows.why"));
        bool canTake = row is { NeedsYou: false };
        (canTake ? intoLinux : intoWindows).IsChecked = true;
        var folder = new PathField(Lang.Say("files.to"), PathMode.Folder, "files")
        {
            MayBeNew = true, IsWritten = true, Value = files.Into, Help = Lang.Say("files.to.why", Named(backup))
        };
        var copy = new Command(Lang.Say("files.go.none"), () => go([.. picker.Ticked.Select(entry => entry.Path)], intoLinux.IsChecked == true ? inside : Path.Combine(folder.Value, Named(backup)), intoLinux.IsChecked == true), "exportFile") { Off = Lang.Say("files.none") };
        void Draw()
        {
            copy.Off = picker.Ticked.Count == 0 ? Lang.Say("files.none") : null;
            copy.Words = picker.Ticked.Count == 0 ? Lang.Say("files.go.none") : Lang.Count("files.go", picker.Ticked.Count);
        }
        picker.TickedChanged += Draw;
        // Where it goes stands below what is chosen and scrolls with it where the text is very large.
        var below = new Stack();
        picker.Below = below;
        bool isAll = false;
        Command whole = null!;
        whole = new Command(Lang.Say("files.all"), () =>
        {
            isAll = !isAll;
            whole.Words = isAll ? Lang.Say("files.home", owner) : Lang.Say("files.all");
            picker.Below = null;
            picker = Picker(isAll ? "/" : files.Home);
            picker.Below = below;
            Body = picker;
            picker.TickedChanged += Draw;
            Draw();
        }, "folder");
        void Where() => folder.Visibility = intoWindows.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        intoWindows.Checked += (_, _) => Where();
        intoWindows.Unchecked += (_, _) => Where();
        Where();
        UIElement[] places = !canTake ? [folder] : [Choice.Group(Lang.Say("files.where"), intoLinux, intoWindows), folder];
        foreach (var part in ((UIElement?[])[.. places, States.Trust(backup)]).OfType<UIElement>()) below.Children.Add(part);
        Body = picker;
        SetButtons(whole.Button(Look.Quiet), copy.Button(Look.Main));
    }

    private static string Named(Saved backup) => $"{backup.Linux} {backup.Made:yyyy-MM-dd}";
}
