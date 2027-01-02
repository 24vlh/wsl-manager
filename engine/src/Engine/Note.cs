using System.Text.Json;
using System.Text.Json.Serialization;

namespace WslManager;

/// <summary>
/// What a job wrote down: the decisions of the person, what it found out, and how far it is. The next start of the program reads it and goes on.
/// A step is written as begun before it acts and as done after its result was looked up.
/// </summary>
public sealed class Note
{
    public const int Newest = 1;
    public int Format { get; set; } = Newest;
    public required string Id { get; init; }
    public required string Kind { get; init; }
    /// <summary>What the person decided. It never changes.</summary>
    public required Dictionary<string, string> Plan { get; init; }
    /// <summary>What the job found out on its way, such as the ID of a new Linux.</summary>
    public Dictionary<string, string> Facts { get; init; } = [];
    public Dictionary<string, StepState> Steps { get; init; } = [];
    public JobState State { get; set; } = JobState.Ready;
    public string ProblemCode { get; set; } = "";
    public string ProblemDetail { get; set; } = "";
    public Dictionary<string, string> ProblemFacts { get; set; } = [];
    public DateTime Begun { get; init; } = DateTime.UtcNow;
    public DateTime Changed { get; set; } = DateTime.UtcNow;

    private static readonly JsonSerializerOptions Form = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public string this[string name] => Plan.GetValueOrDefault(name, "");

    public void Save(Files files, string folder)
    {
        Changed = DateTime.UtcNow;
        files.Write(Path.Combine(folder, Id + ".json"), JsonSerializer.SerializeToUtf8Bytes(this, Form));
    }

    /// <summary>All notes in a folder, the oldest first. One that cannot be read is left where it is and named.</summary>
    public static IReadOnlyList<Note> Read(string folder, Action<string, Exception>? wrong = null)
    {
        var notes = new List<Note>();
        if (!Directory.Exists(folder)) return notes;
        foreach (string path in Directory.EnumerateFiles(folder, "*.json"))
        {
            try
            {
                var note = JsonSerializer.Deserialize<Note>(File.ReadAllBytes(path), Form) ?? throw new JsonException("Empty");
                if (note.Format > Newest) throw new JsonException("Made by a newer version");
                notes.Add(note);
            }
            catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { wrong?.Invoke(path, error); }
        }
        return [.. notes.OrderBy(note => note.Begun)];
    }
}

/// <summary>What lies beside a disk or a backup, so that it can be found and understood without this PC.</summary>
/// <param name="Without">Folders that lay on other disks. They are not in the backup.</param>
public sealed record Description(string Name, string User, string System, string Release, DateTime Made, string Job = "", string Remark = "", string Wsl = "", long Bytes = 0, string Sha256 = "", long FilesBytes = 0, string FilesSha256 = "", IReadOnlyList<string>? Without = null)
{
    public const string BesideDisk = "wsl-manager.json";
    private static readonly JsonSerializerOptions Form = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    public byte[] Bytes8() => JsonSerializer.SerializeToUtf8Bytes(this, Form);
    public static Description? Read(string path)
    {
        try { return JsonSerializer.Deserialize<Description>(File.ReadAllBytes(path), Form); }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }
    public static string BesideBackup(string file) => file + ".json";
    /// <summary>A disk that is a backup has its own. Otherwise the one in its folder speaks for it.</summary>
    public static Description? OfDisk(string file) => Read(BesideBackup(file)) ?? Read(Path.Combine(Path.GetDirectoryName(file)!, BesideDisk));
}
