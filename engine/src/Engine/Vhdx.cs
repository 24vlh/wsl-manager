using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace WslManager;

/// <summary>
/// Every virtual disk carries an ID in its own file. It stays when the file gets another name, folder or drive, so a disk is known again wherever it lies.
/// A copy of the file has the same one. The layout is Microsoft's published format of VHDX files.
/// </summary>
internal static partial class Vhdx
{
    private static readonly Guid Metadata = new("8B7CA206-4790-4B9A-B8FE-575F050F886E"), DiskId = new("BECA12AB-B2E6-4523-93EF-C309E000C746");
    private const int Table = 64 << 10;

    /// <summary>The ID, or nothing when the file is not a virtual disk or cannot be read now. WSL keeps the file of a Linux for itself while it runs, and then Windows is asked.</summary>
    public static string Identity(string path) => InFile(path) is { Length: > 0 } id ? id : OperatingSystem.IsWindows() ? FromWindows(path) : "";

    internal static string InFile(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            return new Guid(Item(file, DiskId, 16)).ToString();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException) { }
        return "";
    }

    /// <summary>Whether the file begins as a virtual disk. Null when nobody can read it now, for example because a running machine keeps it for itself.</summary>
    internal static bool? IsDisk(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            return file.Length >= 8 && At(file, 0, 8).AsSpan().SequenceEqual("vhdxfile"u8);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Where a region of the file begins. The table of the regions is there twice.</summary>
    internal static long? Region(FileStream file, Guid id)
    {
        if (!At(file, 0, 8).AsSpan().SequenceEqual("vhdxfile"u8)) return null;
        foreach (int copy in (int[])[192 << 10, 256 << 10])
        {
            byte[] regions = At(file, copy, Table);
            if (regions.AsSpan(0, 4).SequenceEqual("regi"u8) && Entry(regions, 16, BinaryPrimitives.ReadInt32LittleEndian(regions.AsSpan(8)), id) is { } region) return BinaryPrimitives.ReadInt64LittleEndian(regions.AsSpan(region + 16));
        }
        return null;
    }

    /// <summary>One of the facts that the disk says about itself.</summary>
    internal static byte[] Item(FileStream file, Guid id, int length)
    {
        long start = Region(file, Metadata) ?? throw new InvalidDataException("No virtual disk");
        byte[] items = At(file, start, Table);
        if (!items.AsSpan(0, 8).SequenceEqual("metadata"u8) || Entry(items, 32, BinaryPrimitives.ReadUInt16LittleEndian(items.AsSpan(10)), id) is not { } item) throw new InvalidDataException("It does not say " + id);
        return At(file, start + BinaryPrimitives.ReadUInt32LittleEndian(items.AsSpan(item + 16)), length);
    }

    /// <summary>What Windows itself knows about a virtual disk. That needs no rights and works while the disk is in use.</summary>
    internal static string FromWindows(string path)
    {
        var type = new StorageType { Device = 3, Vendor = new("EC984AEC-A0F9-47E9-901F-71415A66345B") }; // VHDX, by Microsoft.
        int[] how = new int[11];
        (how[0], how[1]) = (2, 1); // The second form of the question, only to ask about it.
        if (!File.Exists(path) || OpenVirtualDisk(in type, path, 0, 0, how, out nint disk) != 0) return "";
        try
        {
            byte[] answer = new byte[64];
            answer[0] = 14; // The ID of the disk.
            uint size = (uint)answer.Length;
            return GetVirtualDiskInformation(disk, ref size, answer, 0) == 0 ? new Guid(answer.AsSpan(8, 16)).ToString() : "";
        }
        finally { CloseHandle(disk); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct StorageType { public int Device; public Guid Vendor; }
    [LibraryImport("virtdisk.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int OpenVirtualDisk(in StorageType type, string path, int access, int flags, int[] how, out nint disk);
    [LibraryImport("virtdisk.dll")] private static partial int GetVirtualDiskInformation(nint disk, ref uint size, [In, Out] byte[] answer, nint used);
    [LibraryImport("kernel32.dll")] private static partial int CloseHandle(nint handle);

    /// <summary>A mark that changes whenever somebody has written to the disk since it was opened. The newer of the two heads of the file counts.</summary>
    public static string Written(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            return ((int[])[64 << 10, 128 << 10]).Select(at => At(file, at, 48)).Where(head => head.AsSpan(0, 4).SequenceEqual("head"u8)).OrderBy(head => BinaryPrimitives.ReadUInt64LittleEndian(head.AsSpan(8))).LastOrDefault() is { } last
                ? $"{new Guid(last.AsSpan(16, 16))} {new Guid(last.AsSpan(32, 16))}" : "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>The disk was not closed well, and what its journal holds still has to be written to its place. Windows does that when it opens the disk.</summary>
    internal static bool HasJournal(FileStream file) => ((int[])[64 << 10, 128 << 10]).Select(at => At(file, at, 64)).Where(head => head.AsSpan(0, 4).SequenceEqual("head"u8)).OrderBy(head => BinaryPrimitives.ReadUInt64LittleEndian(head.AsSpan(8))).LastOrDefault() is not { } last
        || new Guid(last.AsSpan(48, 16)) != Guid.Empty;

    /// <summary>Where the entry with this ID begins. Both tables have entries of 32 bytes that begin with one.</summary>
    private static int? Entry(byte[] table, int first, int count, Guid id)
    {
        for (int at = first; count-- > 0 && at + 32 <= table.Length; at += 32)
            if (new Guid(table.AsSpan(at, 16)) == id) return at;
        return null;
    }

    internal static byte[] At(FileStream file, long where, int length)
    {
        byte[] part = new byte[length];
        file.Seek(where, SeekOrigin.Begin);
        file.ReadExactly(part);
        return part;
    }
}
