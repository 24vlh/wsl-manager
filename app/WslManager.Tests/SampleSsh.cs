using System.Threading;
using Jsy.Desktop;
using WslManager.App;

namespace WslManager.App.Tests;

public sealed partial class SampleManager
{
    private readonly Dictionary<string, SampleSsh> sshs = [];
    /// <summary>SSH of one login of a Linux. Only Shop has keys from the start.</summary>
    public SampleSsh SshOf(string linux, string login = "maria")
    {
        if (!sshs.TryGetValue(linux + "/" + login, out var one)) sshs[linux + "/" + login] = one = new SampleSsh(this, linux, login, linux == "Shop" && login == "maria");
        return one;
    }
    public ISsh Ssh(Target linux, string login = "") => SshOf(linux.Name, login.Length > 0 ? login : "maria");

    public List<KeyOutside> InWindows { get; } = [new(Profile + @"\.ssh\id_rsa", "RSA", 4096, "SHA256:WinRsaExampleOnlyExampleOnlyExampleOnlyExa", true, true), new(Profile + @"\.ssh\github_2024", "ED25519", 256, "", true, false)];
    public Task<IReadOnlyList<KeyOutside>> KeysInWindows() => Task.FromResult<IReadOnlyList<KeyOutside>>(InWindows);
    public Task<KeyOutside?> KeyIn(string file) => Task.FromResult(file.EndsWith("notes.txt", StringComparison.Ordinal) ? null : new KeyOutside(file, "ED25519", 256, "SHA256:FileExampleOnlyExampleOnlyExampleOnlyExam", false, true));
    public bool HasSshManager = true;
    public bool OpenSshManager() { Done.Add("open SSH Manager"); return HasSshManager; }
    internal Task Woken(string linux) => Task.Run(() => Change(all.First(row => row.Name == linux).Target, row => row.Now == RowNow.Ready ? row with { Now = RowNow.Running } : row));
}

/// <summary>SSH of an invented login. It keeps what it is told, so a check sees what becomes of an order.</summary>
public sealed class SampleSsh : ISsh
{
    public const string Print = "SHA256:Qm3fV0x8sT1uYk6ZrWn2bC5dE7gH9jKpLqMvNwXy4Zk", Other = "SHA256:t7RkB2mXcQ9eJv4HsUa6LwPzN1oYfD3gTiE8rKxV5Wc", Passphrase = "correct horse";
    private const string Body = "AAAAC3NzaC1lZDI1NTE5AAAAIExampleOnlyExampleOnlyExampleOnly";
    private static readonly DateTime today = Lang.Now.Date;
    private readonly SampleManager manager;
    private readonly string linux;

    public Ssh Now { get; set; }
    public GitAbout About { get; set; } = new("", "", false, "", []);
    public GitHubKeys Hub { get; set; } = new("", null, null);
    /// <summary>What a server says, by its name. Without an entry it lets everybody in.</summary>
    public Dictionary<string, string> Says { get; } = [];
    public string Shows { get; set; } = Print;
    /// <summary>The next order ends with this reason.</summary>
    public string Refuses { get; set; } = "";

