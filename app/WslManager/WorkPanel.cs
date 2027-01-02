using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;
using ShownJob = Jsy.Desktop.Job;

namespace WslManager.App;

/// <summary>Running work of one Linux: its steps, how far it is, what stopping means, and at the end the result with the next step. Closing it stops nothing.</summary>
internal sealed class WorkPanel : SidePanel
{
    public IWork Work { get; }

    /// <param name="next">What the person does next when it is done.</param>
    /// <param name="besides">What the person has to know beside the work, for example what isn't in the backup.</param>
    /// <param name="restart">Restarts Windows, when the work or its last part waits for that.</param>
    /// <param name="discard">Takes the work back, with the large file that it kept.</param>
    public WorkPanel(IWork work, ShownJob job, Func<Task> restart, Func<Task> discard, string detail = "", Command? next = null, UIElement? besides = null)
    {
        (Work, Detail) = (work, detail);
        var view = new JobView(job) { DoneAction = next?.Button(), SaysState = false }; // The title says it.
        var meanwhile = Words.Small("");
        // The protection of Windows against ransomware. Afterwards the button of the result tries it again.
        var allow = Problems.Allow();
        var refused = new LineButton(allow, Lang.Say("refused.why"));
        // Nothing restarts Windows but this button. Whoever leaves it does that when it suits them.
        var again = new Command(Lang.Say("restart.now"), restart, "restart");
        var waits = new LineButton(again, Lang.Say("restart.note"));
        // A stopped check keeps the file, so that the next try only reads it. It can be very large.
        var drop = new Command(Lang.Say("work.kept.drop"), discard, "delete");
        var kept = new LineButton(drop, "");
        Body = new Stack(besides is null ? [view, refused, waits, kept, meanwhile] : [view, refused, waits, kept, besides, meanwhile]);
        var stop = view.StopButton();
        bool? runs = null;
        // After the end nothing is left to stop. The result has its own button.
        void Draw()
        {
            Title = App.Work.Title(work, job);
            meanwhile.Text = App.Work.Meanwhile(work);
            meanwhile.Visibility = job.IsActive || job.State == Jsy.Desktop.JobState.Waiting ? Visibility.Visible : Visibility.Collapsed;
            // The line follows its command, also when the panel comes back after the help.
            allow.IsHidden = job.IsActive || job.Error is not WorkFailed { Cause: { Code: Problem.AccessRefused } cause } || cause.Facts.ContainsKey("own");
            again.IsHidden = job.IsActive || !(job.Error is WorkFailed { Cause.Code: Problem.RestartNeeded } || work.Now.Result?.GetValueOrDefault("restart") is { Length: > 0 });
            long size = job.IsActive || job.State == Jsy.Desktop.JobState.Waiting || !work.Now.CanGiveUp ? 0 : work.Kept;
            drop.IsHidden = size == 0;
            if (size > 0) kept.Detail = Lang.Say("work.kept", Lang.Size(size));
            if (runs == (job.IsActive || job.State == Jsy.Desktop.JobState.Waiting)) return;
            runs = !(runs ?? false);
            SetButtons(runs.Value ? [stop] : []);
        }
        job.Changed += Draw;
        Draw();
    }
}
