using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>The pages around the first Linux of a PC: what was found from before, what Windows still needs, the restart and the password.</summary>
internal static class FirstPages
{
    /// <summary>The PC had Linux before, or its backups lie on a drive. One press brings all of it back. A damaged one is named and left out.</summary>
    public static UIElement Found(IReadOnlyList<FoundLinux> all, Action<IReadOnlyList<FoundLinux>> bring, Func<Task> fresh)
    {
        var ticks = all.Where(one => one.Problem.Length == 0).Select(one =>
        {
            var tick = Choice.Tick(one.Name, States.About(one));
            // Another program made it, or a hand. Only the person knows whether it is still used there.
            tick.IsChecked = !one.IsForeign && one.Account.Length == 0;
            return (Tick: tick, One: one);
        }).ToArray();
        FoundLinux[] Chosen() => [.. ticks.Where(line => line.Tick.IsChecked == true).Select(line => line.One)];
        string Go() => Chosen().Length is > 0 and var count ? Lang.Count("found.go", count) : Lang.Say("found.go.none");
        var go = new Command(Go(), () => bring(Chosen()), "restore");
        // Each ticked one that another program made, or that has no checksum, gets its own line before the button.
        var words = new Stack();
        void Draw()
        {
            (go.Words, go.Off) = (Go(), Chosen().Length > 0 ? null : Lang.Say("found.none"));
            words.Children.Clear();
            foreach (var one in Chosen())
                if (States.Trust(one) is { } word) { word.Title = one.Name + ": " + word.Title; words.Children.Add(word); }
        }
        foreach (var (tick, _) in ticks) { tick.Checked += (_, _) => Draw(); tick.Unchecked += (_, _) => Draw(); }
        Draw();
        var other = States.Leads("add", Lang.Say("found.fresh"), Lang.Say("found.fresh.why"), fresh);
        return new Stack([new PageTitle(Lang.Say("found.title"), Lang.Say("found.lead")), .. ticks.Select(line => new PanelLine(line.Tick)),
            .. all.Where(one => one.Problem.Length > 0).Select(States.Unusable),
            words, new Cluster(go.Button(Look.Main)), Words.Small(Lang.Say("found.stays")), other]);
    }

    /// <summary>Something that only the person can change on this PC, step by step. The page notices by itself when it was done.</summary>
    public static UIElement Blocked(string what, Func<Task> look)
    {
        var steps = new Instructions();
        for (int step = 1; step <= 4; step++) steps.Add(Lang.Say($"blocked.{what}.{step}"), Lang.Say($"blocked.{what}.{step}.why"));
        // The setting itself is the first thing that a person reads.
        var answer = new ResultHeader();
        answer.Show(Answer.Partly, Lang.Say($"blocked.{what}.title"), Lang.Say($"blocked.{what}.lead"), new Command(Lang.Say("blocked.again"), look, "refresh"), new Command(Lang.Say("blocked.help"), () => AppShell.Current?.ShowHelp("start")), Lang.Say($"blocked.{what}.names"));
        return new Stack(answer, Words.Section(Lang.Say("blocked.how")), steps);
    }

    /// <param name="opens">Windows opens the app again by itself.</param>
    public static UIElement Restart(string name, bool opens, Func<Task> now, Action later)
    {
        var answer = new ResultHeader();
        answer.Show(Answer.Partly, Lang.Say("restart.title"), Lang.Say(opens ? "restart.why" : "restart.why.open", name), new Command(Lang.Say("restart.now"), now, "restart"), new Command(Lang.Say("restart.later"), later), Lang.Say("restart.note"));
        return answer;
    }

    /// <summary>The password is typed in the window of Linux, never here. A window that was closed changed nothing, and the page says so.</summary>
    public static UIElement Password(string name, string user, Func<Task<bool>> choose, Action done)
    {
        var said = new Notice { Outcome = Outcome.Warning, Message = Lang.Say("password.not"), Visibility = Visibility.Collapsed };
        var steps = new Instructions().Add(Lang.Say("password.1", name), Lang.Say("password.1.why")).Add(Lang.Say("password.2"), Lang.Say("password.2.why")).Add(Lang.Say("password.3"), Lang.Say("password.3.why")).Add(Lang.Say("password.4", name), Lang.Say("password.4.why", name));
        var open = new Command(Lang.Say("password.open", name), async () =>
        {
            if (await choose()) done();
            else said.Visibility = Visibility.Visible;
        }, "terminal");
        return new Stack(new PageTitle(Lang.Say("password.title", user), Lang.Say("password.lead", name)), steps, said,
            new Cluster(open.Button(Look.Main), new Command(Lang.Say("password.later"), done).Button(Look.Quiet)), Words.Small(Lang.Say("password.later.why")));
    }
}
