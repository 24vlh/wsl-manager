using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace WslManager;

/// <summary>
/// Every change of a file goes through here. A file gets its name only when it is complete and on the disk, so after a power cut it is there whole or not at all.
/// </summary>
/// <param name="at">For the tests: called before and after every effect. They end the program there.</param>
public sealed partial class Files(Action<string>? at = null)
{
    public const string Unfinished = ".unfinished";
    /// <summary>Windows gets into trouble on a full drive, and disks of Linux break there. So much always stays free.</summary>
    public const long Reserve = 2L << 30;

    public Func<string, long>? Room { get; init; }

    internal void At(string where) => at?.Invoke(where);

    /// <summary>Write a small file of this app whole or not at all. It takes the place of the one before.</summary>
    public void Write(string path, byte[] content)
    {
        At("before writing " + Path.GetFileName(path));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string beside = path + Unfinished;
        using (var file = new FileStream(beside, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(content);
            file.Flush(true);
        }
        At("before naming " + Path.GetFileName(path));
        Replace(beside, path);
        At("after writing " + Path.GetFileName(path));
    }

    /// <summary>
    /// Windows doesn't let a file go while somebody reads it, and says then that access is denied. The window reads the notes of a work while the work writes them, and a virus scanner reads
    /// whatever is new. Each of them needs only a moment. A folder that Windows protects has already refused the new file before it comes to this.
    /// </summary>
    private static void Replace(string from, string to)
    {
        for (int look = 0; ; look++)
        {
            try { File.Move(from, to, true); return; }
            catch (Exception error) when (error is UnauthorizedAccessException or IOException { HResult: SharedNow } && File.Exists(from))
            {
                if (look < 100) { Thread.Sleep(look < 20 ? 10 : 50); continue; }
                // Windows doesn't say which file it is.
                throw new UnauthorizedAccessException($"Access to the path '{to}' is denied.", error);
            }
        }
    }
    private const int SharedNow = unchecked((int)0x80070020);

    /// <summary>A download in the folder of this app that is still unfinished. It goes on where it ended.</summary>
    public FileStream GoOn(string path)
    {
        At("before beginning " + Path.GetFileName(path));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var file = new FileStream(path + Unfinished, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 1 << 20);
        file.Seek(0, SeekOrigin.End);
        return file;
    }

    /// <summary>A new large file. A name that is taken is a problem, nothing is written over.</summary>
    public FileStream Begin(string half)
    {
        At("before beginning " + Path.GetFileName(half));
        Directory.CreateDirectory(Path.GetDirectoryName(half)!);
        return new FileStream(half, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, 1 << 20);
    }

    /// <summary>Give an unfinished download its name.</summary>
    public void Finish(string path)
    {
        At("before finishing " + Path.GetFileName(path));
        if (File.Exists(path + Unfinished)) Replace(path + Unfinished, path);
        At("after finishing " + Path.GetFileName(path));
    }

    /// <summary>Copy a large file into a new one. It gives back the SHA-256 of what was read.</summary>
    public async Task<(string Sha256, long Bytes)> Copy(FileStream source, string half, Action<long, long> progress, CancellationToken stop)
    {
        source.Seek(0, SeekOrigin.Begin);
        await using var target = Begin(half);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long whole = source.Length, done = 0, looked = 0;
        target.SetLength(whole); // Windows gives the whole room at once, so a drive that is too small says it now.
        target.Seek(0, SeekOrigin.Begin);
        byte[] now = new byte[1 << 20], next = new byte[1 << 20];
        Task<int> ahead = Task.FromResult(0);
        try
        {
            for (int read = await source.ReadAsync(now, stop).ConfigureAwait(false); read > 0;)
            {
                // Reading ahead, the SHA-256 and writing go on at the same time.
                ahead = source.ReadAsync(next, stop).AsTask();
                var writes = target.WriteAsync(now.AsMemory(0, read), stop).AsTask();
                sha.AppendData(now, 0, read);
                await writes.ConfigureAwait(false);
                done += read;
                At("while copying");
                progress(done, whole);
                if (done - looked > 128L << 20) { looked = done; if (Free(Path.GetDirectoryName(half)!) < Reserve) throw new Problem(Problem.NoSpace, "", ("folder", Path.GetDirectoryName(half)!)); }
                read = await ahead.ConfigureAwait(false);
                (now, next) = (next, now);
            }
        }
        // After a stop it can still read, and the caller closes the file.
        finally { await ((Task)ahead).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing); }
        target.SetLength(done);
        target.Flush(true);
        return (Convert.ToHexStringLower(sha.GetHashAndReset()), done);
    }

    /// <summary>Both folders are on one drive, so a file changes its place at once. A drive can also be a folder of another one.</summary>
    public bool IsSameDrive(string one, string other) => SameDrive?.Invoke(one, other) ?? (OperatingSystem.IsWindows() && string.Equals(Volume(one), Volume(other), StringComparison.OrdinalIgnoreCase));
    public Func<string, string, bool>? SameDrive { get; init; }

