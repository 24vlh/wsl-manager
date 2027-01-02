using Jsy.Desktop;
using ShownJob = Jsy.Desktop.Job;
using ShownState = Jsy.Desktop.JobState;
using ShownStep = Jsy.Desktop.StepState;

namespace WslManager.App;

/// <summary>Shows work of the engine as a job of the window: a few steps in words, how far it is, how it ended and the way to go on.</summary>
internal static class Work
{
    /// <summary>
    /// The engine works in small steps, so that it can go on after a stop at any moment. A person follows two to five larger ones.
    /// Each larger one has its words and the small ones inside it.
    /// </summary>
    private static readonly Dictionary<string, (string Words, string[] Steps)[]> Larger = new()
    {
        ["install"] = [("wsl", ["wsl"]), ("download", ["download"]), ("create", ["create"]), ("prepare", ["prepare"]), ("try", ["default", "try"])],
        ["backup"] = [("save", ["stop", "save", "start"]), ("read", ["read", "name"])],
        ["go-back"] = [("check", ["look", "check"]), ("create", ["stop", "create", "login", "try"]), ("switch", ["switch", "default", "plan"]), ("save", ["save", "read", "name"]), ("tidy", ["old-look", "old-remove"])],
        ["use-disk"] = [("look", ["look"]), ("switch", ["switch"])],
        ["move"] = [("copy", ["stop", "rights", "copy", "read"]), ("switch", ["switch"]), ("tidy", ["remove"])],
        ["copy"] = [("copy", ["stop", "rights", "copy", "start", "read"]), ("add", ["add", "login"]), ("try", ["try"])],
        ["restore"] = [("wsl", ["wsl"]), ("create", ["look", "create", "login"]), ("try", ["try"])],
        ["shrink"] = [("clean", ["look", "clean"]), ("shrink", ["stop", "shrink", "start"])],
        ["remove"] = [("remove", ["look", "remove", "plan"])],
        ["take-off"] = [("remove", ["aside", "remove", "plan"])],
        ["take-out"] = [("copy", ["take", "name"])],
        ["check-backup"] = [("read", ["read"])],
        ["try-backup"] = [("create", ["wsl", "look", "create"]), ("compare", ["compare", "login", "try"]), ("remove", ["remove"])],
        ["rename"] = [("switch", ["stop", "switch", "backups"])],
        ["copy-backup"] = [("copy", ["copy"]), ("read", ["read", "name"])],
        ["add-disk"] = [("wsl", ["wsl"]), ("add", ["add", "login"]), ("try", ["try"])],
        ["bring-disk"] = [("wsl", ["wsl"]), ("copy", ["look", "copy", "read"]), ("add", ["add", "login"]), ("try", ["try"])],
        ["tools"] = [("install", ["install"]), ("try", ["try"])],
        ["tool"] = [("install", ["install"]), ("try", ["try"])],
        ["update"] = [("load", ["load"]), ("install", ["install"]), ("try", ["try"])],
        ["repair"] = [("end", ["end"]), ("try", ["try"])],
        ["convert"] = [("convert", ["convert"]), ("try", ["try"])],
        ["wsl-update"] = [("install", ["install"]), ("try", ["try"])],
        ["wsl-install"] = [("download", ["download"]), ("install", ["install"]), ("try", ["try"])],
        ["wsl-save"] = [("download", ["download"]), ("save", ["save"])],
        ["wsl-repair"] = [("install", ["install"]), ("try", ["try"])],
        ["wsl-network"] = [("renew", ["renew"]), ("try", ["try"])],
        ["setup"] = [("install", ["install"]), ("try", ["try"])],
        ["android"] = [("install", ["install"]), ("try", ["try"])],
        ["browser-tests"] = [("install", ["install"]), ("try", ["try"])],
        ["rebuild"] = [("save", ["wsl", "stop", "save", "start", "read", "name"]), ("download", ["download"]), ("create", ["create", "prepare"]), ("bring", ["bring", "podman", "volumes"]), ("try", ["try"])]
    };

