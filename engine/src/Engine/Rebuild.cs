using System.IO.Pipelines;
using System.Formats.Tar;
using System.Globalization;
using System.Text.Json;

namespace WslManager;

/// <summary>Something at the top of the home folder of a login.</summary>
/// <param name="IsUsual">Somebody would miss it. The others are left behind by programs, which make them again.</param>
public sealed record HomeItem(string Name, bool IsFolder, long Bytes, bool IsUsual);

/// <summary>A volume of Podman that belongs to the login.</summary>
/// <param name="Place">Its folder in Linux.</param>
public sealed record PodmanVolume(string Name, long Bytes, string Place, IReadOnlyDictionary<string, string> Labels);

/// <summary>What a login of a Linux can take along into a new one.</summary>
/// <param name="Range">The first number and the count of those that belong to the containers of this login.</param>
/// <param name="Others">Volumes with a driver or options of their own. Their files can lie anywhere, so they do not come along.</param>
/// <param name="Unnamed">How many files or folders have a name with a line break or a tab. They are in the backup, and do not come along.</param>
public sealed record LinuxData(string User, int Uid, string Home, string Range, IReadOnlyList<HomeItem> Items, IReadOnlyList<PodmanVolume> Volumes, IReadOnlyList<string> Others, int Unnamed);

public sealed partial class Engine
{
    private static readonly string[] Junk = [".cache", ".npm", ".vscode-server", ".vscode-remote-containers", ".cursor-server", ".windsurf-server", ".bash_logout", ".sudo_as_admin_successful", ".motd_shown", ".wget-hsts", ".lesshst", ".landscape", "snap"];

    /// <summary>What the login of a Linux has in its home folder and in its Podman volumes. Nothing is changed.</summary>
    public async Task<LinuxData> DataOf(Target target, CancellationToken stop = default)
    {
        string[][] lines = [.. (await Short(target, "", Script("mine.sh"), [], stop).ConfigureAwait(false)).Split('\n').Select(line => line.Split('\t'))];
        string[]? user = lines.FirstOrDefault(line => line is ["user", _, _]), home = lines.FirstOrDefault(line => line is ["home", _]), range = lines.FirstOrDefault(line => line is ["range", _, _]);
        if (user is null || home is null || lines.All(line => line[0] != "ready")) throw new Problem(Problem.LinuxFailed, "It doesn't name its files");
        static long Bytes(string text) => long.TryParse(text, CultureInfo.InvariantCulture, out long bytes) ? bytes : 0;
        return new(user[1], int.Parse(user[2], CultureInfo.InvariantCulture), home[1].TrimEnd('/'), range is null ? "" : range[1] + ":" + range[2],
            [.. lines.Where(line => line is ["item", _, _, _]).Select(line => new HomeItem(line[3], line[1] == "d", Bytes(line[2]), !Junk.Contains(line[3])))],
            [.. lines.Where(line => line is ["volume", _, _, _, _]).Select(line => new PodmanVolume(line[1], Bytes(line[2]), line[3], JsonSerializer.Deserialize<Dictionary<string, string>>(line[4]) ?? []))],
            [.. lines.Where(line => line is ["other", _]).Select(line => line[1])], lines.Count(line => line[0] == "odd"));
    }

