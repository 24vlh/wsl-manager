using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>
/// The form for a new Linux. Everything in it is decided already, so one press is enough. On a new PC it is the whole page, later it stands in the panel.
/// </summary>
internal sealed partial class NewLinux
{
    [GeneratedRegex("^[a-z][a-z0-9_-]{0,31}$")] internal static partial Regex Login { get; }
    // Logins that every system brings itself.
    private static readonly HashSet<string> Taken = ["root", "daemon", "bin", "sys", "adm", "mail", "news", "sync", "games", "man", "lp", "proxy", "backup", "list", "irc", "nobody", "sudo", "wheel", "users"];

    private readonly Pc pc;
    private readonly TextBox user;
    private readonly CheckBox password = Choice.Tick(Lang.Say("new.password"), Lang.Say("new.password.why"));
    private readonly CheckBox? first;
    private readonly Command go;
    private readonly Place place;
    private readonly TextBlock size = Words.Small("");
    private readonly ComboBox release = new() { DisplayMemberPath = nameof(App.Release.Name) };
    private readonly Field releaseField;
    private readonly Dictionary<(Distro System, string Release), long> sizes = [];
    private Distro system;

    /// <param name="download">How much a system downloads. The form does not wait for it, and without internet it says nothing.</param>
    public NewLinux(Pc pc, Func<Distro, string, Task<long>> download, Action<Wish> install, Func<Task>? bring = null)
    {
        this.pc = pc;
        var proposal = pc.Proposal;
        user = new TextBox { Text = proposal.User };
        var choices = proposal.Systems.Select(offer =>
        {
            var choice = Choice.Pick("system", Lang.Say("system." + offer) + (Of(offer) is [{ } only] ? " " + only.Name : ""), Lang.Say($"system.{offer}.why"));
            choice.IsChecked = offer == proposal.Systems[0];
            choice.Checked += (_, _) => Take(offer);
            return choice;
        }).ToArray();
        var userField = new Field(Lang.Say("new.user"), user, Lang.Say("new.user.help"));
        place = new Place(pc, proposal.Systems[0].ToString());
        releaseField = new Field(Lang.Say("new.release"), release, " ");
        release.SelectionChanged += (_, _) => { ShowSize(); if (Release.Length > 0 && !sizes.ContainsKey((system, Release))) _ = Measure(system, Release, download); };

        // The first one of the person becomes the default by itself, so only the next ones are asked about.
        if (pc.Linux.Any(row => row.IsMine))
            first = Choice.Tick(Lang.Say("new.first"), pc.Linux.FirstOrDefault(row => row.Linux.IsDefault) is { } now ? Lang.Say("new.first.why", now.Name) : Lang.Say("new.first.none"));

        Form = new Form(Choice.Group(Lang.Say("new.which"), choices), releaseField, size, userField, password, first, place.Line);
        Form.Check(userField, () => user.Text switch
        {
            "" => Lang.Say("new.user.missing"),
            var text when !Login.IsMatch(text) => Lang.Say("new.user.wrong"),
            var text when Taken.Contains(text) => Lang.Say("new.user.taken", text),
            _ => null
        });
        Form.Check(place.NameField, place.Wrong);
        go = Form.Submit(Go(proposal.Systems[0]), () => install(new Wish(system, place.Name, place.Folder, user.Text, password.IsChecked == true, first?.IsChecked == true, Release)));
        if (bring is not null) Before = States.Leads("restore", Lang.Say("new.before"), Lang.Say("new.before.how"), bring);
        Take(proposal.Systems[0]);
        foreach (var offer in proposal.Systems) if (!sizes.ContainsKey((offer, First(offer)))) _ = Measure(offer, First(offer), download);
    }

    private Form Form { get; }
    private LineButton? Before { get; }

    /// <summary>In the panel, beside the systems that are there already.</summary>
    public SidePanel Panel()
    {
        var panel = new SidePanel { Title = Lang.Say("install.new"), Detail = Lang.Say("install.new.detail"), Body = Form };
        panel.SetButtons(go.Button(Look.Main));
        return panel;
    }

    /// <summary>As the whole page, on a PC without a Linux.</summary>
    public UIElement Page() => new Stack([
        new PageTitle(Lang.Say("new.title"), Lang.Say("new.lead")), Form, new Cluster(go.Button(Look.Main)),
        .. pc.Proposal.NeedsWindows ? (UIElement[])[Words.Small(Lang.Say("new.windows"))] : [], .. Before is null ? (UIElement[])[] : [Before]]);

    private IReadOnlyList<Release> Of(Distro offer) => pc.Proposal.Releases?.GetValueOrDefault(offer) ?? [];

    private static string Go(Distro system) => Lang.Say("new.go", Lang.Say("system." + system));

    private string Release => (release.SelectedItem as Release)?.Id ?? "";
    private string First(Distro offer) => Of(offer) is [{ } first, ..] ? first.Id : "";

    private async Task Measure(Distro offer, string version, Func<Distro, string, Task<long>> download)
    {
        sizes[(offer, version)] = 0;
        sizes[(offer, version)] = await download(offer, version);
        ShowSize();
    }

    private void ShowSize()
    {
        long bytes = sizes.GetValueOrDefault((system, Release));
        string download = bytes > 0 ? Lang.Say("new.download", Lang.Size(bytes)) : "";
        var one = release.SelectedItem as Release;
        string until = one is null ? "" : Lang.Say("new.until", one.Until);
        string tools = one is { HasTools: false } && Of(system).FirstOrDefault(other => other.HasTools) is { } with ? Lang.Say("new.tools.not", with.Name) : "";
        string all = string.Join(". ", new[] { download, until, tools }.Where(text => text.Length > 0));
        (releaseField.Help, size.Text) = (all, all);
        size.Visibility = all.Length > 0 && releaseField.Visibility != Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Take(Distro chosen)
    {
        system = chosen;
        // One version is no choice. Then it stands in the name of the system.
        var offered = Of(chosen);
        release.ItemsSource = offered;
        release.SelectedItem = offered.FirstOrDefault();
        releaseField.Visibility = offered.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        go.Words = Go(chosen);
        place.Take(chosen.ToString());
        ShowSize();
    }
}
