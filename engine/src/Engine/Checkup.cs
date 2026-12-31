using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WslManager;

/// <summary>One part that was looked at.</summary>
/// <param name="IsGood">Null when it could not be looked at: something that it needs is wrong, or there is no Linux to ask.</param>
/// <param name="Facts">What was seen, also when it is good. The words are the app's.</param>
public sealed record Finding(string Id, bool? IsGood, string ProblemCode = "", string Detail = "", IReadOnlyDictionary<string, string>? Facts = null)
{
    public string Fact(string name) => Facts?.GetValueOrDefault(name) ?? "";
    [JsonIgnore] public Problem? Problem => ProblemCode.Length == 0 ? null : new Problem(ProblemCode, Detail, [.. (Facts ?? new Dictionary<string, string>()).Select(fact => (fact.Key, fact.Value))]);
}

/// <summary>A whole check, with the Linux that was started for it. Its name is empty when there was none.</summary>
public sealed record Checked(DateTime At, Guid Linux, string Name, IReadOnlyList<Finding> Found)
{
    [JsonIgnore] public bool IsGood => Found.All(finding => finding.IsGood != false);
    public Finding? Of(string id) => Found.FirstOrDefault(finding => finding.Id == id);
}

/// <summary>
/// Finds out part by part how WSL is. A part is left out only when something that it needs is wrong, so that two causes are both named and one cause is named once.
/// It changes nothing. It starts one Linux, as its window would.
/// </summary>
public sealed class Checkup(Engine engine)
{
    public static readonly string[] All = ["wsl", "disks", "space", "starts", "login", "internet", "network"];
    private static readonly Dictionary<string, string[]> Needs = new() { ["starts"] = ["wsl"], ["login"] = ["starts"], ["internet"] = ["starts"], ["network"] = ["starts"] };

    /// <summary>A name alone can come from a file, and an address alone needs no names. So both are tried, and then the two together, as a program does it. Without bash only the name can be tried.</summary>
    internal const string Internet = """
        reaches() { timeout 8 bash -c "exec 3<>/dev/tcp/$1/443" 2>/dev/null && echo "$2"; }
        timeout 8 getent ahosts github.com >/dev/null 2>&1 && echo names
        if command -v bash >/dev/null 2>&1; then reaches 1.1.1.1 addresses & reaches github.com both & wait; else echo unknown; fi
        true
        """;

    /// <summary>
    /// After an error on its disk, or without room on it, Linux goes on and only reads. It starts and answers as always, and nothing in it can be saved.
    /// Seen in Windows with WSL 3.0.5: "emergency_ro" behind "rw" after an error, and a layer that is "ro" when the disk could not be opened for writing.
    /// </summary>
    internal const string Writes = """
        last=; while read -r _ at _ how _; do if [ "$at" = / ]; then last=$how; fi; done < /proc/mounts
        case ",$last," in *,ro,*|*,emergency_ro,*) echo read-only ;; esac
        true
        """;

    /// <param name="linux">The one to start. Without it the default is tried, or the first one of the person when the default belongs to another program.</param>
    /// <param name="begins">Called before each part that is looked at.</param>
    /// <param name="ends">Called with what was found in each part, also in one that was left out.</param>
    /// <returns>It is also kept, see <see cref="Engine.LastCheck"/>. One that is stopped leaves the check before it.</returns>
    public async Task<Checked> Run(Guid? linux = null, Action<string>? begins = null, Action<Finding>? ends = null, CancellationToken stop = default)
    {
        var found = new List<Finding>();
        var list = engine.Wsl.List();
        var mine = list.Where(one => Engine.Owner(one).Length == 0).ToArray();
        var asked = linux is { } id ? list.FirstOrDefault(one => one.Id == id) : mine.FirstOrDefault(one => one.IsDefault) ?? mine.FirstOrDefault(one => one.State == LinuxState.Ready);
        void Found(Finding one) { found.Add(one); ends?.Invoke(one); }
        foreach (string part in All)
        {
            stop.ThrowIfCancellationRequested();
            if (part is "starts" && asked is null || Needs.GetValueOrDefault(part, []).Any(needed => found.Single(one => one.Id == needed).IsGood != true)) { Found(new Finding(part, null)); continue; }
            if (part is "starts" && Closed(asked!) is { } why) { Found(new Finding(part, null, why.Code, "", why.Facts)); continue; }
            begins?.Invoke(part);
            Finding said;
            try { said = new Finding(part, true, Facts: await Look(part, mine, asked, stop).ConfigureAwait(false)); }
            // Work outside this program closed it. That is no fault, and nobody knows yet whether it starts.
            catch (Problem problem) when (part is "starts" && problem.Code == Problem.TargetBusy) { said = new Finding(part, null, problem.Code, problem.Detail, problem.Facts); }
            catch (Problem problem) { said = new Finding(part, false, problem.Code, problem.Detail, problem.Facts); }
            Found(said);
        }
        var all = new Checked(DateTime.Now, asked?.Id ?? Guid.Empty, asked?.Name ?? "", found);
        engine.Remember(all);
        return all;
    }