    /// <summary>
    /// A new Linux beside a worn out one, with what the person chose from the old one. The old one is saved as a whole first, and everything comes from that backup. It stays as it is and can be removed later.
    /// Programs do not come along, and neither does what lies outside of the home folder.
    /// </summary>
    /// <param name="data">What <see cref="DataOf"/> said, with only the items and the volumes that shall come.</param>
    /// <param name="right">What the login may do in the new one. It has no password there yet, as after <see cref="Install"/>.</param>
    public Job Rebuild(Target target, Distro system, string name, string folder, string backupFolder, LinuxData data, AdminRight right, LinuxUse? seen = null, DateTime? time = null)
    {
        var now = Known(target);
        CheckName(name);
        CheckLogin(data.User);
        if (data.User == "root") throw new Problem(Problem.NeedsLogin, "", ("name", target.Name));
        CheckFree(name, folder);
        long bytes = data.Items.Sum(item => item.Bytes) + data.Volumes.Sum(volume => volume.Bytes);
        return Add("rebuild", [.. Of(now), .. Yes(seen), ("system", system.ToString()), ("newName", name), ("newFolder", Full(folder)), .. On(folder), ("who", data.User), ("right", Word(right)), ("home", data.Home), ("uid", data.Uid.ToString(CultureInfo.InvariantCulture)), ("range", data.Range),
            ("items", JsonSerializer.Serialize(data.Items.Select(item => item.Name))), ("volumes", JsonSerializer.Serialize(data.Volumes)), ("need", bytes.ToString(CultureInfo.InvariantCulture)),
            ("file", BackupFile(target.Name, backupFolder, time)), .. On(backupFolder), ("remark", "Before a new Linux beside it")]);
    }
}

/// <summary>
/// A new Linux with the data of an old one. Until it is ready it belongs to the job, and giving up takes it away again. The backup stays, because it is complete in itself.
/// Bringing the data can run again: the same files come from the same backup into the same places, and nobody works in the new one before it is ready.
/// </summary>
internal sealed class Rebuild(Engine engine, Note note) : LinuxJob(engine, note)
{
    private string NewName => this["newName"];
    private string Folder => this["newFolder"];
    private string User => this["who"];
    private string[] Items => JsonSerializer.Deserialize<string[]>(this["items"])!;
    private PodmanVolume[] Volumes => JsonSerializer.Deserialize<PodmanVolume[]>(this["volumes"])!;
    private Linux New => ById("made") ?? throw new Problem(Problem.TargetChanged, "", ("name", NewName), ("now", "gone"));
    protected override IReadOnlyList<string> Tells => ["files", "bytes", "skipped", "volumes.done"];

    protected override IReadOnlyList<Step> Make()
    {
        var system = Enum.Parse<Distro>(this["system"]);
        bool hasVolumes = Volumes.Length > 0;
        return
        [
            HaveWsl(() => Files.Need(Folder, (3L << 30) + long.Parse(this["need"], CultureInfo.InvariantCulture))),
            Pause(RoomToSave),
            .. Save(() => Old, true),
            Download(system),
            Create("create", NewName, Folder, () => new Description(NewName, User, system.ToString(), this["release"], Note.Begun, Note.Id), (made, stop) => Wsl.Create(NewName, Folder, this["image"], made, stop)),
            Prepare(User, this["right"]),
            new("bring", async stop =>
            {
                string from = this["home"].TrimStart('/');
                var place = await Send("bring", [.. Items.Select(item => $"{from}/{item}")], [$"{from}/.local/share/containers"], null, ["tar", "--extract", "--file=-", "--directory=/home/" + User, "--no-same-owner", "--same-permissions"], stop).ConfigureAwait(false);
                await Engine.Ask(New.Id, "root", "sync", [], stop).ConfigureAwait(false);
                Learn("files", place.Count.ToString());
                Learn("bytes", place.Bytes.ToString());
                Learn("skipped", place.Skipped.ToString());
                Learn("brought", "1");
            }, _ => Task.FromResult(this["brought"] == "1")),
            .. hasVolumes ? (Step[])[
                new("podman", async stop =>
                {
                    await Engine.Tool(New.Id, ["--tools=podman"], said => { if (said.State == "progress") Report("podman", said.Amount, 100); }, stop).ConfigureAwait(false);
                    Learn("podman", "1");
                }, _ => Task.FromResult(this["podman"] == "1")),
                new("volumes", BringVolumes, _ => Task.FromResult(this["volumes.done"].Length > 0))
            ] : [],
            Try("try", () => User)
        ];
    }

