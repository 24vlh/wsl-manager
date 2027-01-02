using System.Globalization;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>Work that ended with a problem: what happened, how things are now and what to do, in the words of this work.</summary>
internal sealed class WorkFailed(Problem cause, string words) : Exception(words, cause)
{
    public Problem Cause { get; } = cause;
}

/// <summary>The words for each problem of the engine. The engine gives a code and facts, never a sentence.</summary>
internal static class Problems
{
    /// <summary>The facts that the sentence of a code names, in their order. A code that is not here has a sentence without facts.</summary>
    private static readonly Dictionary<string, string[]> Facts = new()
    {
        [Problem.NameTaken] = ["name"], [Problem.FolderUsed] = ["folder"], [Problem.NoSpace] = ["folder", "free", "needed"], [Problem.DriveGone] = ["folder"],
        [Problem.DiskInUse] = ["file"], [Problem.OtherAccount] = ["account"], [Problem.BackupDamaged] = ["file"], [Problem.BackupUnknown] = ["file"], [Problem.NotLinux] = ["file"], [Problem.TargetChanged] = ["name"],
        [Problem.TargetBusy] = ["name"], [Problem.DiskMissing] = ["name"], [Problem.FirstGeneration] = ["name"], [Problem.NoAnswer] = ["seconds"], [Problem.ToolMissing] = ["name", "tool"],
        [Problem.PasswordMissing] = ["user"], [Problem.InUse] = ["name"], [Problem.ChangedMeanwhile] = ["name"], [Problem.BelongsTo] = ["name", "owner"], [Problem.OtherFiles] = ["folder", "count"],
        [Problem.NoTools] = ["system", "systems"], [Problem.NoUpdates] = ["name"], [Problem.ToolsBusy] = ["name"], [Problem.LinuxFull] = ["name"], [Problem.SettingsForeign] = ["file"], [Problem.ChecksumUnreadable] = ["file"], [Problem.NotTrusted] = ["file"], [Problem.BackupThere] = ["file"], [Problem.BackupDiffers] = ["path"], [Problem.NotInstaller] = ["file"], [Problem.NoFolder] = ["folder", "name"],
        [Problem.NeedsLogin] = ["name"], [Problem.SubstituteNetwork] = ["name"], [Problem.ReadOnly] = ["name"], [Problem.AccessRefused] = ["path"], [Problem.SshRefused] = ["name", "same"]
    };

    /// <summary>Where the general sentence would mislead, the work has one of its own. "Linux doesn't start" is about the one from the backup, not about the one in the list.</summary>
    private static readonly HashSet<string> Own = ["go-back.problem.linux-failed", "restore.problem.linux-failed", "setup.problem.not-proved", "wsl-network.problem.restart-needed", "wsl-network.problem.substitute-network"];

    public static string? Explain(Exception error) => error switch { WorkFailed failed => failed.Message, Problem problem => Say(problem), _ => null };

    /// <param name="name">The Linux that this is about, for a problem that does not name it itself.</param>
    /// <param name="kind">The work that it ended.</param>
    public static string Say(Problem problem, string name = "", string kind = "")
    {
        object[] facts = [.. Facts.GetValueOrDefault(problem.Code, []).Select(fact => Value(fact, problem.Facts.GetValueOrDefault(fact == "path" ? "folder" : fact) is { Length: > 0 } value ? value : fact == "name" ? name : ""))];
        // Windows says only that the drive is full, the engine also how much is missing.
        string own = $"{kind}.problem.{problem.Code}", key = Own.Contains(own) ? "work." + own
            : problem.Code == Problem.NoSpace && !problem.Facts.ContainsKey("needed") ? "problem.no-space.full"
            : problem.Code == Problem.AccessRefused && problem.Facts.ContainsKey("own") ? "problem.access-refused.own"
            : problem.Code == Problem.AccessRefused && problem.Facts.GetValueOrDefault("folder") is not { Length: > 0 } ? "problem.access-refused.some"
            : problem.Code == Problem.TargetBusy && problem.Facts.GetValueOrDefault("saves") is { Length: > 0 } ? "problem.target-busy.saves"
            : problem.Code == Problem.TargetBusy && problem.Facts.GetValueOrDefault("waits") is { Length: > 0 } ? "problem.target-busy.waits"
            : problem.Code == Problem.SshRefused ? "problem.ssh-refused." + problem.Facts.GetValueOrDefault("reason", "other")
            : problem.Code == Problem.ServerRefused && problem.Facts.ContainsKey("busy") ? "problem.server-refused.busy"
            : problem.Code == Problem.WindowsFailed && problem.Facts.GetValueOrDefault("work") == "restart" ? "problem.windows-failed.restart"
            : problem.Code == Problem.DriveGone && problem.Facts.GetValueOrDefault("now") == "other-drive" ? "problem.drive-gone.other" : "problem." + problem.Code;
        string words = Lang.Say(key, facts);
        return kind == "backup" && (problem.Code is Problem.DriveGone or Problem.NoSpace) ? words + " " + Lang.Say("work.backup.elsewhere") : words;
    }

    /// <summary>Windows keeps a folder closed for this app. Its protection against ransomware does that, and only the person can allow the app there.</summary>
    public static Command Allow() => new(Lang.Say("refused.open"), () => Outside.WindowsPage("windowsdefender://ransomwareprotection"), "shield");

    /// <summary>
    /// Say what went wrong where the person looks: in the open panel, otherwise above the page. In a narrow window and beside a wide panel the page is hidden, and a message on it would be read by nobody.
    /// </summary>
    public static void Tell(string words, Command? action = null) => (AppShell.Current?.Panel?.Notices ?? AppShell.Current?.Notices)?.Tell(Outcome.Failure, words, action);

    /// <summary>Something short that touches a file. When Windows refuses it, the message has the button for it. Everything else goes on to whoever asked.</summary>
    public static async Task Try(Func<Task> go)
    {
        try { await go(); }
        catch (Problem problem) when (problem.Code == Problem.AccessRefused && !problem.Facts.ContainsKey("own")) { Tell(Say(problem), Allow()); }
    }

    private static object Value(string fact, string value) => fact switch
    {
        "folder" when value.Length > 0 => States.Drive(value) is { Length: > 0 } drive ? drive : value,
        "file" => System.IO.Path.GetFileName(value),
        "free" or "needed" when long.TryParse(value, CultureInfo.InvariantCulture, out long bytes) => Lang.Size(bytes),
        "seconds" when double.TryParse(value, CultureInfo.InvariantCulture, out double seconds) => Lang.Duration(TimeSpan.FromSeconds(seconds)),
        _ => value
    };
}
