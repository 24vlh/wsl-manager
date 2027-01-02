using System.Diagnostics;

namespace WslManager;

/// <summary>
/// One step of a job. Every step can run again: it takes away its own half result and starts over.
/// </summary>
/// <param name="Id">Stable, for example "download". The interface has the words.</param>
/// <param name="Do">The work.</param>
/// <param name="Proof">Looks whether the result is really there. Only this makes a step done.</param>
/// <param name="Holds">Asked when the program was away: is the result still there? It has to be right at every later moment of the job. Null trusts the note.</param>
/// <param name="CanStop">The person may stop it. Without that a stop counts after the step.</param>
public sealed record Step(string Id, Func<CancellationToken, Task> Do, Func<CancellationToken, Task<bool>> Proof, Func<bool>? Holds = null, bool CanStop = true);

/// <summary>
/// Work on one Linux, in steps that are written down. After a crash, a restart or a stop it goes on at the step that is open, or it is given up and everything is as before.
/// </summary>
public abstract class Job
{
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Dictionary<string, (double Done, double Total, bool About)> amounts = [];
    private readonly Dictionary<string, (long From, double Took)> times = [];
    private long told;
    private string waits = "";
    private IReadOnlyList<Step>? steps;

    protected Job(Engine engine, Note note) => (Engine, Note) = (engine, note);

    public Engine Engine { get; }
    public Note Note { get; }
    public IReadOnlyList<Step> Steps => steps ??= Make();
    /// <summary>Everything that an interface shows. It can come from any thread.</summary>
    public event Action<JobProgress>? Changed;

    protected abstract IReadOnlyList<Step> Make();
    /// <summary>The facts for <see cref="JobProgress.Result"/>.</summary>
    protected virtual IReadOnlyList<string> Tells => ["left"];
    /// <summary>After a stop or an error: what is needed so that the person can work on, for example start the Linux again. The job can still go on.</summary>
    protected virtual Task Settle() => Task.CompletedTask;
    /// <summary>The job does nothing more for now. Files that it holds are free again, so that the person and WSL can use them.</summary>
    protected virtual void Leave() { }
    /// <summary>Take away everything that this job made and nothing else. It can run again.</summary>
    protected abstract Task Undo(CancellationToken stop);

    protected IWsl Wsl => Engine.Wsl;
    protected Files Files => Engine.Files;
    protected string this[string name] => Note.Plan.GetValueOrDefault(name) ?? Note.Facts.GetValueOrDefault(name, "");

    /// <summary>The person may work in the new state already, or the old one is being deleted. From here the job can only be finished. Giving up would delete that work.</summary>
    public bool HasSwitched => this["switched"] == "1";

    /// <summary>Write down something that was found out, before anything relies on it.</summary>
    protected void Learn(string name, string value)
    {
        if (Note.Facts.GetValueOrDefault(name) == value) return;
        Note.Facts[name] = value;
        Save();
    }

    private protected void Save() => Note.Save(Files, Engine.NotesFolder);