    /// <summary>What the page above the work is called: what is being done, and after an end without success what is true now.</summary>
    public static string Title(IWork work, ShownJob job)
    {
        var now = work.Now;
        string Say(string what) => Lang.Say($"work.{now.Kind}.{what}", now.Name, States.Drive(work.Folder), work.User);
        if (job.IsActive || job.State == ShownState.Waiting) return Say("title");
        // The result below says it in full.
        if (job.State == ShownState.Done) return now.Kind is "wsl-update" or "wsl-repair" or "wsl-install" or "wsl-network" ? Lang.Say("windows.title") : now.Name;
        return Say(Late(now, "not"));
    }

    /// <summary>Work that ended before it was done, in two or three sentences: what isn't there yet, why, and how things are.</summary>
    public static string Cut(IWork work)
    {
        var now = work.Now;
        string Say(string what) => Lang.Say($"work.{now.Kind}.{what}", now.Name, States.Drive(work.Folder), work.User);
        return Say(Late(now, "not")) + ". " + Why(now, Say);
    }

    /// <summary>Why work is not done: it failed, the person stopped it, or the app or the PC went off. This stays true after a new start of the app.</summary>
    private static string Why(JobProgress now, Func<string, string> say) => now.State switch
    {
        JobState.Failed => Problems.Say(Cause(now), now.Name, now.Kind) + " " + say(Late(now, "failed")),
        JobState.Stopped => say(Late(now, "stopped")),
        _ => say("unfinished")
    };
    private static Problem Cause(JobProgress now) => new(now.ProblemCode, now.ProblemDetail, [.. (now.Facts ?? new Dictionary<string, string>()).Select(fact => (fact.Key, fact.Value))]);

    /// <summary>What the person may do meanwhile, and what is true when they stop it now.</summary>
    public static string Meanwhile(IWork work) => Lang.Say("work.meanwhile", Lang.Say($"work.{work.Now.Kind}.{Late(work.Now, "stopped")}", work.Now.Name, States.Drive(work.Folder), work.User));

    /// <summary>The Linux can't be opened while this work needs it closed. It can again once it was started, or once the new one has its place.</summary>
    public static bool Closes(IWork work) => work.Now switch
    {
        { Kind: "remove" or "take-off" or "use-disk" or "repair" or "convert" } => true,
        // It needs the Linux closed only for the backup. The new one is made beside it, while the person goes on working.
        { Kind: "rebuild" } now => now.Steps.Any(step => step.Id == "stop" && step.State != StepState.Waiting) && now.Steps.Last(step => step.Id is "save" or "start").State != StepState.Done,
        // While two change places, or the disk its place, it is on its way from one to the other. The work can't be given up any more then, and the Linux can't be used yet.
        { Kind: "go-back" or "move" } now => now.Steps.Any(step => step.Id == "stop" && step.State != StepState.Waiting) && now.Steps.Any(step => step.Id == "switch" && step.State != StepState.Done),
        { Kind: "backup" or "copy" or "shrink", CanGiveUp: true } now => now.Steps.Any(step => step.Id == "stop" && step.State != StepState.Waiting) && now.Steps.All(step => step.Id != "start" || step.State != StepState.Done),
        _ => false
    };

    /// <summary>The backup itself is at fault, so the same one again would only fail again.</summary>
    private static bool IsBackup(Problem cause, JobProgress end) => end.CanGiveUp && (cause.Code is Problem.BackupDamaged or Problem.BackupUnknown || cause.Code == Problem.LinuxFailed && (end.Kind is "go-back" or "restore"));

