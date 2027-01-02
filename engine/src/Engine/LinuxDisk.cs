using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace WslManager;

/// <summary>Whether a Linux lies on a virtual disk. Unreadable says nothing about it: somebody else uses the disk, or it is made in a way that this app can't read. Damaged: the end of the file is missing, and it holds a Linux or nobody can tell any more.</summary>
public enum DiskHolds { Unreadable, Linux, Other, Damaged }

/// <summary>
/// Looks into the disk of a Linux without starting it: is a system there, and which one. The file is only read, nothing is connected and nobody is asked for rights.
/// WSL puts one file system, ext4, on the whole disk. Both layouts are published: VHDX by Microsoft, ext4 in the documentation of the Linux kernel.
/// What was written last may still wait in the journals of both. The names of folders and of the system are far older than that.
/// </summary>
internal sealed class LinuxDisk : IDisposable
{
    public static (DiskHolds Holds, string System, string Release) Look(string file)
    {
        bool isCut = false;
        try
        {
            using var disk = new LinuxDisk(file);
            isCut = disk.IsCut();
            disk.ReadFileSystem();
            if (!disk.IsLinuxDisk) return (DiskHolds.Other, "", "");
            // A data disk has the same file system. Only a system has people who can log in.
            if (disk.Find("etc/passwd") is null) return (DiskHolds.Other, "", "");
            string about = disk.Text("usr/lib/os-release") ?? disk.Text("etc/os-release") ?? "";
            var (system, release) = SystemFacts.Read(about);
            return (isCut ? DiskHolds.Damaged : DiskHolds.Linux, system, release);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or OverflowException) { return (isCut ? DiskHolds.Damaged : DiskHolds.Unreadable, "", ""); }
    }

    // ---- The virtual disk

    private static readonly Guid Parameters = new("CAA16737-FA36-4D43-B3B6-33F0AA44E76B"), Size = new("2FA54224-CD1B-4876-B211-5DBED83BF4B8"), Sector = new("8141BF1D-A96F-4709-BA47-F233A8FAAB5F"), Blocks = new("2DC27766-F623-4200-9D64-115E9BFD4A08");
    private readonly FileStream file;
    private readonly long table, size;
    private readonly uint part;
    private readonly long partsInChunk;

    private LinuxDisk(string path)
    {
        file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        try
        {
            var region = Vhdx.Region(file, Blocks) ?? throw new InvalidDataException("No table of blocks");
            table = region;
            byte[] how = Vhdx.Item(file, Parameters, 8), sector = Vhdx.Item(file, Sector, 4);
            part = BinaryPrimitives.ReadUInt32LittleEndian(how);
            // It only holds what differs from another disk.
            if ((how[4] & 2) != 0) throw new InvalidDataException("It needs another disk");
            if (!BitOperations.IsPow2(part) || part is < 1 << 20 or > 256 << 20) throw new InvalidDataException("Blocks of " + part);
            partsInChunk = (1L << 23) * BinaryPrimitives.ReadUInt32LittleEndian(sector) / part;
            if (partsInChunk <= 0) throw new InvalidDataException("No chunk");
            size = BinaryPrimitives.ReadInt64LittleEndian(Vhdx.Item(file, Size, 8));
        }
        catch { file.Dispose(); throw; }
    }
    public void Dispose() => file.Dispose();

    /// <summary>
    /// A block that was written lies behind the end of the file, so the file was cut off, for example by a copy that broke. Windows refuses such a disk.
    /// A thin disk is none: its blocks that nobody wrote have no place in the file. While the journal still has to be worked in, the table is not the last word.
    /// </summary>
    private bool IsCut()
    {
        if (size is <= 0 or > 64L << 40 || Vhdx.HasJournal(file)) return false;
        long blocks = (size - 1) / part + 1, entries = blocks + (blocks - 1) / partsInChunk, whole = file.Length;
        if (table + entries * 8 > whole) return true;
        for (long first = 0; first < entries;)
        {
            int count = (int)Math.Min(entries - first, 1 << 17);
            byte[] some = Vhdx.At(file, table + first * 8, count * 8);
            for (int i = 0; i < count; i++)
            {
                ulong entry = BinaryPrimitives.ReadUInt64LittleEndian(some.AsSpan(i * 8));
                // Between the blocks of each chunk stands one entry for a map that only a disk on top of another one has.
                if ((entry & 7) == 6 && (first + i) % (partsInChunk + 1) != partsInChunk && (entry & ~0xFFFFFul) > (ulong)Math.Max(0, whole - part)) return true;
            }
            first += count;
        }
        return false;
    }