    public SampleSsh(SampleManager manager, string linux, string login, bool isFull)
    {
        (this.manager, this.linux) = (manager, linux);
        string[] people = linux == "Shop" ? ["maria", "deploy"] : ["maria"];
        Now = new(login, people, isFull, isFull, true, true, false, false, SampleManager.Home[..^5] + login, [], [], [], [], []);
        if (!isFull) return;
        KeyFile Key(string name, string type, int bits, KeyOpens opens, bool isLoaded, string end) => new(name, type, bits, "SHA256:" + (name + "ExampleOnlyExampleOnlyExampleOnlyExampleOnly")[..43].Replace('_', 'x').Replace('-', 'x'), "maria@shop", true, PublicHalf.There, false, opens, opens == KeyOpens.Start, false, isLoaded, $"ssh-{type.ToLowerInvariant()} {Body}{end} maria@shop", today.AddDays(-30));
        Now = Now with
        {
            Keys = [Key("deploy", "RSA", 4096, KeyOpens.Each, false, "Dep"), Key("id_ed25519", "ED25519", 256, KeyOpens.Start, true, "Main"), Key("old_laptop", "RSA", 2048, KeyOpens.Each, false, "Old") with { Half = PublicHalf.Missing, IsOpenToOthers = true, Public = "" }, Key("work", "ED25519", 256, KeyOpens.Use, true, "Work")],
            Vault = [new("camera", "SHA256:CameraExampleOnlyExampleOnlyExampleOnlyExam", false)],
            Servers =
            [
                new("web-1", "203.0.113.10", "deploy", 22, "id_ed25519", "", true, "in", today.AddHours(7).AddMinutes(40), today.AddDays(-21).AddHours(9).AddMinutes(12)), new("web-2", "10.0.0.12", "deploy", 22, "id_ed25519", "web-1"),
                new("backup-box", "192.0.2.40", "maria", 22, "deploy", "", true, "refused", today.AddHours(7).AddMinutes(41), today.AddDays(-60).AddHours(18).AddMinutes(5)), new(SshPageSite, SshPageSite, "git", 22, "id_ed25519", "", true, "in", today.AddHours(7).AddMinutes(40), today.AddDays(-21).AddHours(9).AddMinutes(12))
            ],
            Tunnels = [new(1, "Shop database", TunnelKind.Local, "web-1", 5433, "db.internal:5432", true, TunnelNow.Runs, today.AddHours(7).AddMinutes(38)), new(2, "Show my site", TunnelKind.Remote, "web-1", 8080, "localhost:3000", false), new(3, "Browse through web-1", TunnelKind.Socks, "web-1", 1080, "", false)],
            Accounts = [new(SampleManager.Home + "/work", "Maria Pop", "maria@work.example", "work", true)]
        };
        About = new("Maria Pop", "maria@example.com", true, "id_ed25519", [new(SampleManager.Home + "/notes", "https://github.com/maria-pop/notes.git"), new(SampleManager.Home + "/projects/invoices", "git@github.com:maria-pop/invoices.git"), new(SampleManager.Home + "/projects/shop-website", "git@github.com:maria-pop/shop-website.git"), new(SampleManager.Home + "/work/planning", "git@github.com:maria-work/planning.git")]);
        Hub = new("maria-pop", [$"ssh-ed25519 {Body}Main"], []);
        Says["backup-box"] = "refused";
        Says["web-2"] = "unknown";
    }

    private const string SshPageSite = "github.com";
    private void Did(string what) => manager.Done.Add($"ssh {linux}: {what}");
    private Task Order(string what, Action then, string passphrase = "", string key = "")
    {
        if (Refuses.Length > 0) { string reason = Refuses; Refuses = ""; throw Fault(reason); }
        if (key.Length > 0 && Now.Keys.FirstOrDefault(one => one.Name == key) is { IsLocked: true, IsKept: false } && passphrase != Passphrase) throw Fault("passphrase-wrong");
        Did(what);
        then();
        return Task.CompletedTask;
    }
    private Problem Fault(string reason) => new(Problem.SshRefused, "", ("reason", reason), ("name", linux), ("same", "id_ed25519"));
    private void Key(string name, Func<KeyFile, KeyFile> change) => Now = Now with { Keys = [.. Now.Keys.Select(one => one.Name == name ? change(one) : one)] };
    private void Server(string name, Func<SshServer, SshServer> change) => Now = Now with { Servers = [.. Now.Servers.Select(one => one.Name == name ? change(one) : one)] };
    private void Tunnel(int number, Func<SshTunnel, SshTunnel> change) => Now = Now with { Tunnels = [.. Now.Tunnels.Select(one => one.Number == number ? change(one) : one)] };
    private void Comes(string name, string type, int bits, string comment, KeyOpens opens, bool isLocked) => Now = Now with { IsThere = true, CanKeep = true, Keys = [.. Now.Keys.Append(new(name, type.ToUpperInvariant(), bits, "SHA256:" + (name + "NewExampleOnlyExampleOnlyExampleOnlyExampleOnly")[..43], comment, isLocked, PublicHalf.There, false, opens, opens == KeyOpens.Start, false, isLocked, $"ssh-{type.ToLowerInvariant()} {Body}{name} {comment}", Lang.Now)).OrderBy(one => one.Name)] };

    public async Task<Ssh> Look(CancellationToken stop)
    {
        await manager.Woken(linux);
        return Now;
    }

