using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace WslManager;

/// <summary>What a login may do as administrator, with sudo. Some: only certain commands. Asks: everything, after it typed its password. Free: everything, without being asked.</summary>
public enum AdminRight { No, Some, Asks, Free }

/// <summary>Whether a password opens a login. Empty: there is none, and none is asked for.</summary>
public enum PasswordState { None, Set, Empty }

/// <summary>A login in Linux. Rules are the words of sudo for what it may do.</summary>
public sealed record Login(string Name, int Uid, bool IsDefault, AdminRight Right, PasswordState Password, string Shell, IReadOnlyList<string> Rules);

/// <summary>A line of the rules for administrators, with its file.</summary>
public sealed record AdminRule(string File, string Text);

/// <summary>
/// An SSH key. OpensThis: whoever has its private half gets in here as this login, when the SSH server runs. Without it the key lies here and opens something else.
/// </summary>
/// <param name="IsLocked">A private key that wants a passphrase.</param>
/// <param name="Options">What the line of a key that opens this Linux limits, for example the addresses it works from.</param>
public sealed record SshKey(string Login, string File, bool OpensThis, string Type, string Fingerprint, string Comment, string Line, bool IsLocked = false, DateTime? Changed = null, string Options = "");

/// <summary>Everything that opens a Linux or administers it, in one list. No password, hash or private key is in it.</summary>
/// <param name="Server">The SSH server: null when there is none, otherwise whether it starts with this Linux.</param>
/// <param name="CanChoosePassword">Linux has its program for it.</param>
public sealed record Access(IReadOnlyList<Login> Logins, IReadOnlyList<AdminRule> Rules, IReadOnlyList<SshKey> Keys, bool? Server, bool CanChoosePassword);

public sealed partial class Engine
{
    /// <summary>Who can open a Linux and administer it. It only reads, but a Linux that is stopped starts for it.</summary>
    public async Task<Access> Access(Target linux, CancellationToken stop = default) =>
        Read(await Short(linux, "root", Script("access.sh"), [], stop).ConfigureAwait(false), Wsl.List().First(one => one.Id == linux.Id).Uid);

    /// <summary>
    /// Whether a login is asked for its password before it administers. Asking needs a password, otherwise nobody could administer with sudo any more.
    /// The rules of others stay as they are. The one of this app is the last that counts.
    /// </summary>
    /// <param name="right">Asks or Free.</param>
    public async Task<Access> SetRight(Target linux, string login, AdminRight right, CancellationToken stop = default)
    {
        string word = Word(right);
        CheckLogin(login);
        var before = await Access(linux, stop).ConfigureAwait(false);
        var now = before.Logins.FirstOrDefault(one => one.Name == login) ?? throw new Problem(Problem.TargetChanged, "", ("user", login), ("now", "gone"));
        if (now.Right == right) return before;
        if (right == AdminRight.Asks && now.Password != PasswordState.Set) throw new Problem(Problem.PasswordMissing, "", ("user", login));
        await Short(linux, "root", Script("right.sh"), [login, word], stop).ConfigureAwait(false);
        var after = await Access(linux, stop).ConfigureAwait(false);
        return after.Logins.FirstOrDefault(one => one.Name == login)?.Right == right ? after : throw new Problem(Problem.NotProved, "", ("user", login), ("right", word));
    }

    /// <summary>
    /// The person types a password for a login in a window of Linux. The engine only opens the window and never sees what is typed. Linux keeps no password, only its hash in /etc/shadow.
    /// </summary>
    /// <returns>False when the window was closed or the two entries were different. Nothing has changed then.</returns>
    public async Task<bool> ChoosePassword(Target linux, string login, CancellationToken stop = default)
    {
        var access = await Access(linux, stop).ConfigureAwait(false);
        if (access.Logins.All(one => one.Name != login)) throw new Problem(Problem.TargetChanged, "", ("user", login), ("now", "gone"));
        if (!access.CanChoosePassword) throw new Problem(Problem.ToolMissing, "", ("name", linux.Name), ("tool", "passwd"));
        return await Wsl.Type(linux.Id, "root", ["passwd", "--", login], stop).ConfigureAwait(false);
    }

    /// <summary>Take back one SSH key for good. It is looked at again before, and when it is not as the person saw it, nothing is done.</summary>
    public async Task<Access> Forget(Target linux, SshKey seen, CancellationToken stop = default)
    {
        if (!(await Access(linux, stop).ConfigureAwait(false)).Keys.Contains(seen)) throw new Problem(Problem.TargetChanged, "", ("file", seen.File));
        await Short(linux, seen.Login, Script("forget.sh"), [seen.OpensThis ? "opens" : "private", seen.File, seen.Line], stop).ConfigureAwait(false);
        var after = await Access(linux, stop).ConfigureAwait(false);
        return after.Keys.Contains(seen) ? throw new Problem(Problem.NotProved, "", ("file", seen.File)) : after;
    }

    /// <summary>A short script outside of a job. It never disturbs one.</summary>
    private async Task<string> Short(Target linux, string user, string script, IReadOnlyList<string> values, CancellationToken stop)
    {
        Known(linux);
        NotBusy(linux.Id.ToString(), linux.Name);
        return await Ask(linux.Id, user, script, values, stop).ConfigureAwait(false);
    }