    internal async Task Run(CancellationToken stop)
    {
        bool isBack = Note.State != JobState.Ready;
        Begin(JobState.Running);
        Step? open = null;
        try
        {
            if (isBack)
            {
                await Follow(stop).ConfigureAwait(false);
                BeforeGoingOn();
                // What was done before the program went away may be gone, for example when the power failed. From there on everything is done again.
                if (Steps.FirstOrDefault(step => Note.Steps.GetValueOrDefault(step.Id) == StepState.Done && step.Holds?.Invoke() == false) is { } lost)
                    foreach (var step in Steps.SkipWhile(step => step != lost)) Note.Steps[step.Id] = StepState.Waiting;
            }
            foreach (var step in Steps)
            {
                open = step;
                if (Note.Steps.GetValueOrDefault(step.Id) == StepState.Done) continue;
                stop.ThrowIfCancellationRequested();
                bool wasOpen = Note.Steps.GetValueOrDefault(step.Id) != StepState.Waiting;
                Note.Steps[step.Id] = StepState.Running;
                Save();
                times[step.Id] = (clock.ElapsedMilliseconds, 0);
                Tell(true);
                var token = step.CanStop ? stop : CancellationToken.None;
                if (!wasOpen || !await step.Proof(token).ConfigureAwait(false)) await Act(step, token).ConfigureAwait(false);
                Note.Steps[step.Id] = StepState.Done;
                Save();
                times[step.Id] = (0, (clock.ElapsedMilliseconds - times[step.Id].From) / 1000d);
                Tell(true);
            }
            Note.State = JobState.Done;
            Save();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { await End(JobState.Stopped, open, null).ConfigureAwait(false); }
        catch (Exception error) when (Cause(error, Note["folder"]) is { } problem) { await End(JobState.Failed, open, problem).ConfigureAwait(false); }
        finally { Leave(); }
        Tell(true);
    }

    private async Task Act(Step step, CancellationToken stop)
    {
        // When something else shuts WSL down, the same step runs once more by itself.
        try { await step.Do(stop).ConfigureAwait(false); }
        catch (Problem problem) when (problem.Code == Problem.StoppedOutside) { await step.Do(stop).ConfigureAwait(false); }
        if (!await step.Proof(stop).ConfigureAwait(false)) throw new Problem(Problem.NotProved, "", ("step", step.Id));
    }

    /// <summary>Look whether what the job needs is within reach. A drive that is only unplugged is not a lost result, and nothing may be done again because of it.</summary>
    protected virtual void BeforeGoingOn() { }

    /// <summary>The folder of this app can have moved since. What Windows keeps for this job and leads into that folder leads to its new place first.</summary>
    protected virtual Task Follow(CancellationToken stop) => Task.CompletedTask;

    private void Begin(JobState state)
    {
        (Note.State, Note.ProblemCode, Note.ProblemDetail) = (state, "", "");
        Note.ProblemFacts.Clear();
        Save();
        Tell(true);
    }

    private void Write(Problem problem)
    {
        (Note.ProblemCode, Note.ProblemDetail) = (problem.Code, problem.Detail);
        foreach (var (name, value) in problem.Facts) Note.ProblemFacts[name] = value;
    }

    /// <summary>What has a way out. Nothing for a mistake of the program.</summary>
    internal static Problem? Cause(Exception error, string folder = "") => error switch
    {
        Problem problem => problem,
        IOException file => Files.Explain(file, folder),
        UnauthorizedAccessException refused => new Problem(Problem.AccessRefused, refused.Message, ("folder", RefusedAt(refused, folder))),
        _ => null
    };

    /// <summary>The folder that Windows keeps closed. The exception names it, and a job works with more than one.</summary>
    internal static string RefusedAt(UnauthorizedAccessException refused, string folder) => refused.Message.Split('\'') is [_, { Length: > 3 } path, ..] ? path : folder;

    private async Task End(JobState state, Step? open, Problem? problem)
    {
        if (open is not null) Note.Steps[open.Id] = state == JobState.Stopped ? StepState.Stopped : StepState.Failed;
        Note.State = state;
        if (problem is not null) Write(problem);
        // The note comes first. If the program ends while things are put in order, the next start knows how it was.
        Save();
        Tell(true);
        Leave();
        await Help().ConfigureAwait(false);
    }

    /// <summary>A Linux that doesn't start any more has a cause of its own, which the list of the person says. This job is as far as it was, and giving it up can't depend on that.</summary>
    private async Task Help()
    {
        try { await Settle().ConfigureAwait(false); }
        catch (Problem second) { Learn("settled", second.Code); }
    }

    /// <summary>Everything as before. After the switch the job can only be finished. When something is in the way, the note says so, and the job still wants to be given up.</summary>
    internal async Task GiveUp(CancellationToken stop)
    {
        if (HasSwitched) throw new InvalidOperationException("This job can only be finished.");
        Begin(JobState.GivingUp);
        try
        {
            await Follow(stop).ConfigureAwait(false);
            await Undo(stop).ConfigureAwait(false);
            await Help().ConfigureAwait(false);
            Note.State = JobState.GivenUp;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception error) when (Cause(error, Note["folder"]) is { } problem) { Write(problem); }
        finally { Leave(); }
        Save();
        Tell(true);
    }

    // ---- Progress

    protected void Report(string step, double done, double total = 0, bool about = false)
    {
        lock (amounts) amounts[step] = (done, total, about);
        Tell(false);
    }

    /// <summary>The job waits for something outside, for example "internet". Empty goes on.</summary>
    protected internal void Wait(string what)
    {
        waits = what;
        Tell(true);
    }

    private void Tell(bool now)
    {
        if (Changed is null) return;
        long time = clock.ElapsedMilliseconds;
        if (!now && time - Interlocked.Read(ref told) < 100) return;
        Interlocked.Exchange(ref told, time);
        Changed(Progress());
    }

    public JobProgress Progress()
    {
        lock (amounts)
            return new JobProgress(Note.Id, Note.Kind, Note["name"], Note.State, [.. Steps.Select(step =>
            {
                var amount = amounts.GetValueOrDefault(step.Id);
                var (from, took) = times.GetValueOrDefault(step.Id);
                return new StepProgress(step.Id, Note.Steps.GetValueOrDefault(step.Id), amount.Done, amount.Total, amount.About, took > 0 ? took : from > 0 ? (clock.ElapsedMilliseconds - from) / 1000d : 0);
            })], waits, Steps.FirstOrDefault(step => Note.Steps.GetValueOrDefault(step.Id) == StepState.Running)?.CanStop ?? true, !HasSwitched, Note.ProblemCode, Note.ProblemDetail, new Dictionary<string, string>(Note.ProblemFacts),
                Note.State == JobState.Done ? Tells.Where(Note.Facts.ContainsKey).ToDictionary(name => name, name => Note.Facts[name]) : null);
    }

    /// <summary>How large the unfinished file is that a stopped or failed job keeps, so that it can go on from there. It goes when the job is given up.</summary>
    public virtual long Kept => 0;

    // ---- What every job needs

    /// <summary>The Linux of the plan, as it is now. When its ID, name or folder changed since the person said yes, nothing is done.</summary>
    protected Linux Same(Target target)
    {
        var now = Wsl.List().FirstOrDefault(linux => linux.Id == target.Id);
        if (now is null) throw new Problem(Problem.TargetChanged, "", ("name", target.Name), ("now", "gone"));
        if (!string.Equals(now.Name, target.Name, StringComparison.OrdinalIgnoreCase)) throw new Problem(Problem.TargetChanged, "", ("name", target.Name), ("now", now.Name));
        if (!Engine.SameFolder(now.Folder, target.Folder)) throw new Problem(Problem.TargetChanged, "", ("name", target.Name), ("folder", target.Folder), ("now", now.Folder));
        return now;
    }

    protected Linux? ById(string fact) => Guid.TryParse(this[fact], out var id) ? Wsl.List().FirstOrDefault(linux => linux.Id == id) : null;

    protected async Task<bool> IsStopped(Guid id, CancellationToken stop) => !(await Wsl.Running(stop).ConfigureAwait(false)).Contains(id);
}
