using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;

namespace WslManager.Tests;

/// <summary>
/// The real systems of the publishers in containers without rights on this PC. Windows is missing here, but every script of the engine meets the shell, the tools and the files that it meets in WSL.
/// They have no network and a storage of their own, and all of it goes at the end.
/// </summary>
/// <param name="home">The folder of this run alone, on the disk of this Linux. systems.sh makes it and takes it away, also when the run is cut off.</param>
/// <param name="isOnline">With the internet, for what comes from the servers of each system. These boxes may also mount something inside of themselves, as Linux does in WSL, because Podman needs it for its volumes. On this PC they have no more rights than the others.</param>
internal sealed class Boxes(string home, bool isOnline = false) : IWsl
{
    public string Root { get; } = Directory.CreateDirectory(Path.Combine(home, "pc")).FullName;
    /// <summary>The scripts for developer tools work only inside WSL and know it by the name of its kernel. So a box says this name, also on a computer whose Linux is another one.</summary>
    private readonly string kernel = Says(home, "6.18.0-microsoft-standard-WSL2");
    private readonly List<Linux> list = [];
    private readonly Dictionary<Guid, string> running = [];
    private readonly Lock gate = new();
    /// <summary>What the person types into the window of each Linux, and what the program in it said. The systems run side by side, so each has its own.</summary>
    public readonly ConcurrentDictionary<Guid, string> Typed = [], Answered = [];

