using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WslManager;

/// <summary>
/// A folder in Linux that a disk uses, reserves or has left, with the facts for a decision. The words and rules are those of the disk tool, so WSL Disk Manager shows the same.
/// State is used, line, files, unfinished, left, returns, free, refused or unknown. Sure says that a record of the tool names the folder. Without it a disk only probably left it.
/// Removable says that freeing it would change something. Files are never deleted.
/// </summary>
public sealed record FolderName(string Folder, string State, bool Sure = false, string By = "", bool Removable = false, string Why = "", string Message = "", string? Image = null, string? Path = null,
    bool Locked = false, string? Owner = null, long? Born = null, string[]? Files = null, int Count = 0, int Folders = 0, long Size = 0, bool Complete = true, int? Line = null)
{
    /// <summary>Everything that the decision of the person rests on.</summary>
    internal bool IsAs(FolderName seen) => (Folder, State, Sure, Removable, Why, Image) == (seen.Folder, seen.State, seen.Sure, seen.Removable, seen.Why, seen.Image) && (Locked, Owner, Born, Count, Line) == (seen.Locked, seen.Owner, seen.Born, seen.Count, seen.Line);
}

public sealed partial class Engine
{
    /// <summary>The exact file of the project WSL Disk Manager. It is never changed here. A new one comes with its new digest.</summary>
    internal const string DiskToolSha256 = "1cf1dee161e56847a7d2ba00b6e8b7e86dbee10d3da7ccf71d6a0049ad6cdb5c";
    private static readonly JsonSerializerOptions Answers = new(JsonSerializerDefaults.Web);

    /// <summary>Folder names in Linux that a disk uses or has left. It only reads, but a Linux that is stopped starts for it. Ask for one that runs already.</summary>
    /// <param name="known">Folders that the person has added. They are always in the answer.</param>
    public async Task<IReadOnlyList<FolderName>> Names(Target linux, IEnumerable<string>? known = null, CancellationToken stop = default) =>
        (await Disk(linux, ["names", .. known ?? []], stop).ConfigureAwait(false)).GetProperty("names").Deserialize<FolderName[]>(Answers)!;

    /// <summary>Give one name back. It is looked at again before, and when it is not as the person saw it, nothing is done. Repeating it does no harm.</summary>
    /// <returns>What Linux holds under this name now.</returns>
    public async Task<FolderName> FreeName(Target linux, FolderName seen, CancellationToken stop = default)
    {
        var now = (await Names(linux, [seen.Folder], stop).ConfigureAwait(false)).FirstOrDefault(name => name.Folder == seen.Folder);
        if (now is null || !now.Removable || !now.IsAs(seen)) throw new Problem(Problem.TargetChanged, now?.Message ?? "", ("folder", seen.Folder), ("state", seen.State), ("now", now?.State ?? "gone"));
        return (await Disk(linux, ["free", seen.Folder], stop).ConfigureAwait(false)).Deserialize<FolderName>(Answers)!;
    }

    private async Task<JsonElement> Disk(Target linux, string[] values, CancellationToken stop)
    {
        string said = await Short(linux, "root", DiskScript, values, stop).ConfigureAwait(false);
        JsonElement answer;
        try { using var all = JsonDocument.Parse(said); answer = all.RootElement.Clone(); }
        catch (JsonException) { throw new Problem(Problem.LinuxFailed, said); }
        if (answer.TryGetProperty("result", out var result)) return result;
        string code = answer.GetProperty("error").GetString() ?? "", words = answer.TryGetProperty("message", out var message) ? message.GetString() ?? "" : "";
        throw new Problem(code switch
        {
            "python" => Problem.ToolMissing,
            "locked" => Problem.TargetBusy,
            "timeout" => Problem.NoAnswer,
            "busy" or "fstab" => Problem.TargetChanged,
            _ => Problem.LinuxFailed
        }, words, ("name", linux.Name), code == "python" ? ("tool", "python3") : ("reason", code));
    }

    /// <summary>The tool goes into Linux as text and nothing of it stays there, unless it has a disk to connect at the next start. Linux compares the digest once more.</summary>
    internal static string DiskScript { get; } = $$"""
        if command -v python3 >/dev/null 2>&1; then
        python3 -I -B -c '
        import hashlib, sys
        SOURCE = sys.stdin.buffer.read()
        if hashlib.sha256(SOURCE).hexdigest() != sys.argv.pop(1): sys.exit("The disk tool arrived changed.")
        exec(compile(SOURCE, "wsl-disk.py", "exec"))' {{DiskToolSha256}} "$@" <<'END-OF-THE-DISK-TOOL' || exit 3
        {{DiskTool()}}END-OF-THE-DISK-TOOL
        else echo '{"error": "python"}'; fi
        """;

    private static string DiskTool()
    {
        using var file = typeof(Engine).Assembly.GetManifestResourceStream("wsl-disk.py") ?? throw new FileNotFoundException("wsl-disk.py");
        byte[] bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        return Convert.ToHexStringLower(SHA256.HashData(bytes)) == DiskToolSha256 ? Encoding.UTF8.GetString(bytes) : throw new InvalidDataException("wsl-disk.py is not the checked file.");
    }
}
