using System.Globalization;
using System.Text;

namespace WslManager;

/// <summary>When Linux asks for the passphrase of a key. Start: never, because Linux keeps it, encrypted. Window: in the first window after a start. Use: when Git or ssh first needs it. Each: every time. Elsewhere: ssh-install.sh of "wsl" opens it.</summary>
public enum KeyOpens { Each, Use, Window, Start, Elsewhere }

/// <summary>The public half of a key. Other: it belongs to another key. Broken: ssh can't read it.</summary>
public enum PublicHalf { There, Missing, Broken, Other }

/// <summary>A private key in ~/.ssh of a login, without anything secret.</summary>
/// <param name="IsLocked">It wants a passphrase.</param>
/// <param name="IsOpenToOthers">Others in this Linux can read it, so ssh refuses it.</param>
/// <param name="IsKept">Linux keeps its passphrase.</param>
/// <param name="HasTrouble">It should have been ready after the start, and the kept passphrase didn't open it.</param>
/// <param name="Public">Its public half as one line, for GitHub or a server.</param>
public sealed record KeyFile(string Name, string Type, int Bits, string Fingerprint, string Comment, bool IsLocked, PublicHalf Half, bool IsOpenToOthers, KeyOpens Opens, bool IsKept, bool HasTrouble, bool IsLoaded, string Public, DateTime Changed)
{
    public bool IsBroken => Half != PublicHalf.There || IsOpenToOthers;
}

/// <summary>A key that SSH Manager keeps in its vault. Only SSH Manager changes it.</summary>
public sealed record VaultKey(string Name, string Fingerprint, bool IsLoaded);

/// <summary>A name for ssh. Key and Through are empty when there is none. IsOwn: this app wrote it. The others stand in the settings of the person, or come from SSH Manager when IsManagers, and are only shown.</summary>
/// <param name="Said">What the last try said, as in <see cref="SshAnswer.Reason"/>, or "in". Empty before the first one and after a change.</param>
/// <param name="Trusted">Since when the person trusts its fingerprint. Null when this app doesn't know it.</param>
public sealed record SshServer(string Name, string Address, string Login, int Port, string Key, string Through, bool IsOwn = true, string Said = "", DateTime? Tested = null, DateTime? Trusted = null, bool IsManagers = false);

/// <summary>Local: something behind the server gets a port here. Remote: something here gets a port on the server. Socks: a browser goes through the server.</summary>
public enum TunnelKind { Local, Remote, Socks }

/// <summary>Tries: the connection broke and is made again.</summary>
public enum TunnelNow { Stopped, Tries, Runs }

/// <summary>A tunnel. Goal is ADDRESS:PORT, and empty for a browser. Number 0 is a new one.</summary>
public sealed record SshTunnel(int Number, string Name, TunnelKind Kind, string Server, int Port, string Goal, bool Starts, TunnelNow Now = TunnelNow.Stopped, DateTime? Since = null);

/// <summary>Another name, address and key for every project in a folder.</summary>
public sealed record FolderAccount(string Folder, string Name, string Address, string Key, bool Signs);

/// <summary>Everything about SSH for one login of a Linux. No passphrase and no private half is in it.</summary>
/// <param name="ManagerSigns">SSH Manager signs every commit, and that counts more than what is set here.</param>
/// <param name="Login">Whose keys these are.</param>
/// <param name="Logins">The people of this Linux. Each one has keys of their own.</param>
public sealed record Ssh(string Login, IReadOnlyList<string> Logins, bool IsThere, bool CanKeep, bool HasGit, bool HasSystemd, bool HasManager, bool ManagerSigns, string Home, IReadOnlyList<KeyFile> Keys, IReadOnlyList<VaultKey> Vault, IReadOnlyList<SshServer> Servers, IReadOnlyList<SshTunnel> Tunnels, IReadOnlyList<FolderAccount> Accounts);

/// <summary>What came of a try. Reason is empty when it went well, otherwise one of: unknown, changed, refused, no-name, closed, silent, key-broken, port-busy, other.</summary>
/// <param name="Words">What ssh or Git said.</param>
/// <param name="Account">Whom a Git site sees.</param>
public sealed record SshAnswer(string Reason, string Words = "", string Account = "") { public bool IsGood => Reason.Length == 0; }

/// <summary>The identity that a server shows, and the one that is known. Known is empty at the first time.</summary>
public sealed record ServerIdentity(string Shows, string Kind, string Known, SshAnswer Answer);

