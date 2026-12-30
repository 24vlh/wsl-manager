using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WslManager;

/// <summary>A backup that a plan made, with the numbers of the file and of its description. Under its name something else can lie one day.</summary>
/// <param name="Drive">Where it was made. While this drive is away, nobody can say what became of the file.</param>
public sealed record Kept(string File, string Number, string Described, DateTime Made, string Drive);

/// <summary>Backups of one Linux by themselves. The person turned them on, and nothing else does.</summary>
/// <param name="Drive">The drive to which the person said yes. Another one with the same letter gets nothing.</param>
/// <param name="Day">Null means every day.</param>
/// <param name="Keep">How many of its own stay. Whatever the person made, or a job before a change, is never counted or removed.</param>
/// <param name="Since">When it was turned on.</param>
/// <param name="Last">When the newest one was begun.</param>
/// <param name="WaitsSince">Since when one is due and could not be made.</param>
/// <param name="ProblemCode">Why the last try made none. Empty while it only waits because the Linux is in use.</param>
public sealed record Plan([property: JsonIgnore] Guid Linux, string Folder, string Drive, DayOfWeek? Day, int Keep, DateTime Since, DateTime? Last = null, DateTime? WaitsSince = null, string ProblemCode = "", IReadOnlyDictionary<string, string>? ProblemFacts = null)
{
    public int Format { get; init; } = 1;
    /// <summary>What it made and still has, the oldest first.</summary>
    public IReadOnlyList<Kept> Made { get; init; } = [];

    /// <summary>The unfinished work that kept the last one away.</summary>
    [JsonIgnore] internal string? WaitsForJob => ProblemCode == Problem.TargetBusy ? ProblemFacts?.GetValueOrDefault("job", "") ?? "" : null;

    /// <summary>One is due from midnight of its day until it is made, also days later. A moment in the future comes from a clock that was wrong, and doesn't count.</summary>
    public bool IsDue(DateTime now)
    {
        var begins = now.Date.AddDays(Day is { } day ? -(((int)now.DayOfWeek - (int)day + 7) % 7) : 0);
        var before = Last <= now ? Last : Since <= now ? Since : (DateTime?)null;
        return before is null || before < begins;
    }
}

public sealed partial class Engine
{
    private static readonly JsonSerializerOptions PlanForm = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private string PlansFolder => Path.Combine(Data, "Plans");
    private string PlanFile(Guid linux) => Path.Combine(PlansFolder, linux + ".json");

    /// <summary>Null when the person never turned it on. A plan that cannot be read is a problem: they count on their backups.</summary>
    public Plan? PlanOf(Guid linux)
    {
        // The work that it waited for can be finished or left since then. That keeps no backup away any more, and the next look makes it or finds out what does.
        return Written(linux) is { } plan ? plan.WaitsForJob is { } job && !Unfinished().Any(one => one.Note.Id == job) ? plan with { WaitsSince = null, ProblemCode = "", ProblemFacts = null } : plan : null;
    }

    /// <summary>A backup by itself waited for this job, so it should not wait for the next hour too.</summary>
    public bool IsWaitedFor(string job) => Directory.Exists(PlansFolder) && Directory.GetFiles(PlansFolder, "*.json").Any(path =>
    {
        try { return Guid.TryParse(Path.GetFileNameWithoutExtension(path), out var linux) && Written(linux)?.WaitsForJob == job; }
        catch (Exception error) when (error is Problem or IOException or UnauthorizedAccessException) { return false; }
    });

