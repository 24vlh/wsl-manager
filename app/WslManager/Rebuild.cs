using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>
/// A fresh Linux beside one that is worn out, with the files that the person takes along. Everything that somebody would miss is ticked already.
/// What does not come is said before the press, because the person looks for it later in the new one.
/// </summary>
internal sealed class RebuildPanel : AskedPanel
{
    private readonly LinuxRow row;

    public RebuildPanel(LinuxRow row) => (this.row, Title, Detail) = (row, Lang.Say("rebuild.title", row.Name), row.System);

    public void Fill(Pc pc, LinuxData data, Func<Distro, string, Task<long>> download, Func<Wish, LinuxData, Task> go)
    {
        var systems = pc.Proposal.Systems;
        // The same system as now, when the app offers it. Most people want a clean one and no other one.
        var system = systems.FirstOrDefault(one => row.Linux.System.Contains(one.ToString(), StringComparison.OrdinalIgnoreCase) || row.System.StartsWith(one.ToString(), StringComparison.OrdinalIgnoreCase), systems[0]);
        var place = new Place(pc, row.Name);
        var size = Words.Small("");
        var choices = systems.Select(offer =>
        {
            var choice = Choice.Pick("system", Lang.Say("system." + offer), Lang.Say($"system.{offer}.why"));
            choice.IsChecked = offer == system;
            choice.Checked += (_, _) => { system = offer; _ = Measure(); };
            return choice;
        }).ToArray();
        var password = Choice.Tick(Lang.Say("new.password"), Lang.Say("new.password.why"));

        var items = data.Items.OrderByDescending(item => item.Bytes).Select(item => (Tick: Tick(item.Name, item.Bytes, item.IsUsual), Item: item)).ToArray();
        var volumes = data.Volumes.OrderByDescending(volume => volume.Bytes).Select(volume => (Tick: Tick(volume.Name, volume.Bytes, true), Volume: volume)).ToArray();
        LinuxData Chosen() => data with { Items = [.. items.Where(one => one.Tick.IsChecked == true).Select(one => one.Item)], Volumes = [.. volumes.Where(one => one.Tick.IsChecked == true).Select(one => one.Volume)] };
        string Taken()
        {
            var chosen = Chosen();
            return chosen.Items.Count == 0 ? Lang.Say("rebuild.files.none") : Lang.Count("rebuild.files.words", chosen.Items.Count, Lang.Size(chosen.Items.Sum(item => item.Bytes)), data.Items.Count);
        }
        Stack Boxes(IEnumerable<CheckBox> ticks) => new([.. ticks.Select(tick => new PanelLine(tick))]);
        var files = new Summary(Lang.Say("rebuild.files", data.Home), Taken, Boxes(items.Select(one => one.Tick)));
        foreach (var (tick, _) in items) { tick.Checked += (_, _) => files.Refresh(); tick.Unchecked += (_, _) => files.Refresh(); }

        var form = new Form(Choice.Group(Lang.Say("new.which"), choices), size, place.Line, files, password);
        form.Check(place.NameField, place.Wrong);
        List<UIElement> lines = [Words.Body(Lang.Say("rebuild.lead", row.Name)), form];
        if (volumes.Length > 0) lines.AddRange([Words.Section(Lang.Say("rebuild.volumes")), Words.Small(Lang.Say("rebuild.volumes.why")), Boxes(volumes.Select(one => one.Tick))]);
        lines.AddRange([Words.Section(Lang.Say("rebuild.without")), new PanelLine("code", Lang.Say("rebuild.programs"), Lang.Say("rebuild.programs.why", row.Name)), new PanelLine("physicalDrive", Lang.Say("rebuild.outside"), Lang.Say("rebuild.outside.why"))]);
        if (data.Others.Count > 0) lines.Add(new PanelLine("archive", Lang.Say("rebuild.others", string.Join(", ", data.Others)), Lang.Say("rebuild.others.why")) { DetailState = State.Caution });
        if (data.Unnamed > 0) lines.Add(new PanelLine("file", Lang.Count("rebuild.unnamed", data.Unnamed), Lang.Say("rebuild.unnamed.why")) { DetailState = State.Caution });
        lines.AddRange(CloseFirst.Before(row));
        Body = new Stack([.. lines]);
        SetButtons(form.Submit(Lang.Say("rebuild.go"), () => go(new Wish(system, place.Name, place.Folder, data.User, password.IsChecked == true), Chosen()), "addComputer").Button(Look.Main));
        _ = Measure();

        async Task Measure()
        {
            var asked = system;
            long bytes = await download(asked, "");
            if (asked != system) return;
            size.Text = bytes > 0 ? Lang.Say("new.download", Lang.Size(bytes)) : "";
            size.Visibility = bytes > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static CheckBox Tick(string name, long bytes, bool isUsual)
    {
        // The others are left behind by programs, which make them again.
        var tick = Choice.Tick(name, isUsual ? Lang.Size(bytes) : Lang.Say("rebuild.left", Lang.Size(bytes)));
        tick.IsChecked = isUsual;
        return tick;
    }
}
