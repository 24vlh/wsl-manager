using System.Formats.Tar;
using System.Text.RegularExpressions;

namespace WslManager;

/// <summary>A file that the person chose, and the Linux in it.</summary>
/// <param name="Name">From the description beside it, otherwise made from the names of the file and its folder.</param>
/// <param name="ProblemCode">Why no Linux can come from it. Empty when one can.</param>
/// <param name="Proof">Where the checksum comes from with which it is compared.</param>
/// <param name="IsForeign">This application did not make it.</param>
public sealed record LinuxFile(string File, string Name, string System, string Release, DateTime Made, long Bytes, bool IsDisk, string ProblemCode = "", Proof Proof = Proof.Own, bool IsForeign = false);

public sealed partial class Engine
{
    /// <summary>
    /// What a file holds. It is only read, and only as far as needed. One that another program made has no description, so an archive is looked through until it says its system.
    /// A disk is asked itself, see <see cref="LinuxDisk"/>. When it can't be read, its job says whether there is a Linux in it.
    /// </summary>
    public async Task<LinuxFile> Recognise(string file, CancellationToken stop = default)
    {
        file = Full(file);
        var info = new FileInfo(file);
        if (!info.Exists) throw new Problem(Problem.DriveGone, "", ("folder", file), ("now", "away"));
        var sum = Checksum.Of(file).From;
        bool isForeign = IsForeign(file);
        LinuxFile Is(string problem = "", Description? about = null, string system = "", string release = "", bool isDisk = false) => new(file, about is { Name.Length: > 0 } ? about.Name : NameFrom(file, system, release),
            about is { System.Length: > 0 } ? about.System : system, about is { Release.Length: > 0 } ? about.Release : release, about?.Made ?? info.LastWriteTimeUtc, info.Length, isDisk, problem.Length == 0 && sum == Proof.Unreadable ? Problem.ChecksumUnreadable : problem, sum, isForeign);
        if (file.EndsWith(DiskEnding, StringComparison.OrdinalIgnoreCase))
        {
            var beside = Description.Read(Path.Combine(info.DirectoryName!, Description.BesideDisk));
            var disk = DiskIn(file);
            return Is(disk is null && Vhdx.IsDisk(file) is null ? Problem.DiskInUse : disk is null or { Holds: DiskHolds.Other } ? Problem.NotLinux : Wsl.List().Any(linux => SameFolder(linux.Disk, file)) ? Problem.OnList : "", beside, disk?.System ?? "", disk?.Release ?? "", true);
        }
        if (Description.Read(Description.BesideBackup(file)) is { Name.Length: > 0 } known)
            return Is(known.Bytes > 0 && known.Bytes != info.Length || Backups().Any(one => SameFolder(one.File, file) && one.IsDamaged) ? Problem.BackupDamaged : "", known);
        if (!Pack.IsArchive(file)) return Is(Problem.NotLinux);
        // Only WSL unpacks this kind. It refuses one without a Linux.
        if (!Pack.CanOpen(file)) return Is();
        try { return await SystemIn(file, stop).ConfigureAwait(false) is { } found ? Is(system: found.System, release: found.Release) : Is(Problem.NotLinux); }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException or FormatException) { return Is(Problem.BackupDamaged); }
    }

    /// <summary>What /etc/os-release says. Empty for a Linux without it, null when the archive holds no Linux.</summary>
    private static async Task<(string System, string Release)?> SystemIn(string file, CancellationToken stop)
    {
        await using var packed = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous);
        await using var files = Pack.Open(file, packed);
        await using var tar = new TarReader(files);
        bool isLinux = false;
        while (await tar.GetNextEntryAsync(false, stop).ConfigureAwait(false) is { } entry)
        {
            string path = BackupFiles.Clean(entry.Name);
            isLinux |= path is "etc/passwd" or "etc/wsl.conf" or "etc/fstab";
            // One of both is often only a link to the other.
            if (path is not ("etc/os-release" or "usr/lib/os-release") || !IsFile(entry) || entry.DataStream is null || entry.Length > 1 << 16) continue;
            using var text = new StreamReader(entry.DataStream);
            return SystemFacts.Read(await text.ReadToEndAsync(stop).ConfigureAwait(false));
        }
        return isLinux ? ("", "") : null;
    }

    /// <summary>"Work-20261220-190000.tar.gz" is Work. Every disk is called ext4, so its folder says more. When that is no word either, it is named after its system.</summary>
    public static string NameFrom(string file, string system = "", string release = "")
    {
        string name = Path.GetFileName(file);
        name = name[..(name.IndexOf(".tar", StringComparison.OrdinalIgnoreCase) is > 0 and var end ? end : name.LastIndexOf('.') is > 0 and var dot ? dot : name.Length)];
        if (name.Equals("ext4", StringComparison.OrdinalIgnoreCase)) name = Path.GetFileName(Path.GetDirectoryName(file)) ?? "";
        // The Store keeps every one in a folder with the first name, and WSL itself in one with a long number.
        if (name.Equals("LocalState", StringComparison.OrdinalIgnoreCase) || Guid.TryParse(name, out _)) name = "";
        name = OtherSigns().Replace(MomentBehind().Replace(name, ""), "-").Trim('-', '.', '_');
        if (name.Length == 0 && system.Length > 0)
            name = OtherSigns().Replace((Enum.GetNames<Distro>().FirstOrDefault(own => own.Equals(system, StringComparison.OrdinalIgnoreCase)) ?? char.ToUpperInvariant(system[0]) + system[1..]) + "-" + release, "-").Trim('-', '.', '_');
        return name.Length == 0 ? "Linux" : name[..Math.Min(name.Length, 40)];
    }
    [GeneratedRegex(@"[-_ ]\d{8}([-_T]?\d{4,6})?$")] private static partial Regex MomentBehind();
    [GeneratedRegex(@"[^A-Za-z0-9._-]+")] private static partial Regex OtherSigns();
}
