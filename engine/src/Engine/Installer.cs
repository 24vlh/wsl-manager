using System.Runtime.InteropServices;
using System.Text.Json;

namespace WslManager;

/// <summary>One version of WSL that Microsoft shows.</summary>
/// <param name="Address">Its installer for the processor of this PC, with the SHA-256 that its publisher says.</param>
public sealed record WslRelease(string Version, DateTime Day, long Bytes, bool IsPreview = false, string Address = "", string Sha256 = "")
{
    /// <summary>This app needs a later one, and asks for it again with the next work.</summary>
    public bool IsTooOld => System.Version.TryParse(Version, out var number) && number < Images.LeastWsl;
}

/// <summary>An installer of WSL from Microsoft that lies on a drive.</summary>
public sealed record WslPackage(string File, Version Version);

public sealed partial class Engine
{
    /// <summary>The versions of WSL that Microsoft shows, the newest first. Only those with an installer for this PC and its SHA-256.</summary>
    public async Task<IReadOnlyList<WslRelease>> WslReleases(CancellationToken stop = default)
    {
        const string server = "github.com";
        try
        {
            using var answer = JsonDocument.Parse(await Images.Text("https://api.github.com/repos/microsoft/WSL/releases?per_page=30", stop).ConfigureAwait(false));
            return ReadReleases(answer.RootElement, RuntimeInformation.OSArchitecture == Architecture.Arm64 ? ".arm64.msi" : ".x64.msi").OrderByDescending(one => Version.Parse(one.Version)).Take(10).ToArray() is { Length: > 0 } all ? all
                : throw new Problem(Problem.ServerRefused, "No version with an installer", ("server", server));
        }
        catch (NotNow error) { throw error.Waits == "internet" ? new Problem(Problem.NoInternet, error.Message, ("server", server)) : new Problem(Problem.ServerRefused, error.Message, ("server", server), ("busy", "1")); }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { throw new Problem(Problem.ServerRefused, error.Message, ("server", server)); }
    }

    private static IEnumerable<WslRelease> ReadReleases(JsonElement all, string ending)
    {
        foreach (var one in all.EnumerateArray())
        {
            string version = one.GetProperty("tag_name").GetString()!.TrimStart('v');
            if (!Version.TryParse(version, out _) || one.GetProperty("draft").GetBoolean()) continue;
            foreach (var file in one.GetProperty("assets").EnumerateArray())
            {
                string name = file.GetProperty("name").GetString()!, address = file.GetProperty("browser_download_url").GetString()!;
                string sha = file.TryGetProperty("digest", out var digest) && digest.GetString() is { } text && text.StartsWith("sha256:", StringComparison.Ordinal) ? text[7..].ToLowerInvariant() : "";
                if (!name.StartsWith("wsl.", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(ending, StringComparison.OrdinalIgnoreCase)) continue;
                if (sha.Length != 64 || !address.StartsWith("https://github.com/microsoft/WSL/", StringComparison.OrdinalIgnoreCase)) continue;
                yield return new WslRelease(version, one.GetProperty("published_at").GetDateTime(), file.GetProperty("size").GetInt64(), one.GetProperty("prerelease").GetBoolean(), address, sha);
                break;
            }
        }
    }

    /// <summary>Install this version of WSL, also an earlier one. Every Linux on this PC is closed for it.</summary>
    public Job InstallWsl(WslRelease release, IReadOnlyList<Ending> seen) => Anew("wsl-install", [("name", "WSL"), ("version", release.Version), ("address", release.Address), ("sha", release.Sha256), .. YesPlan(seen)]);

    /// <summary>The same from an installer that lies on a drive. It has to be one of Microsoft for WSL.</summary>
    public Job InstallWsl(string file, IReadOnlyList<Ending> seen)
    {
        var package = Wsl.Look(Full(file)) ?? throw new Problem(Problem.NotInstaller, "", ("file", file));
        return Anew("wsl-install", [("name", "WSL"), ("version", package.Version.ToString()), ("from", package.File), .. YesPlan(seen)]);
    }

    /// <summary>Put the installer of a version into a folder of the person, for later or for another PC.</summary>
    public Job SaveInstaller(WslRelease release, string folder)
    {
        folder = Full(folder);
        string file = Path.Combine(folder, Path.GetFileName(new Uri(release.Address).AbsolutePath));
        if (File.Exists(folder)) throw new Problem(Problem.FolderUsed, "", ("folder", folder));
        if (File.Exists(file)) throw new Problem(Problem.BackupThere, "", ("file", file), ("folder", folder));
        return Add("wsl-save", [("name", "WSL " + release.Version), ("version", release.Version), ("address", release.Address), ("sha", release.Sha256), ("folder", folder), ("file", file), .. On(folder)]);
    }

    /// <summary>Turn on what Windows has for Linux and what is off or missing. It needs a restart afterwards, which the person chooses.</summary>
    public async Task TurnOn(CancellationToken stop = default)
    {
        bool isOff = !Wsl.HasPlatform || !Wsl.IsPlatformOn;
        if (isOff)
        {
            await Wsl.TurnOn(stop).ConfigureAwait(false);
            Files.Write(AskedFile, System.Text.Encoding.UTF8.GetBytes(Moment()));
        }
        if (await Wsl.Version(stop).ConfigureAwait(false) is null)
            try { await Wsl.Update(stop).ConfigureAwait(false); }
            catch (Problem problem) when (isOff && problem.Code == Problem.RestartNeeded) { }
        if (isOff) throw new Problem(Problem.RestartNeeded);
    }

    private static IEnumerable<(string, string)> YesPlan(IReadOnlyList<Ending> seen) => Yeses(seen).Select(yes => ("yes " + yes.Key, yes.Value));
}

/// <summary>An installer of WSL in a folder of the person. It has its name only when its SHA-256 is right.</summary>
internal sealed class SaveInstaller(Engine engine, Note note) : LinuxJob(engine, note)
{
    private string File => this["file"];

    protected override IReadOnlyList<Step> Make() =>
    [
        new("download", async stop => Learn("image", await Engine.Images.Get(this, this["address"], this["sha"], ".msi", (done, total) => Report("download", done, total), stop).ConfigureAwait(false)),
            _ => Task.FromResult(HasImage), () => HasImage || System.IO.File.Exists(File)),
        new("save", async stop =>
        {
            NeedDrive(this["folder"]);
            if (this["made"].Length == 0) Learn("made", Directory.Exists(this["folder"]) ? "0" : "1");
            Directory.CreateDirectory(this["folder"]);
            Drop(Half(File));
            await using (var from = new FileStream(this["image"], FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan | FileOptions.Asynchronous))
            {
                Files.Need(this["folder"], from.Length);
                var (sha, _) = await Files.Copy(from, Half(File), (done, whole) => Report("save", done, whole), stop).ConfigureAwait(false);
                if (sha != this["sha"]) throw new Problem(Problem.CopyDamaged, "", ("file", File));
            }
            if (Wsl.Look(this["image"]) is null) throw new Problem(Problem.NotInstaller, "", ("file", File));
            Learn(Is(Half(File)), Files.Number(Half(File)));
            Name(Half(File), File);
        }, _ => Task.FromResult(IsOurs(File)))
    ];

    private bool HasImage => this["image"].Length > 0 && System.IO.File.Exists(this["image"]);

    protected override Task Undo(CancellationToken stop)
    {
        Drop(Half(File));
        Drop(File);
        if (this["made"] == "1") Files.DeleteEmpty(this["folder"]);
        return Task.CompletedTask;
    }
}