    /// <summary>Which drive holds a folder, by the ID that Windows gives to each one. The letter says nothing: another stick can have it tomorrow. Empty when no drive is there.</summary>
    public string DriveOf(string folder) => DriveId?.Invoke(folder) ?? (OperatingSystem.IsWindows() ? VolumeId(Volume(folder)) : "/");
    public Func<string, string>? DriveId { get; init; }

    private static string VolumeId(string root)
    {
        char[] name = new char[64];
        if (!root.EndsWith('\\')) root += '\\';
        // A drive of the network has no ID of its own.
        return GetVolumeNameForVolumeMountPointW(root, name, (uint)name.Length) ? new string(name, 0, Array.IndexOf(name, '\0')) : Directory.Exists(root) ? root : "";
    }

    private static string Volume(string path)
    {
        char[] name = new char[1024];
        return GetVolumePathNameW(Path.GetFullPath(path), name, (uint)name.Length) ? new string(name, 0, Array.IndexOf(name, '\0')) : path;
    }
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetVolumePathNameW(string path, [Out] char[] name, uint length);
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetVolumeNameForVolumeMountPointW(string root, [Out] char[] name, uint length);

    /// <summary>The ID that a virtual disk carries in itself. Nothing when it has none or cannot be read now.</summary>
    public string Identity(string disk) => DiskId?.Invoke(disk) ?? Vhdx.Identity(disk);

