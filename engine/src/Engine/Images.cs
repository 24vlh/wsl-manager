using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WslManager;

/// <summary>
/// The files of the publishers. Their addresses and SHA-256 come from the list that WSL itself uses, for CentOS from the project's own list.
/// A download goes on where it ended, waits while there is no internet, and counts only with the right SHA-256.
/// </summary>
public sealed partial class Images
{
    private readonly Engine engine;
    private readonly Web web;
    internal Images(Engine engine, HttpClient client) => (this.engine, web) = (engine, new Web(client));

    /// <summary>The first version that makes a disk smaller, also an encrypted one.</summary>
    public static readonly Version LeastWsl = new(3, 0, 5);
    private const string OfMicrosoft = "https://raw.githubusercontent.com/microsoft/WSL/master/distributions/DistributionInfo.json";
    private const string OfCentOS = "https://mirror.stream.centos.org/SIGs/10-stream/altimages/images/wsl/x86_64/SHA256SUM";

    private string Folder => Path.Combine(engine.Data, "Images");

    /// <summary>
    /// What can be installed, the recommended one first. They stand here and are not asked for, so the page also shows them without internet.
    /// Of Debian and CentOS the lists of the publishers have only one. The days are those of the publishers: https://ubuntu.com/about/release-cycle, https://wiki.debian.org/LTS and https://www.centos.org/cl-vs-cs
    /// </summary>
    private static readonly Dictionary<Distro, LinuxRelease[]> All = new()
    {
        [Distro.Ubuntu] = [new("26.04", "26.04 LTS", new(2031, 5, 31)), new("24.04", "24.04 LTS", new(2029, 5, 31)), new("22.04", "22.04 LTS", new(2027, 5, 31))],
        [Distro.Debian] = [new("13", "13", new(2030, 6, 30))],
        [Distro.CentOS] = [new("10", "10", new(2030, 5, 31))]
    };

    /// <summary>One whose free updates have ended is no longer offered. The recommended one always is.</summary>
    public static IReadOnlyList<LinuxRelease> Releases(Distro system) => [.. All[system].Where((one, at) => at == 0 || one.Until >= DateOnly.FromDateTime(DateTime.UtcNow))];

    /// <summary>Where the newest file of a system is, and its SHA-256.</summary>
    public async Task<(string Address, string Sha256)> Find(Distro system, string version, CancellationToken stop)
    {
        string list = await Text(system == Distro.CentOS ? OfCentOS : OfMicrosoft, stop).ConfigureAwait(false);
        if (system == Distro.CentOS)
        {
            var newest = CentOSFile().Matches(list).OrderBy(match => match.Groups[2].Value, StringComparer.Ordinal).LastOrDefault() ?? throw new Problem(Problem.ImageDamaged, "The list of CentOS has no file");
            return (OfCentOS[..(OfCentOS.LastIndexOf('/') + 1)] + newest.Groups[2].Value, newest.Groups[1].Value.ToLowerInvariant());
        }
        string name = system == Distro.Ubuntu ? "Ubuntu-" + (version.Length > 0 ? version : All[system][0].Id) : "Debian";
        try
        {
            using var all = JsonDocument.Parse(list);
            var file = all.RootElement.GetProperty("ModernDistributions").GetProperty(system.ToString()).EnumerateArray().First(entry => entry.GetProperty("Name").GetString() == name).GetProperty("Amd64Url");
            string address = file.GetProperty("Url").GetString()!, sha = file.GetProperty("Sha256").GetString()!.ToLowerInvariant();
            if (sha.StartsWith("0x", StringComparison.Ordinal)) sha = sha[2..];
            if (!address.StartsWith("https://", StringComparison.Ordinal) || !Sha256().IsMatch(sha)) throw new Problem(Problem.ImageDamaged, "The list of Microsoft is not usable");
            return (address, sha);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException) { throw new Problem(Problem.ImageDamaged, error.Message); }
    }

    /// <summary>How much an installation of this system downloads now. 0 while nobody can say it, for example without internet. Nothing waits for this.</summary>
    public async Task<long> Size(Distro system, string version, CancellationToken stop)
    {
        try
        {
            var (address, sha) = await Find(system, version, stop).ConfigureAwait(false);
            if (File.Exists(Path.Combine(Folder, sha + ".wsl"))) return new FileInfo(Path.Combine(Folder, sha + ".wsl")).Length;
            using var answer = await web.Ask(address, stop).ConfigureAwait(false);
            return answer.Content.Headers.ContentLength ?? 0;
        }
        catch (Exception error) when (error is NotNow or Problem) { return 0; }
    }

    /// <summary>The checked file of a system. One that is there already is checked again and used.</summary>
    internal async Task<string> Get(Job job, Distro system, string version, Action<string, string> learn, Action<long, long> progress, CancellationToken stop)
    {
        for (int turn = 1; ; turn++)
        {
            var (address, sha) = await Patiently(job, () => Find(system, version, stop), stop).ConfigureAwait(false);
            learn("release", Path.GetFileName(address));
            try { return await Get(job, address, sha, ".wsl", progress, stop).ConfigureAwait(false); }
            // The publisher has replaced the file since the list was read.
            catch (Problem problem) when (turn == 1 && (problem.Code == Problem.ImageDamaged || problem.Code == Problem.ServerRefused && problem.Facts["status"] is "404" or "410")) { }
        }
    }

