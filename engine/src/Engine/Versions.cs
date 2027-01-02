using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WslManager;

/// <summary>A version of a system that its publisher still keeps safe without money.</summary>
/// <param name="Id">As the publisher counts it, for example "26.04".</param>
/// <param name="Name">What a person calls it, for example "26.04 LTS".</param>
/// <param name="Until">The day on which the free updates end.</param>
public sealed record LinuxRelease(string Id, string Name, DateOnly Until);

/// <summary>A version of a tool that a person can choose.</summary>
/// <param name="Id">What is kept: "26" takes every 26.x, "0.179" every 0.179.x, and "2.108.0" only this one.</param>
/// <param name="Name">What a person reads, for example "26 LTS" or "21.2".</param>
public sealed record ToolVersion(string Id, string Name);

/// <summary>
/// Which versions of the developer tools their makers have now. Each maker says it in another way, and this turns it into at most three lines, the recommended one first.
/// A tool whose system has only one version, such as Python, is not here. Without internet nobody knows more than one, and nothing waits for it.
/// </summary>
internal sealed partial class Versions(Web web)
{
    /// <summary>The tools of npm, and what they are called there.</summary>
    internal static readonly IReadOnlyDictionary<string, string> AtNpm = new Dictionary<string, string> { ["pnpm"] = "pnpm", ["typescript"] = "typescript", ["angular"] = "@angular/cli", ["nest"] = "@nestjs/cli", ["codex"] = "@openai/codex" };
    /// <summary>Every tool whose version can be chosen.</summary>
    internal static readonly IReadOnlyList<string> Tools = ["node", "powershell", "gh", "claude", .. AtNpm.Keys];
    private const int Most = 3;
    private readonly ConcurrentDictionary<string, (long At, IReadOnlyList<ToolVersion> Found)> known = [];
    /// <summary>The answer of each maker counts so long, because the same page is opened several times.</summary>
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(30);

    public async Task<IReadOnlyList<ToolVersion>> Of(string tool, Distro system, CancellationToken stop)
    {
        if (!Tools.Contains(tool)) return [];
        string key = tool is "powershell" or "claude" ? $"{tool} {system}" : tool;
        if (known.TryGetValue(key, out var before) && Environment.TickCount64 - before.At < Fresh.TotalMilliseconds) return before.Found;
        try
        {
            var found = await Ask(tool, system, stop).ConfigureAwait(false);
            if (found.Count > 0) known[key] = (Environment.TickCount64, found);
            return found;
        }
        catch (Exception error) when (error is NotNow or Problem or JsonException or InvalidDataException or InvalidOperationException or KeyNotFoundException or FormatException) { return []; }
    }

    private async Task<IReadOnlyList<ToolVersion>> Ask(string tool, Distro system, CancellationToken stop) => tool switch
    {
        "node" => Node(await Text("https://raw.githubusercontent.com/nodejs/Release/main/schedule.json", stop).ConfigureAwait(false), DateTime.UtcNow),
        "gh" => Lines(GitHubRelease().Matches(await Text("https://github.com/cli/cli/releases.atom", stop).ConfigureAwait(false)).Select(match => match.Groups[1].Value), isExact: true),
        "powershell" => PowerShell(await Packages(system switch
        {
            Distro.Ubuntu => "https://packages.microsoft.com/ubuntu/26.04/prod/dists/resolute/main/binary-amd64/Packages.gz",
            Distro.Debian => "https://packages.microsoft.com/debian/13/prod/dists/trixie/main/binary-amd64/Packages.gz",
            _ => "https://packages.microsoft.com/rhel/10/prod/"
        }, stop).ConfigureAwait(false)),
        "claude" => Lines((await Packages(system == Distro.CentOS ? "https://downloads.claude.ai/claude-code/rpm/stable/" : "https://downloads.claude.ai/claude-code/apt/stable/dists/stable/main/binary-amd64/Packages", stop).ConfigureAwait(false))
            .Where(one => one.Name == "claude-code").Select(one => one.Version)),
        _ => Npm(await Text("https://registry.npmjs.org/" + AtNpm[tool], stop, "application/vnd.npm.install-v1+json").ConfigureAwait(false))
    };

    /// <summary>All lines that are still looked after. The newest with long support is the recommended one, as its maker says.</summary>
    internal static IReadOnlyList<ToolVersion> Node(string schedule, DateTime now)
    {
        using var all = JsonDocument.Parse(schedule);
        bool Has(JsonElement line, string what) => line.TryGetProperty(what, out var day) && DateTime.ParseExact(day.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture) <= now;
        var lines = all.RootElement.EnumerateObject().Where(line => NodeLine().IsMatch(line.Name) && Has(line.Value, "start") && !Has(line.Value, "end"))
            .Select(line => (Number: int.Parse(line.Name[1..], CultureInfo.InvariantCulture), IsLong: Has(line.Value, "lts"))).OrderByDescending(line => line.Number).ToArray();
        var first = lines.FirstOrDefault(line => line.IsLong);
        return [.. lines.OrderByDescending(line => line.IsLong && line == first).Take(Most).Select(line => new ToolVersion($"{line.Number}", line.IsLong ? $"{line.Number} LTS" : $"{line.Number}"))];
    }

