using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;
using ShownJob = Jsy.Desktop.Job;
using ShownState = Jsy.Desktop.JobState;

namespace WslManager.App;

/// <summary>An installation in one place: while it works, after it was cut off, and when it is ready.</summary>
internal static class InstallPage
{
    /// <param name="ready">It is installed and has started once.</param>
    /// <param name="restart">Windows was changed and needs a restart before it can go on.</param>
    /// <param name="removed">The person gave it up, and nothing of it is left.</param>
    public static (UIElement Page, ShownJob Job) Make(AppShell window, IWork work, bool isFirst, Action ready, Action restart, Func<ShownJob, Task> removed)
    {
        string name = work.Now.Name;
        var job = Work.Show(work);
        var title = new PageTitle(Work.Title(work, job));
        var view = new JobView(job) { SaysState = false }; // The title says it.
        var giveUp = new Command(Lang.Say("install.giveup", name), async () =>
        {
            if (!await window.Ask(GiveUp(work))) return;
            await work.GiveUp(default);
            await removed(job);
        }, "delete");

        void Draw()
        {
            bool runs = job.IsActive || job.State == ShownState.Waiting;
            title.Title = Work.Title(work, job);
            title.Lead = !runs ? Lang.Say("install.stopped.lead") : work.Left is { } left ? Lang.Say("install.lead.left", Lang.Duration(TimeSpan.FromMinutes(Math.Max(1, Math.Ceiling(left.TotalMinutes))))) : Lang.Say("install.lead");
            giveUp.IsHidden = runs;
            if (work.Now.ProblemCode == Problem.RestartNeeded && !runs) { job.Changed -= Draw; restart(); return; }
            if (job.State != ShownState.Done) return;
            job.Changed -= Draw;
            ready();
        }
        job.Changed += Draw;
        Draw();
        return (new Stack(title, view, isFirst ? new PanelLine("information", Lang.Say("welcome.title"), Lang.Say("welcome.why")) : null, new Cluster(view.StopButton(), giveUp.Button(Look.Quiet))), job);
    }

    /// <summary>What an installation left behind. It names exactly what goes.</summary>
    private static ConfirmPanel GiveUp(IWork work)
    {
        var now = work.Now;
        List<string> goes = [];
        if (now.Steps.FirstOrDefault(step => step.Id == "download") is { Done: > 0 } download) goes.Add(Lang.Say("install.giveup.goes.download", Lang.Size(download.Done)));
        if (now.Steps.Any(step => step.Id is "create" or "prepare" or "try" && step.State != StepState.Waiting)) goes.Add(Lang.Say("install.giveup.goes.half", now.Name, States.Drive(work.Folder)));
        return new ConfirmPanel(Lang.Say("install.giveup.title", now.Name), Lang.Say("install.giveup.go"), Lang.Say("install.giveup.message"), danger: false)
            .Goes([.. goes]).Stays(Lang.Say("install.giveup.stays"));
    }

    private static string Release(IWork work) => (work as IHasRelease)?.Release ?? "";

    public static UIElement Ready(MainWindow window, IWork work, string backups, IManager manager, Action list)
    {
        string name = work.Now.Name;
        LineButton Leads(string glyph, string what, Func<Task> go) => States.Leads(glyph, Lang.Say("ready." + what), Lang.Say($"ready.{what}.why"), go);
        async Task<LinuxRow?> Its() => (await manager.Look(default)).Linux.FirstOrDefault(row => row.Name == name);
        var folder = new TextBox { Text = backups };
        // Off until the person wants it. It takes room on a drive.
        string Why() => Lang.Say(States.Drive(folder.Text) == States.Drive(work.Folder) ? "ready.backup.one" : "ready.backup.why", folder.Text);
        var weekly = Choice.Switch(Lang.Say("ready.backup"), Why());
        async void Plan(object? sender, RoutedEventArgs e)
        {
            bool isOn = weekly.IsChecked == true;
            BackupPlan? now = null;
            try
            {
                if (await Its() is not { } linux) return;
                now = linux.Plan;
                if (!isOn && now is not null) await manager.SetPlan(linux.Target, null);
                if (isOn && now?.Folder != folder.Text) await manager.SetPlan(linux.Target, (now ?? BackupPlan.Usual("")) with { Folder = folder.Text });
            }
            catch (Problem problem)
            {
                // The switch and the folder show what is true.
                if (isOn && now is not null) folder.Text = now.Folder; else weekly.IsChecked = !isOn;
                Problems.Tell(Problems.Say(problem, name));
            }
        }
        var where = new Summary(Lang.Say("ready.backup.where"), () => folder.Text, new PathField(Lang.Say("ready.backup.folder"), folder, _ => Pick.Folder("backups", Lang.Say("ready.backup.folder").Replace("_", ""))));
        weekly.Checked += Plan;
        // The folder can be chosen before the switch is on and after it. While somebody types, half a path is no folder.
        folder.TextChanged += (_, e) => { Choice.Explain(weekly, Why()); if (!folder.IsKeyboardFocused && weekly.IsChecked == true) Plan(folder, e); };
        folder.LostKeyboardFocus += (_, e) => { if (weekly.IsChecked == true) Plan(folder, e); };
        weekly.Unchecked += Plan;
        var answer = new ResultHeader();
        answer.Show(Answer.Yes, Lang.Say("ready.title", Release(work) is { Length: > 0 } version ? name + " " + version : name), Lang.Say("ready.why", work.User) + " " + Lang.Say("ready.where", work.Folder),
            new Command(Lang.Say("ready.open", name), async () => { if (await Its() is { } linux) await manager.Open(linux.Target); }, "terminal"),
            new Command(Lang.Say("ready.list"), list), Lang.Say("ready.note", name));
        return new Stack(answer, Words.Section(Lang.Say("ready.next")),
            Leads("article", "first", () => { window.ShowHelp("first"); return Task.CompletedTask; }),
            Leads("openFolder", "files", async () => { if (await Its() is { } linux) await manager.OpenFiles(linux.Target); }),
            Leads("code", "tools", async () => { if (await Its() is { } linux) await window.ShowTools(linux); }),
            weekly, where);
    }
}
