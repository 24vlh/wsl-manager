using System.IO;

namespace WslManager.App;

public partial interface IManager
{
    /// <summary>The keys, servers, tunnels and Git of one login.</summary>
    /// <param name="login">Empty takes the usual login of this Linux. It can only be looked at then, and the answer says who it is.</param>
    ISsh Ssh(Target linux, string login = "");
    /// <summary>The private keys that lie where ssh of Windows looks for them.</summary>
    Task<IReadOnlyList<KeyOutside>> KeysInWindows();
    /// <summary>Null when this file holds no private key.</summary>
    Task<KeyOutside?> KeyIn(string file);
    /// <summary>Open SSH Manager. False when this PC doesn't have it.</summary>
    bool OpenSshManager();
}

/// <summary>What can be asked and changed about SSH for one login of a Linux. Every question starts a Linux that is closed.</summary>
public interface ISsh
{
    Task<Ssh> Look(CancellationToken stop);

    Task MakeKey(string kind, int bits, string file, string comment, KeyOpens opens, string passphrase);
    /// <param name="from">A file of Windows.</param>
    Task BringKey(string file, string from, KeyOpens opens, string passphrase);
    Task BringKeyFrom(Target other, string login, string key, string file, KeyOpens opens, string passphrase);
    Task RepairKey(string file, string passphrase);
    Task RenameKey(string file, string name);
    Task RemoveKey(string file);
    Task SetOpens(string file, KeyOpens opens, string passphrase = "");
    Task ChangePassphrase(string file, string now, string next);
    Task LoadKey(string file, string passphrase = "");
    Task UnloadKey(string file);
    Task UnloadKeys();

    Task SaveServer(SshServer server, string before = "");
    Task RemoveServer(string name);
    /// <summary>Who the server says it is. Neither a key nor a password goes there.</summary>
    Task<ServerIdentity> Identity(string name, CancellationToken stop);
    Task<SshAnswer> Trust(string name, string fingerprint);
    Task<SshAnswer> TrustSite(string site);
    Task<SshAnswer> Test(string name, bool isGit = false);
    /// <summary>Opens a window of Linux that asks for the password of the server once.</summary>
    Task<SshAnswer> PutKey(SshServer server);
    Task OpenServer(string name);

    Task<int> SaveTunnel(SshTunnel tunnel);
    Task<SshAnswer> StartTunnel(int number);
    Task StopTunnel(int number);
    Task RemoveTunnel(int number);

    Task<GitAbout> Git(string folder, CancellationToken stop);
    Task NameAuthor(string name, string address);
    Task SignWith(string file, bool always);
    Task<SshAnswer> TrySigning(string folder = "");
    Task SaveAccount(FolderAccount account);
    Task RemoveAccount(string folder);
    Task<SshAnswer> LeadProject(string folder, string address);
    /// <summary>Whether a push would be taken. Nothing is sent.</summary>
    Task<SshAnswer> TryPush(string folder);
    /// <summary>What GitHub knows of this login. It asks GitHub.</summary>
    Task<GitHubKeys> GitHub(CancellationToken stop);
    Task Register(string file, string title, bool forSigning);
    /// <summary>Opens a window of Linux in which the person signs in. False when nobody did.</summary>
    Task<bool> SignIn();
}

