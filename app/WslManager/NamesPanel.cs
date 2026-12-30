using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>
/// Folders that disks used before. The person ticks what goes, nothing is ticked beforehand. The sure ones stand on top, and one that holds files has no tick box.
/// </summary>
internal sealed class NamesPanel : AskedPanel
{
    private readonly MainWindow window;
    private readonly IManager manager;
    private readonly LinuxRow row;
    private readonly List<(CheckBox Tick, FolderName Name)> choices = [];
    private readonly Command remove;

    public NamesPanel(MainWindow window, IManager manager, LinuxRow row)
    {
        (this.window, this.manager, this.row) = (window, manager, row);
        Title = Lang.Say("names.title", row.Name);
        remove = new Command(Go(), () => Remove([.. choices.Where(choice => choice.Tick.IsChecked == true).Select(choice => choice.Name)]), "delete");
    }

    /// <param name="also">Folders that the person named. They stand here also when they have to stay, with the reason.</param>
    public void Fill(IReadOnlyList<FolderName> names, IReadOnlyList<string> also)
    {
        var other = new Command(Lang.Say("names.other"), () => { Another(also).Show(window); }, "folder");
        choices.Clear();
        List<UIElement> lines = [Words.Small(Lang.Say("names.lead"))];
        foreach (var name in names.Where(name => name.Removable).OrderByDescending(name => name.Sure).ThenBy(name => name.Folder, StringComparer.Ordinal))
        {
            string born = name.Born is { } time ? Lang.Date(DateTimeOffset.FromUnixTimeSeconds(time).LocalDateTime) : "";
            var tick = Choice.Tick(name.Folder, name.Sure ? Lang.Say("names.sure", name.By, born) : Lang.Say("names.perhaps", name.Owner is null or "root" ? Lang.Say("names.root") : name.Owner, born));
            // A screen reader ticks a box without a click.
            tick.Checked += (_, _) => Draw();
            tick.Unchecked += (_, _) => Draw();
            choices.Add((tick, name));
            lines.Add(new PanelLine(tick));
        }
        foreach (var name in names.Where(name => !name.Removable && (name.State == "files" || also.Contains(name.Folder))))
            lines.Add(name.State == "files"
                ? new PanelLine("folder", name.Folder, Holds(name), new Command(Lang.Say("names.show"), () => manager.OpenFiles(row.Target, name.Folder)).Button(Look.Link))
                : new PanelLine("folder", name.Folder, Lang.Say("names.stays." + name.State)));
        if (lines.Count == 1) lines[0] = Words.Body(Lang.Say("names.left"));
        Body = new Stack([.. lines]);
        SetButtons(other.Button(Look.Quiet), remove.Button(Look.Main));
        Draw();
    }

    /// <summary>What is in it. A folder that holds only empty folders says so, and one that is too large to be counted in a moment says "more than".</summary>
    private static string Holds(FolderName name) => name.Why == "other" ? Lang.Say("names.nofolder") : name.Count == 0 && name.Folders > 0 ? Lang.Count("names.folders", name.Folders) : Lang.Count(name.Complete ? "names.files" : "names.files.more", name.Count, Lang.Size(name.Size));

    /// <summary>Each name goes for itself. One that changed meanwhile stays and is named, and the others are done.</summary>
    private async Task Remove(FolderName[] chosen)
    {
        int gone = 0;
        List<string> wrong = [];
        foreach (var name in chosen)
        {
            try { await manager.FreeName(row.Target, name, default); gone++; }
            catch (Problem problem) { wrong.Add(Problems.Say(problem, name.Folder)); }
        }
        try { await window.ShowNames(row, this); }
        finally
        {
            if (gone > 0) Say(window, Outcome.Verified, Lang.Count("names.gone", gone));
            foreach (string words in wrong) Say(window, Outcome.Warning, words);
        }
    }

    /// <summary>A folder that isn't in the list. The app only looks at it, and then it stands in the list with what can be done.</summary>
    private AskedPanel Another(IReadOnlyList<string> also)
    {
        var folder = new TextBox();
        var field = new Field(Lang.Say("names.other.folder"), folder, Lang.Say("names.other.help"));
        var form = new Form(field);
        form.Check(field, () => folder.Text.Trim() is ['/', _, ..] ? null : Lang.Say("names.other.wrong"));
        var panel = new AskedPanel { Title = Lang.Say("names.other.title", row.Name), Detail = row.System, Previous = this, Body = new Stack(Words.Body(Lang.Say("names.other.lead")), form) };
        panel.SetButtons(form.Submit(Lang.Say("names.other.go"), () =>
        {
            string[] named = [.. also, folder.Text.Trim().TrimEnd('/')];
            return panel.Ask(window, Asked.Linux(row), stop => Developers.Unless(manager.Names(row.Target, named, stop)), names => { window.Fill(this, row, names, named); window.Open(this); });
        }).Button(Look.Main));
        return panel;
    }

    private static string Go(params FolderName[] names) => names.Length switch
    {
        0 => Lang.Say("names.go.none"),
        1 => Lang.Say("names.go", names[0].Folder),
        _ => Lang.Count("names.go.many", names.Length)
    };

    private void Draw()
    {
        var ticked = choices.Where(choice => choice.Tick.IsChecked == true).ToArray();
        remove.Words = Go([.. ticked.Select(choice => choice.Name)]);
        remove.Off = ticked.Length == 0 ? Lang.Say("names.none") : null;
        remove.IsHidden = choices.Count == 0;
    }
}
