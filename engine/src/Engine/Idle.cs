using System.Text;
using System.Text.RegularExpressions;

namespace WslManager;

public sealed partial class Engine
{
    /// <summary>The settings of WSL for all Linux systems of this person. WSL reads them when it starts.</summary>
    public string WslSettings { get; init; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".wslconfig");

    /// <summary>Whether Linux keeps running when nobody uses it. Null when somebody wrote other times into the file by hand.</summary>
    public bool? KeepsRunning() => Idle.IsOn(ReadSettings().Text);

    /// <summary>Counts from the next start of WSL. Everything else in the file stays, and the file before is kept in the folder of the data.</summary>
    public void KeepRunning(bool on) => WriteSettings(text => Idle.Change(text, on));

    private void WriteSettings(Func<string, string> change)
    {
        // Another program can write the file in the same moment. Then its text counts, and the change is made once more in that one.
        for (int left = 5; ; left--)
        {
            var (before, text) = ReadSettings();
            string after = change(text);
            if (after == text) return;
            // This one has to lie beside the file for a moment, because Windows exchanges two files at once only on the same drive.
            string fresh = $"{WslSettings}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllBytes(fresh, new UTF8Encoding(false).GetBytes(after));
                var (now, _) = ReadSettings();
                if (now is null != before is null || now is not null && !now.AsSpan().SequenceEqual(before))
                {
                    if (left > 1) continue;
                    throw new Problem(Problem.SettingsForeign, "It is changed all the time", ("file", WslSettings));
                }
                if (now is null) File.Move(fresh, WslSettings);
                else
                {
                    // Two changes in one second: the older file is the one that the person had.
                    Directory.CreateDirectory(Data);
                    string kept = Path.Combine(Data, $".wslconfig.backup-{DateTime.Now:yyyyMMdd-HHmmss}");
                    if (!File.Exists(kept)) File.Copy(WslSettings, kept);
                    if (after.Length > 0) File.Replace(fresh, WslSettings, null); else File.Delete(WslSettings);
                }
                return;
            }
            finally { File.Delete(fresh); }
        }
    }

    private (byte[]? Bytes, string Text) ReadSettings()
    {
        var file = new FileInfo(WslSettings);
        if (file.LinkTarget is null && !file.Exists && !Directory.Exists(WslSettings)) return (null, "");
        // A link leads to a file that belongs to something else, for example to a collection of settings.
        if (file.LinkTarget is not null || !file.Exists) throw new Problem(Problem.SettingsForeign, "It is a link or a folder", ("file", WslSettings));
        byte[] bytes = File.ReadAllBytes(WslSettings);
        try { if (new UTF8Encoding(false, true).GetString(bytes) is var text && !text.Contains('\0')) return (bytes, text); }
        catch (DecoderFallbackException) { }
        throw new Problem(Problem.SettingsForeign, "It is not saved as UTF-8", ("file", WslSettings));
    }
}

/// <summary>Two lines in the settings of WSL. The scripts of "wsl" write the same two, so a change in one shows in the other.</summary>
internal static partial class Idle
{
    private static readonly (string Section, string Key)[] keys = [("general", "instanceIdleTimeout"), ("wsl2", "vmIdleTimeout")];

    /// <summary>One line with the section in which it stands, read as WSL reads it: the first line with a key counts.</summary>
    private sealed class Line(string text, string section, bool isHead = false, string key = "", string value = "")
    {
        public string Text = text;
        public bool IsHead => isHead;
        public string Value => value;
        public bool In(string name) => section.Equals(name, StringComparison.OrdinalIgnoreCase);
        public bool Is((string Section, string Key) wanted) => In(wanted.Section) && key.Equals(wanted.Key, StringComparison.OrdinalIgnoreCase);
        public void End(string with) { if (!Text.EndsWith('\n') && !Text.EndsWith('\r')) Text += with; }
    }

