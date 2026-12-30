using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jsy.Desktop;

namespace WslManager.App.Tests;

/// <summary>
/// The words of the app and of the library in every language. The way to a screen is written with the English words, as a person reads them. In another language the same button is found by them.
/// </summary>
internal static partial class Spoken
{
    /// <summary>For each key the words of each language. A word with a number has several forms.</summary>
    public static IReadOnlyDictionary<string, Dictionary<string, string[]>> All { get; } = Read();

    [GeneratedRegex(@"\\\{(\d)[^}]*}")] private static partial Regex Gap();
    [GeneratedRegex(@"\{\d[^}]*}")] private static partial Regex Filled();

    private static Dictionary<string, Dictionary<string, string[]>> Read()
    {
        var all = new Dictionary<string, Dictionary<string, string[]>>();
        foreach (var from in new[] { typeof(MainWindow).Assembly, typeof(Lang).Assembly })
            foreach (string name in from.GetManifestResourceNames().Where(name => name.Contains("Words") && name.EndsWith(".json")))
            {
                using var file = new StreamReader(from.GetManifestResourceStream(name)!);
                using var words = JsonDocument.Parse(file.ReadToEnd());
                foreach (var word in words.RootElement.EnumerateObject())
                    all.TryAdd(word.Name, word.Value.EnumerateObject().ToDictionary(one => one.Name, one => one.Value.ValueKind == JsonValueKind.Array ? one.Value.EnumerateArray().Select(form => form.GetString()!).ToArray() : [one.Value.GetString()!]));
            }
        return all;
    }

    /// <summary>What a button with these English words says in the language of now. A name that is the same everywhere, such as that of a Linux, comes back as it is.</summary>
    public static string Say(string english)
    {
        if (Lang.Current == "en") return english;
        string? best = null;
        int most = 2;
        foreach (var words in All.Values.Where(words => words["en"].Length == 1))
        {
            string said = words["en"][0].Replace("_", "");
            // The words that fit most closely count: "Stop installing" and not "Stop {0}".
            int own = Filled().Replace(said, "").Count(char.IsLetter);
            if (own <= most || Regex.Match(english, "^" + Gap().Replace(Regex.Escape(said), "(?<v$1>.+?)") + "$") is not { Success: true } found) continue;
            (best, most) = (Filled().Replace(words[Lang.Current][0].Replace("_", ""), gap => found.Groups["v" + gap.Value[1]].Value), own);
        }
        return best ?? english;
    }
}