    /// <summary>The checked file at an address. One that is there already is checked again and used.</summary>
    internal async Task<string> Get(Job job, string address, string sha, string ending, Action<long, long> progress, CancellationToken stop)
    {
        string path = Path.Combine(Folder, sha + ending);
        using var mine = await Alone(job, path, stop).ConfigureAwait(false);
        if (File.Exists(path) && await IsRight(path, sha, stop).ConfigureAwait(false)) return path;
        await Patiently(job, async () => { await Load(address, path, progress, stop).ConfigureAwait(false); return true; }, stop).ConfigureAwait(false);
        if (await IsRight(path + Files.Unfinished, sha, stop).ConfigureAwait(false))
        {
            engine.Files.Finish(path);
            return path;
        }
        engine.Files.Delete(path + Files.Unfinished);
        throw new Problem(Problem.ImageDamaged, "", ("address", address));
    }

    /// <summary>Two installations can need the same file at once, also from two windows or the command line. One loads it, and the other waits and then finds it complete.</summary>
    private async Task<FileStream> Alone(Job job, string path, CancellationToken stop)
    {
        Directory.CreateDirectory(Folder);
        try
        {
            for (; ; await Task.Delay(engine.Patience, stop).ConfigureAwait(false))
                // Windows refuses it with another error in the moment in which the other one gives it back.
                try { return new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException && File.Exists(path + ".lock")) { job.Wait("download"); }
        }
        finally { job.Wait(""); }
    }

    private async Task Load(string address, string path, Action<long, long> progress, CancellationToken stop)
    {
        await using var file = engine.Files.GoOn(path);
        using var answer = await web.Ask(address, stop, file.Length).ConfigureAwait(false);
        if (answer.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable) return; // All of it is there. The SHA-256 decides.
        // A server that does not know how to go on sends everything again.
        if (answer.StatusCode != HttpStatusCode.PartialContent) file.SetLength(0);
        long whole = file.Length + (answer.Content.Headers.ContentLength ?? 0);
        engine.Files.Need(Folder, whole - file.Length);
        await using var from = await answer.Content.ReadAsStreamAsync(stop).ConfigureAwait(false);
        byte[] buffer = new byte[1 << 17];
        for (int read; (read = await Web.Read(from, buffer, stop).ConfigureAwait(false)) > 0;)
        {
            await file.WriteAsync(buffer.AsMemory(0, read), stop).ConfigureAwait(false);
            engine.Files.At("while loading");
            progress(file.Length, whole);
        }
        file.Flush(true);
        if (whole > 0 && file.Length < whole) throw new NotNow("internet", "The connection ended early");
    }

    /// <summary>What passes by itself is no error. The job says what it waits for, and goes on by itself. A busy server is asked less and less often, up to once a minute.</summary>
    private async Task<T> Patiently<T>(Job job, Func<Task<T>> work, CancellationToken stop)
    {
        try
        {
            for (int busy = 0; ;)
            {
                try { return await work().ConfigureAwait(false); }
                catch (NotNow later)
                {
                    job.Wait(later.Waits);
                    busy = later.Waits == "server" ? Math.Min(busy + 1, 5) : 0;
                }
                await Task.Delay(engine.Patience * Math.Min(1 << busy, 20), stop).ConfigureAwait(false);
            }
        }
        finally { job.Wait(""); }
    }

    internal async Task<string> Text(string address, CancellationToken stop)
    {
        using var answer = await web.Ask(address, stop).ConfigureAwait(false);
        await using var from = await answer.Content.ReadAsStreamAsync(stop).ConfigureAwait(false);
        using var text = new MemoryStream();
        byte[] buffer = new byte[1 << 16];
        for (int read; (read = await Web.Read(from, buffer, stop).ConfigureAwait(false)) > 0;)
        {
            text.Write(buffer, 0, read);
            if (text.Length > 4 << 20) throw new Problem(Problem.ImageDamaged, "The list is too long", ("address", address));
        }
        return Encoding.UTF8.GetString(text.GetBuffer(), 0, (int)text.Length);
    }

    private static async Task<bool> IsRight(string path, string sha, CancellationToken stop)
    {
        await using var file = Pack.Read(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(file, stop).ConfigureAwait(false)) == sha;
    }

    /// <summary>
    /// An image stays a week, so another try is fast. A half download too. One can have 700 MB, and nobody would look for it in the folder of the app.
    /// What an unfinished work still needs stays with it.
    /// </summary>
    internal void Clean()
    {
        if (!Directory.Exists(Folder)) return;
        string[] old = [.. Directory.EnumerateFiles(Folder).Where(path => File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddDays(-7))];
        if (old.Length == 0) return;
        // By name, because the folder of this app can have moved since.
        var needed = engine.Unfinished().Select(job => Path.GetFileName(job.Note.Facts.GetValueOrDefault("image", ""))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string path in old.Where(path => !needed.Contains(Path.GetFileName(path))))
            try { engine.Files.Delete(path); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { } // Somebody reads it. The next look comes to it.
    }

    [GeneratedRegex(@"(?m)^([a-fA-F0-9]{64})[ \t]+\*?(CentOS-Stream-Image-WSL-Base\.x86_64-10-\d{12}\.wsl)\r?$")] private static partial Regex CentOSFile();
    [GeneratedRegex(@"^[0-9a-f]{64}\z")] private static partial Regex Sha256();
}
