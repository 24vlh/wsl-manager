using System.Text.RegularExpressions;

namespace WslManager;

/// <summary>Where the checksum comes from with which a backup is compared.</summary>
public enum Proof
{
    /// <summary>In the description that this application wrote.</summary>
    Own,
    /// <summary>In a file beside it. Many programs write it like this.</summary>
    Beside,
    /// <summary>Nobody noted one. Whether the file is still as it was made, nobody can say.</summary>
    None,
    /// <summary>There is one, and it cannot be read. That is another case than a missing one: somebody noted it for a day like this.</summary>
    Unreadable
}

/// <summary>What is known about a file from the time when it was made.</summary>
/// <param name="Inside">SHA-256 of the files in it, unpacked. Empty when only the file itself was noted.</param>
/// <param name="Outside">SHA-256 of the file as it lies there.</param>
/// <param name="File">The file with the checksum.</param>
internal sealed partial record Checksum(Proof From, string Inside = "", string Outside = "", string File = "")
{
    /// <summary>One list for several files, under the names that are usual for it.</summary>
    private static readonly string[] Lists = ["SHA256SUM", "SHA256SUMS", "SHA256SUMS.txt"];
    /// <summary>A list of checksums is small. Something else under its name can be of any size.</summary>
    private const int Most = 1 << 20;

    public static string Beside(string file) => file + ".sha256";
    [GeneratedRegex(@"^\s*\\?(?<sum>[0-9a-fA-F]{64})(?:[ \t]+\*?(?<name>.+?))?\s*$")] private static partial Regex Row { get; }

    /// <summary>The checksum of a backup or a disk. The own description comes first, then a file only for this one, then a list for the whole folder.</summary>
    public static Checksum Of(string file)
    {
        string own = Description.BesideBackup(file), beside = Beside(file), name = Path.GetFileName(file);
        if (System.IO.File.Exists(own))
        {
            if (Description.Read(own) is not { } about) return new Checksum(Proof.Unreadable, File: own);
            // A note about a backup of another program is a description too. The checksum that was beside it then stands in it.
            if (about.FilesSha256.Length > 0 || about.Sha256.Length > 0) return new Checksum(about.Job.Length > 0 ? Proof.Own : Proof.Beside, about.FilesSha256, about.Sha256, own);
        }
        if (System.IO.File.Exists(beside))
        {
            // The only line is meant for this file, also when both got another name since.
            if (Rows(beside) is not { } rows) return new Checksum(Proof.Unreadable, File: beside);
            string sum = rows.FirstOrDefault(row => IsFor(row.Name, name)).Sum ?? (rows is [var only] ? only.Sum : "");
            return sum.Length > 0 ? new Checksum(Proof.Beside, Outside: sum, File: beside) : new Checksum(Proof.Unreadable, File: beside);
        }
        foreach (string list in Lists.Select(list => Path.Combine(Path.GetDirectoryName(file) ?? "", list)).Where(System.IO.File.Exists))
        {
            if (Rows(list) is not { } rows) return new Checksum(Proof.Unreadable, File: list);
            if (rows.FirstOrDefault(row => IsFor(row.Name, name)).Sum is { } sum) return new Checksum(Proof.Beside, Outside: sum, File: list);
        }
        return new Checksum(Proof.None);
    }

    private static bool IsFor(string said, string name) => said.Replace('\\', '/').Split('/')[^1].Equals(name, StringComparison.OrdinalIgnoreCase);

    /// <summary>Every line with a checksum. Null when the file cannot be read or holds none.</summary>
    private static List<(string Sum, string Name)>? Rows(string path)
    {
        try
        {
            if (new FileInfo(path).Length > Most) return null;
            var rows = System.IO.File.ReadAllLines(path).Select(line => Row.Match(line)).Where(row => row.Success).Select(row => (row.Groups["sum"].Value.ToLowerInvariant(), row.Groups["name"].Value)).ToList();
            return rows.Count > 0 ? rows : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }
}

public sealed partial class Engine
{
    /// <summary>This application made neither this file nor a description for it. Its programs come from somebody else, and in Linux they reach the files of the person in Windows.</summary>
    public static bool IsForeign(string file) => file.EndsWith(DiskEnding, StringComparison.OrdinalIgnoreCase)
        ? Description.Read(Path.Combine(Path.GetDirectoryName(file)!, Description.BesideDisk)) is not { Job.Length: > 0 }
        : Description.Read(Description.BesideBackup(file)) is not { Job.Length: > 0 };

    /// <summary>
    /// What a job needs before it uses a backup: the checksum as it is now, so that nothing else can take its place later. One that cannot be read ends it here.
    /// Without a checksum, or when somebody else made the file, the person has to have said yes to just that.
    /// </summary>
    private static (string, string)[] Trusted(string file, bool isTrusted)
    {
        file = Full(file);
        var sum = Checksum.Of(file);
        if (sum.From == Proof.Unreadable) throw new Problem(Problem.ChecksumUnreadable, "", ("file", file), ("sum", sum.File));
        bool isDisk = file.EndsWith(DiskEnding, StringComparison.OrdinalIgnoreCase), isForeign = IsForeign(file);
        if (!isTrusted && File.Exists(file) && (isForeign || !isDisk && sum.From == Proof.None)) throw new Problem(Problem.NotTrusted, "", ("file", file), ("foreign", isForeign ? "1" : "0"), ("sum", sum.From == Proof.None ? "0" : "1"));
        return [("sum", sum.From.ToString()), ("sum.inside", sum.Inside), ("sum.outside", sum.Outside)];
    }
}
