using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace WslManager;

/// <summary>One file, folder or link in a backup.</summary>
/// <param name="Link">Where a link leads to, or the first name of a file that has several.</param>
public sealed record TarEntry(string Path, char Kind, long Size, DateTime Changed, string Link = "", int Mode = 0, long User = 0, long Group = 0)
{
    public bool IsFolder => Kind == '5';
}

/// <summary>
/// Looks at a tar while its bytes go by, so a check of a backup also knows what is in it, without a second reading and without starting Linux.
/// It keeps the content of a few small files that it is asked for, and knows whether the archive was complete to its end.
/// </summary>
public sealed class Tar(params string[] wanted)
{
    private const int Block = 512;
    private readonly byte[] head = new byte[Block];
    private readonly HashSet<string> wants = [.. wanted];
    private int filled, empty;
    private long left, pad;
    private MemoryStream? kept;
    private string keeps = "", longName = "", longLink = "";
    private TarEntry? now;
    private IncrementalHash? content;
    private long longSize = -1;

    /// <summary>What was found of the wanted files.</summary>
    public Dictionary<string, string> Texts { get; } = [];
    public long Count { get; private set; }
    /// <summary>The end mark was there. Without it the archive was cut off.</summary>
    public bool IsWhole => empty >= 2 && left == 0;
    public event Action<TarEntry>? Found;
    /// <summary>An entry went by to its end, with the SHA-256 of its content.</summary>
    public event Action<TarEntry, byte[]>? Ended;

    public void Feed(ReadOnlySpan<byte> data)
    {
        while (data.Length > 0)
        {
            if (left > 0)
            {
                int part = (int)Math.Min(left, data.Length);
                kept?.Write(data[..part]);
                if (now is not null) content!.AppendData(data[..part]);
                left -= part;
                data = data[part..];
                if (left == 0) { Close(); End(); }
                continue;
            }
            if (pad > 0)
            {
                int part = (int)Math.Min(pad, data.Length);
                pad -= part;
                data = data[part..];
                continue;
            }
            int more = Math.Min(Block - filled, data.Length);
            data[..more].CopyTo(head.AsSpan(filled));
            filled += more;
            data = data[more..];
            if (filled < Block) return;
            filled = 0;
            Head();
        }
    }

    private void Head()
    {
        if (head.AsSpan().IndexOfAnyExcept((byte)0) < 0) { empty++; return; }
        if (empty >= 2) return; // After the end mark nothing counts.
        empty = 0;
        long sum = Number(148, 8), real = 8 * ' ';
        for (int i = 0; i < Block; i++) if (i is < 148 or >= 156) real += head[i];
        if (sum != real) throw new Problem(Problem.BackupDamaged, "The archive inside is damaged");
        char kind = head[156] == 0 ? '0' : (char)head[156];
        long size = longSize >= 0 && kind is not ('x' or 'g' or 'L' or 'K') ? longSize : Number(124, 12);
        // Links, folders and devices have no content, whatever their size says.
        if (kind is '1' or '2' or '3' or '4' or '5' or '6') size = 0;
        (left, pad) = (size, (Block - size % Block) % Block);
        if (kind is 'x' or 'L' or 'K') { (kept, keeps) = (new MemoryStream(), kind.ToString()); if (size == 0) Close(); return; }
        if (kind == 'g') { (kept, keeps) = (null, ""); return; }

        string path = longName.Length > 0 ? longName : Prefix() + Text(0, 100);
        path = path.StartsWith("./", StringComparison.Ordinal) ? path[2..] : path;
        string link = longLink.Length > 0 ? longLink : Text(157, 100);
        (longName, longLink, longSize) = ("", "", -1);
        Count++;
        var entry = new TarEntry(path.TrimEnd('/'), kind, size, DateTime.UnixEpoch.AddSeconds(Math.Clamp(Number(136, 12), 0, 253402300799)), link, (int)Number(100, 8), Number(108, 8), Number(116, 8));
        Found?.Invoke(entry);
        (kept, keeps) = kind is '0' or '7' && size is > 0 and < 1 << 20 && wants.Contains(path) ? (new MemoryStream(), path) : (null, "");
        if (Ended is null) return;
        (now, content) = (entry, content ?? IncrementalHash.CreateHash(HashAlgorithmName.SHA256));
        if (size == 0) End();
    }