    /// <summary>What Linux would read at this place of its disk. A block that nobody ever wrote is full of zeros.</summary>
    private byte[] Read(long where, int length)
    {
        if (where < 0 || length < 0 || where > size - length) throw new InvalidDataException("Behind the end of the disk");
        byte[] all = new byte[length];
        for (int done = 0; done < length;)
        {
            long number = (where + done) / part, inside = (where + done) % part;
            int now = (int)Math.Min(length - done, part - inside);
            ulong entry = BinaryPrimitives.ReadUInt64LittleEndian(Vhdx.At(file, table + (number + number / partsInChunk) * 8, 8));
            if ((entry & 7) == 6) Vhdx.At(file, (long)(entry & ~0xFFFFFul) + inside, now).CopyTo(all, done);
            done += now;
        }
        return all;
    }

    // ---- The file system

    private const uint LongNumbers = 0x80, ScatteredGroups = 0x10;
    private bool IsLinuxDisk;
    private long block, firstBlock, blocksInGroup;
    private uint filesInGroup, kinds, firstScattered;
    private int fileSize, groupSize;
    private bool hasFewCopies;

    private void ReadFileSystem()
    {
        if (size < 4096) return;
        byte[] super = Read(1024, 1024);
        uint At(int where) => BinaryPrimitives.ReadUInt32LittleEndian(super.AsSpan(where));
        ushort Short(int where) => BinaryPrimitives.ReadUInt16LittleEndian(super.AsSpan(where));
        if (Short(0x38) != 0xEF53) return;
        IsLinuxDisk = true;
        if (At(0x18) > 6) throw new InvalidDataException("Blocks of the file system");
        (block, firstBlock, blocksInGroup, filesInGroup) = (1024L << (int)At(0x18), At(0x14), At(0x20), At(0x28));
        (kinds, fileSize, firstScattered, hasFewCopies) = (At(0x60), Short(0x58), At(0x104), (At(0x64) & 1) != 0);
        groupSize = (kinds & LongNumbers) != 0 ? Short(0xFE) : 32;
        if (blocksInGroup == 0 || filesInGroup == 0 || fileSize < 128 || fileSize > block || groupSize < 32 || groupSize > block) throw new InvalidDataException("The head of the file system");
    }

    private sealed record Entry(int Kind, long Length, uint Flags, byte[] Places);
    private const int Folder = 4, Plain = 8, Link = 10;

    private Entry File(uint number)
    {
        if (number == 0) throw new InvalidDataException("No file has the number 0");
        long group = (number - 1) / filesInGroup, inside = (number - 1) % filesInGroup, inBlock = block / groupSize, set = group / inBlock;
        long groups = firstBlock + 1 + set;
        if ((kinds & ScatteredGroups) != 0 && set >= firstScattered)
        {
            long first = set * inBlock;
            groups = firstBlock + first * blocksInGroup + (HasCopy(first) ? 1 : 0);
        }
        byte[] about = Read(groups * block + group % inBlock * groupSize, groupSize);
        long files = BinaryPrimitives.ReadUInt32LittleEndian(about.AsSpan(8)) | (groupSize >= 64 ? (long)BinaryPrimitives.ReadUInt32LittleEndian(about.AsSpan(0x28)) << 32 : 0);
        byte[] one = Read(files * block + inside * fileSize, 128);
        return new(BinaryPrimitives.ReadUInt16LittleEndian(one) >> 12, BinaryPrimitives.ReadUInt32LittleEndian(one.AsSpan(4)) | (long)BinaryPrimitives.ReadUInt32LittleEndian(one.AsSpan(0x6C)) << 32,
            BinaryPrimitives.ReadUInt32LittleEndian(one.AsSpan(0x20)), one[0x28..0x64]);
    }

    /// <summary>The head of the file system stands again at the start of some groups: of all, or only of 0, 1 and the powers of 3, 5 and 7.</summary>
    private bool HasCopy(long group)
    {
        if (!hasFewCopies || group <= 1) return true;
        return new long[] { 3, 5, 7 }.Any(root => { long power = root; while (power < group) power *= root; return power == group; });
    }

