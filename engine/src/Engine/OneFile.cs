using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WslManager;

/// <summary>
/// A name is no proof that a file is still the same one. Each drive gives every file a number, and a new file under an old name has another number.
/// So what a job deletes or renames is opened first, so that nobody can exchange it, then it is recognised by its number, and then it goes through that same opening.
/// </summary>
public sealed partial class Files
{
    /// <summary>The number of a file or folder, together with that of its drive. Empty when nothing has this name.</summary>
    public static string Number(string path)
    {
        if (!OperatingSystem.IsWindows()) return NumberHere(path);
        using var one = Open(path, 0, 7);
        return one is null ? "" : Number(one);
    }

    /// <summary>The number of a file that is open already. Whatever happens to its name, this is the one that is read.</summary>
    public static string Number(FileStream file) => OperatingSystem.IsWindows() ? Number(file.SafeFileHandle) : NumberHere("", (int)file.SafeFileHandle.DangerousGetHandle());

    /// <summary>When a file was made.</summary>
    public DateTime Made(string path) => MadeAt?.Invoke(path) ?? File.GetCreationTimeUtc(path);
    public Func<string, DateTime>? MadeAt { get; init; }

    /// <summary>Delete this one file, or this one empty folder.</summary>
    /// <returns>False when the name leads to another one now, or to nothing. Then nothing was done.</returns>
    public bool Delete(string path, string number)
    {
        At("before deleting " + Path.GetFileName(path));
        bool isGone;
        if (OperatingSystem.IsWindows())
        {
            using var one = OpenToChange(path, number);
            if (one is not null) Check(SetFileInformationByHandle(one, 4, [1, 0, 0, 0], 4), path);
            isGone = one is not null;
        }
        else if (isGone = number.Length > 0 && NumberHere(path) == number) File.Delete(path);
        At("after deleting " + Path.GetFileName(path));
        return isGone;
    }

    /// <summary>Another name or folder on the same drive for this one file or folder. Nothing is written over: when the new name is taken, that is a problem.</summary>
    public void Rename(string from, string number, string to)
    {
        At("before the new place of " + Path.GetFileName(to));
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        if (Path.Exists(to)) throw new Problem(Problem.FolderUsed, "", ("folder", Path.GetDirectoryName(to)!), ("file", to));
        if (OperatingSystem.IsWindows())
        {
            using var one = OpenToChange(from, number) ?? throw new Problem(Problem.TargetChanged, "", ("file", from), ("now", "other-file"));
            byte[] name = System.Text.Encoding.Unicode.GetBytes(Exact(to)), data = new byte[24 + name.Length];
            // No replacing, no root folder, then the length and the name.
            BitConverter.TryWriteBytes(data.AsSpan(16), name.Length);
            name.CopyTo(data, 20);
            Check(SetFileInformationByHandle(one, 3, data, data.Length), to);
        }
        else if (number.Length == 0 || NumberHere(from) != number) throw new Problem(Problem.TargetChanged, "", ("file", from), ("now", "other-file"));
        else if (Directory.Exists(from)) Directory.Move(from, to);
        else File.Move(from, to);
        At("after the new place of " + Path.GetFileName(to));
    }

    // ---- Windows

    /// <summary>Opened so that nobody can rename, exchange or write to it until it is closed. Others may read. Nothing when it is another one by now.</summary>
    private static SafeFileHandle? OpenToChange(string path, string number)
    {
        if (number.Length == 0) return null;
        // A virus scanner or the search of Windows can have a new file open for a moment.
        for (int look = 0; ; look++)
        {
            try
            {
                var one = Open(path, DeleteRight | ReadAttributes, 1);
                if (one is null || Number(one) == number) return one;
                one.Dispose();
                return null;
            }
            catch (IOException error) when ((error.HResult & 0xFFFF) == 32 && look < 30) { Thread.Sleep(100); }
        }
    }

    private static SafeFileHandle? Open(string path, uint rights, uint share)
    {
        // A link is opened itself and never what it leads to. The second flag lets a folder be opened.
        var one = CreateFileW(Exact(path), rights, share, 0, 3, 0x00200000 | 0x02000000, 0);
        if (!one.IsInvalid) return one;
        int code = Marshal.GetLastPInvokeError();
        one.Dispose();
        // No such file, folder, drive, or a drive that was pulled out.
        return code is 2 or 3 or 15 or 21 or 53 or 67 or 1167 ? null : throw Wrong(code, path);
    }

    private static string Number(SafeFileHandle one)
    {
        Check(GetVolumeInformationByHandleW(one, 0, 0, out _, 0, out uint can, 0, 0), "");
        if ((can & StableNumbers) != 0)
        {
            Check(GetFileInformationByHandleEx(one, 18, out FileNumber now, Marshal.SizeOf<FileNumber>()), "");
            return $"{now.Drive:x}-{now.High:x}{now.Low:x16}";
        }
        // Sticks and cards often have a simpler file system. There the number tells the place in the folder, so another name changes it. The moment when the file was made stays.
        Check(GetFileInformationByHandle(one, out var old), "");
        return $"{old.Drive:x}-made-{((ulong)old.MadeHigh << 32) | old.MadeLow:x}";
    }

    private static string Exact(string path) => path.StartsWith(@"\\", StringComparison.Ordinal) ? path : @"\\?\" + Path.GetFullPath(path);
    private static void Check(bool isDone, string path) { if (!isDone) throw Wrong(Marshal.GetLastPInvokeError(), path); }
    private static IOException Wrong(int code, string path) => new($"{new Win32Exception(code).Message} {path}", unchecked((int)0x80070000) | code);

    private const uint DeleteRight = 0x00010000, ReadAttributes = 0x80, StableNumbers = 0x01000000;
    [StructLayout(LayoutKind.Sequential)] private struct FileNumber { public ulong Drive, Low, High; }
    [StructLayout(LayoutKind.Sequential)] private struct OldNumber { public uint Kind, MadeLow, MadeHigh, ReadLow, ReadHigh, WrittenLow, WrittenHigh, Drive, SizeHigh, SizeLow, Links, High, Low; }
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)] private static partial SafeFileHandle CreateFileW(string path, uint rights, uint share, nint security, uint how, uint flags, nint like);
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out FileNumber number, int size);
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetFileInformationByHandle(SafeFileHandle file, out OldNumber number);
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetVolumeInformationByHandleW(SafeFileHandle file, nint name, uint length, out uint serial, nint longest, out uint can, nint system, uint size);
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetFileInformationByHandle(SafeFileHandle file, int kind, byte[] data, int size);

    // ---- Linux, for the tests

    private static string NumberHere(string path, int file = -100)
    {
        byte[] now = new byte[256];
        // The number, and the moment when it was made, because Linux can give a number again.
        return statx(file, path, path.Length > 0 ? 0x100 : 0x1000, 0x900, now) == 0 ? $"{BitConverter.ToUInt64(now, 136):x}-{BitConverter.ToUInt64(now, 32):x}-{BitConverter.ToInt64(now, 80):x}{BitConverter.ToUInt32(now, 88):x8}" : "";
    }
    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int statx(int folder, string path, int flags, uint want, byte[] now);
}