    /// <param name="others">Leads to the other backups. When the backup itself is at fault, the same one again would only fail again.</param>
    public static ShownJob Show(IWork work, Func<Task>? others = null)
    {
        var before = work.Now;
        object[] all = [before.Name, States.Drive(work.Folder), work.User, work.Makes, work.Folder];
        string Say(string what) => Lang.Say($"work.{before.Kind}.{what}", all);

        var job = new ShownJob(Say("title"), async (job, stop) =>
        {
            void Take(JobProgress now) => Fill(job, now, Say);
            work.Changed += Take;
            try { await work.Run(stop); }
            finally { work.Changed -= Take; }
            var end = work.Now;
            Take(end);
            if (end.State == JobState.Failed)
            {
                var cause = Cause(end);
                if (IsBackup(cause, end) && others is not null) (job.Continue, job.ContinueWords) = (others, Lang.Say("work.others"));
                throw new WorkFailed(cause, Why(end, Say));
            }
            stop.ThrowIfCancellationRequested();
            job.DoneWords = string.Join(" ", [Say("done"), .. Besides(end), .. NoPassword(work)]);
        })
        {
            Records = [work.Linux.ToString()], StopWords = Say("stop"), StoppedWords = Lang.Say("work.you.stopped", Say("stopped")), DoneWords = Say("done")
        };
        // A download goes on where it was. Every other step is done from its beginning.
        foreach (var (words, _) in Inside(before)) job.AddStep(Say("step." + words)).StoppedWords = Lang.Say(words == "download" ? "work.step.goeson" : "work.step.again");
        // It was begun before the app started, and it is not done. Only a restart of Windows was expected, and after that it goes on.
        if (!work.GoesOn && before.Steps.Any(step => step.State != StepState.Waiting))
        {
            Fill(job, before with { State = JobState.Stopped }, Say);
            // The one that broke off does not look like those that never began.
            foreach (var (words, steps) in Inside(before))
                if (steps.Any(step => step.State != StepState.Done)) { job.AddStep(Say("step." + words)).Begin(); break; }
            job.EndAs(ShownState.Unfinished, Why(before, Say));
        }
        return job;
    }

    /// <summary>What a person has to know beside that it is done: files with another name, what was left out, and what is still in the old place.</summary>
    private static IEnumerable<string> Besides(JobProgress end)
    {
        string Fact(string name) => end.Result?.GetValueOrDefault(name) ?? "";
        if (int.TryParse(Fact("renamed"), out int renamed) && renamed > 0) yield return Lang.Count("work.renamed", renamed);
        if (int.TryParse(Fact("skipped"), out int skipped) && skipped > 0) yield return Lang.Count(Fact("into").Length > 0 || end.Kind == "rebuild" ? "work.skipped.linux" : "work.skipped", skipped);
        if (int.TryParse(Fact("same"), out int same)) yield return Lang.Count("work.same", same);
        if (Fact("again").Length > 0) yield return Lang.Say("work.again", end.Name);
        if (Fact("restart").Length > 0) yield return Lang.Say("work.restart");
        if (Fact("left") is { Length: > 0 } left) yield return Lang.Say("work.left", left, end.Name);
    }

    /// <summary>The login of a fresh Linux asks for a password and has none yet, so nothing in the system can be changed until the person chooses it.</summary>
    private static string[] NoPassword(IWork work) => work is { AsksPassword: true, Now.Kind: not "install" } ? [Lang.Say("work.password", work.Makes, work.User)] : [];

    /// <summary>
    /// Some work passes a point after which it can only be finished: the new one has the place of the old, or removing has begun.
    /// What is true after an end differs before and after that point, so each side has its own words.
    /// </summary>
    private static string Late(JobProgress now, string words) => !now.CanGiveUp && (now.Kind is "go-back" or "move" or "remove" or "take-off") ? words + ".late" : words;

    /// <summary>The larger steps that this work has, each with its small ones in their order.</summary>
    private static IEnumerable<(string Words, StepProgress[] Steps)> Inside(JobProgress now) =>
        Larger[now.Kind].Select(larger => (larger.Words, now.Steps.Where(step => larger.Steps.Contains(step.Id)).ToArray())).Where(larger => larger.Item2.Length > 0);

    private static void Fill(ShownJob job, JobProgress now, Func<string, string> say)
    {
        job.StoppedWords = Lang.Say("work.you.stopped", say(Late(now, "stopped")));
        // Without these words a wait looks as if the app were stuck.
        job.Say(now is { State: JobState.Running, WaitsFor.Length: > 0 } ? Lang.Say("work.waits." + now.WaitsFor) : "");
        foreach (var (words, steps) in Inside(now))
        {
            var shown = job.AddStep(say("step." + words));
            if (steps.All(step => step.State == StepState.Done))
            {
                if (shown.State != ShownStep.Complete) shown.End(words != "download" ? "" : steps[^1].Total > 0 ? Lang.Say("install.checked", Lang.Size(steps[^1].Total)) : Lang.Say("install.there"));
            }
            else if (now.State == JobState.Running && steps.FirstOrDefault(step => step.State == StepState.Running) is { } at)
            {
                if (shown.State != ShownStep.Running) shown.Begin();
                if (at.Total > 0) job.Report(at.Done, at.Total);
            }
        }
    }
}