    private void End()
    {
        if (now is not { } entry) return;
        now = null;
        Ended?.Invoke(entry, content!.GetHashAndReset());
    }

    private void Close()
    {
        if (kept is null) return;
        byte[] content = kept.ToArray();
        kept = null;
        if (keeps == "L") longName = Encoding.UTF8.GetString(content).TrimEnd('\0');
        else if (keeps == "K") longLink = Encoding.UTF8.GetString(content).TrimEnd('\0');
        else if (keeps == "x") Extended(content);
        else Texts[keeps] = Encoding.UTF8.GetString(content);
    }

    /// <summary>Records such as "23 path=a long name\n", which count for the next file.</summary>
    private void Extended(byte[] content)
    {
        for (int at = 0; at < content.Length;)
        {
            int space = Array.IndexOf(content, (byte)' ', at);
            if (space < 0 || !int.TryParse(Encoding.ASCII.GetString(content, at, space - at), out int length) || length <= space - at + 1 || at + length > content.Length) return;
            // A value can hold any bytes, for example rights of a file, so only the name before "=" decides.
            int equal = Array.IndexOf(content, (byte)'=', space, at + length - space);
            if (equal > 0)
            {
                string name = Encoding.ASCII.GetString(content, space + 1, equal - space - 1);
                if (name is "path" or "linkpath" or "size")
                {
                    string value = Encoding.UTF8.GetString(content, equal + 1, at + length - equal - 2);
                    if (name == "path") longName = value;
                    else if (name == "linkpath") longLink = value;
                    else if (long.TryParse(value, out long size)) longSize = size;
                }
            }
            at += length;
        }
    }

    private string Prefix() => head.AsSpan(257, 5).SequenceEqual("ustar"u8) && head[262] == 0 && Text(345, 155) is { Length: > 0 } prefix ? prefix + "/" : "";
    private string Text(int from, int length)
    {
        var text = head.AsSpan(from, length);
        int end = text.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? text : text[..end]);
    }
    private long Number(int from, int length)
    {
        if ((head[from] & 0x80) != 0) return BinaryPrimitives.ReadInt64BigEndian(head.AsSpan(from + length - 8, 8));
        long value = 0;
        foreach (byte one in head.AsSpan(from, length))
            if (one is >= (byte)'0' and <= (byte)'7') value = value * 8 + one - '0';
            else if (value > 0 || one == 0) break;
        return value;
    }

    // ---- What a Linux says about itself

    /// <summary>The files that say which system it is and who logs in.</summary>
    public static readonly string[] AboutLinux = ["etc/passwd", "etc/wsl.conf", "etc/os-release", "usr/lib/os-release"];

    /// <summary>The login: the one in wsl.conf, otherwise the one with the number that Windows has.</summary>
    public string Login(int uid)
    {
        bool isUser = false;
        foreach (string line in Lines("etc/wsl.conf"))
        {
            if (line.StartsWith('[')) isUser = line == "[user]";
            else if (isUser && line.Split('=', 2) is [var name, var value] && name.Trim() == "default" && value.Trim().Length > 0) return value.Trim();
        }
        return Lines("etc/passwd").Select(line => line.Split(':')).FirstOrDefault(parts => parts.Length > 2 && parts[2] == uid.ToString())?[0] ?? "";
    }

    /// <summary>For example "CentOS Stream 10".</summary>
    public string System => (Texts.ContainsKey("etc/os-release") ? Lines("etc/os-release") : Lines("usr/lib/os-release"))
        .FirstOrDefault(line => line.StartsWith("PRETTY_NAME=", StringComparison.Ordinal))?[12..].Trim('"', '\'') ?? "";

    private IEnumerable<string> Lines(string file) => Texts.GetValueOrDefault(file, "").Split('\n').Select(line => line.Trim());
}