/// <summary>A private key outside of this Linux, in a folder of Windows. Without its public half an old one shows no fingerprint.</summary>
public sealed record KeyOutside(string File, string Type, int Bits, string Fingerprint, bool IsLocked, bool HasPublic);

/// <summary>What Git knows about a login. Key is the name of the file in ~/.ssh, or what the person wrote when it lies elsewhere.</summary>
public sealed record GitAbout(string Name, string Address, bool Signs, string Key, IReadOnlyList<GitProject> Projects);

/// <summary>A project and where it is pushed to.</summary>
public sealed record GitProject(string Folder, string Address)
{
    /// <summary>The same project over SSH. Empty when it uses SSH already or the address is no web address.</summary>
    public string OverSsh => Uri.TryCreate(Address, UriKind.Absolute, out var web) && web.Scheme == "https" && web.AbsolutePath.Trim('/').Length > 0 ? $"git@{web.Host}:{web.AbsolutePath.Trim('/')}{(web.AbsolutePath.EndsWith(".git", StringComparison.Ordinal) ? "" : ".git")}" : "";
    public string Host => Uri.TryCreate(Address, UriKind.Absolute, out var web) ? web.Host : Address.IndexOf('@') is var at && Address.IndexOf(':') is > 0 and var end && end > at ? Address[(at + 1)..end] : "";
}

/// <summary>Who is signed in with GitHub CLI, and which keys GitHub knows. Account is null without GitHub CLI and empty when nobody is signed in. A list is null when GitHub did not answer.</summary>
public sealed record GitHubKeys(string? Account, IReadOnlyList<string>? Access, IReadOnlyList<string>? Signing)
{
    /// <summary>The same key, whatever stands behind it as a comment.</summary>
    public static bool Has(IReadOnlyList<string>? list, string key) => list?.Any(one => Body(one) == Body(key)) == true;
    private static string Body(string key) => string.Join(' ', key.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2));
}

public sealed partial class Engine
{
    /// <summary>
    /// The fingerprints that these sites publish, so that nobody has to compare them. Read on 2 January 2027: docs.github.com and api.github.com/meta, docs.gitlab.com/user/gitlab_com, support.atlassian.com with bitbucket.org/site/ssh, docs.codeberg.org/security/ssh-fingerprint.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> GitSites = new Dictionary<string, IReadOnlyList<string>>
    {
        ["github.com"] = ["SHA256:+DiY3wvvV6TuJJhbpZisF/zLDA0zPMSvHdkr4UvCOqU", "SHA256:p2QAMXNIC1TJYWeIOttrVc98/R1BUFWu3/LiyKgUfQM", "SHA256:uNiVztksCsDhcc0u9e8BujQXVUpKZIDTMczCvj3tD2s"],
        ["gitlab.com"] = ["SHA256:eUXGGm1YGsMAS7vkcx6JOJdOGHPem5gQp4taiCfCLB8", "SHA256:HbW3g8zUjNSksFbqTiUWPWg2Bq1x8xdGUrliXFzSnUw", "SHA256:ROQFvPThGrW4RuWLoL9tq9I9zJ42fK4XywyRtbOz/EQ", "SHA256:GPQejtZppT30ZIAkUg/zDhPJ8CDF7Zrn7bBE0EJO+co"],
        ["bitbucket.org"] = ["SHA256:ybgmFkzwOSotHTHLJgHO0QN8L0xErw6vd0VhFA9m3SM", "SHA256:FC73VB6C4OQLSCrjEayhMp9UMxS97caD/Yyi2bhW/J0", "SHA256:46OSHA1Rmj8E8ERTC6xkNcmGOw9oFxYr0WF6zWW8l1E"],
        ["codeberg.org"] = ["SHA256:mIlxA9k46MmM6qdJOdMnAQpzGxF4WIVVL+fj+wZbw0g", "SHA256:T9FYDEHELhVkulEKKwge5aVhVTbqCW0MIRwAfpARs/E", "SHA256:6QQmYi4ppFS4/+zSZ5S4IU+4sa6rwvQ4PbhCtPEBekQ", "SHA256:3PFfeqF2HP1uaeJWdpcWMMRLsNy4TtcU0sdOZuJVgVo"]
    };

    /// <summary>Everything about SSH for a login. It only reads, but a Linux that is stopped starts for it.</summary>
    /// <param name="login">Empty asks for the usual login of this Linux.</param>
    public async Task<Ssh> Ssh(Target linux, string login, CancellationToken stop = default) => ReadSsh(await Keys(linux, login, ["look"], stop).ConfigureAwait(false));

