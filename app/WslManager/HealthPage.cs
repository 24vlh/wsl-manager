using System.Windows;
using System.Windows.Automation;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>
/// How WSL is, part by part, with one step for each part that needs one, and when it was looked at last. Nothing is looked at before the person asks for it.
/// Below stand the disks that can be a Linux and that this app can't use as they are.
/// </summary>
internal sealed class HealthPage
{
    private static readonly Dictionary<string, string> Signs = new() { ["wsl"] = "laptop", ["disks"] = "physicalDrive", ["space"] = "freeSpace", ["starts"] = "power", ["login"] = "signIn", ["internet"] = "globe", ["network"] = "wired" };
    /// <summary>After this time a good answer says how it was, and not how it is.</summary>
    private static readonly TimeSpan Fresh = TimeSpan.FromDays(7);

    private readonly MainWindow window;
    private readonly IManager manager;
    private readonly CancellationToken closing;
    private readonly ResultHeader answer = new();
    private readonly Stack parts = new(), disks = new();
    private readonly Command check, stop, look;
    private readonly Dictionary<string, Finding> seen = [];
    private CancellationTokenSource? checking;
    private string now = "";
    private Pc? pc;
    private IReadOnlyList<LostDisk>? lost;

    public HealthPage(MainWindow window, IManager manager, CancellationToken closing)
    {
        (this.window, this.manager, this.closing) = (window, manager, closing);
        check = new Command(Lang.Say("health.check"), () => Check(null), "inspect");
        stop = new Command(Lang.Say("health.stop"), () => checking?.Cancel(), "stop");
        look = new Command(Lang.Say("health.lost.look"), LookForDisks, "search");
        // The buttons stay where they are while the lines change, so the keyboard keeps its place.
        Page = new ContentPage(new Stack(new Ends(Words.Section(Lang.Say("health.parts")), stop.Button(Look.Quiet)), parts, Words.Section(Lang.Say("health.lost")), Words.Small(Lang.Say("health.lost.why")), disks, new Cluster(look.Button()))) { Tools = answer };
        Draw();
    }

    public UIElement Page { get; }
    public Command Now => check;

    /// <returns>How many parts need the person, for the name of the page.</returns>
    public int Fill(Pc pc)
    {
        this.pc = pc;
        if (checking is null) Draw();
        if (lost is { Count: > 0 } seen) _ = Renew(seen);
        return manager.LastCheck?.Found.Count(finding => finding.IsGood == false) ?? 0;
    }

    /// <param name="row">The Linux that is started for it. Null takes the default.</param>
    public async Task Check(LinuxRow? row)
    {
        if (checking is not null) return;
        using var mine = checking = CancellationTokenSource.CreateLinkedTokenSource(closing);
        seen.Clear();
        now = Checkup.All[0];
        Draw();
        void Show(Action change) => window.Dispatcher.InvokeAsync(() => { if (checking != mine) return; change(); Draw(); });
        try { await manager.CheckHealth(row?.Target, part => Show(() => now = part), finding => Show(() => seen[finding.Id] = finding), mine.Token); }
        catch (OperationCanceledException) { }
        finally
        {
            checking = null;
            Draw();
        }
    }