    private async Task BringVolumes(CancellationToken stop)
    {
        async Task<string> Say(params string[] words) => await Engine.Ask(New.Id, "", Engine.Script("volumes.sh"), words, stop).ConfigureAwait(false);
        string root = (await Say("begin").ConfigureAwait(false)).Split('\n').FirstOrDefault(line => line.StartsWith("root ", StringComparison.Ordinal))?[5..].Trim() ?? "";
        if (!root.StartsWith('/')) throw new Problem(Problem.LinuxFailed, "Podman doesn't name its folder");
        foreach (var volume in Volumes) await Say(["make", volume.Name, .. volume.Labels.Select(label => $"{label.Key}={label.Value}")]).ConfigureAwait(false);
        // In a container the login is the administrator, and everybody else in it has a number from the range of this login. That range can be another one in the new Linux, so the numbers go along as the containers know them.
        int own = int.Parse(this["uid"], CultureInfo.InvariantCulture);
        long[] range = this["range"].Length > 0 ? [.. this["range"].Split(':').Select(number => long.Parse(number, CultureInfo.InvariantCulture))] : [0, 0];
        int Inside(int number) => number != own && number >= range[0] && number < range[0] + range[1] ? (int)(number - range[0] + 1) : 0;
        await Send("volumes", [.. Volumes.Select(volume => volume.Place[1..^"/_data".Length])], [], Inside, ["podman", "unshare", "tar", "--extract", "--file=-", "--directory=" + root, "--numeric-owner", "--same-owner", "--same-permissions"], stop).ConfigureAwait(false);
        await Say("whole").ConfigureAwait(false);
        Learn("volumes.done", Volumes.Length.ToString());
    }

    /// <summary>Send what was chosen from the backup to a command in the new Linux. A backup that is damaged ends the archive as a broken one.</summary>
    private async Task<Place> Send(string step, string[] wanted, string[] without, Func<int, int>? owner, string[] command, CancellationToken stop)
    {
        var now = New;
        var pipe = new Pipe();
        using var both = CancellationTokenSource.CreateLinkedTokenSource(stop);
        async Task<Place> Pack()
        {
            Exception? wrong = null;
            try
            {
                await using var into = pipe.Writer.AsStream(leaveOpen: true);
                LinuxPlace place;
                await using (var tar = new TarWriter(into, TarEntryFormat.Pax, leaveOpen: true))
                {
                    place = new LinuxPlace(tar, wanted, without, owner);
                    await place.Fill(Engine, this["file"], (done, whole) => Report(step, done, whole), bytes =>
                    {
                        if (Files.Free(now.Folder) < bytes + Files.Reserve) throw new Problem(Problem.NoSpace, "", ("folder", now.Folder));
                        Files.At("while bringing");
                    }, both.Token).ConfigureAwait(false);
                }
                // Nothing was chosen, or it is not in the backup. The tar of Linux takes an archive without its end for a broken one.
                if (place.IsEmpty) await into.WriteAsync(new byte[1024], both.Token).ConfigureAwait(false);
                return place;
            }
            catch (Exception error) { wrong = error; throw; }
            finally { await pipe.Writer.CompleteAsync(wrong).ConfigureAwait(false); }
        }
        var sends = Pack();
        try { await Wsl.Give(now.Id, command, pipe.Reader.AsStream(), stop).ConfigureAwait(false); }
        catch
        {
            await both.CancelAsync().ConfigureAwait(false);
            await pipe.Reader.CompleteAsync().ConfigureAwait(false);
            // What is wrong with the backup is the reason, and not that the command in Linux missed the rest of it.
            try { await sends.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            throw;
        }
        await pipe.Reader.CompleteAsync().ConfigureAwait(false);
        return await sends.ConfigureAwait(false);
    }

    protected override async Task Settle()
    {
        if (this["read"].Length == 0 && this["file.bytes"].Length == 0) ClearSaved();
        await StartAgain(CancellationToken.None).ConfigureAwait(false);
    }
    internal override Linux? Unready => Made(NewName, Folder);
    protected override async Task Undo(CancellationToken stop)
    {
        await Clear(NewName, Folder, stop).ConfigureAwait(false);
        if (!IsOurs(this["file"])) ClearSaved();
    }
}
