using System.Text.Json;

namespace WslManager;

/// <summary>What the app would like to ask about the backups of a Linux. AlwaysInUse and Failed are about those that are made by themselves.</summary>
public enum BackupQuestion { None, NoBackup, AlwaysInUse, Failed }

public sealed partial class Engine
{
    /// <summary>What the person heard or answered. It counts for this one reason and no longer: after the next good backup, a new one begins a new time of waiting.</summary>
    private sealed record Heard(BackupQuestion Kind, DateTime? Since, bool IsLeft = false, DateTime? Told = null);

    /// <summary>A stick that lies in a drawer over the weekend is no reason to ask.</summary>
    private static readonly TimeSpan AsksAfter = TimeSpan.FromDays(3);
    /// <summary>Somebody who didn't see the message, or forgot it, hears it again.</summary>
    private static readonly TimeSpan Again = TimeSpan.FromDays(7);
    private string HeardFile => Path.Combine(Data, "Heard.json");

    /// <summary>The Linux systems with a question that is still open. One that belongs to another program is never among them.</summary>
    public IReadOnlyDictionary<Guid, BackupQuestion> Questions(DateTime now)
    {
        var heard = ReadHeard();
        return Reasons(now).Where(one => !(heard.GetValueOrDefault(one.Linux.Id) is { IsLeft: true } last && IsSame(last, one.Heard))).ToDictionary(one => one.Linux.Id, one => one.Heard.Kind);
    }

    /// <summary>The person doesn't want to hear this again. Another reason is another question.</summary>
    public void LeaveQuestion(Guid linux, DateTime now)
    {
        if (Reasons(now).FirstOrDefault(one => one.Linux.Id == linux) is { Heard: { } reason }) Hear(linux, last => reason with { IsLeft = true, Told = last?.Told });
    }

    /// <summary>
    /// What Windows should say while no window is open: automatic backups that are missing for days. A Linux that never had one is not among them, nobody is interrupted for that.
    /// Call <see cref="Told"/> after the message was shown. When the power goes in between, it comes twice and not never.
    /// </summary>
    public IReadOnlyDictionary<Guid, BackupQuestion> ToTell(DateTime now)
    {
        var heard = ReadHeard();
        return Questions(now).Where(one => one.Value != BackupQuestion.NoBackup && !(heard.GetValueOrDefault(one.Key)?.Told is { } told && told <= now && now - told < Again)).ToDictionary();
    }

    public void Told(Guid linux, DateTime now)
    {
        if (Reasons(now).FirstOrDefault(one => one.Linux.Id == linux) is { Heard: { } reason }) Hear(linux, _ => reason with { Told = now });
    }

    private static bool IsSame(Heard one, Heard other) => (one.Kind, one.Since) == (other.Kind, other.Since);

    private IEnumerable<(Linux Linux, Heard Heard)> Reasons(DateTime now)
    {
        Lazy<HashSet<string>> saved = new(() => new(Backups().Where(one => !one.IsDamaged).Select(one => one.Name), StringComparer.OrdinalIgnoreCase));
        foreach (var linux in Listed().Where(linux => Owner(linux).Length == 0))
        {
            Plan? plan;
            bool isBroken = false;
            try { plan = PlanOf(linux.Id); }
            catch (Problem problem) when (problem.Code == Problem.PlanBroken) { (plan, isBroken) = (null, true); }
            // They count on these, and nobody can say since when none was made. So this one doesn't wait.
            if (isBroken) yield return (linux, new(BackupQuestion.Failed, null));
            else if (plan?.WaitsSince is { } since && now - since >= AsksAfter) yield return (linux, new(plan.ProblemCode.Length > 0 ? BackupQuestion.Failed : BackupQuestion.AlwaysInUse, since));
            else if (plan is null && !saved.Value.Contains(linux.Name)) yield return (linux, new(BackupQuestion.NoBackup, null));
        }
    }

    /// <summary>When it cannot be read, the questions come once more. Nothing else is lost.</summary>
    private Dictionary<Guid, Heard> ReadHeard()
    {
        try { return JsonSerializer.Deserialize<Dictionary<Guid, Heard>>(File.ReadAllBytes(HeardFile), PlanForm) ?? []; }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or JsonException) { return []; }
    }

    private void Hear(Guid linux, Func<Heard?, Heard> change)
    {
        using var alone = Alone("heard.lock");
        var heard = ReadHeard();
        heard[linux] = change(heard.GetValueOrDefault(linux));
        Files.Write(HeardFile, JsonSerializer.SerializeToUtf8Bytes(heard, PlanForm));
    }
}