    /// <summary>The content of a folder or a small file.</summary>
    private byte[] Content(Entry entry, int most)
    {
        if (entry.Length is < 0 || entry.Length > most) throw new InvalidDataException("Too long");
        // Such a file is so small that it lies where its places would stand. No distribution makes one.
        if ((entry.Flags & 0x1000_0000) != 0) throw new InvalidDataException("Inside of its entry");
        byte[] all = new byte[entry.Length];
        void Take(long at, long from, long count)
        {
            for (long i = 0; i < count && (at + i) * block < all.Length; i++)
                Read((from + i) * block, (int)Math.Min(block, all.Length - (at + i) * block)).CopyTo(all, (int)((at + i) * block));
        }
        if ((entry.Flags & 0x8_0000) != 0) Extents(entry.Places, Take, 0);
        else
            // The old way, from ext2 and ext3: twelve blocks by their number, then a block full of numbers.
            for (int i = 0; i < 13 && i * block < all.Length; i++)
            {
                uint place = BinaryPrimitives.ReadUInt32LittleEndian(entry.Places.AsSpan(i * 4));
                if (place == 0) continue;
                if (i < 12) { Take(i, place, 1); continue; }
                byte[] more = Read(place * block, (int)block);
                for (int j = 0; j < block / 4; j++) if (BinaryPrimitives.ReadUInt32LittleEndian(more.AsSpan(j * 4)) is not 0 and var next) Take(12 + j, next, 1);
            }
        return all;
    }

    private void Extents(byte[] node, Action<long, long, long> take, int depth)
    {
        if (depth > 5 || BinaryPrimitives.ReadUInt16LittleEndian(node) != 0xF30A) throw new InvalidDataException("The places of a file");
        int count = BinaryPrimitives.ReadUInt16LittleEndian(node.AsSpan(2));
        bool isLast = BinaryPrimitives.ReadUInt16LittleEndian(node.AsSpan(6)) == 0;
        for (int i = 0, at = 12; i < count && at + 12 <= node.Length; i++, at += 12)
        {
            uint first = BinaryPrimitives.ReadUInt32LittleEndian(node.AsSpan(at));
            if (isLast)
            {
                int length = BinaryPrimitives.ReadUInt16LittleEndian(node.AsSpan(at + 4));
                // Longer ones are reserved and not written yet. They read as zeros.
                if (length <= 0x8000) take(first, (long)BinaryPrimitives.ReadUInt16LittleEndian(node.AsSpan(at + 6)) << 32 | BinaryPrimitives.ReadUInt32LittleEndian(node.AsSpan(at + 8)), length);
            }
            else Extents(Read(((long)BinaryPrimitives.ReadUInt16LittleEndian(node.AsSpan(at + 8)) << 32 | BinaryPrimitives.ReadUInt32LittleEndian(node.AsSpan(at + 4))) * block, (int)block), take, depth + 1);
        }
    }

    private uint? In(Entry folder, string name)
    {
        byte[] all = Content(folder, 4 << 20), wanted = Encoding.UTF8.GetBytes(name);
        for (int at = 0; at + 8 <= all.Length;)
        {
            uint number = BinaryPrimitives.ReadUInt32LittleEndian(all.AsSpan(at));
            int length = BinaryPrimitives.ReadUInt16LittleEndian(all.AsSpan(at + 4)), letters = all[at + 6];
            if (length < 8 || at + 8 + letters > all.Length) throw new InvalidDataException("A folder that can't be read");
            if (number != 0 && all.AsSpan(at + 8, letters).SequenceEqual(wanted)) return number;
            at += length;
        }
        return null;
    }

    /// <summary>A file or folder from the top of the disk. Links on the way are followed, as Linux does.</summary>
    private Entry? Find(string path, int links = 0)
    {
        const uint Top = 2;
        if (links > 8) return null;
        var now = File(Top);
        string[] names = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < names.Length; i++)
        {
            if (now.Kind != Folder || In(now, names[i]) is not { } number) return null;
            now = File(number);
            if (now.Kind != Link) continue;
            // A short target stands where the places of a file would be.
            string target = Encoding.UTF8.GetString(now.Length < 60 && (now.Flags & 0x8_0000) == 0 ? now.Places[..(int)now.Length] : Content(now, 4096));
            var way = new List<string>(target.StartsWith('/') ? [] : names[..i]);
            foreach (string step in target.Split('/', StringSplitOptions.RemoveEmptyEntries).Concat(names[(i + 1)..]))
                if (step == "..") { if (way.Count > 0) way.RemoveAt(way.Count - 1); } else if (step != ".") way.Add(step);
            return Find(string.Join('/', way), links + 1);
        }
        return now;
    }

    private string? Text(string path) => Find(path) is { Kind: Plain } found ? Encoding.UTF8.GetString(Content(found, 1 << 16)) : null;
}

/// <summary>What a Linux says about itself in os-release: its short name and its version.</summary>
internal static class SystemFacts
{
    public static (string System, string Release) Read(string text)
    {
        var facts = text.Split('\n').Select(line => line.Split('=', 2)).Where(line => line.Length == 2).DistinctBy(line => line[0]).ToDictionary(line => line[0], line => line[1].Trim().Trim('"', '\''));
        return (facts.GetValueOrDefault("ID", ""), facts.GetValueOrDefault("VERSION_ID", ""));
    }
}