    /// <summary>The two rights that a person can choose, as the scripts call them.</summary>
    private static string Word(AdminRight right) => right switch { AdminRight.Asks => "asks", AdminRight.Free => "free", _ => throw new ArgumentOutOfRangeException(nameof(right)) };

    private static void CheckLogin(string login) { if (!UserName().IsMatch(login)) throw new Problem(Problem.NameWrong, "", ("user", login)); }

    // ---- Reading what access.sh says

    internal static Access Read(string said, int uid)
    {
        var lines = said.Split('\n').Select(line => line.Split('\t')).ToList();
        if (lines.All(line => line[0] != "ready")) throw new Problem(Problem.LinuxFailed, said);
        IEnumerable<string[]> All(string kind, int parts) => lines.Where(line => line[0] == kind && line.Length >= parts);
        string own = All("own", 2).FirstOrDefault()?[1] ?? "";
        var logins = All("login", 5).Select(line => (Name: line[1], Uid: int.Parse(line[2], CultureInfo.InvariantCulture), Password: Enum.Parse<PasswordState>(line[3], true), Shell: line[4])).ToList();
        // Linux names its login itself, otherwise the number in the list of Windows counts.
        if (logins.All(login => login.Name != own)) own = logins.FirstOrDefault(login => login.Uid == uid).Name ?? "";
        return new Access(
            [.. logins.Select(login =>
            {
                string[] may = [.. All("may", 3).Where(line => line[1] == login.Name).Select(line => string.Join('\t', line[2..]))];
                var rules = may.SkipWhile(line => !line.Contains(" may run the following")).Skip(1).Select(line => line.Trim()).Where(line => line.Length > 0).ToArray();
                bool neverAsks = login.Uid == 0 || may.TakeWhile(line => !line.Contains(" may run the following")).Any(line => line.Contains("!authenticate"));
                return new Login(login.Name, login.Uid, login.Name == own, login.Uid == 0 ? AdminRight.Free : Right(rules, neverAsks), login.Password, login.Shell, rules);
            })],
            [.. All("rule", 3).Select(line => new AdminRule(line[1], string.Join('\t', line[2..]).Trim()))],
            [
                .. All("opens", 4).Select(line => Key(line[1], line[2], true, string.Join('\t', line[3..]))),
                .. All("private", 6).Select(line => Key(line[1], line[2], false, string.Join('\t', line[5..])) with { IsLocked = line[3] == "locked", Changed = DateTimeOffset.FromUnixTimeSeconds(long.Parse(line[4], CultureInfo.InvariantCulture)).UtcDateTime })
            ],
            All("server", 2).FirstOrDefault() is { } server ? server[1] == "on" : null,
            All("tool", 2).Any(line => line[1] == "passwd"));
    }

    /// <summary>The last rule that fits counts, as in sudo itself. A tag such as NOPASSWD holds until the next one in the same line.</summary>
    internal static AdminRight Right(IEnumerable<string> rules, bool neverAsks)
    {
        var right = AdminRight.No;
        foreach (string rule in rules)
        {
            if (SudoRule().Match(rule) is not { Success: true } parts) continue;
            bool isAdmin = parts.Groups["who"].Value.Split(':')[0].Split(',').Select(name => name.Trim()).Any(name => name is "ALL" or "root" or "#0"), asks = !neverAsks;
            foreach (string part in parts.Groups["what"].Value.Split(','))
            {
                string what = part.Trim();
                for (Match tag; (tag = SudoTag().Match(what)).Success; what = what[tag.Length..])
                    if (tag.Groups[1].Value is "PASSWD" or "NOPASSWD") asks = !neverAsks && tag.Groups[1].Value == "PASSWD";
                if (isAdmin && what == "ALL") right = asks ? AdminRight.Asks : AdminRight.Free;
                else if (isAdmin && what == "!ALL") right = AdminRight.No;
                else if (right == AdminRight.No && !what.StartsWith('!')) right = AdminRight.Some;
            }
        }
        return right;
    }

    /// <summary>One line of a public key: what it limits, its type, the key and a remark.</summary>
    private static SshKey Key(string login, string file, bool opensThis, string line)
    {
        if (PublicKey().Match(line) is not { Success: true } key) return new SshKey(login, file, opensThis, "", "", "", line);
        string print = "";
        try { print = "SHA256:" + Convert.ToBase64String(SHA256.HashData(Convert.FromBase64String(key.Groups["key"].Value))).TrimEnd('='); }
        catch (FormatException) { }
        return new SshKey(login, file, opensThis, key.Groups["type"].Value, print, key.Groups["comment"].Value.Trim(), line, Options: key.Groups["options"].Value.Trim());
    }

    [GeneratedRegex(@"^\((?<who>[^)]*)\)\s*(?<what>.+)$")] private static partial Regex SudoRule();
    [GeneratedRegex(@"^([A-Z_]+):\s*")] private static partial Regex SudoTag();
    [GeneratedRegex(@"^(?<options>.*?)(?<type>(?:ssh|ecdsa|sk)[a-z0-9@.-]*)[ \t]+(?<key>AAAA[A-Za-z0-9+/]+={0,2})(?<comment>.*)$")] private static partial Regex PublicKey();
}