public sealed partial class Manager
{
    public ISsh Ssh(Target linux, string login = "") => new SshOf(this, linux, login);
    public Task<IReadOnlyList<KeyOutside>> KeysInWindows() => Task.Run(() => Engine.KeysIn(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh")));
    public Task<KeyOutside?> KeyIn(string file) => Task.Run(() => Engine.KeyIn(file));
    public bool OpenSshManager() => desk.OpenProgram("SSH Manager");

    private sealed class SshOf(Manager manager, Target linux, string login) : ISsh
    {
        private readonly Engine engine = manager.engine;

        private Task<T> Ask<T>(Func<CancellationToken, Task<T>> ask) { var stop = manager.closing.Token; return Of(linux, () => ask(stop), stop); }
        private Task Order(Func<CancellationToken, Task> order) => Ask(async stop => { await order(stop).ConfigureAwait(false); return true; });

        public Task<Ssh> Look(CancellationToken stop) => Of(linux, () => engine.Ssh(linux, login, stop), stop);

        public Task MakeKey(string kind, int bits, string file, string comment, KeyOpens opens, string passphrase) => Order(stop => engine.MakeKey(linux, login, kind, bits, file, comment, opens, passphrase, stop));
        public Task BringKey(string file, string from, KeyOpens opens, string passphrase) => Order(stop => engine.BringKey(linux, login, file, from, opens, passphrase, stop));
        public Task BringKeyFrom(Target other, string otherLogin, string key, string file, KeyOpens opens, string passphrase) => Order(stop => engine.BringKey(linux, login, file, other, otherLogin, key, opens, passphrase, stop));
        public Task RepairKey(string file, string passphrase) => Order(stop => engine.RepairKey(linux, login, file, passphrase, stop));
        public Task RenameKey(string file, string name) => Order(stop => engine.RenameKey(linux, login, file, name, stop));
        public Task RemoveKey(string file) => Order(stop => engine.RemoveKey(linux, login, file, stop));
        public Task SetOpens(string file, KeyOpens opens, string passphrase = "") => Order(stop => engine.SetOpens(linux, login, file, opens, passphrase, stop));
        public Task ChangePassphrase(string file, string now, string next) => Order(stop => engine.ChangePassphrase(linux, login, file, now, next, stop));
        public Task LoadKey(string file, string passphrase = "") => Order(stop => engine.LoadKey(linux, login, file, passphrase, stop));
        public Task UnloadKey(string file) => Order(stop => engine.UnloadKey(linux, login, file, stop));
        public Task UnloadKeys() => Order(stop => engine.UnloadKeys(linux, login, stop));

        public Task SaveServer(SshServer server, string before = "") => Order(stop => engine.SaveServer(linux, login, server, before, stop));
        public Task RemoveServer(string name) => Order(stop => engine.RemoveServer(linux, login, name, stop));
        public Task<ServerIdentity> Identity(string name, CancellationToken stop) => Of(linux, () => engine.Identity(linux, login, name, stop), stop);
        public Task<SshAnswer> Trust(string name, string fingerprint) => Ask(stop => engine.Trust(linux, login, name, fingerprint, stop));
        public Task<SshAnswer> TrustSite(string site) => Ask(stop => engine.TrustSite(linux, login, site, stop));
        public Task<SshAnswer> Test(string name, bool isGit = false) => Ask(stop => engine.TestServer(linux, login, name, isGit, stop));
        public Task<SshAnswer> PutKey(SshServer server) => Ask(stop => engine.PutKey(linux, login, server, stop));
        public Task OpenServer(string name) => Order(stop => engine.OpenServer(linux, login, name, stop));

        public Task<int> SaveTunnel(SshTunnel tunnel) => Ask(stop => engine.SaveTunnel(linux, login, tunnel, stop));
        public Task<SshAnswer> StartTunnel(int number) => Ask(stop => engine.StartTunnel(linux, login, number, stop));
        public Task StopTunnel(int number) => Order(stop => engine.StopTunnel(linux, login, number, stop));
        public Task RemoveTunnel(int number) => Order(stop => engine.RemoveTunnel(linux, login, number, stop));

        public Task<GitAbout> Git(string folder, CancellationToken stop) => Of(linux, () => engine.GitOf(linux, login, folder, stop), stop);
        public Task NameAuthor(string name, string address) => Order(stop => engine.NameAuthor(linux, login, name, address, stop));
        public Task SignWith(string file, bool always) => Order(stop => engine.SignWith(linux, login, file, always, stop));
        public Task<SshAnswer> TrySigning(string folder = "") => Ask(stop => engine.TrySigning(linux, login, folder, stop));
        public Task SaveAccount(FolderAccount account) => Order(stop => engine.SaveAccount(linux, login, account, stop));
        public Task RemoveAccount(string folder) => Order(stop => engine.RemoveAccount(linux, login, folder, stop));
        public Task<SshAnswer> LeadProject(string folder, string address) => Ask(stop => engine.LeadProject(linux, login, folder, address, stop));
        public Task<SshAnswer> TryPush(string folder) => Ask(stop => engine.TryPush(linux, login, folder, stop));
        public Task<GitHubKeys> GitHub(CancellationToken stop) => Of(linux, () => engine.GitHub(linux, login, stop), stop);
        public Task Register(string file, string title, bool forSigning) => Order(stop => engine.RegisterAtGitHub(linux, login, file, title, forSigning, stop));
        public Task<bool> SignIn() => Ask(stop => engine.SignInToGitHub(linux, login, stop));
    }
}