    private static IReadOnlyList<ToolVersion> PowerShell(IReadOnlyList<(string Name, string Version)> all)
    {
        var isLong = all.Where(one => one.Name == "powershell-lts").Select(one => Line(Number(one.Version)!, 2)).ToHashSet();
        return [.. Lines(all.Where(one => one.Name == "powershell").Select(one => one.Version)).Select(one => isLong.Contains(one.Id) ? one with { Name = one.Name + " LTS" } : one)];
    }

    private static IReadOnlyList<ToolVersion> Npm(string said)
    {
        using var all = JsonDocument.Parse(said);
        // A version can be out and not meant for everybody yet. Above "latest" nothing is offered.
        var latest = Number(all.RootElement.GetProperty("dist-tags").GetProperty("latest").GetString()!);
        return Lines(all.RootElement.GetProperty("versions").EnumerateObject().Where(one => !one.Value.TryGetProperty("deprecated", out _)).Select(one => one.Name).Where(one => latest is not null && Number(one) is { } number && number <= latest));
    }

    /// <summary>
    /// The newest line and the two before it. A line is the first number in which the versions differ: 22, 21 and 20 for one that counts so, 0.180, 0.179 and 0.178 for one that is still at 0,
    /// and single versions for one that only counts its last number. So each tool has a choice as far as its maker has one.
    /// </summary>
    /// <param name="isExact">The maker has a file of each version and nothing that leads from one to the next. Then the newest of each line is meant, and only this one.</param>
    internal static IReadOnlyList<ToolVersion> Lines(IEnumerable<string> versions, bool isExact = false)
    {
        var all = versions.Select(Number).OfType<Version>().Distinct().OrderDescending().ToArray();
        for (int places = 1; places <= 3; places++)
        {
            var lines = all.GroupBy(one => Line(one, places)).ToArray();
            if (lines.Length < 2 && places < 3) continue;
            return [.. lines.Take(Most).Select(line => new ToolVersion(isExact ? line.First().ToString(3) : line.Key, isExact || places == 3 ? line.First().ToString(3) : line.First().ToString(2)))];
        }
        return [];
    }

    private static string Line(Version one, int places) => one.ToString(places);
    /// <summary>"7.6.11-1.deb" and "2.1.345-1" count by their number. One before its release has letters in it, and is none.</summary>
    private static Version? Number(string said) => Released().Match(said) is { Success: true } found ? Version.Parse(found.Groups[1].Value) : null;

    /// <summary>Names and versions in the list of packages of a source, as apt or dnf reads it.</summary>
    private async Task<IReadOnlyList<(string Name, string Version)>> Packages(string address, CancellationToken stop)
    {
        if (!address.EndsWith('/'))
            return [.. AptPackage().Matches(await Text(address, stop).ConfigureAwait(false)).Select(match => (match.Groups[1].Value, AptVersion().Match(match.Value).Groups[1].Value))];
        string list = RpmList().Match(await Text(address + "repodata/repomd.xml", stop).ConfigureAwait(false)).Groups[1].Value;
        if (list.Length == 0) return [];
        return [.. RpmPackage().Matches(await Text(address + list, stop).ConfigureAwait(false)).Select(match => (match.Groups[1].Value, match.Groups[2].Value))];
    }

    /// <summary>The list of TypeScript has 9 MB, packed 2. So it comes packed, and no answer may become larger than 32 MB.</summary>
    private async Task<string> Text(string address, CancellationToken stop, string kind = "")
    {
        using var answer = await web.Ask(address, stop, kind: kind, isPacked: true).ConfigureAwait(false);
        await using var from = await answer.Content.ReadAsStreamAsync(stop).ConfigureAwait(false);
        using var packed = new MemoryStream();
        await Copy(from, packed).ConfigureAwait(false);
        packed.Position = 0;
        if (packed.Length < 2 || packed.GetBuffer() is not [0x1f, 0x8b, ..]) return Encoding.UTF8.GetString(packed.GetBuffer(), 0, (int)packed.Length);
        await using var unpack = new GZipStream(packed, CompressionMode.Decompress);
        using var text = new MemoryStream();
        await Copy(unpack, text).ConfigureAwait(false);
        return Encoding.UTF8.GetString(text.GetBuffer(), 0, (int)text.Length);

        async Task Copy(Stream source, MemoryStream into)
        {
            byte[] buffer = new byte[1 << 16];
            for (int read; (read = await Web.Read(source, buffer, stop).ConfigureAwait(false)) > 0;)
            {
                into.Write(buffer, 0, read);
                if (into.Length > 32 << 20) throw new InvalidDataException("The list is too long: " + address);
            }
        }
    }

    [GeneratedRegex(@"^v[0-9]+\z")] private static partial Regex NodeLine();
    [GeneratedRegex(@"<title>GitHub CLI ([0-9.]+)</title>")] private static partial Regex GitHubRelease();
    [GeneratedRegex(@"^([0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6})(?:-[0-9]+(?:\.deb)?)?\z")] private static partial Regex Released();
    [GeneratedRegex(@"(?m)^Package: (powershell|powershell-lts|claude-code)\r?\n(?:[^\r\n]+\r?\n)*")] private static partial Regex AptPackage();
    [GeneratedRegex(@"(?m)^Version: (\S+)")] private static partial Regex AptVersion();
    [GeneratedRegex(@"<location href=""(repodata/[^""/]*primary\.xml\.gz)""")] private static partial Regex RpmList();
    [GeneratedRegex(@"<name>(powershell|powershell-lts|claude-code)</name>\s*<arch>[^<]*</arch>\s*<version [^>]*ver=""([^""]+)""")] private static partial Regex RpmPackage();
}