    /// <summary>Create a key. OpenSSH comes into Linux first when it is missing.</summary>
    /// <param name="kind">ed25519, rsa or ecdsa.</param>
    public async Task MakeKey(Target linux, string login, string kind, int bits, string file, string comment, KeyOpens opens, string passphrase, CancellationToken stop = default)
    {
        if ((kind, bits) is not (("ed25519", 256) or ("rsa", 3072 or 4096) or ("ecdsa", 256 or 384 or 521))) throw new ArgumentOutOfRangeException(nameof(kind));
        await Ready(linux, login, opens == KeyOpens.Start, stop).ConfigureAwait(false);
        await Keys(linux, login, ["make", kind, Number(bits), file, comment, Word(opens)], stop, secret: passphrase).ConfigureAwait(false);
    }

    /// <summary>Copy a private key into Linux. Its public half is made from it. The original stays.</summary>
    public async Task BringKey(Target linux, string login, string file, ReadOnlyMemory<byte> key, KeyOpens opens, string passphrase, CancellationToken stop = default)
    {
        if (key.Length is 0 or > 64 * 1024) throw new Problem(Problem.SshRefused, "", ("reason", "not-a-key"), ("name", linux.Name));
        await Ready(linux, login, opens == KeyOpens.Start, stop).ConfigureAwait(false);
        await Keys(linux, login, ["take", file, Word(opens)], stop, secret: passphrase, bytes: Convert.ToBase64String(key.Span)).ConfigureAwait(false);
    }

    /// <summary>Copy a key from another Linux. It passes through the memory of this program and is written nowhere else.</summary>
    public async Task BringKey(Target linux, string login, string file, Target from, string fromLogin, string fromFile, KeyOpens opens, string passphrase, CancellationToken stop = default)
    {
        string said = await Keys(from, fromLogin, ["give", fromFile], stop).ConfigureAwait(false);
        byte[] key = Convert.FromBase64String(Lines(said, "bytes", 2).First()[1]);
        try { await BringKey(linux, login, file, key, opens, passphrase, stop).ConfigureAwait(false); }
        finally { Array.Clear(key); }
    }

    /// <summary>Copy a private key from a file of Windows.</summary>
    public async Task BringKey(Target linux, string login, string file, string from, KeyOpens opens, string passphrase, CancellationToken stop = default)
    {
        var about = new FileInfo(from);
        if (!about.Exists || about.Length is 0 or > 64 * 1024) throw new Problem(Problem.SshRefused, "", ("reason", "not-a-key"), ("name", linux.Name));
        byte[] key = await File.ReadAllBytesAsync(from, stop).ConfigureAwait(false);
        try { await BringKey(linux, login, file, key, opens, passphrase, stop).ConfigureAwait(false); }
        finally { Array.Clear(key); }
    }