    private void Draw()
    {
        var last = manager.LastCheck;
        (check.IsHidden, stop.IsHidden) = (checking is not null, checking is null);
        if (checking is not null) answer.Run(Lang.Say("health.doing." + now));
        else if (last is null) answer.Show(Answer.Unknown, Lang.Say("health.never"), Lang.Say("health.never.why"), check);
        else
        {
            string when = Lang.Say(last.Name.Length > 0 ? "health.when" : "health.when.none", Lang.When(last.At), last.Name);
            var wrong = last.Found.Where(finding => finding.IsGood == false).ToArray();
            if (wrong.Length > 0) answer.Show(Answer.No, Lang.Count("health.wrong", wrong.Length), wrong.Length == 1 ? Says(wrong[0], last.Name) : "", check, note: when);
            else if (Lang.Now - last.At > Fresh) answer.Show(Answer.Outdated, Lang.Say("health.old"), Lang.Say("health.old.why"), check, note: when);
            else if (last.Of("starts") is { IsGood: null } skipped) answer.Show(Answer.Partly, Lang.Say("health.partly"), Says(skipped, last.Name), check, note: when);
            else answer.Show(Answer.Yes, Lang.Say("health.good"), "", check, note: when);
        }
        parts.Children.Clear();
        // How Windows connects Linux is nothing that a person has to know as long as it is as usual.
        foreach (string part in Checkup.All.Where(part => part != "network" || Of(part)?.IsGood == false))
            foreach (var line in Line(part, Of(part), last?.Name ?? "")) parts.Children.Add(line);
        Finding? Of(string part) => checking is null ? last?.Of(part) : seen.GetValueOrDefault(part);
    }

    private IEnumerable<UIElement> Line(string part, Finding? finding, string name)
    {
        var state = new RowState();
        if (finding is null)
        {
            (state.State, state.SymbolName, state.Label) = (State.Inactive, checking is null ? "neverDone" : "clock", Lang.Say(checking is null ? "health.state.never" : part == now ? "health.state.now" : "health.state.waits"));
            state.IsRunning = checking is not null && part == now;
            yield return new PanelLine(Signs[part], Lang.Say("health.part." + part), Lang.Say("health.about." + part), state);
            yield break;
        }
        (state.State, state.SymbolName, state.Label) = finding.IsGood switch
        {
            true => (State.Active, "check", Lang.Say("health.state.good")),
            false => (State.Error, null, Lang.Say("health.state.wrong")),
            _ => (State.Inactive, "skip", Lang.Say("health.state.skipped"))
        };
        var step = checking is null && finding.IsGood == false ? Step(finding, name) : null;
        yield return new PanelLine(Signs[part], Lang.Say("health.part." + part), Says(finding, name), step is null ? state : new Cluster(state, step.Button())) { DetailState = finding.IsGood == false ? State.Error : State.Normal };
        if (finding is not { IsGood: false, Detail.Length: > 0 }) yield break;
        var exact = new OutputText { Height = 110 };
        AutomationProperties.SetName(exact, Lang.Say("cause.exact"));
        foreach (string text in finding.Detail.Split('\n')) exact.AddLine(text);
        yield return new Disclosure(Lang.Say("cause.show"), Lang.Say("cause.hide"), exact);
    }

    /// <summary>What was seen in this part, in one or two sentences.</summary>
    internal static string Says(Finding one, string name)
    {
        if (one.IsGood == true)
            return one.Id switch
            {
                "wsl" => Lang.Say("windows.version", one.Fact("version")),
                "disks" => one.Fact("count") is "0" or "" ? Lang.Say("health.disks.none") : Lang.Count("health.disks.good", long.Parse(one.Fact("count"), System.Globalization.CultureInfo.InvariantCulture)),
                "space" => one.Fact("folder").Length == 0 ? Lang.Say("health.disks.none") : Lang.Say("health.space.good", States.Drive(one.Fact("folder")), Lang.Size(long.Parse(one.Fact("free"), System.Globalization.CultureInfo.InvariantCulture))),
                "starts" => Lang.Say("health.starts.good", one.Fact("name")),
                "login" => Lang.Say("health.login.good", one.Fact("name"), one.Fact("user")),
                _ => Lang.Say("health.internet.good", one.Fact("name"))
            };
        if (one.Problem is not { } problem) return Lang.Say(name.Length == 0 && one.Id == "starts" ? "health.nolinux" : "health.needs");
        // While the check still runs, only the part itself says which Linux it is about.
        if (one.Fact("name") is { Length: > 0 } own) name = own;
        return (one.Id, one.IsGood) switch
        {
            ("wsl", false) => Lang.Say(problem.Code == Problem.OldWsl ? "health.wsl.old" : "health.wsl.gone", one.Fact("version")),
            ("disks", false) => Lang.Count("health.disks.gone", long.TryParse(one.Fact("count"), out long count) ? count : 1, one.Fact("name")),
            ("login", false) => Lang.Say(one.Fact("gone").Length > 0 ? "health.login.gone" : "health.login.wrong", name),
            ("internet", false) when one.Fact("why") is { Length: > 0 } why => Lang.Say("health.internet." + why, one.Fact("name")),
            _ => Problems.Say(problem, name)
        };
    }