    public Task MakeKey(string kind, int bits, string file, string comment, KeyOpens opens, string passphrase) => Order($"make {kind} {bits} {file} {comment} {opens}", () => Comes(file, kind, bits, comment, opens, passphrase.Length > 0));
    private static void Opens(bool isLocked, string passphrase, Func<Problem> fault) { if (isLocked && passphrase != Passphrase) throw fault(); }
    public Task BringKey(string file, string from, KeyOpens opens, string passphrase) { bool isLocked = opens != KeyOpens.Each; Opens(isLocked, passphrase, () => Fault("passphrase-wrong")); return Order($"bring {file} from {from}", () => Comes(file, "ed25519", 256, "", opens, isLocked)); }
    public Task BringKeyFrom(Target other, string login, string key, string file, KeyOpens opens, string passphrase) { bool isLocked = opens != KeyOpens.Each; Opens(isLocked, passphrase, () => Fault("passphrase-wrong")); return Order($"bring {file} from {other.Name}, {login}, {key}", () => Comes(file, "ed25519", 256, "", opens, isLocked)); }
    public Task RepairKey(string file, string passphrase) => Order("repair " + file, () => Key(file, one => one with { Half = PublicHalf.There, IsOpenToOthers = false, Public = "ssh-rsa AAAAOld maria@shop" }), passphrase, file);
    public Task RenameKey(string file, string name) => Order($"rename {file} {name}", () => { Key(file, one => one with { Name = name }); Now = Now with { Servers = [.. Now.Servers.Select(one => one.Key == file ? one with { Key = name } : one)], Accounts = [.. Now.Accounts.Select(one => one.Key == file ? one with { Key = name } : one)] }; if (About.Key == file) About = About with { Key = name }; });
    public Task RemoveKey(string file) => Order("remove " + file, () => Now = Now with { Keys = [.. Now.Keys.Where(one => one.Name != file)] });
    public Task SetOpens(string file, KeyOpens opens, string passphrase = "") => Order($"opens {file} {opens}", () => Key(file, one => one with { Opens = opens, IsKept = opens == KeyOpens.Start && one.IsLocked }), passphrase, opens == KeyOpens.Start ? file : "");
    public Task ChangePassphrase(string file, string now, string next) { if (Now.Keys.First(one => one.Name == file).IsLocked && now != Passphrase) throw Fault("passphrase-wrong"); return Order("change " + file, () => Key(file, one => one with { IsLocked = true })); }
    public Task LoadKey(string file, string passphrase = "") => Order("load " + file, () => Key(file, one => one with { IsLoaded = true }), passphrase, file);
    public Task UnloadKey(string file) => Order("unload " + file, () => Key(file, one => one with { IsLoaded = false }));
    public Task UnloadKeys() => Order("unload all", () => Now = Now with { Keys = [.. Now.Keys.Select(one => one with { IsLoaded = false })] });

    public Task SaveServer(SshServer server, string before = "") => Order($"server {server.Name} {server.Login}@{server.Address}:{server.Port} {server.Key} {server.Through} was {before}", () => Now = Now with { Servers = [.. Now.Servers.Where(one => one.Name != before && one.Name != server.Name), server] });
    public Task RemoveServer(string name) => Order("remove server " + name, () => Now = Now with { Servers = [.. Now.Servers.Where(one => one.Name != name)] });
    public Task<ServerIdentity> Identity(string name, CancellationToken stop) => Task.FromResult(new ServerIdentity(Shows, "ED25519", Says.GetValueOrDefault(name) == "changed" ? Print : "", new(Says.GetValueOrDefault(name) is "unknown" or "changed" ? Says[name] : "")));
    public Task<SshAnswer> Trust(string name, string fingerprint) { Did($"trust {name} {fingerprint}"); Says.Remove(name); Server(name, one => one with { Trusted = Lang.Now }); return Task.FromResult(new SshAnswer("")); }
    public Task<SshAnswer> TrustSite(string site) { Did("trust site " + site); return Task.FromResult(new SshAnswer(Says.GetValueOrDefault(site) == "false" ? "changed" : "")); }
    private SshAnswer Answer(string name, string account = "") => new(Says.GetValueOrDefault(name, ""), Says.TryGetValue(name, out string? why) ? why == "refused" ? "maria@192.0.2.40: Permission denied (publickey)." : "ssh: " + why : "", account);
    public Task<SshAnswer> Test(string name, bool isGit = false)
    {
        Did($"test {name}{(isGit ? " git" : "")}");
        var answer = Answer(name, isGit ? "maria-pop" : "");
        Server(name, one => one with { Said = answer.IsGood ? "in" : answer.Reason, Tested = Lang.Now });
        return Task.FromResult(answer);
    }
    public Task<SshAnswer> PutKey(SshServer server) { Did("put key on " + server.Name); Says.Remove(server.Name); return Test(server.Name); }
    public Task OpenServer(string name) => Order("open " + name, () => { });

