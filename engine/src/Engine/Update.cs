using System.Globalization;

namespace WslManager;

/// <summary>What a Linux can bring up to date now.</summary>
/// <param name="Bytes">What they download. With apt 0 when everything lies there already. dnf always says the whole.</param>
/// <param name="Programs">Each one with its versions. What comes along for the first time has no old one.</param>
public sealed record LinuxUpdates(int Count, long Bytes, IReadOnlyList<ProgramUpdate> Programs);

/// <summary>A program that can be newer.</summary>
public sealed record ProgramUpdate(string Name, string Old, string New);

public sealed partial class Engine
{
    /// <summary>Ask the servers of this Linux what is newer. Only its lists of programs change. A closed one is started for this.</summary>
    public async Task<LinuxUpdates> Updates(Target target, CancellationToken stop = default)
    {
        int count = 0;
        long bytes = 0;
        var programs = new List<ProgramUpdate>();
        await Updater(Known(target).Id, "look", (word, value) =>
        {
            if (word == "count") count = int.Parse(value, CultureInfo.InvariantCulture);
            if (word == "bytes") bytes = long.Parse(value, CultureInfo.InvariantCulture);
            if (word == "new" && value.Split('\t') is [var name, var old, var next]) programs.Add(new(name, old, next));
        }, stop).ConfigureAwait(false);
        return new(count, bytes, [.. programs.OrderBy(one => one.Name, StringComparer.Ordinal)]);
    }

    /// <summary>Bring the programs inside a Linux up to date. It stays in use meanwhile, and nothing in it is closed.</summary>
    public Job Update(Target target) => Add("update", Of(Known(target)));

    internal async Task Updater(Guid id, string what, Action<string, string> hears, CancellationToken stop)
    {
        string end = "", about = "";
        await Talk(id, "root", Script("update.sh"), [what], line =>
        {
            if (line.Split(' ', 2) is not [var word, var value]) return;
            if (word == "ended") end = value;
            else if (word == "said") about = value;
            else hears(word, value);
        }, stop).ConfigureAwait(false);
        if (end == "3") throw new Problem(Problem.NoUpdates, about);
        Ended(end, about);
    }

    /// <summary>What a script that installs something ended with, as a problem that the person understands. The scripts of "wsl" use the same numbers.</summary>
    private static void Ended(string end, string about)
    {
        if (end == "0") return;
        throw end switch
        {
            "10" => new Problem(Problem.NoInternet, about),
            "11" => new Problem(Problem.ServerRefused, about),
            "12" => new Problem(Problem.LinuxFull, about),
            "13" => new Problem(Problem.ToolsBusy, about),
            "14" => new Problem(Problem.NotProved, about),
            "15" => new OperationCanceledException(about),
            "" => new Problem(Problem.StoppedOutside, about),
            _ => new Problem(Problem.LinuxFailed, about.Length > 0 ? about : "exit " + end)
        };
    }
}

/// <summary>
/// The programs inside a Linux, brought up to date. The download can stop at any moment and goes on where it was.
/// Putting them in ends by itself, because half a package leaves Linux in disorder. After a crash Linux finishes what was begun, and then comes the rest.
/// </summary>
internal sealed class UpdateLinux(Engine engine, Note note) : LinuxJob(engine, note)
{
    protected override IReadOnlyList<Step> Make() =>
    [
        new("load", async stop =>
        {
            Same(Old);
            await Quiet().ConfigureAwait(false);
            var asked = stop.Register(() => _ = Quiet());
            try { await Run("load").ConfigureAwait(false); }
            // The download was ended by this stop, and says so as a failure.
            catch (Problem) when (stop.IsCancellationRequested) { }
            finally { await asked.DisposeAsync().ConfigureAwait(false); }
            stop.ThrowIfCancellationRequested();
            Learn("loaded", "1");
        }, _ => Task.FromResult(this["loaded"] == "1")),
        new("install", async stop =>
        {
            Same(Old);
            await Run("install").ConfigureAwait(false);
            Learn("installed", "1");
        }, _ => Task.FromResult(this["installed"] == "1")),
        new("try", async stop =>
        {
            await Engine.Updater(Old.Id, "check", (_, _) => { }, stop).ConfigureAwait(false);
            Learn("tried", "1");
        }, _ => Task.FromResult(this["tried"] == "1"))
    ];

    private Task Run(string what) => Engine.Updater(Old.Id, what, (word, value) => { if (word == "at") Report(what, long.Parse(value, CultureInfo.InvariantCulture), 100); }, CancellationToken.None);

    /// <summary>End a download, also one from before. Linux doesn't end with this app.</summary>
    private async Task Quiet()
    {
        try { await Engine.Updater(Old.Id, "stop", (_, _) => { }, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception error) when (error is Problem or OperationCanceledException) { }
    }

    /// <summary>What was put in stays. It is complete, and the rest can come at any time.</summary>
    protected override Task Undo(CancellationToken stop) => Task.CompletedTask;
}