    public Action<string, string>? RightsOf { get; init; }
    /// <summary>A folder can be opened by the same people as another one. What that one has from the folders above it is written down, because the new one lies elsewhere.</summary>
    public void GiveRights(string from, string to)
    {
        if (RightsOf is not null) { RightsOf(from, to); return; }
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var rights = new DirectoryInfo(from).GetAccessControl(System.Security.AccessControl.AccessControlSections.Access);
            rights.SetAccessRuleProtection(true, true);
            var given = new System.Security.AccessControl.DirectorySecurity();
            given.SetSecurityDescriptorSddlForm(rights.GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access), System.Security.AccessControl.AccessControlSections.Access);
            Directory.CreateDirectory(to);
            new DirectoryInfo(to).SetAccessControl(given);
        }
        catch (UnauthorizedAccessException error) { throw new Problem(Problem.AccessRefused, error.Message, ("folder", to)); }
        // A drive such as exFAT knows no rights.
        catch (Exception error) when (error is NotSupportedException or InvalidOperationException) { throw new Problem(Problem.AccessRefused, error.Message, ("folder", to)); }
        catch (IOException error) { throw Explain(error, to); }
    }

    public Func<string, string>? AccountOf { get; init; }
    /// <summary>
    /// The other account of this PC that made this disk, by its name. Empty when it is of this person, of Windows itself, or of an account that is gone, for example from an earlier Windows.
    /// Windows gives what an administrator makes to all administrators, so the folder is asked too. Nobody but Windows knows which disks another account has on its list.
    /// </summary>
    public string Account(string file)
    {
        if (AccountOf is not null) return AccountOf(file);
        if (!OperatingSystem.IsWindows()) return "";
        try
        {
            using var me = System.Security.Principal.WindowsIdentity.GetCurrent();
            foreach (FileSystemInfo one in (FileSystemInfo[])[new FileInfo(file), new DirectoryInfo(Path.GetDirectoryName(file)!)])
            {
                var all = one is FileInfo plain ? (System.Security.AccessControl.FileSystemSecurity)plain.GetAccessControl(System.Security.AccessControl.AccessControlSections.Owner) : ((DirectoryInfo)one).GetAccessControl(System.Security.AccessControl.AccessControlSections.Owner);
                if (all.GetOwner(typeof(System.Security.Principal.SecurityIdentifier)) is not System.Security.Principal.SecurityIdentifier owner || !owner.Value.StartsWith("S-1-5-21-", StringComparison.Ordinal) && !owner.Value.StartsWith("S-1-12-1-", StringComparison.Ordinal)) continue;
                return owner == me.User ? "" : owner.Translate(typeof(System.Security.Principal.NTAccount)).Value.Split('\\')[^1];
            }
        }
        // An account that is gone has no name any more, and a stick knows no owner.
        catch (Exception error) when (error is System.Security.Principal.IdentityNotMappedException or IOException or UnauthorizedAccessException or SystemException) { }
        return "";
    }
    /// <summary>To compare both ways on a real Windows.</summary>
    public static (string InFile, string FromWindows) Identities(string disk) => (Vhdx.InFile(disk), OperatingSystem.IsWindows() ? Vhdx.FromWindows(disk) : "");
    public Func<string, string>? DiskId { get; init; }

    /// <summary>
    /// The disk of a Linux that is stopped, for this program alone. WSL has to write to a disk that it starts, and while this file is open nobody else may.
    /// So nobody can start this Linux until it is closed again. Nothing when somebody writes to the disk or could do so.
    /// </summary>
    public FileStream? Own(string disk)
    {
        try { return new FileStream(disk, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.SequentialScan | FileOptions.Asynchronous); }
        catch (IOException) when (File.Exists(disk)) { return null; }
    }

    /// <summary>The state of a disk. It is another one as soon as its Linux was started again.</summary>
    public static string Stamp(string disk) => new FileInfo(disk) is { Exists: true } file ? $"{file.Length} {file.LastWriteTimeUtc.Ticks} {Vhdx.Written(disk)}" : "";

    /// <summary>The top folders of all drives in and at this PC. Drives of the network are left out.</summary>
    public Func<IEnumerable<string>> Drives { get; init; } = () => DriveInfo.GetDrives().Where(drive => drive.DriveType is DriveType.Fixed or DriveType.Removable && drive.IsReady).Select(drive => drive.RootDirectory.FullName);

    /// <summary>Every file with one of these endings on these drives, folder by folder from the top. What may not be read, links to other folders and Windows itself are left out.</summary>
    public IEnumerable<string> Find(string[] endings, Action<string>? at, CancellationToken stop)
    {
        var how = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var folders = new Queue<string>(Drives());
        while (folders.TryDequeue(out string? folder))
        {
            stop.ThrowIfCancellationRequested();
            at?.Invoke(folder);
            string[] files, inside;
            // A drive can go away while it is searched.
            try { (files, inside) = ([.. Directory.EnumerateFiles(folder, "*", how).Where(file => endings.Any(ending => file.EndsWith(ending, StringComparison.OrdinalIgnoreCase)))], Directory.GetDirectories(folder, "*", how)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { continue; }
            foreach (string file in files) yield return file;
            foreach (string next in inside)
                if (!next.Equals(windows, StringComparison.OrdinalIgnoreCase)) folders.Enqueue(next);
        }
    }

    /// <summary>For the folder of this app only. In any other folder a file is recognised by its number first.</summary>
    public void Delete(string path)
    {
        At("before deleting " + Path.GetFileName(path));
        File.Delete(path);
        At("after deleting " + Path.GetFileName(path));
    }

    public void MakeFolder(string folder)
    {
        At("before making the folder");
        Directory.CreateDirectory(folder);
        At("after making the folder");
    }

    /// <summary>Delete an unfinished folder of this app with everything in it. Any other folder is refused.</summary>
    public void DeleteFolder(string folder)
    {
        if (!folder.EndsWith(Unfinished, StringComparison.Ordinal)) throw new ArgumentException("Only an unfinished folder can go as a whole.", nameof(folder));
        At("before deleting the unfinished folder");
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        At("after deleting the unfinished folder");
    }

    /// <summary>Remove a folder only when nothing is in it.</summary>
    public void DeleteEmpty(string folder)
    {
        At("before removing the folder");
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        At("after removing the folder");
    }

    public long Free(string folder)
    {
        if (Room is not null) return Room(folder);
        string root = Path.GetPathRoot(Path.GetFullPath(folder)) ?? folder;
        var drive = new DriveInfo(root);
        if (!drive.IsReady) throw new Problem(Problem.DriveGone, "", ("drive", root));
        return drive.AvailableFreeSpace;
    }

    /// <summary>Is there room for so many bytes, and the reserve on top?</summary>
    public void Need(string folder, long bytes)
    {
        long free = Free(folder);
        if (free < bytes + Reserve) throw new Problem(Problem.NoSpace, "", ("folder", folder), ("free", free.ToString()), ("needed", (bytes + Reserve).ToString()));
    }

    /// <summary>An error of Windows about a file, as a problem that has a way out.</summary>
    public static Problem Explain(IOException error, string path) => (error.HResult & 0xFFFF) switch
    {
        2 when Closed((error as FileNotFoundException)?.FileName, path) is { } folder => new Problem(Problem.AccessRefused, error.Message, ("folder", folder)),
        112 or 39 or 28 => new Problem(Problem.NoSpace, error.Message, ("folder", path)),
        21 or 3 or 15 or 55 or 59 or 64 or 1167 or 483 or 433 => new Problem(Problem.DriveGone, error.Message, ("folder", path)),
        _ => new Problem(Problem.WindowsFailed, error.Message, ("folder", path))
    };

    /// <summary>
    /// The protection of Windows against ransomware does not say "denied" when a program makes a file. It says that the file is not there.
    /// So the folder has to be asked once more: when a new file is not possible in it either, Windows keeps it closed.
    /// </summary>
    private static string? Closed(params string?[] places)
    {
        foreach (string place in places.OfType<string>().Where(place => place.Length > 0))
        {
            if ((Directory.Exists(place) ? place : Path.GetDirectoryName(place)) is not { Length: > 0 } folder || !Directory.Exists(folder)) continue;
            try { new FileStream(Path.Combine(folder, $".{Guid.NewGuid():N}"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose).Dispose(); }
            catch (Exception error) when (error is UnauthorizedAccessException or FileNotFoundException) { return folder; }
            catch (IOException) { } // A full or missing drive has its own words.
        }
        return null;
    }
}