    public Task<int> SaveTunnel(SshTunnel tunnel)
    {
        int number = tunnel.Number > 0 ? tunnel.Number : Now.Tunnels.Select(one => one.Number).DefaultIfEmpty().Max() + 1;
        Did($"tunnel {number} {tunnel.Name} {tunnel.Kind} {tunnel.Server} {tunnel.Port} {tunnel.Goal} {tunnel.Starts}");
        Now = Now with { Tunnels = [.. Now.Tunnels.Where(one => one.Number != number).Append(tunnel with { Number = number, Now = TunnelNow.Stopped, Since = null }).OrderBy(one => one.Number)] };
        return Task.FromResult(number);
    }
    public Task<SshAnswer> StartTunnel(int number)
    {
        Did("start tunnel " + number);
        var answer = Answer(Says.ContainsKey("tunnel") ? "tunnel" : Now.Tunnels.First(one => one.Number == number).Server);
        if (answer.IsGood) Tunnel(number, one => one with { Now = TunnelNow.Runs, Since = Lang.Now });
        return Task.FromResult(answer);
    }
    public Task StopTunnel(int number) => Order("stop tunnel " + number, () => Tunnel(number, one => one with { Now = TunnelNow.Stopped, Since = null }));
    public Task RemoveTunnel(int number) => Order("remove tunnel " + number, () => Now = Now with { Tunnels = [.. Now.Tunnels.Where(one => one.Number != number)] });

    public Task<GitAbout> Git(string folder, CancellationToken stop) => Task.FromResult(folder.Length == 0 ? About : About with { Projects = [new(folder + "/site", "https://github.com/maria-pop/site.git")] });
    public Task NameAuthor(string name, string address) => Order($"author {name} {address}", () => About = About with { Name = name, Address = address });
    public Task SignWith(string file, bool always) => Order($"sign {file} {always}", () => About = About with { Key = file, Signs = always });
    public Task<SshAnswer> TrySigning(string folder = "") { Did("try signing " + folder); return Task.FromResult(Answer("sign")); }
    public Task SaveAccount(FolderAccount account) => Order($"account {account.Folder} {account.Name} {account.Address} {account.Key} {account.Signs}", () => Now = Now with { Accounts = [.. Now.Accounts.Where(one => one.Folder != account.Folder), account] });
    public Task RemoveAccount(string folder) => Order("remove account " + folder, () => Now = Now with { Accounts = [.. Now.Accounts.Where(one => one.Folder != folder)] });
    public Task<SshAnswer> LeadProject(string folder, string address)
    {
        Did($"lead {folder} {address}");
        var answer = Answer("lead");
        if (answer.IsGood) About = About with { Projects = [.. About.Projects.Select(one => one.Folder == folder ? one with { Address = address } : one)] };
        return Task.FromResult(answer);
    }
    public Task<SshAnswer> TryPush(string folder) { Did("try push " + folder); return Task.FromResult(Answer("push")); }
    public Task<GitHubKeys> GitHub(CancellationToken stop) => Task.FromResult(Hub);
    public Task Register(string file, string title, bool forSigning) => Order($"register {file} {title} {(forSigning ? "signing" : "access")}", () =>
    {
        string key = Now.Keys.First(one => one.Name == file).Public;
        Hub = forSigning ? Hub with { Signing = [.. Hub.Signing ?? [], key] } : Hub with { Access = [.. Hub.Access ?? [], key] };
    });
    public Task<bool> SignIn() { Did("sign in"); Hub = new("maria-pop", Hub.Access ?? [], Hub.Signing ?? []); return Task.FromResult(true); }
}
