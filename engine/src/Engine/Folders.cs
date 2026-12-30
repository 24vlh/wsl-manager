using System.Text.Json;

namespace WslManager;

/// <summary>The folders that a person chose for later: where a new Linux goes, and where one goes when it goes back to a backup. Without a choice the app proposes one each time.</summary>
public sealed partial class Engine
{
    private sealed record Folders(string? New, Dictionary<Guid, string> Back) { public int Format { get; init; } = 1; }
    private string FoldersFile => Path.Combine(Data, "Folders.json");

    /// <summary>In this folder a new Linux gets a folder of its own. Null leaves it to the app.</summary>
    public string? NewFolder => ReadFolders().New;
    public void SetNewFolder(string? folder)
    {
        folder = Usable(folder);
        ChangeFolders(now => now with { New = folder });
    }

    /// <summary>In this folder one Linux gets its new folder when it goes back to a backup. Null leaves it to the app.</summary>
    public string? BackFolder(Guid linux) => ReadFolders().Back.GetValueOrDefault(linux);
    public void SetBackFolder(Target target, string? folder)
    {
        var linux = Known(target);
        folder = Usable(folder);
        ChangeFolders(now => now with { Back = Changed(now.Back, linux.Id, folder) });
    }

    /// <summary>After going back the same Linux has another ID in Windows, and keeps its folder.</summary>
    internal void PassFolder(Guid from, Guid to)
    {
        if (BackFolder(from) is not null) ChangeFolders(now => now.Back.TryGetValue(from, out string? folder) ? now with { Back = Changed(Changed(now.Back, to, folder), from, null) } : now);
    }

    /// <summary>It can be new, and then it is made when something comes into it. Its drive has to be there.</summary>
    private string? Usable(string? folder)
    {
        if (folder is null) return null;
        folder = Full(folder);
        if (File.Exists(folder)) throw new Problem(Problem.FolderUsed, "", ("folder", folder));
        if (Files.DriveOf(folder) is not { Length: > 0 }) throw new Problem(Problem.DriveGone, "", ("folder", folder), ("now", "away"));
        return folder;
    }

    private static Dictionary<Guid, string> Changed(Dictionary<Guid, string> all, Guid linux, string? folder)
    {
        var next = all.Where(one => one.Key != linux).ToDictionary();
        if (folder is not null) next[linux] = folder;
        return next;
    }

    private Folders ReadFolders()
    {
        try { if (JsonSerializer.Deserialize<Folders>(File.ReadAllBytes(FoldersFile), PlanForm) is { Back: not null, Format: 1 } all) return all; }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or JsonException) { }
        return new Folders(null, []);
    }

    private void ChangeFolders(Func<Folders, Folders> change)
    {
        using var alone = Alone("folders.lock");
        var now = ReadFolders();
        var next = change(now);
        if (next != now) Files.Write(FoldersFile, JsonSerializer.SerializeToUtf8Bytes(next, PlanForm));
    }
}
