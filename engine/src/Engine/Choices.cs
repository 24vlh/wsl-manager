using System.Text.Json;

namespace WslManager;

public sealed partial class Engine
{
    private string ChoicesFile => Path.Combine(Data, "Choices.json");

    /// <summary>A small choice of the person for the programs that use this engine, such as the window in which Linux opens. Empty when there is none.</summary>
    public string Choice(string name) => ReadChoices().GetValueOrDefault(name, "");
    public void SetChoice(string name, string value)
    {
        using var alone = Alone("choices.lock");
        var all = ReadChoices();
        if (all.GetValueOrDefault(name, "") == value) return;
        if (value.Length > 0) all[name] = value;
        else all.Remove(name);
        Files.Write(ChoicesFile, JsonSerializer.SerializeToUtf8Bytes(all, PlanForm));
    }

    private Dictionary<string, string> ReadChoices()
    {
        try { if (JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(ChoicesFile)) is { } all && all.Values.All(value => value is not null)) return all; }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or JsonException) { }
        return [];
    }

    /// <summary>A folder of Linux as the person writes it, in full. "~" is the one of its login. One that isn't there is a problem of its own.</summary>
    public async Task<string> FolderIn(Target target, string folder, string home, CancellationToken stop = default)
    {
        folder = folder.Trim();
        // The window of Windows gives \\wsl.localhost\NAME\var\www.
        foreach (string start in (string[])[@"\\wsl.localhost\", @"\\wsl$\"])
            if (folder.StartsWith(start, StringComparison.OrdinalIgnoreCase))
            {
                string[] parts = folder[start.Length..].Split('\\', 2);
                folder = string.Equals(parts[0], target.Name, StringComparison.OrdinalIgnoreCase) ? "/" + (parts.Length > 1 ? parts[1].Replace('\\', '/') : "") : throw new Problem(Problem.NoFolder, "", ("folder", folder), ("name", target.Name));
            }
        if (folder is "" or "~") folder = home;
        else if (folder.StartsWith("~/", StringComparison.Ordinal)) folder = home.TrimEnd('/') + folder[1..];
        else if (folder[0] != '/') folder = home.TrimEnd('/') + "/" + folder;
        string said = await Ask(Known(target).Id, "", "if [ -d \"$1\" ] && [ -x \"$1\" ]; then echo yes; else echo no; fi", [folder], stop).ConfigureAwait(false);
        return said.Trim() == "yes" ? folder : throw new Problem(Problem.NoFolder, "", ("folder", folder), ("name", target.Name));
    }

    /// <summary>A program has this disk open, mostly WSL itself. Nobody can copy it whole then.</summary>
    public bool IsInUse(string disk)
    {
        try { using var alone = new FileStream(disk, FileMode.Open, FileAccess.Read, FileShare.None); return false; }
        catch (IOException error) when (error is not (FileNotFoundException or DirectoryNotFoundException or DriveNotFoundException)) { return true; }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or DriveNotFoundException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The disks that WSL Disk Manager keeps for a Linux. Its list is only read, and one that can't be read says nothing.</summary>
    public static IReadOnlyList<(string Name, string File)> DisksOf(string list, Guid linux)
    {
        try
        {
            using var all = JsonDocument.Parse(File.ReadAllBytes(list));
            var mine = new List<(string, string)>();
            foreach (var one in all.RootElement.EnumerateArray())
                if (one.TryGetProperty("DistributionId", out var id) && id.ValueKind == JsonValueKind.String && id.TryGetGuid(out var who) && who == linux && one.GetProperty("Path").GetString() is { Length: > 0 } file)
                    mine.Add((one.TryGetProperty("Title", out var title) && title.ValueKind == JsonValueKind.String && title.GetString() is { Length: > 0 } text ? text : Path.GetFileNameWithoutExtension(file), file));
            return mine;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException) { return []; }
    }
}