    /// <summary>What helps now. Nothing when the list says that it is well again meanwhile, or when only something outside this app helps.</summary>
    private Command? Step(Finding wrong, string name)
    {
        if (pc is null) return null;
        LinuxRow? named = window.Named(name);
        Command Go(string words, Func<Task> go, string glyph) => new(Lang.Say(words), go, glyph);
        switch (wrong.Id)
        {
            case "wsl": return wrong.ProblemCode == Problem.OldWsl ? Go("health.do.update", window.ShowWindows, "renew") : Go("health.do.repair", () => window.ShowRepair(), "maintenance");
            case "disks": return pc.Linux.FirstOrDefault(row => row.Id == wrong.Fact("id") && row.NeedsYou) is { } gone ? window.Act(gone.Id) : null;
            case "space": return pc.Linux.Where(row => row.IsMine && !row.NeedsYou && States.Drive(row.Linux.Folder).Equals(States.Drive(wrong.Fact("folder")), StringComparison.OrdinalIgnoreCase)).MaxBy(row => row.Bytes) is { } largest
                ? Go("health.do.room", () => window.ShowRoom(largest), "freeSpace") : null;
            case "starts" when wrong.ProblemCode == Problem.ReadOnly: return Go("health.do.restart", window.ShowWindows, "shutDown");
            case "starts": return named is { NeedsYou: true } ? window.Act(named.Id) : null;
            case "network": return Go("health.do.network", window.ShowNetwork, "maintenance");
            case "login": return named is { NeedsYou: false } ? Go("health.do.login", () => window.ShowAccess(named), "signIn") : null;
            default: return Go("health.do.restart", window.ShowWindows, "shutDown");
        }
    }

    // ---- Disks that this app can't use as they are

    public async Task LookForDisks()
    {
        lost = await manager.LostDisks(closing);
        DrawDisks();
    }

    /// <summary>One that was restored or added meanwhile leaves the list by itself.</summary>
    private async Task Renew(IReadOnlyList<LostDisk> seen)
    {
        var now = await manager.StillLost(seen);
        if (lost != seen || now.Count == seen.Count) return;
        lost = now;
        DrawDisks();
    }

    private void DrawDisks()
    {
        disks.Children.Clear();
        if (lost is { Count: 0 }) disks.Children.Add(Words.Body(Lang.Say("health.lost.none")));
        foreach (var one in lost ?? [])
        {
            string size = Lang.Size(one.Bytes), when = Lang.When(one.Changed);
            disks.Children.Add(one.IsDamaged
                ? new PanelLine("physicalDrive", one.Name, Lang.Say("health.lost.damaged", one.File, size, when), new Command(Lang.Say("saved.show"), () => manager.ShowFile(one.File), "openFolder").Button(Look.Quiet)) { DetailState = State.Caution }
                : one.IsDeleted
                ? new PanelLine("delete", one.Name, Lang.Say(one.From.Length > 0 ? "health.lost.bin" : "health.lost.bin.only", States.Drive(one.File), one.From, size, when), new Command(Lang.Say("health.lost.bin.open"), manager.OpenBin, "openFolder").Button())
                : new PanelLine("physicalDrive", one.Name, Lang.Say("health.lost.unread", one.File, size, when),
                    new Cluster(new Command(Lang.Say("saved.show"), () => manager.ShowFile(one.File), "openFolder").Button(Look.Quiet), new Command(Lang.Say("health.lost.try"), () => window.ShowAdd(one.File), "importFile").Button())));
        }
    }
}