    private Plan? Written(Guid linux)
    {
        try
        {
            var plan = JsonSerializer.Deserialize<Plan>(File.ReadAllBytes(PlanFile(linux)), PlanForm) ?? throw new JsonException("Empty");
            // The name of the file says whose it is. So it can go along to another Linux in one step.
            return plan.Format <= 1 ? plan with { Linux = linux } : throw new JsonException("Made by a newer version");
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (JsonException error) { throw new Problem(Problem.PlanBroken, error.Message, ("file", PlanFile(linux))); }
    }

    /// <summary>Turn the backups by themselves on, or change them. What was made until now stays on the list.</summary>
    public Plan SetPlan(Target target, string folder, DayOfWeek? day, int keep, DateTime? time = null)
    {
        Known(target);
        ArgumentOutOfRangeException.ThrowIfLessThan(keep, 1);
        folder = Full(folder);
        Plan? before = null;
        // One that cannot be read begins anew with this yes. The backups that it made are of the person then.
        try { before = PlanOf(target.Id); }
        catch (Problem problem) when (problem.Code == Problem.PlanBroken) { EndPlan(target.Id); }
        string drive = Files.DriveOf(folder);
        // While the stick is in a drawer the day and the number can change, and it is still the same stick that is waited for.
        if (drive.Length == 0 && before is not null && SameFolder(before.Folder, folder)) drive = before.Drive;
        else KeepPlace(folder);
        return Change(target.Id, was => (was ?? new Plan(target.Id, folder, drive, day, keep, time ?? DateTime.Now)) with { Folder = folder, Drive = drive, Day = day, Keep = keep, WaitsSince = was?.ProblemCode.Length > 0 ? null : was?.WaitsSince, ProblemCode = "", ProblemFacts = null })!; // Who changes it after a failure gave an answer.
    }

    /// <summary>Turn them off. The backups stay, and from then on they are of the person.</summary>
    public void EndPlan(Guid linux)
    {
        if (!HasPlan(linux)) return;
        using var alone = Alone("change.lock");
        Files.Delete(PlanFile(linux));
    }

    /// <summary>After going back the same Linux has another ID in Windows. The plan and its list go along.</summary>
    internal void PassPlan(Guid from, Guid to)
    {
        if (!HasPlan(from)) return;
        using var alone = Alone("change.lock");
        Files.Rename(PlanFile(from), Files.Number(PlanFile(from)), PlanFile(to));
    }

    internal bool HasPlan(Guid linux) => File.Exists(PlanFile(linux));

    /// <summary>
    /// Look at every plan: go on with what was cut off, make what is due, and remove the oldest of its own when more are there than should stay.
    /// A Linux in use is left alone and waits. Only one program does this at a time, another one gets nothing to do.
    /// </summary>
    /// <param name="wrong">Called with a plan that cannot be read.</param>
    public async Task<IReadOnlyList<Plan>> RunPlans(DateTime now, Action<string, Exception>? wrong = null, CancellationToken stop = default)
    {
        // This runs at every start of the app, once an hour, and without its window too. So it is also the time to clear old downloads away.
        Images.Clean();
        if (!Directory.Exists(PlansFolder)) return [];
        using var alone = Alone("run.lock", waits: false);
        if (alone is not null)
            foreach (var plan in Plans(wrong))
            {
                stop.ThrowIfCancellationRequested();
                try { await Follow(plan, now, stop).ConfigureAwait(false); }
                // Another job works on this Linux. The next look comes to it. One that waits for the person can wait for weeks, so then they hear of it.
                catch (Problem problem) when (problem.Code == Problem.TargetBusy) { if (problem.Facts.GetValueOrDefault("waits", "").Length > 0) Failed(plan.Linux, now, problem.Code, problem.Facts); }
                // One plan that fails keeps no other one from its backup.
                catch (Exception error) when (Job.Cause(error) is { } problem) { Failed(plan.Linux, now, problem.Code, problem.Facts); }
            }
        return Plans(wrong);
    }

    /// <summary>All plans, the one that waits longest first.</summary>
    public IReadOnlyList<Plan> Plans(Action<string, Exception>? wrong = null)
    {
        var plans = new List<Plan>();
        foreach (string path in Directory.Exists(PlansFolder) ? Directory.GetFiles(PlansFolder, "*.json") : [])
        {
            try { if (Guid.TryParse(Path.GetFileNameWithoutExtension(path), out var id) && PlanOf(id) is { } plan) plans.Add(plan); }
            catch (Exception error) when (error is Problem or IOException or UnauthorizedAccessException) { wrong?.Invoke(path, error); }
        }
        return [.. plans.OrderBy(plan => plan.WaitsSince ?? DateTime.MaxValue).ThenBy(plan => plan.Last)];
    }

    private async Task Follow(Plan plan, DateTime now, CancellationToken stop)
    {
        var id = plan.Linux;
        bool IsIts(Note note) => note["due"].Length > 0 && note["id"] == id.ToString();
        // Finished, and then the power went before it stood on the list.
        foreach (var note in Note.Read(NotesFolder).Where(note => note.State == JobState.Done && IsIts(note) && !note.Facts.ContainsKey("counted"))) Count(id, note);
        Tidy(id);

        var job = Unfinished().FirstOrDefault(job => IsIts(job.Note));
        if (job is null)
        {
            if (PlanOf(id)?.IsDue(now) != true || Wsl.List().FirstOrDefault(linux => linux.Id == id) is not { } linux) return;
            var use = await Uses(Target.Of(linux), stop).ConfigureAwait(false);
            if (use.Silent is { } silent) throw silent;
            if (!use.IsFree) { Wait(id, now); return; }
            // A backup of the person that failed before it was written left nothing, and it would keep every automatic one away until somebody looks at it. So this one takes its place.
            foreach (var old in Unfinished().Where(old => old.Note.Kind == "backup" && old.Note["due"].Length == 0 && old.Note["id"] == id.ToString() && old.Note.Facts.GetValueOrDefault("file.bytes", "").Length == 0 && old.Note.State is JobState.Failed or JobState.GivingUp && !IsHeld(old)).ToList())
                await GiveUp(old, stop).ConfigureAwait(false);
            // No yes to anything that runs: when somebody opens it now, the job leaves it alone.
            job = Add("backup", [.. Of(linux), ("file", BackupFile(linux.Name, plan.Folder, now)), (LinuxJob.On(plan.Folder), plan.Drive), ("remark", ""), ("due", now.ToString("O", CultureInfo.InvariantCulture))]);
        }
        await Run(job, stop).ConfigureAwait(false);
        if (job.Note.State == JobState.Done) { Count(id, job.Note); Tidy(id); }
        else if (job.Note.State == JobState.Failed)
        {
            var (code, facts) = (job.Note.ProblemCode, job.Note.ProblemFacts);
            await GiveUp(job, stop).ConfigureAwait(false);
            if (code is Problem.InUse or Problem.ChangedMeanwhile) Wait(id, now); else Failed(id, now, code, facts);
        }
    }

    private static DateTime Due(Note note) => DateTime.Parse(note["due"], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    private void Wait(Guid id, DateTime now) => Change(id, was => was is null ? null : Waiting(was, now) with { ProblemCode = "", ProblemFacts = null });
    // A moment in the future comes from a clock that was wrong.
    private static Plan Waiting(Plan plan, DateTime now) => plan with { WaitsSince = plan.WaitsSince <= now ? plan.WaitsSince : now };
    private void Failed(Guid id, DateTime now, string code, IReadOnlyDictionary<string, string> facts) => Change(id, was => was is null ? null : Waiting(was, now) with { ProblemCode = code, ProblemFacts = facts });

    private void Count(Guid id, Note note)
    {
        string file = note["file"], described = Description.BesideBackup(file);
        string Number(string path) => note.Facts.GetValueOrDefault(LinuxJob.Is(path), "");
        Change(id, was => was is null ? null : was with
        {
            Last = Due(note), WaitsSince = null, ProblemCode = "", ProblemFacts = null,
            Made = [.. was.Made.Where(one => one.File != file), new Kept(file, Number(file), Number(described), Due(note), note.Plan.GetValueOrDefault(LinuxJob.On(Path.GetDirectoryName(file)!), ""))]
        });
        // Twice is the same as once, so this mark can come after it.
        note.Facts["counted"] = "1";
        note.Save(Files, NotesFolder);
    }

    /// <summary>
    /// The oldest ones go when more are there than should stay. A file that the person moved or exchanged is not of the plan any more, so it neither counts nor goes.
    /// The order is that of the list. The clock of the PC can have been wrong.
    /// </summary>
    private void Tidy(Guid id)
    {
        if (PlanOf(id) is not { } plan) return;
        // On a drive that is away nothing can be looked up, so these stay on the list as they are.
        var there = plan.Made.Where(one => Files.DriveOf(Path.GetDirectoryName(one.File)!) == one.Drive).ToList();
        var mine = there.Where(one => one.Number.Length > 0 && Files.Number(one.File) == one.Number).ToList();
        foreach (var one in mine.SkipLast(plan.Keep).ToArray())
        {
            // The description first: when the power goes between the two, the backup is on the list still and goes the next time.
            Files.Delete(Description.BesideBackup(one.File), one.Described);
            Files.Delete(one.File, one.Number);
            mine.Remove(one);
        }
        string[] gone = [.. there.Except(mine).Select(one => one.File)];
        if (gone.Length > 0) Change(id, was => was is null ? null : was with { Made = [.. was.Made.Where(one => !gone.Contains(one.File))] });
    }

    /// <summary>Read, change and write one plan while no other program does. When the change gives nothing, the plan was turned off meanwhile and stays so.</summary>
    /// <summary>The person wrote a note to this one, so it is no longer one of many. It stays until the person removes it.</summary>
    private void Keep(string file, string number)
    {
        foreach (var plan in Plans().Where(plan => plan.Made.Any(one => one.Number == number && SameFolder(one.File, file))))
            Change(plan.Linux, was => was is null ? null : was with { Made = [.. was.Made.Where(one => one.Number != number || !SameFolder(one.File, file))] });
    }

    private Plan? Change(Guid linux, Func<Plan?, Plan?> change)
    {
        using var alone = Alone("change.lock");
        var next = change(PlanOf(linux));
        if (next is not null) Files.Write(PlanFile(linux), JsonSerializer.SerializeToUtf8Bytes(next, PlanForm));
        return next;
    }

    /// <summary>Held by one program at a time, and free as soon as that ends. Without waiting, nothing means that another one has it.</summary>
    private FileStream? Alone(string name, bool waits = true)
    {
        for (int tries = 1; ; tries++)
        {
            try
            {
                Directory.CreateDirectory(PlansFolder);
                return new FileStream(Path.Combine(PlansFolder, name), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (Exception error) when (NoRoomHere(error) is { } closed) { throw closed; }
            catch (IOException) when (!waits) { return null; }
            catch (IOException) when (tries < 100) { Thread.Sleep(50); }
        }
    }

    /// <summary>
    /// Nothing can be saved in the folder of this app, for example below "Program Files". Without a note no work begins, because after an interruption nobody could go on with it or take it back.
    /// The way out is another folder for the app, and not a permission for the folder that the work is about.
    /// </summary>
    private Problem? NoRoomHere(Exception error) => Job.Cause(error, Data) is { Code: Problem.AccessRefused } problem ? new Problem(Problem.AccessRefused, problem.Detail, ("folder", Data), ("own", "1")) : null;
}