    public async Task<(int Code, string Out, string Wrong)> Podman(string[] arguments, Stream? input = null, Stream? output = null, CancellationToken stop = default)
    {
        var how = new ProcessStartInfo("podman") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in (string[])["--root", Path.Combine(home, "boxes"), "--runroot", Path.Combine(home, "run"), .. arguments]) how.ArgumentList.Add(argument);
        using var process = Process.Start(how)!;
        var gives = Task.Run(async () => { try { if (input is not null) await input.CopyToAsync(process.StandardInput.BaseStream, stop); } catch (IOException) { } finally { process.StandardInput.Close(); } }, CancellationToken.None);
        var wrong = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using var said = new MemoryStream();
        try { await process.StandardOutput.BaseStream.CopyToAsync(output ?? said, 1 << 18, stop); await gives; }
        catch { process.Kill(true); throw; }
        await process.WaitForExitAsync(stop);
        return (process.ExitCode, Encoding.UTF8.GetString(said.ToArray()), await wrong);
    }
    private async Task Good(string[] arguments, Stream? input = null, Stream? output = null, CancellationToken stop = default)
    {
        var (code, _, wrong) = await Podman(arguments, input, output, stop);
        if (code != 0) throw new Problem(Problem.WindowsFailed, $"podman {arguments[0]}: {wrong}");
    }
    private static string Says(string home, string kernel) { string file = Path.Combine(home, "kernel"); File.WriteAllText(file, kernel + "\n"); return file; }
    private static string Box(Guid id) => "box-" + id.ToString("N");

    public IReadOnlyList<Linux> List() { lock (gate) return [.. list]; }
    public Linux Named(string name) => List().Single(linux => linux.Name == name);
    public Task<IReadOnlySet<Guid>> Running(CancellationToken stop) { lock (gate) return Task.FromResult<IReadOnlySet<Guid>>(running.Keys.ToHashSet()); }
    public Task<Version?> Version(CancellationToken stop) => Task.FromResult<Version?>(Images.LeastWsl);
    public bool HasPlatform => true;
    public Task Update(CancellationToken stop) => Task.CompletedTask;
    public Task<Repaired> Repair(CancellationToken stop) => Task.FromResult(Repaired.Whole);
    public Task RenewNetwork(CancellationToken stop) => Task.CompletedTask;
    public WslPackage? Look(string file) => null;
    public Task<Repaired> Install(string file, CancellationToken stop) => Task.FromResult(Repaired.Whole);
    public bool IsPlatformOn => true;
    public Task TurnOn(CancellationToken stop) => Task.CompletedTask;
    public Task SkipFirstQuestions(Guid id, CancellationToken stop) => Task.CompletedTask;

    /// <summary>In a box there are 65,536 numbers for logins, and no file system for the layers of images. So the first login of a new one gets a range that is there.</summary>
    public const string FewNumbers = "mkdir -p /etc/containers/storage.conf.d; printf '[storage]\\ndriver=\"vfs\"\\n' | tee /etc/containers/storage.conf >/etc/containers/storage.conf.d/box.conf; sed -i -E 's/^(SUB_[UG]ID_MIN)[[:space:]].*/\\1 10000/; s/^(SUB_[UG]ID_MAX)[[:space:]].*/\\1 60000/; s/^(SUB_[UG]ID_COUNT)[[:space:]].*/\\1 20000/' /etc/login.defs\n";
    public async Task Create(string name, string folder, string image, Action look, CancellationToken stop)
    {
        await using var files = File.OpenRead(image);
        await Import(name, folder, files, look, stop);
        await Good(["exec", "--interactive", Box(Named(name).Id), "/bin/sh", "-s"], new MemoryStream(Encoding.UTF8.GetBytes(FewNumbers)), stop: stop);
    }
    public async Task Import(string name, string folder, Stream files, Action look, CancellationToken stop)
    {
        var made = new Linux(Guid.NewGuid(), name, folder);
        await Good(["import", "--quiet", "-", Box(made.Id)], files, stop: stop);
        await Good(["run", "--detach", "--name", Box(made.Id), .. (string[])(isOnline ? ["--cap-add", "SYS_ADMIN"] : ["--network", "none"]), "--volume", kernel + ":/proc/sys/kernel/osrelease:ro", "--hostname", "PC", Box(made.Id), "sleep", "infinity"], stop: stop);
        // A sandbox in the box mounts a /proc of its own. Many kernels allow that only where a whole one can be seen, and Podman covers parts of it. WSL covers nothing.
        if (isOnline) await Good(["exec", Box(made.Id), "/bin/sh", "-c", "mkdir -p /dev/whole && mount -t proc proc /dev/whole"], stop: stop);
        File.WriteAllText(made.Disk, "The files are in " + Box(made.Id));
        look();
        lock (gate) list.Add(made);
    }
    public Task Export(string name, Stream files, CancellationToken stop) => Good(["export", Box(Named(name).Id)], output: files, stop: stop);
    public Task ShutDown(CancellationToken stop) => throw new NotSupportedException();
    public Task Hold(Guid id, CancellationToken stop) => throw new NotSupportedException();
    public Task Stop(string name, CancellationToken stop) { lock (gate) running.Remove(Named(name).Id); return Task.CompletedTask; }
    public async Task Unregister(string name, CancellationToken stop)
    {
        var gone = Named(name);
        await Good(["rm", "--force", "--time", "0", Box(gone.Id)], stop: stop);
        await Good(["rmi", "--force", Box(gone.Id)], stop: stop);
        File.Delete(gone.Disk);
        lock (gate) { running.Remove(gone.Id); list.RemoveAll(linux => linux.Id == gone.Id); }
    }
    private void Change(Func<Linux, bool> which, Func<Linux, Linux> change) { lock (gate) for (int i = 0; i < list.Count; i++) if (which(list[i])) list[i] = change(list[i]); }
    // Folders and disk files belong to Windows. Here only the list knows them.
    public Task Relocate(Guid id, string disk, CancellationToken stop) { Change(linux => linux.Id == id, linux => linux with { Folder = Path.GetDirectoryName(disk)!, DiskFile = Path.GetFileName(disk) }); return Task.CompletedTask; }
    public Task Adopt(string name, string disk, CancellationToken stop) => throw new NotSupportedException();
    public Task Shrink(string name, CancellationToken stop) => Task.CompletedTask;
    public Task ConvertOld(string name, Action made, CancellationToken stop) => throw new NotSupportedException();
    public Task Rename(Guid id, string name, CancellationToken stop) { Change(linux => linux.Id == id, linux => linux with { Name = name }); return Task.CompletedTask; }
    public Task MakeDefault(string name, CancellationToken stop) { Change(_ => true, linux => linux with { IsDefault = linux.Name == name }); return Task.CompletedTask; }

    public async Task<string> Say(Guid id, string user, string script, IReadOnlyList<string> values, CancellationToken stop, Action<string>? tells = null)
    {
        // The login counts from the start of a Linux, as in WSL.
        string? login;
        lock (gate) login = running.GetValueOrDefault(id);
        if (login is null)
        {
            login = (await Podman(["exec", Box(id), "sed", "-n", "s/^default=//p", "/etc/wsl.conf"], stop: stop)).Out.Trim();
            lock (gate) running[id] = login = login.Length > 0 ? login : "root";
        }
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(script + "\necho the-end\n"));
        // Each line at once, as from WSL. The engine counts how long a script says nothing.
        using var hears = new Lines(tells ?? (_ => { }));
        var (code, _, wrong) = await Podman(["exec", "--interactive", "--user", user.Length > 0 ? user : login, "--workdir", "/", Box(id), "/bin/sh", "-s", "--", .. values], input, hears, stop);
        string said = hears.All;
        return code == 0 && said.EndsWith("the-end\n", StringComparison.Ordinal) ? said[..^8] : throw new Problem(Problem.LinuxFailed, (wrong + "\n" + said).Trim(), ("exit", code.ToString()));
    }
    public async Task Give(Guid id, IReadOnlyList<string> command, Stream bytes, CancellationToken stop)
    {
        string login = (await Podman(["exec", Box(id), "sed", "-n", "s/^default=//p", "/etc/wsl.conf"], stop: stop)).Out.Trim();
        var (code, said, wrong) = await Podman(["exec", "--interactive", "--user", login.Length > 0 ? login : "root", "--workdir", "/", Box(id), .. command], bytes, stop: stop);
        if (code != 0) throw new Problem(Problem.LinuxFailed, (wrong + "\n" + said).Trim(), ("exit", code.ToString()));
    }
    public async Task<bool> Type(Guid id, string user, IReadOnlyList<string> command, CancellationToken stop)
    {
        var (code, said, wrong) = await Podman(["exec", "--interactive", "--user", user, Box(id), .. command], new MemoryStream(Encoding.UTF8.GetBytes(Typed.GetValueOrDefault(id, ""))), stop: stop);
        Answered[id] = $"exit {code}\n{said}\n{wrong}";
        return code == 0;
    }
}