    /// <summary>Why this Linux isn't started now. Work on it may have ended it on purpose, for example to copy its disk.</summary>
    private Problem? Closed(Linux asked) =>
        engine.Unfinished().FirstOrDefault(job => job.Note["id"] == asked.Id.ToString() || job.Note["name"].Equals(asked.Name, StringComparison.OrdinalIgnoreCase)) is { } busy ? new Problem(Problem.TargetBusy, "", ("name", asked.Name), ("kind", busy.Note.Kind))
        : asked.Generation == 2 && !File.Exists(asked.Disk) ? new Problem(Problem.DiskMissing, "", ("name", asked.Name), ("file", asked.Disk)) : null;

    private async Task<Dictionary<string, string>> Look(string part, IReadOnlyList<Linux> mine, Linux? asked, CancellationToken stop)
    {
        switch (part)
        {
            case "wsl":
                var version = await engine.Wsl.Version(stop).ConfigureAwait(false) ?? throw new Problem(Problem.NoWsl);
                if (!engine.Wsl.HasPlatform) throw new Problem(Problem.NoWsl, "", ("version", version.ToString()));
                if (version < Images.LeastWsl) throw new Problem(Problem.OldWsl, "", ("version", version.ToString()), ("needed", Images.LeastWsl.ToString()));
                return new() { ["version"] = version.ToString() };
            case "disks":
                Linux[] gone = [.. mine.Where(HasNoDisk)];
                if (gone.Length > 0) throw new Problem(Problem.DiskMissing, "", ("name", gone[0].Name), ("id", gone[0].Id.ToString()), ("file", gone[0].Disk), ("count", gone.Length.ToString(CultureInfo.InvariantCulture)));
                return new() { ["count"] = mine.Count.ToString(CultureInfo.InvariantCulture) };
            case "space":
                // The one with the least room. A disk that is away was said already.
                var drives = mine.Where(linux => !HasNoDisk(linux)).GroupBy(linux => Path.GetPathRoot(linux.Folder), StringComparer.OrdinalIgnoreCase).Select(drive => (Folder: drive.First().Folder, Free: engine.Files.Free(drive.First().Folder))).ToArray();
                if (drives.Length == 0) return [];
                var least = drives.MinBy(drive => drive.Free);
                engine.Files.Need(least.Folder, 0);
                return new() { ["folder"] = least.Folder, ["free"] = least.Free.ToString(CultureInfo.InvariantCulture) };
            case "starts":
                // As the first person of Linux, who is always there. Whether the usual one can log in is another question.
                var clock = Stopwatch.StartNew();
                if ((await engine.Ask(asked!.Id, "root", Writes, [], stop).ConfigureAwait(false)).Trim() == "read-only") throw new Problem(Problem.ReadOnly, "", ("name", asked.Name));
                return new() { ["name"] = asked.Name, ["seconds"] = clock.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) };
            case "login":
                string[] opens = (await engine.Ask(asked!.Id, "", Engine.Script("usual.sh"), [asked.Uid.ToString(CultureInfo.InvariantCulture)], stop).ConfigureAwait(false)).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (opens.FirstOrDefault(line => line.StartsWith("gone ", StringComparison.Ordinal)) is { } lost) throw new Problem(Problem.LinuxFailed, "", ("name", asked.Name), ("user", opens[0]), ("gone", lost[5..]));
                return new() { ["name"] = asked.Name, ["user"] = opens.FirstOrDefault() ?? "" };
            case "network":
                // WSL falls back to a substitute when its usual network does not start. Then most connections between Windows and Linux are lost, and nothing else says so.
                // An older WSL has no such program. Then nobody knows it, and that is no fault.
                string mode = (await engine.Ask(asked!.Id, "root", "if command -v wslinfo >/dev/null 2>&1; then wslinfo --networking-mode 2>/dev/null || true; fi", [], stop, Engine.ShortPatience).ConfigureAwait(false)).Trim();
                if (mode.Equals("consomme", StringComparison.OrdinalIgnoreCase)) throw new Problem(Problem.SubstituteNetwork, "", ("name", asked.Name), ("mode", mode));
                return new() { ["name"] = asked.Name, ["mode"] = mode };
            default:
                // As the first person too: a login that is broken says nothing about the network.
                string said = await engine.Ask(asked!.Id, "root", Internet, [], stop).ConfigureAwait(false);
                string[] can = said.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (can.Contains("both") || can.Contains("names") && can.Contains("unknown")) return new() { ["name"] = asked.Name };
                throw new Problem(Problem.NoInternet, "", ("name", asked.Name), ("why", can.Contains("names") ? "blocked" : can.Contains("addresses") ? "names" : "none"));
        }
    }

    private static bool HasNoDisk(Linux linux) => linux is { State: LinuxState.Ready, Generation: 2 } && !File.Exists(linux.Disk);
}

public sealed partial class Engine
{
    private string CheckFile => Path.Combine(Data, "Check.json");

    /// <summary>The last check that came to its end. Null before the first one, or when nobody can read it any more.</summary>
    public Checked? LastCheck
    {
        get
        {
            try { return JsonSerializer.Deserialize<Checked>(File.ReadAllBytes(CheckFile), PlanForm) is { Found: not null } last ? last : null; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return null; }
        }
    }

    /// <summary>The person has the answer already. When it can't be kept, only the next look is without it.</summary>
    internal void Remember(Checked all)
    {
        try { Files.Write(CheckFile, JsonSerializer.SerializeToUtf8Bytes(all, PlanForm)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Problem) { }
    }
}