    /// <summary>The private keys in a folder of Windows. It only reads, and keeps nothing of them.</summary>
    public static IReadOnlyList<KeyOutside> KeysIn(string folder)
    {
        try { return [.. new DirectoryInfo(folder).EnumerateFiles().Where(file => file.Length is > 0 and <= 64 * 1024 && file.Extension != ".pub").OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase).Select(file => KeyIn(file.FullName)).OfType<KeyOutside>()]; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>What a file says about the key in it. Null when it holds none.</summary>
    public static KeyOutside? KeyIn(string file)
    {
        string[] lines;
        try { if (new FileInfo(file).Length > 64 * 1024) return null; lines = File.ReadAllLines(file); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
        if (lines.Length < 3 || !lines[0].StartsWith("-----BEGIN ", StringComparison.Ordinal) || !lines[0].EndsWith("PRIVATE KEY-----", StringComparison.Ordinal)) return null;
        bool isLocked = lines[0].Contains("ENCRYPTED") || lines.Take(4).Any(line => line.Contains("ENCRYPTED")), hasPublic = false;
        byte[]? half = null;
        try
        {
            // An OpenSSH key says in the open how it is locked, and then its public half.
            if (lines[0].Contains("OPENSSH"))
            {
                byte[] all = Convert.FromBase64String(string.Concat(lines.Skip(1).TakeWhile(line => !line.StartsWith('-')).Select(line => line.Trim())));
                int at = 15;
                byte[] Next() { int length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(all.AsSpan(at)); byte[] part = all.AsSpan(at + 4, length).ToArray(); at += 4 + length; return part; }
                isLocked = Encoding.ASCII.GetString(Next()) != "none"; Next(); Next(); at += 4; half = Next();
                Array.Clear(all);
            }
            if (File.Exists(file + ".pub") && File.ReadAllText(file + ".pub").Split(' ') is { Length: > 1 } words) { byte[] beside = Convert.FromBase64String(words[1].Trim()); hasPublic = half is null || beside.AsSpan().SequenceEqual(half); half ??= beside; }
        }
        catch (Exception error) when (error is FormatException or ArgumentException or IOException or UnauthorizedAccessException) { }
        var (type, bits) = half is null ? ("", 0) : KindOf(half);
        return new(file, type, bits, half is null ? "" : "SHA256:" + Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(half)).TrimEnd('='), isLocked, hasPublic);
    }

    private static (string Type, int Bits) KindOf(byte[] half)
    {
        int at = 0;
        ReadOnlySpan<byte> Next() { int length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(half.AsSpan(at)); var part = half.AsSpan(at + 4, length); at += 4 + length; return part; }
        string name = Encoding.ASCII.GetString(Next());
        if (name.StartsWith("ecdsa-sha2-nistp", StringComparison.Ordinal)) return ("ECDSA", int.TryParse(name[16..], CultureInfo.InvariantCulture, out int size) ? size : 0);
        if (name != "ssh-rsa") return (name.Replace("ssh-", "").ToUpperInvariant(), name == "ssh-ed25519" ? 256 : 0);
        Next();
        var number = Next().TrimStart((byte)0);
        return ("RSA", number.Length * 8 - System.Numerics.BitOperations.LeadingZeroCount((uint)number[0]) + 24);
    }

    /// <summary>Make the public half again and let only the login read the private one. The private half stays as it is.</summary>
    public Task RepairKey(Target linux, string login, string file, string passphrase, CancellationToken stop = default) => Keys(linux, login, ["repair", file], stop, secret: passphrase);

    /// <summary>Rename a key. The servers, folders and signatures that use it follow.</summary>
    public Task RenameKey(Target linux, string login, string file, string name, CancellationToken stop = default) => Keys(linux, login, ["name", file, name], stop);

    /// <summary>Delete both halves for good.</summary>
    public Task RemoveKey(Target linux, string login, string file, CancellationToken stop = default) => Keys(linux, login, ["remove", file], stop);

    /// <summary>Choose when Linux asks for the passphrase. Every way but Start also forgets a kept one.</summary>
    public async Task SetOpens(Target linux, string login, string file, KeyOpens opens, string passphrase = "", CancellationToken stop = default)
    {
        await Ready(linux, login, opens == KeyOpens.Start, stop).ConfigureAwait(false);
        await Keys(linux, login, ["opens", file, Word(opens)], stop, secret: passphrase).ConfigureAwait(false);
    }

    /// <summary>Change the passphrase of a key. A kept one changes with it.</summary>
    public Task ChangePassphrase(Target linux, string login, string file, string now, string next, CancellationToken stop = default) => Keys(linux, login, ["change", file], stop, secret: now, fresh: next);

    /// <summary>Open a key until this Linux stops. Without a passphrase the kept one counts.</summary>
    public Task LoadKey(Target linux, string login, string file, string passphrase = "", CancellationToken stop = default) => Keys(linux, login, ["load", file], stop, secret: passphrase);
    public Task UnloadKey(Target linux, string login, string file, CancellationToken stop = default) => Keys(linux, login, ["unload", file], stop);
    public Task UnloadKeys(Target linux, string login, CancellationToken stop = default) => Keys(linux, login, ["unload-all"], stop);

    // ---- Servers

    /// <summary>Save a name for ssh. It sends nothing.</summary>
    /// <param name="before">The name that it had. Empty for a new one.</param>
    public async Task SaveServer(Target linux, string login, SshServer server, string before = "", CancellationToken stop = default)
    {
        await Ready(linux, login, false, stop).ConfigureAwait(false);
        await Keys(linux, login, ["server", server.Name, server.Address, Or(server.Login), Number(server.Port), Or(server.Key), Or(server.Through), Or(before)], stop).ConfigureAwait(false);
    }
    public Task RemoveServer(Target linux, string login, string name, CancellationToken stop = default) => Keys(linux, login, ["server-away", name], stop);

    /// <summary>Ask a server who it is. Neither a key nor a password goes there.</summary>
    public async Task<ServerIdentity> Identity(Target linux, string login, string name, CancellationToken stop = default)
    {
        string said = await Keys(linux, login, ["identity", name], stop).ConfigureAwait(false);
        var shows = Lines(said, "shows", 3).FirstOrDefault();
        return new(shows?[1] ?? "", shows?[2].Trim('(', ')') ?? "", Lines(said, "known", 3).FirstOrDefault()?[1] ?? "", Answered(said));
    }

    /// <summary>Trust the server with exactly this fingerprint from now on. When it shows another one at this moment, nothing is done.</summary>
    public async Task<SshAnswer> Trust(Target linux, string login, string name, string fingerprint, CancellationToken stop = default) => Answered(await Keys(linux, login, ["trust", name, fingerprint], stop).ConfigureAwait(false));

    /// <summary>Whether a server lets this login in with its key. A Git site also says whom it sees.</summary>
    public async Task<SshAnswer> TestServer(Target linux, string login, string name, bool isGit = false, CancellationToken stop = default) => Answered(await Keys(linux, login, isGit ? ["test", name, "git"] : ["test", name], stop).ConfigureAwait(false));

    /// <summary>The same as <see cref="Identity"/> and <see cref="Trust"/> in one, for a site whose fingerprints are published. Another one is never trusted.</summary>
    /// <returns>Good when the site is known now. "changed" when it shows a fingerprint that it does not publish.</returns>
    public async Task<SshAnswer> TrustSite(Target linux, string login, string site, CancellationToken stop = default)
    {
        var shows = await Identity(linux, login, site, stop).ConfigureAwait(false);
        if (shows.Shows.Length == 0) return shows.Answer;
        if (!GitSites[site].Contains(shows.Shows)) return new("changed", shows.Shows);
        return shows.Known == shows.Shows ? new("") : await Trust(linux, login, site, shows.Shows, stop).ConfigureAwait(false);
    }

    /// <summary>Put the public half of its key on a server, in a window of Linux. There the person types the password of the server, which the engine never sees.</summary>
    /// <returns>Whether the key lets us in now.</returns>
    public async Task<SshAnswer> PutKey(Target linux, string login, SshServer server, CancellationToken stop = default)
    {
        NotBusy(Known(linux).Id.ToString(), linux.Name);
        var ssh = await Ssh(linux, login, stop).ConfigureAwait(false);
        await Wsl.Type(linux.Id, login, ["ssh-copy-id", "-i", $"{ssh.Home}/.ssh/{server.Key}.pub", server.Name], stop).ConfigureAwait(false);
        return await TestServer(linux, login, server.Name, stop: stop).ConfigureAwait(false);
    }

    /// <summary>Open a window of Linux with this server in it.</summary>
    public async Task OpenServer(Target linux, string login, string name, CancellationToken stop = default)
    {
        NotBusy(Known(linux).Id.ToString(), linux.Name);
        await Ssh(linux, login, stop).ConfigureAwait(false);
        await Wsl.Type(linux.Id, login, ["ssh", "--", name], stop).ConfigureAwait(false);
    }

    // ---- Tunnels

    /// <summary>Save a tunnel. One that runs stops for it.</summary>
    /// <returns>Its number.</returns>
    public async Task<int> SaveTunnel(Target linux, string login, SshTunnel tunnel, CancellationToken stop = default)
    {
        await Ready(linux, login, tunnel.Starts, stop).ConfigureAwait(false);
        int number = tunnel.Number > 0 ? tunnel.Number : (await Ssh(linux, login, stop).ConfigureAwait(false)).Tunnels.Select(one => one.Number).DefaultIfEmpty().Max() + 1;
        await Keys(linux, login, ["tunnel", Number(number), tunnel.Name, tunnel.Kind.ToString().ToLowerInvariant(), tunnel.Server, Number(tunnel.Port), Or(tunnel.Goal), tunnel.Starts ? "on" : "off"], stop).ConfigureAwait(false);
        return number;
    }

    /// <summary>Start a tunnel. Linux goes on while it runs, also after the window is closed.</summary>
    public async Task<SshAnswer> StartTunnel(Target linux, string login, int number, CancellationToken stop = default)
    {
        var answer = Answered(await Keys(linux, login, ["tunnel-start", Number(number)], stop).ConfigureAwait(false));
        if (answer.IsGood) await Hold(Known(linux), stop).ConfigureAwait(false);
        return answer;
    }
    public Task StopTunnel(Target linux, string login, int number, CancellationToken stop = default) => Keys(linux, login, ["tunnel-stop", Number(number)], stop);
    public Task RemoveTunnel(Target linux, string login, int number, CancellationToken stop = default) => Keys(linux, login, ["tunnel-away", Number(number)], stop);

    // ---- Git

    /// <summary>Sign every commit of a login with a key, or only the ones where the person asks for it.</summary>
    public Task SignWith(Target linux, string login, string file, bool always, CancellationToken stop = default) => Keys(linux, login, ["sign", file, always ? "on" : "off"], stop);

    /// <summary>Make a signed commit in an empty folder, check it as others would, and delete the folder.</summary>
    /// <param name="folder">Where the folder is made, for the account of a folder.</param>
    public async Task<SshAnswer> TrySigning(Target linux, string login, string folder = "", CancellationToken stop = default) => Answered(await Keys(linux, login, folder.Length > 0 ? ["sign-try", folder] : ["sign-try"], stop).ConfigureAwait(false));

    public Task SaveAccount(Target linux, string login, FolderAccount account, CancellationToken stop = default) => Keys(linux, login, ["account", account.Folder, account.Name, account.Address, account.Key, account.Signs ? "on" : "off"], stop);
    public Task RemoveAccount(Target linux, string login, string folder, CancellationToken stop = default) => Keys(linux, login, ["account-away", folder], stop);

    /// <summary>Lead a project to another address. When nobody lets it in there, the old one comes back.</summary>
    public async Task<SshAnswer> LeadProject(Target linux, string login, string folder, string address, CancellationToken stop = default) => Answered(await Keys(linux, login, ["project", folder, address], stop).ConfigureAwait(false));

    /// <summary>Whether a push from this project would be taken. Nothing is sent.</summary>
    public async Task<SshAnswer> TryPush(Target linux, string login, string folder, CancellationToken stop = default) => Answered(await Keys(linux, login, ["push-try", folder], stop).ConfigureAwait(false));

    /// <summary>Name, address, signature and projects of a login.</summary>
    /// <param name="folder">Where to look for projects. Empty looks at home.</param>
    public async Task<GitAbout> GitOf(Target linux, string login, string folder = "", CancellationToken stop = default)
    {
        string said = await Keys(linux, login, folder.Length > 0 ? ["git", folder] : ["git"], stop).ConfigureAwait(false);
        string Is(string word) => Lines(said, "is", 3).FirstOrDefault(line => line[1] == word)?[2] ?? "";
        string key = Is("key");
        int at = key.LastIndexOf("/.ssh/", StringComparison.Ordinal);
        return new(Is("name"), Is("mail"), Is("signs") == "true", Is("format") != "ssh" ? key : at >= 0 && key[(at + 6)..] is var name && !name.Contains('/') ? name.EndsWith(".pub", StringComparison.Ordinal) ? name[..^4] : name : key,
            [.. Lines(said, "project", 3).Select(line => new GitProject(line[1], line[2])).OrderBy(one => one.Folder, StringComparer.OrdinalIgnoreCase)]);
    }

    /// <summary>The name and the address in every commit of a login.</summary>
    public Task NameAuthor(Target linux, string login, string name, string address, CancellationToken stop = default)
    {
        (name, address) = (name.Trim(), address.Trim());
        if (name.Length == 0 || name.Any(char.IsControl) || name.IndexOfAny(['<', '>']) >= 0) throw new Problem(Problem.NameWrong, "", ("name", name));
        if (!Address().IsMatch(address)) throw new Problem(Problem.NameWrong, "", ("address", address));
        return Keys(linux, login, ["who", name, address], stop);
    }

    /// <summary>What GitHub knows of this login. It asks GitHub.</summary>
    public async Task<GitHubKeys> GitHub(Target linux, string login, CancellationToken stop = default)
    {
        string said;
        try { said = await Keys(linux, login, ["github"], stop).ConfigureAwait(false); }
        catch (Problem problem) when (problem.Code == Problem.SshRefused && problem.Facts["reason"] == "needs-gh") { return new(null, null, null); }
        IReadOnlyList<string>? List(string word) => said.Split('\n').Contains("knows-" + word) ? [.. Lines(said, word, 2).Select(line => line[1])] : null;
        return new(Lines(said, "sees", 2).FirstOrDefault()?[1] ?? "", List("access"), List("sign"));
    }

    /// <summary>Tell GitHub the public half of a key. When GitHub CLI may not do that yet, a window of Linux opens in which the person allows it.</summary>
    public async Task RegisterAtGitHub(Target linux, string login, string file, string title, bool forSigning, CancellationToken stop = default)
    {
        string[] words = ["register", file, title, forSigning ? "signing" : "authentication"];
        try { await Keys(linux, login, words, stop).ConfigureAwait(false); }
        catch (Problem problem) when (problem.Code == Problem.SshRefused && problem.Facts["reason"] == "needs-right")
        {
            if (!await Wsl.Type(linux.Id, login, ["env", "GH_BROWSER=/mnt/c/Windows/explorer.exe", "gh", "auth", "refresh", "--hostname", "github.com", "--scopes", "admin:public_key,admin:ssh_signing_key"], stop).ConfigureAwait(false)) throw;
            await Keys(linux, login, words, stop).ConfigureAwait(false);
        }
    }

    /// <summary>Sign a login in to GitHub in a window of Linux, with the right to add keys. The person types the code there, and the engine sees neither it nor the page.</summary>
    public async Task<bool> SignInToGitHub(Target linux, string login, CancellationToken stop = default)
    {
        NotBusy(Known(linux).Id.ToString(), linux.Name);
        return await Wsl.Type(linux.Id, login, ["env", "GH_BROWSER=/mnt/c/Windows/explorer.exe", "gh", "auth", "login", "--hostname", "github.com", "--git-protocol", "ssh", "--skip-ssh-key", "--scopes", "admin:public_key,admin:ssh_signing_key", "--web"], stop).ConfigureAwait(false)
            && (await GitHub(linux, login, stop).ConfigureAwait(false)).Account is { Length: > 0 };
    }

    // ---- How it is said

    private static string Or(string value) => value.Length > 0 ? value : "-";
    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Word(KeyOpens opens) => opens switch { KeyOpens.Each => "each", KeyOpens.Use => "use", KeyOpens.Window => "window", KeyOpens.Start => "start", _ => throw new ArgumentOutOfRangeException(nameof(opens)) };

    /// <summary>The programs, and the right of this login to services that begin with Linux.</summary>
    private async Task Ready(Target linux, string login, bool stays, CancellationToken stop)
    {
        var now = await Ssh(linux, login, stop).ConfigureAwait(false);
        if (!now.IsThere || !now.CanKeep) Refused(linux, await Short(linux, "root", Script("ssh-root.sh"), [login, "get"], stop).ConfigureAwait(false));
        if (stays && now.HasSystemd) await Short(linux, "root", Script("ssh-root.sh"), [login, "stay"], stop).ConfigureAwait(false);
    }

    /// <summary>
    /// What is secret goes into the text of the script, which Linux reads as its input. A value would stand in the list of running programs, where every program can read it.
    /// </summary>
    internal static string SshScript(string secret, string fresh, string bytes)
    {
        foreach (string one in (string[])[secret, fresh]) if (one.AsSpan().IndexOfAny('\n', '\r', '\0') >= 0) throw new Problem(Problem.SshRefused, "", ("reason", "wrong-words"));
        static string Quoted(string value) => "'" + value.Replace("'", "'\\''") + "'";
        return new StringBuilder().Append("secret=").Append(Quoted(secret)).Append("\nfresh=").Append(Quoted(fresh)).Append("\nbytes=").Append(Quoted(bytes)).Append("\nrun_text=").Append(Quoted(Text("ssh-run.sh"))).Append('\n').Append(Script("ssh.sh")).ToString();
    }

    private async Task<string> Keys(Target linux, string login, IReadOnlyList<string> values, CancellationToken stop, string secret = "", string fresh = "", string bytes = "")
    {
        if (login.Length > 0 || values is not ["look"]) CheckLogin(login);
        if (values.Any(value => value.Any(char.IsControl))) throw new Problem(Problem.SshRefused, "", ("reason", "wrong-words"), ("name", linux.Name));
        string said = await Short(linux, login, SshScript(secret, fresh, bytes), values, stop).ConfigureAwait(false);
        Refused(linux, said);
        return said;
    }

    /// <summary>A "no" of the script is a problem. Where a server or Git said it, it is an answer and no problem.</summary>
    private static void Refused(Target linux, string said)
    {
        string[] lines = said.Split('\n');
        if (!lines.Contains("ready")) throw new Problem(Problem.LinuxFailed, said);
        if (lines.Any(line => line.StartsWith("said\t", StringComparison.Ordinal))) return;
        if (lines.FirstOrDefault(line => line.StartsWith("no ", StringComparison.Ordinal)) is { } no)
            throw new Problem(Problem.SshRefused, "", [("reason", no[3..].Trim()), ("name", linux.Name), .. Lines(said, "same", 2).Select(line => ("same", line[1]))]);
    }

    private static IEnumerable<string[]> Lines(string said, string kind, int parts) => said.Split('\n').Select(line => line.Split('\t')).Where(line => line[0] == kind && line.Length >= parts);

    private static SshAnswer Answered(string said)
    {
        string reason = Lines(said, "said", 2).FirstOrDefault()?[1] ?? "";
        return new(reason == "in" ? "" : reason, string.Join('\n', Lines(said, "ssh", 2).Select(line => line[1])).Trim(), Lines(said, "sees", 2).FirstOrDefault()?[1] ?? "");
    }

    internal static Ssh ReadSsh(string said)
    {
        bool Has(string word) => said.Split('\n').Contains(word);
        static string None(string value) => value == "-" ? "" : value;
        static DateTime? Time(string seconds) => long.TryParse(seconds, CultureInfo.InvariantCulture, out long count) ? DateTimeOffset.FromUnixTimeSeconds(count).UtcDateTime : null;
        static int Whole(string value) => int.TryParse(value, CultureInfo.InvariantCulture, out int number) ? number : 0;
        var loaded = Lines(said, "loaded", 2).Select(line => line[1]).ToHashSet();
        var halves = Lines(said, "public", 3).ToDictionary(line => line[1], line => line[2]);
        var keys = Lines(said, "key", 10).Select(line =>
        {
            // "256 SHA256:… a comment (ED25519)". It is empty when nobody can read the key without its passphrase.
            string[] about = line[9].Split(' ', 3);
            string rest = about.Length > 2 ? about[2] : "", type = rest.EndsWith(')') && rest.LastIndexOf('(') is >= 0 and var at ? rest[(at + 1)..^1] : "", print = about.Length > 1 ? about[1] : "";
            return new KeyFile(line[1], type, Whole(about[0]), print, type.Length > 0 ? rest[..^(type.Length + 2)].Trim() is var comment && comment != "no comment" ? comment : "" : rest,
                line[2] == "locked", Enum.Parse<PublicHalf>(line[3], true), line[4] == "wide", line[5] == "autoadd" ? KeyOpens.Elsewhere : Enum.Parse<KeyOpens>(line[5], true), line[6] == "yes", line[7] == "yes", print.Length > 0 && loaded.Contains(print), halves.GetValueOrDefault(line[1], ""), Time(line[8]) ?? default);
        });
        var tested = Lines(said, "tested", 4).ToDictionary(line => line[1]);
        var trusted = Lines(said, "trusted", 4).ToDictionary(line => line[1]);
        SshServer Known(SshServer one) => one with { Said = tested.GetValueOrDefault(one.Name)?[2] ?? "", Tested = Time(tested.GetValueOrDefault(one.Name)?[3] ?? ""), Trusted = Time(trusted.GetValueOrDefault(one.Name)?[3] ?? "") };
        return new(Lines(said, "me", 2).FirstOrDefault()?[1] ?? "", [.. Lines(said, "login", 2).Select(line => line[1])], Lines(said, "ssh", 2).Any(), Has("openssl"), Has("git"), Has("systemd"), Has("ssh-manager"), Has("manager-signs"), Lines(said, "home", 2).FirstOrDefault()?[1] ?? "",
            [.. keys.OrderBy(key => key.Name, StringComparer.OrdinalIgnoreCase)],
            [.. Lines(said, "foreign", 3).Select(line => new VaultKey(line[2], line[1], loaded.Contains(line[1])))],
            [.. Lines(said, "server", 7).Select(line => Known(new(line[1], line[2], None(line[3]), Whole(line[4]), None(line[5]), None(line[6])))), .. Lines(said, "own", 7).Select(line => Known(new(line[1], line[2], line[3], Whole(line[4]), line[5], None(line[6]), false))),
                .. Lines(said, "managers", 7).Select(line => Known(new(line[1], line[2], line[3], Whole(line[4]), line[5], None(line[6]), false, IsManagers: true)))],
            [.. Lines(said, "tunnel", 9).Select(line => new SshTunnel(Whole(line[1]), line[2], Enum.Parse<TunnelKind>(line[3], true), line[4], Whole(line[5]), None(line[6]), line[7] == "on", Enum.Parse<TunnelNow>(line[8], true), Time(line.ElementAtOrDefault(9) ?? "")))],
            [.. Lines(said, "account", 6).Select(line => new FolderAccount(line[1], line[2], line[3], line[4], line[5] == "on"))]);
    }
}
