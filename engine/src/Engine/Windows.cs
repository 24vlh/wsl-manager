using System.Globalization;
using System.Text.Json;

namespace WslManager;

public sealed partial class Engine
{
    /// <summary>The newest version of WSL that its publisher offers to everybody. Null while nobody can say it, for example without internet.</summary>
    public async Task<Version?> NewestWsl(CancellationToken stop = default)
    {
        try
        {
            using var answer = JsonDocument.Parse(await Images.Text("https://api.github.com/repos/microsoft/WSL/releases/latest", stop).ConfigureAwait(false));
            return Version.TryParse(answer.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v'), out var newest) ? newest : null;
        }
        catch (Exception error) when (error is NotNow or Problem or JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    /// <summary>Close every Linux on this PC and the part of Windows that runs them. The next one that is opened starts it again.</summary>
    /// <param name="seen">What the person saw running. Anything else keeps everything open.</param>
    public async Task ShutDown(IReadOnlyList<Ending> seen, CancellationToken stop = default)
    {
        await CheckEnds(Yeses(seen), null, stop).ConfigureAwait(false);
        await Wsl.ShutDown(stop).ConfigureAwait(false);
    }

    /// <summary>Bring WSL up to date. Every Linux on this PC is closed for it.</summary>
    /// <param name="version">The one that the person was told.</param>
    public Job UpdateWsl(Version version, IReadOnlyList<Ending> seen) => Anew("wsl-update", [("name", "WSL"), ("version", version.ToString()), .. Yeses(seen).Select(yes => ("yes " + yes.Key, yes.Value))]);

    /// <summary>Put WSL back as it was installed, with the version that it has. Every Linux on this PC is closed for it, and their files stay as they are.</summary>
    public Job RepairWsl(IReadOnlyList<Ending> seen) => Anew("wsl-repair", [("name", "WSL"), .. Yeses(seen).Select(yes => ("yes " + yes.Key, yes.Value))]);

    /// <summary>A repair or an update that failed has nothing to take back. So the next one takes its place, and nobody has to clear it away first.</summary>
    private Job Anew(string kind, IEnumerable<(string, string)> plan)
    {
        foreach (var old in Unfinished().OfType<WslUpdate>().Where(old => !IsHeld(old))) old.Replace();
        return Add(kind, plan);
    }

    /// <summary>The newest version of this app at its publisher. It is asked for only when a person wants to know it.</summary>
    /// <param name="mine">The version that runs. One that is only a try-out also hears of newer try-outs.</param>
    /// <returns>Null when nothing was published yet.</returns>
    public async Task<AppRelease?> NewestApp(string mine, CancellationToken stop = default)
    {
        JsonDocument answer;
        try { answer = JsonDocument.Parse(await Images.Text("https://api.github.com/repos/24vlh/wsl-manager/releases?per_page=30", stop).ConfigureAwait(false)); }
        // A project that shows nothing yet is not there for its visitors.
        catch (Problem problem) when (problem.Code == Problem.ServerRefused && problem.Facts.GetValueOrDefault("status") == "404") { return null; }
        catch (NotNow error) { throw error.Waits == "internet" ? new Problem(Problem.NoInternet, error.Message, ("server", "github.com")) : new Problem(Problem.ServerRefused, error.Message, ("server", "github.com"), ("busy", "1")); }
        catch (JsonException error) { throw new Problem(Problem.ServerRefused, error.Message, ("server", "github.com")); }
        using (answer)
        {
            string Text(JsonElement one, string name) => one.TryGetProperty(name, out var value) ? value.ToString() : "";
            var newest = (answer.RootElement.ValueKind == JsonValueKind.Array ? answer.RootElement.EnumerateArray().ToArray() : [])
                .Where(one => Text(one, "draft") != "True" && (Text(one, "prerelease") != "True" || mine.Contains('-'))).Select(one => Text(one, "tag_name").TrimStart('v')).Where(IsVersion).Order(Comparer<string>.Create(Compare)).LastOrDefault();
            return newest is null ? null : new AppRelease(newest, Compare(newest, mine) > 0);
        }
    }

    private static bool IsVersion(string text) => Version.TryParse(text.Split('-')[0], out _);

    /// <summary>The order of versions such as 1.0.0-rc.2 and 1.0.0-rc.1-preview. What follows a line is a try-out of what stands before it, so it comes earlier. Numbers count as numbers.</summary>
    internal static int Compare(string one, string other)
    {
        string[] mine = one.Split('+')[0].Split('-'), yours = other.Split('+')[0].Split('-');
        if (Version.TryParse(mine[0], out var first) && Version.TryParse(yours[0], out var second) && first.CompareTo(second) is not 0 and var order) return order;
        for (int at = 1; at < Math.Min(mine.Length, yours.Length); at++)
            if (Words(mine[at].Split('.'), yours[at].Split('.')) is not 0 and var step) return step;
        return yours.Length - mine.Length;

        static int Words(string[] mine, string[] yours)
        {
            for (int at = 0; at < Math.Min(mine.Length, yours.Length); at++)
            {
                bool isNumber = long.TryParse(mine[at], out long left), isOther = long.TryParse(yours[at], out long right);
                int step = isNumber && isOther ? left.CompareTo(right) : isNumber != isOther ? (isNumber ? -1 : 1) : string.CompareOrdinal(mine[at], yours[at]);
                if (step != 0) return step;
            }
            return mine.Length.CompareTo(yours.Length);
        }
    }

    private static Dictionary<string, string> Yeses(IReadOnlyList<Ending> seen) => seen.ToDictionary(ending => ending.Linux.Id.ToString(), ending => ending.Use.Yes);

    /// <summary>Everything that would end now was named to the person. What was opened since is new, and so is work of this app.</summary>
    internal async Task CheckEnds(IReadOnlyDictionary<string, string> yes, Job? own, CancellationToken stop)
    {
        lock (gate)
            if (working.FirstOrDefault(id => id != own?.Note.Id) is { } busy) throw Busy(open[busy]);
        foreach (var now in await EndsWithWsl(stop).ConfigureAwait(false))
        {
            string? known = yes.GetValueOrDefault(now.Linux.Id.ToString());
            if (known == LinuxUse.Anything) continue;
            var fresh = now.Use.Programs.Where(program => program.Keys.Except((known ?? "").Split(' ')).Any()).ToList();
            if (!now.Use.IsKnown || fresh.Count > 0 || known is null && now.Use.Terminals > 0)
                throw new Problem(Problem.InUse, "", ("name", now.Linux.Name), ("programs", string.Join("\n", fresh.Select(program => program.Name))));
        }
    }

    /// <summary>What takes the room of a Linux on its drive.</summary>
    public async Task<LinuxRoom> Room(Target target, CancellationToken stop = default)
    {
        var linux = Known(target);
        var said = (await Ask(linux.Id, "root", Script("room.sh"), [], stop).ConfigureAwait(false)).Split('\n').Select(line => line.Split('\t')).Where(line => line.Length == 2).ToDictionary(line => line[0], line => long.Parse(line[1], CultureInfo.InvariantCulture));
        long disk = new FileInfo(linux.Disk).Length, used = said.GetValueOrDefault("used"), packages = said.GetValueOrDefault("packages");
        if (used <= 0) throw new Problem(Problem.LinuxFailed, "df says nothing about /");
        return new LinuxRoom(disk, Math.Max(0, disk - used), Math.Min(packages, used));
    }
}

/// <param name="Empty">What Linux does not use any more and Windows has not got back yet.</param>
/// <param name="Packages">Loaded for installations. They can be loaded again.</param>
public sealed record LinuxRoom(long Disk, long Empty, long Packages);

/// <summary>A version of this app that its publisher shows.</summary>
public sealed record AppRelease(string Version, bool IsNewer);

/// <summary>WSL in its new version, or put back in the version that it has, and a Linux that starts with it.</summary>
internal sealed class WslUpdate(Engine engine, Note note) : Job(engine, note)
{
    private bool IsRepair => Note.Kind == "wsl-repair";
    private Dictionary<string, string> Yes => Note.Plan.Where(entry => entry.Key.StartsWith("yes ", StringComparison.Ordinal)).ToDictionary(entry => entry.Key[4..], entry => entry.Value);

    protected override IReadOnlyList<Step> Make() =>
    [
        // The installer of Windows ends every Linux without a question. So the question comes right before it, also when this goes on after days.
        new("install", async stop =>
        {
            await Engine.CheckEnds(Yes, this, stop).ConfigureAwait(false);
            await Wsl.ShutDown(stop).ConfigureAwait(false);
            // Without anything to put back Windows can still install WSL, and does the parts that are missing.
            var done = IsRepair ? await Wsl.Repair(stop).ConfigureAwait(false) : Repaired.Nothing;
            if (done == Repaired.Nothing) await Wsl.Update(stop).ConfigureAwait(false);
            if (done == Repaired.AfterRestart) Learn("restart", Engine.Moment());
            // The version is the same as before, so it proves nothing.
            if (IsRepair) Learn("repaired", "1");
        }, async stop => IsRepair ? this["repaired"] == "1" && Wsl.HasPlatform && await Wsl.Version(stop).ConfigureAwait(false) is not null : await Wsl.Version(stop).ConfigureAwait(false) >= Version.Parse(this["version"]), CanStop: false),
        new("try", async stop =>
        {
            if (Wsl.List().Where(linux => Engine.Owner(linux).Length == 0 && linux.State == LinuxState.Ready && File.Exists(linux.Disk)).OrderByDescending(linux => linux.IsDefault).FirstOrDefault() is { } one)
            {
                try { await Engine.Ask(one.Id, "", "true", [], stop).ConfigureAwait(false); }
                // The files of WSL are not all in their places yet, so this says nothing about the repair. After the restart it goes on by itself, and then an error counts.
                catch (Problem problem) when (Engine.IsBeforeRestart(this["restart"]) && problem.Code is Problem.LinuxFailed or Problem.NoAnswer or Problem.WindowsFailed or Problem.NoWsl or Problem.TargetBusy)
                {
                    throw new Problem(Problem.RestartNeeded, problem.Detail);
                }
            }
            if (!Engine.IsBeforeRestart(this["restart"])) Learn("restart", "");
            Learn("tried", "1");
        }, _ => Task.FromResult(this["tried"] == "1"))
    ];

    protected override IReadOnlyList<string> Tells => ["restart"];

    internal void Replace()
    {
        Note.State = JobState.GivenUp;
        Save();
    }

    /// <summary>Windows has the one version or the other, never a half one.</summary>
    protected override Task Undo(CancellationToken stop) => Task.CompletedTask;
}