    [GeneratedRegex(@"[^\r\n]*(?:\r\n|\r|\n)|[^\r\n]+\z")] private static partial Regex EachLine();
    [GeneratedRegex(@"\A\s*\[([^\]#]*)\]")] private static partial Regex Head();
    [GeneratedRegex(@"\A\s*([^=#\s]+)\s*=([^#\r\n]*)")] private static partial Regex Pair();
    [GeneratedRegex(@"\A-0*[1-9][0-9]*\z")] private static partial Regex Never();
    [GeneratedRegex(@"\A([^=]*=[ \t]*)([^#\r\n]*?)([ \t]*(?:#[^\r\n]*)?)(\r\n|\r|\n|\z)")] private static partial Regex Value();
    [GeneratedRegex(@"\r\n|\n|\r")] private static partial Regex Break();

    private static List<Line> Lines(string text)
    {
        string section = "";
        var lines = new List<Line>();
        foreach (Match part in EachLine().Matches(text))
        {
            string plain = part.Value.TrimStart('\uFEFF');
            if (Head().Match(plain) is { Success: true } head) lines.Add(new(part.Value, section = head.Groups[1].Value.Trim(), true));
            else if (Pair().Match(plain) is { Success: true } pair) lines.Add(new(part.Value, section, false, pair.Groups[1].Value, pair.Groups[2].Value.Trim().Trim('"')));
            else lines.Add(new(part.Value, section));
        }
        return lines;
    }

    /// <summary>
    /// The first of the two decides. A Linux whose own time never ends stays open, and WSL counts the other time only when no Linux is open at all.
    /// The scripts of "wsl" ask for both and call one alone a value by hand.
    /// </summary>
    public static bool? IsOn(string text) => Values(text) is [{ } own, _] && Never().IsMatch(own) ? true : Values(text).All(value => value is null) ? false : null;

    private static string?[] Values(string text)
    {
        var lines = Lines(text);
        return [.. keys.Select(key => lines.Find(line => line.Is(key))?.Value)];
    }

    /// <summary>The new text of the file. Everything else in it stays. An empty text means that the file is not needed.</summary>
    public static string Change(string text, bool on)
    {
        // Turned on it writes both, as the scripts of "wsl" do.
        if (Values(text).All(value => on ? value is not null && Never().IsMatch(value) : value is null)) return text;
        return Set(text, [.. keys.Select(key => (key.Section, key.Key, on ? "-1" : null))]);
    }

    /// <summary>What a setting says, as it stands there. Null when it is missing or says nothing.</summary>
    public static string? Get(string text, string section, string key) => Lines(text).Find(line => line.Is((section, key)))?.Value is { Length: > 0 } value ? value : null;

    /// <summary>The same text with other values. Null takes a setting out. Everything else in the file stays.</summary>
    public static string Set(string text, params (string Section, string Key, string? Value)[] wanted)
    {
        var lines = Lines(text);
        string end = Break().Match(text) is { Success: true } found ? found.Value : "\r\n";
        foreach (var (section, name, value) in wanted)
        {
            var key = (Section: section, Key: name);
            var old = lines.FindAll(line => line.Is(key));
            if (value is null) foreach (var line in old) Drop(lines, line);
            else if (old.Count > 0)
            {
                old[0].Text = Value().Replace(old[0].Text, part => part.Groups[1].Value + value + part.Groups[3].Value + part.Groups[4].Value);
                lines.RemoveAll(line => line != old[0] && line.Is(key));
            }
            else
            {
                int at = lines.FindIndex(line => line.IsHead && line.In(key.Section));
                if (at < 0)
                {
                    if (lines.Count > 0) lines[^1].End(end);
                    at = lines.Count;
                    lines.Add(new($"[{key.Section}]{end}", key.Section, true));
                }
                lines[at].End(end);
                lines.Insert(at + 1, new($"{key.Key}={value}{end}", key.Section, false, key.Key, value));
            }
        }
        string result = string.Concat(lines.Select(line => line.Text));
        return string.IsNullOrWhiteSpace(result.TrimStart('\uFEFF')) ? "" : result;
    }

    /// <summary>A section that is empty without this line goes too. A comment counts as content.</summary>
    private static void Drop(List<Line> lines, Line line)
    {
        int head = lines.FindLastIndex(lines.IndexOf(line), one => one.IsHead);
        lines.Remove(line);
        int next = lines.FindIndex(head + 1, one => one.IsHead);
        if (next < 0) next = lines.Count;
        if (!lines[head].Text.Contains('#') && lines[(head + 1)..next].All(one => string.IsNullOrWhiteSpace(one.Text))) lines.RemoveRange(head, next - head);
    }
}
