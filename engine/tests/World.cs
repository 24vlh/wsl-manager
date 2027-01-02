using System.Formats.Tar;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace WslManager.Tests;

/// <summary>The power fails here. Nothing in the engine may catch this.</summary>
internal sealed class PowerCut : Exception;

/// <summary>
/// A PC with drives, a list of Linux and the internet, all of it in a temporary folder. It never touches the real WSL.
/// The program can be ended at every single effect: before it, in the middle of it and after it. From then on that program can do nothing more.
/// </summary>
internal sealed class World : IWsl, IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("wsl-manager-").FullName;
    private readonly List<Linux> list = [];
    /// <summary>What config.sh wrote, and the logins that people.sh made.</summary>
    public Dictionary<Guid, string[]> Configs { get; } = [];
    public HashSet<string> People { get; } = ["maria"];
    private readonly Dictionary<Guid, string> running = [];
    public Version? Installed = new(3, 0, 5);
    /// <summary>The part of Windows for Linux comes with the restart after its installation.</summary>
    public bool HasPlatform { get; set; } = true;
    private bool isPlatformPending;
    public DateTime Booted = DateTime.UtcNow.AddHours(-3);
    public int Permissions;
    public byte[] Image = Disk("root", RandomNumberGenerator.GetBytes(50_000));

    /// <summary>The file of the person in it.</summary>
    public byte[] Work => Image.Length == 0 ? [] : Read(Image, "/work");

    /// <summary>The disk of a Linux in these tests is a real tar: who logs in, and one file of the person.</summary>
    /// <param name="volume">One file in a volume of Podman, which belongs to somebody in the containers.</param>
    public static byte[] Disk(string login, byte[] files, byte[]? volume = null)
    {
        using var disk = new MemoryStream();
        using (var tar = new TarWriter(disk, TarEntryFormat.Pax, true))
        {
            void Add(string path, byte[] content) => tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, path) { DataStream = new MemoryStream(content), ModificationTime = DateTimeOffset.UnixEpoch });
            tar.WriteEntry(new PaxTarEntry(TarEntryType.Directory, "./etc/") { ModificationTime = DateTimeOffset.UnixEpoch });
            Add("./etc/passwd", Encoding.UTF8.GetBytes($"root:x:0:0::/root:/bin/bash\n{login}:x:1000:1000::/home/{login}:/bin/bash\n"));
            Add("./etc/wsl.conf", Encoding.UTF8.GetBytes($"[boot]\nsystemd=true\n[user]\ndefault={login}\n"));
            Add("./usr/lib/os-release", Encoding.UTF8.GetBytes("NAME=\"CentOS Stream\"\nPRETTY_NAME=\"CentOS Stream 10 (Coughlan)\"\n"));
            Add("." + Me + "/" + new string('a', 140) + "/work", files);
            if (volume is not null)
            {
                tar.WriteEntry(new PaxTarEntry(TarEntryType.Directory, "." + Volume + "/") { Uid = 1000, Gid = 1000, ModificationTime = DateTimeOffset.UnixEpoch });
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "." + Volume + "/rows") { Uid = 100_998, Gid = 1000, DataStream = new MemoryStream(volume), ModificationTime = DateTimeOffset.UnixEpoch });
            }
        }
        return disk.ToArray();
    }
    public const string Me = "/home/me";
    public const string Volume = Me + "/.local/share/containers/storage/volumes/data/_data";
    private static byte[] Read(byte[] disk, string end)
    {
        using var tar = new TarReader(new MemoryStream(disk));
        while (tar.GetNextEntry(true) is { } entry)
            if (entry.Name.EndsWith(end, StringComparison.Ordinal)) { using var content = new MemoryStream(); entry.DataStream!.CopyTo(content); return content.ToArray(); }
        throw new InvalidDataException("Not in the disk: " + end);
    }
    public Func<HttpRequestMessage, Task<HttpResponseMessage>>? Web;
    public long Room = 500L << 30;

    // ---- The power
    public int Moments, CutAt;
    public bool IsDead;
    public List<string> Where = [];
    public Action<string>? Meanwhile;

    public void At(string where)
    {
        if (IsDead) throw new PowerCut();
        Moments++;
        Where.Add(where);
        if (where.StartsWith("after the new place") || where.StartsWith("after deleting")) Held();
        Meanwhile?.Invoke(where);
        if (Moments != CutAt) return;
        IsDead = true;
        throw new PowerCut();
    }

    /// <summary>The PC is on again: nothing runs, and a new program starts.</summary>
    public Engine Boot(int cutAt = 0)
    {
        Booted = DateTime.UtcNow.AddSeconds(-40);
        (HasPlatform, isPlatformPending, StartsAfterRestart) = (HasPlatform || isPlatformPending, false, false);
        running.Clear();
        Stuck.Clear();
        going.Clear();
        foreach (string disk in attached.Keys.ToList()) Eject(disk);
        return Reopen(cutAt);
    }
    /// <summary>Where the program keeps its data. The person can move the whole folder of the app while it is closed.</summary>
    public string DataFolder { get; private set; } = "Data";
    public void MoveData()
    {
        string old = In(DataFolder);
        DataFolder += "-moved";
        Directory.Move(old, In(DataFolder));
    }

    public Engine Reopen(int cutAt = 0)
    {
        (Moments, CutAt, IsDead) = (0, cutAt, false);
        Where.Clear();
        return new Engine(In(DataFolder), this, new Files(At) { Room = _ => Room, SameDrive = (_, _) => IsOneDrive, DiskId = Identity, AccountOf = file => Account(file), RightsOf = (from, to) => { Directory.CreateDirectory(to); if (!Given.Contains((from, to))) Given.Add((from, to)); }, DriveId = Drive, MadeAt = path => File.GetCreationTimeUtc(path).AddSeconds(strangers.Contains(path) ? 60 : 0), Drives = () => Directory.EnumerateDirectories(Root) }, new HttpClient(new Net(this))) { Patience = TimeSpan.FromMilliseconds(5), LinuxPatience = LinuxPatience, ToolFiles = system => system == Distro.CentOS ? ToolFiles : new Dictionary<string, byte[]>(ToolFiles) { ["system.sh"] = Encoding.UTF8.GetBytes($"SYSTEM_NAME='{system}'\nSYSTEM_ID={system}\n") }, Uptime = () => (long)(DateTime.UtcNow - Booted).TotalMilliseconds };
    }

    /// <summary>Whose rights each folder was given.</summary>
    public List<(string From, string To)> Given { get; } = [];

    public string In(string path) => Path.Combine(Root, path);
    public Linux Put(string name, string folder, string login, byte[] files, bool isDefault = false, bool runs = false)
    {
        var linux = new Linux(Guid.NewGuid(), name, In(folder), isDefault, System: "CentOS");
        Directory.CreateDirectory(linux.Folder);
        Directory.CreateDirectory(Home(linux));
        File.WriteAllBytes(linux.Disk, Disk(login, files));
        list.Add(linux);
        if (runs) Start(linux);
        return linux;
    }
    public string Login(Linux linux) => Encoding.UTF8.GetString(Read(Bytes(linux.Disk), "wsl.conf")).Split("default=")[1].Trim();
    public byte[] Inside(Linux linux) => Read(Bytes(linux.Disk), "/work");
    /// <summary>A search of the drives waits at this file. Without it the search of these few folders can be over before a test looks at it.</summary>
    public (string At, ManualResetEventSlim For)? Waits { get; set; }
    /// <summary>In place of the ID in a real virtual disk: a copy has the same, another Linux another one.</summary>
    private string Identity(string disk)
    {
        if (Waits is { } waits && waits.At == disk) waits.For.Wait(TimeSpan.FromSeconds(30));
        // A few tests use real ones.
        if (Vhdx.InFile(disk) is { Length: > 0 } real) return real;
        try { return Whole(disk) is { Length: > 0 } files ? Convert.ToHexString(SHA256.HashData(files))[..16] : ""; }
        catch (Exception error) when (error is InvalidDataException or UnauthorizedAccessException) { return ""; }
        // It is no disk, or another program keeps the file to itself. Of a disk that Windows has connected, Windows knows the ID.
        catch (IOException) { return ""; }
    }
    // ---- Drives. Each top folder is one. Another stick can take the letter of one that went away.
    private readonly HashSet<string> others = [];
    private string Drive(string path)
    {
        string letter = Path.GetRelativePath(Root, path).Split('/')[0];
        return gone.Contains(letter) ? "" : letter + (others.Contains(letter) ? " other" : "");
    }
    private readonly HashSet<string> gone = [];
    public void Unplug(string letter) { Move(letter, "~" + letter); gone.Add(letter); }
    public void PlugIn(string letter) { gone.Remove(letter); if (Directory.Exists(In(letter))) Directory.Delete(In(letter), true); Move("~" + letter, letter); }
    /// <summary>The stick of somebody else, with the same letter and these files.</summary>
    /// <param name="isSame">It is the right stick, and only its files were exchanged.</param>
    public void PlugInOther(string letter, bool isSame, params (string Path, byte[] Bytes)[] files)
    {
        Unplug(letter);
        gone.Remove(letter);
        if (!isSame) others.Add(letter);
        foreach (var (path, bytes) in files) { Directory.CreateDirectory(Path.GetDirectoryName(In(path))!); File.WriteAllBytes(In(path), bytes); strangers.Add(In(path)); }
    }
    /// <summary>A person needs a while to put a file somewhere, above all after a power cut. The tests do it at once, so its time is set.</summary>
    private readonly HashSet<string> strangers = [];

    /// <summary>Somebody puts a file of their own in the place of another one. Windows does not let them while WSL has that open.</summary>
    public bool Exchange(string file, byte[] bytes)
    {
        if (!File.Exists(file) || attached.ContainsKey(file)) return false;
        Directory.CreateDirectory(In("Kept"));
        File.Move(file, In($"Kept/{Moments}-{Path.GetFileName(file)}"));
        File.WriteAllBytes(file, bytes);
        strangers.Add(file);
        return true;
    }
    public void TakeOther(string letter) { strangers.Clear(); others.Remove(letter); PlugIn(letter); }
    private void Move(string from, string to) { if (Directory.Exists(In(from))) Directory.Move(In(from), In(to)); }

    /// <summary>The person connects a disk in Windows, or a virtual machine has it.</summary>
    public void Connect(string disk) => attached[disk] = new FileStream(disk, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    public void Disconnect(string disk) => Eject(disk);
    /// <summary>The disk of a Linux lies somewhere else, and the list does not know it.</summary>
    public string Lose(string name, string to)
    {
        var linux = Named(name);
        running.Remove(linux.Id);
        Eject(linux.Disk);
        Directory.CreateDirectory(Path.GetDirectoryName(In(to))!);
        Directory.Move(linux.Folder, In(to));
        return Path.Combine(In(to), linux.DiskFile);
    }
    /// <summary>What is in a disk file, or nothing when it is not there.</summary>
    public byte[] Whole(string disk) => File.Exists(disk) ? Read(Bytes(disk), "/work") : [];
    /// <summary>Every Linux, every folder and every file, to compare before and after.</summary>
    public string Picture(bool withoutIds = false) =>
        string.Join("\n", list.OrderBy(l => l.Name, StringComparer.Ordinal).Select(l => $"{l.Name} {(withoutIds ? "" : l.Id)} {l.Folder} {l.IsDefault} {l.State}")) + "\n--\n" +
        string.Join("\n", Directory.EnumerateFileSystemEntries(Root, "*", SearchOption.AllDirectories).Where(p => !p.StartsWith(In("Data")) && !p.StartsWith(In("Backups"))).Order(StringComparer.Ordinal).Select(p => p[Root.Length..] + (File.Exists(p) ? " " + Convert.ToHexString(SHA256.HashData(Bytes(p)))[..12] : "")));

    // ---- The disks that WSL holds
    // It opens a disk for itself when its Linux starts, is saved or is made. It keeps it after that Linux was stopped, until its whole machine ends.
    // Nobody else can read, move or delete the file then. And while the engine has it open, WSL cannot start that Linux.

    private readonly Dictionary<string, FileStream> attached = [];
    private readonly HashSet<Guid> busy = [];

    private void Attach(Linux linux)
    {
        if (busy.Contains(linux.Id)) throw new IOException("WSL reads this Linux at the moment");
        if (attached.ContainsKey(linux.Disk)) return;
        attached[linux.Disk] = new FileStream(linux.Disk, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        // Linux writes to a disk as soon as it is there.
        File.SetLastWriteTimeUtc(linux.Disk, File.GetLastWriteTimeUtc(linux.Disk).AddSeconds(1));
    }
    private void Eject(string disk) { if (attached.Remove(disk, out var file)) file.Dispose(); }
    private byte[] Bytes(string disk)
    {
        if (!attached.TryGetValue(disk, out var file)) return File.ReadAllBytes(disk);
        byte[] all = new byte[file.Length];
        file.Seek(0, SeekOrigin.Begin);
        file.ReadExactly(all);
        return all;
    }
    /// <summary>The whole file, also while WSL has it.</summary>
    public byte[] Raw(string file) => File.Exists(file) ? Bytes(file) : [];
    /// <summary>Linux writes to its disk.</summary>
    public void Write(Linux linux, byte[] disk)
    {
        Attach(linux);
        var file = attached[linux.Disk];
        file.SetLength(0);
        file.Write(disk);
        file.Flush();
    }
    /// <summary>In Windows the engine cannot take away or move a disk that WSL holds. Here the file system lets it, so this says it.</summary>
    private void Held()
    {
        if (attached.Keys.FirstOrDefault(disk => !File.Exists(disk)) is { } lost) throw new InvalidOperationException("WSL held this disk: " + lost);
    }

    // ---- WSL
    public IReadOnlyList<Linux> List()
    {
        if (IsDead) throw new PowerCut();
        foreach (var (id, left) in going.ToArray())
        {
            if (left > 0) { going[id] = left - 1; continue; }
            going.Remove(id);
            list.RemoveAll(linux => linux.Id == id);
        }
        return [.. list];
    }
    private readonly Dictionary<Guid, int> going = [];
    /// <summary>For how many looks at the list a half Linux stays there after a creation that ended early.</summary>
    public int Tidying = 4;
    /// <summary>The other account of the PC that a disk belongs to.</summary>
    public Func<string, string> Account = _ => "";
    /// <summary>The same for the test, also while the power is off.</summary>
    public IReadOnlyList<Linux> All => [.. list];
    public Linux Named(string name) => list.Single(linux => linux.Name == name);
    public bool Runs(string name) => running.ContainsKey(Named(name).Id);
    public void Start(Linux linux) { Attach(linux); running[linux.Id] = Login(linux); }
    public bool IsRunning(Linux linux) => running.ContainsKey(linux.Id);
    public void End(Linux linux) => running.Remove(linux.Id);
    public Task<IReadOnlySet<Guid>> Running(CancellationToken stop) { stop.ThrowIfCancellationRequested(); return Task.FromResult<IReadOnlySet<Guid>>(running.Keys.ToHashSet()); }
    public Task<Version?> Version(CancellationToken stop) => IsDead ? throw new PowerCut() : Task.FromResult(Installed);
    public Task Update(CancellationToken stop)
    {
        At("before the update of WSL");
        // WSL asks every time while its part of Windows is missing, also when that only waits for the restart.
        if (Installed is null || !HasPlatform) Permissions++;
        if (SaysNo) throw new Problem(Problem.PermissionDeclined);
        Installed = Offered;
        isPlatformPending |= !HasPlatform;
        At("after the update of WSL");
        return HasPlatform ? Task.CompletedTask : throw new Problem(Problem.RestartNeeded);
    }
    /// <summary>Whether Windows still has the package from which WSL was installed, and how often it put it back.</summary>
    public bool HasPackage = true;
    public int Repairs;
    /// <summary>A file of WSL is in use, so Windows needs a restart for it. Until then a Linux starts or not.</summary>
    public bool RepairWaits, StartsAfterRestart;
    public Task<Repaired> Repair(CancellationToken stop)
    {
        At("before the repair of WSL");
        if (!HasPackage) return Task.FromResult(Repaired.Nothing);
        Permissions++;
        if (SaysNo) throw new Problem(Problem.PermissionDeclined);
        Repairs++;
        running.Clear();
        At("after the repair of WSL");
        return Task.FromResult(RepairWaits ? Repaired.AfterRestart : Repaired.Whole);
    }
    /// <summary>What WSL runs on once its service was started again.</summary>
    public string NetworkAfter = "nat";
    public Task RenewNetwork(CancellationToken stop)
    {
        At("before the network starts again");
        Permissions++;
        if (SaysNo) throw new Problem(Problem.PermissionDeclined);
        Network = NetworkAfter;
        At("after the network started again");
        return Task.CompletedTask;
    }
    /// <summary>The installers of WSL on this PC, each with its version. Every other file is none.</summary>
    public WslPackage? Look(string file) => File.Exists(file) && File.ReadAllText(file) is { } text && text.StartsWith("WSL ") && System.Version.TryParse(text[4..], out var version) ? new(file, version) : null;
    public Task<Repaired> Install(string file, CancellationToken stop)
    {
        At("before the installer of WSL");
        Permissions++;
        if (SaysNo) throw new Problem(Problem.PermissionDeclined);
        Installed = Look(file)!.Version;
        running.Clear();
        At("after the installer of WSL");
        return Task.FromResult(RepairWaits ? Repaired.AfterRestart : Repaired.Whole);
    }
    public bool IsPlatformOn { get; set; } = true;
    public Task TurnOn(CancellationToken stop)
    {
        At("before turning on the platform");
        Permissions++;
        if (SaysNo) throw new Problem(Problem.PermissionDeclined);
        isPlatformPending = true;
        At("after turning on the platform");
        return Task.CompletedTask;
    }
    private void NeedPlatform() { if (!HasPlatform || Installed is null) throw new Problem(Problem.NoWsl); }

    private void Change(Guid id, Func<Linux, Linux> change) => list[list.FindIndex(linux => linux.Id == id)] = change(list.First(linux => linux.Id == id));
    private Linux New(string name, string folder)
    {
        if (list.Any(linux => linux.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new Problem(Problem.WindowsFailed, "The name exists");
        var made = new Linux(Guid.NewGuid(), name, folder, State: LinuxState.Installing);
        Directory.CreateDirectory(folder);
        if (File.Exists(made.Disk)) throw new Problem(Problem.WindowsFailed, "The disk exists");
        list.Add(made);
        return made;
    }
    public async Task Create(string name, string folder, string image, Action look, CancellationToken stop)
    {
        NeedPlatform();
        At("before creating " + name);
        var made = New(name, folder);
        byte[] files = File.ReadAllBytes(image);
        File.WriteAllBytes(made.Disk, files[..100]);
        Attach(made); // WSL has its new disk open from the first moment.
        At("while creating " + name);
        look();
        At("while filling " + name);
        Write(made, files);
        await Task.CompletedTask;
        Change(made.Id, linux => linux with { State = LinuxState.Ready, IsDefault = !list.Any(l => l.IsDefault) });
        At("after creating " + name);
    }
    public async Task Import(string name, string folder, Stream files, Action look, CancellationToken stop)
    {
        NeedPlatform();
        At("before importing " + name);
        var made = New(name, folder);
        try
        {
            attached[made.Disk] = new FileStream(made.Disk, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            {
                var disk = attached[made.Disk];
                At("while making the disk of " + name);
                look();
                byte[] buffer = new byte[30_000];
                for (int read; (read = await files.ReadAsync(buffer, stop)) > 0;)
                {
                    disk.Write(buffer, 0, read);
                    At("while importing " + name);
                }
            }
        }
        catch (Exception error) when (error is not PowerCut)
        {
            // WSL takes the half one away itself, and its list has it a little longer.
            Eject(made.Disk);
            File.Delete(made.Disk);
            going[made.Id] = Tidying;
            throw;
        }
        attached[made.Disk].Flush();
        Change(made.Id, linux => linux with { State = LinuxState.Ready, IsDefault = !list.Any(l => l.IsDefault) });
        At("after importing " + name);
    }
    /// <summary>What comes out of a Linux in place of what is in it.</summary>
    public Func<byte[], byte[]>? Exported;
    public async Task Export(string name, Stream files, CancellationToken stop)
    {
        At("before saving " + name);
        var linux = Named(name);
        running.Remove(linux.Id);
        // Nobody can start this Linux meanwhile.
        Attach(linux);
        busy.Add(linux.Id);
        try
        {
            foreach (byte[] part in (Exported?.Invoke(Bytes(linux.Disk)) ?? Bytes(linux.Disk)).Chunk(30_000))
            {
                stop.ThrowIfCancellationRequested();
                await files.WriteAsync(part, stop);
                At("while saving " + name);
            }
        }
        finally { busy.Remove(linux.Id); }
        At("after saving " + name);
    }
    public Task Stop(string name, CancellationToken stop) { At("before stopping " + name); if (going.ContainsKey(Named(name).Id)) throw new Problem(Problem.TargetChanged, "There is no distribution with the supplied name."); running.Remove(Named(name).Id); Open.Remove(Named(name).Id); Stuck.Remove(Named(name).Id); At("after stopping " + name); return Task.CompletedTask; }
    /// <summary>Which Linux stays open without a window, each time somebody asked for it.</summary>
    public readonly List<Guid> Holds = [];
    /// <summary>What ssh.sh says, and how it was asked: as whom, with which words, and what stood before the script.</summary>
    public Func<IReadOnlyList<string>, string> SshTool = _ => "ready\n";
    public readonly List<(string User, IReadOnlyList<string> Words, string Before)> SshAsked = [];
    /// <summary>Those that stay open now.</summary>
    public readonly HashSet<Guid> Open = [];
    public Task Hold(Guid id, CancellationToken stop) { Holds.Add(id); Open.Add(id); Start(All.Single(linux => linux.Id == id)); return Task.CompletedTask; }
    public int ShutDowns;
    /// <summary>What an update of WSL brings.</summary>
    public Version Offered = Images.LeastWsl;
    public Task ShutDown(CancellationToken stop)
    {
        At("before the shutdown");
        ShutDowns++;
        running.Clear();
        foreach (string disk in attached.Keys.ToList()) Eject(disk);
        At("after the shutdown");
        return Task.CompletedTask;
    }
    public Task Unregister(string name, CancellationToken stop)
    {
        At("before removing " + name);
        var gone = Named(name);
        if (going.ContainsKey(gone.Id)) throw new Problem(Problem.TargetChanged, "There is no distribution with the supplied name.");
        running.Remove(gone.Id);
        Change(gone.Id, linux => linux with { State = LinuxState.Removing });
        if (File.Exists(gone.Disk)) Attach(gone); // WSL can only delete what nobody else has open.
        Eject(gone.Disk);
        File.Delete(gone.Disk);
        // The home of its login is in the disk too.
        if (Directory.Exists(Home(gone))) Directory.Delete(Home(gone), true);
        At("while removing " + name);
        list.RemoveAll(linux => linux.Id == gone.Id);
        if (gone.IsDefault && list.Count > 0) Change(list[0].Id, linux => linux with { IsDefault = true });
        At("after removing " + name);
        return Task.CompletedTask;
    }
    public Task Rename(Guid id, string name, CancellationToken stop)
    {
        At("before the new name " + name);
        if (running.ContainsKey(id)) throw new Problem(Problem.WindowsFailed, "It runs");
        if (list.Any(linux => linux.Name == name)) throw new Problem(Problem.WindowsFailed, "The name exists");
        Change(id, linux => linux with { Name = name });
        At("after the new name " + name);
        return Task.CompletedTask;
    }
    /// <summary>The new folder is on the drive of the old one.</summary>
    public bool IsOneDrive;
    public Task Relocate(Guid id, string disk, CancellationToken stop)
    {
        string folder = Path.GetDirectoryName(disk)!;
        At("before the new folder " + Path.GetFileName(folder));
        if (running.ContainsKey(id)) throw new Problem(Problem.WindowsFailed, "It runs");
        Change(id, linux => linux with { Folder = folder, DiskFile = Path.GetFileName(disk) });
        At("after the new folder " + Path.GetFileName(folder));
        return Task.CompletedTask;
    }
    /// <summary>Virtual disks that hold files and no Linux.</summary>
    public HashSet<string> DataDisks = [];
    public Task Adopt(string name, string disk, CancellationToken stop)
    {
        NeedPlatform();
        At("before adding " + name);
        if (list.Any(linux => linux.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new Problem(Problem.WindowsFailed, "The name exists");
        if (!File.Exists(disk)) throw new Problem(Problem.DiskMissing);
        var made = new Linux(Guid.NewGuid(), name, Path.GetDirectoryName(disk)!, DiskFile: Path.GetFileName(disk), State: LinuxState.Installing);
        list.Add(made);
        Attach(made);
        At("while adding " + name);
        if (DataDisks.Contains(disk)) { list.RemoveAll(linux => linux.Id == made.Id); Eject(disk); throw new Problem(Problem.NotLinux, "", ("file", disk)); }
        Change(made.Id, linux => linux with { State = LinuxState.Ready });
        At("after adding " + name);
        return Task.CompletedTask;
    }
    public int Shrinks;
    /// <summary>A Linux of the first generation is a folder of files, without a disk.</summary>
    public void MakeOld(string name)
    {
        var linux = Named(name);
        End(linux); Eject(linux.Disk);
        Directory.CreateDirectory(Path.Combine(linux.Folder, "rootfs"));
        File.Move(linux.Disk, Path.Combine(linux.Folder, "rootfs", "all"));
        Change(linux.Id, one => one with { Generation = 1 });
    }
    public byte[] InsideOld(string folder) => Path.Combine(folder, "rootfs", "all") is var file && File.Exists(file) ? Read(File.ReadAllBytes(file), "/work") : [];
    public async Task ConvertOld(string name, Action look, CancellationToken stop)
    {
        At("before converting " + name);
        var linux = Named(name);
        if (File.Exists(linux.Disk)) throw new Problem(Problem.FolderUsed, "The disk exists");
        byte[] files = File.ReadAllBytes(Path.Combine(linux.Folder, "rootfs", "all"));
        try
        {
            File.WriteAllBytes(linux.Disk, files[..100]);
            At("while making the disk of " + name);
            look();
            At("while converting " + name);
            stop.ThrowIfCancellationRequested();
        }
        // WSL takes the half one away itself.
        catch (OperationCanceledException) { File.Delete(linux.Disk); throw; }
        File.WriteAllBytes(linux.Disk, files);
        look();
        Change(linux.Id, one => one with { Generation = 2 });
        At("before deleting the old files of " + name);
        Directory.Delete(Path.Combine(linux.Folder, "rootfs"), true);
        await Task.CompletedTask;
        At("after converting " + name);
    }
    public Task Shrink(string name, CancellationToken stop) { At("before shrinking " + name); running.Remove(Named(name).Id); Attach(Named(name)); Eject(Named(name).Disk); Shrinks++; At("after shrinking " + name); return Task.CompletedTask; }
    public Task MakeDefault(string name, CancellationToken stop)
    {
        At("before the default " + name);
        for (int i = 0; i < list.Count; i++) list[i] = list[i] with { IsDefault = list[i].Name == name };
        At("after the default " + name);
        return Task.CompletedTask;
    }
    /// <summary>These run, but no program can start in them until they are ended.</summary>
    public readonly HashSet<Guid> Stuck = [];
    /// <summary>A Linux that does not start.</summary>
    public Func<Linux, bool> Breaks = _ => false;
    /// <summary>These have a damaged disk, so WSL doesn't start them.</summary>
    public readonly HashSet<Guid> Damaged = [];
    /// <summary>These start, and nothing in them can be saved.</summary>
    public readonly HashSet<Guid> OnlyRead = [];
    public HashSet<Guid> Quiet = [];
    /// <summary>WSL ends a Linux that nobody uses. Here at once, in place of after 15 seconds.</summary>
    public bool EndsIdle;
    /// <summary>It starts, but not with the login of the person.</summary>
    public readonly HashSet<Guid> NoLogin = [];
    /// <summary>The login of the person is not in it any more, so WSL opens it as root.</summary>
    public readonly HashSet<Guid> LostLogin = [];
    /// <summary>What Linux reaches of the internet, as the question of the check says it.</summary>
    public string Reaches = "names\naddresses\nboth\n";
    public List<Guid> Starts = [];
    /// <summary>Linux says nothing any more to a script like this.</summary>
    public Func<string, bool> Hangs = _ => false;
    /// <summary>These say nothing at all any more, also after they were ended.</summary>
    public readonly HashSet<Guid> HangsIn = [];
    public TimeSpan LinuxPatience = TimeSpan.FromMinutes(3);
    /// <summary>The disk tool in Linux, with its action and its folders.</summary>
    public Func<IReadOnlyList<string>, string> DiskTool = _ => """{"result": {"names": []}}""";
    /// <summary>What the scripts were told that each login may do.</summary>
    public Dictionary<string, string> Rights = [];
    /// <summary>The home of the login of a Linux. A real folder, so that files from a backup can be put into it.</summary>
    public string Home(Linux linux) => In("Home/" + linux.Name);

    /// <summary>The same as put.sh does.</summary>
    private string PutTool(Linux linux, IReadOnlyList<string> values)
    {
        string half = Path.Combine(Home(linux), values[1]);
        switch (values[0])
        {
            case "begin" or "end":
                At("before clearing " + values[1]);
                if (Directory.Exists(half)) Directory.Delete(half, true);
                At("after clearing " + values[1]);
                if (values[0] == "end") return "ready\n";
                Directory.CreateDirectory(half);
                return $"room {LinuxRoom / 1024}\nhome /home/{Login(linux)}\n";
            case "free":
                string name = values[2];
                for (int more = 2; Path.Exists(Path.Combine(Home(linux), name)); more++) name = $"{values[2]} ({more})";
                return Directory.Exists(half) ? $"free {name}\n" : "named\n";
            case "name":
                At("before naming " + values[2]);
                if (Directory.Exists(half)) Directory.Move(half, Path.Combine(Home(linux), values[2]));
                At("after naming " + values[2]);
                return Directory.Exists(Path.Combine(Home(linux), values[2])) ? "ready\n" : throw new Problem(Problem.LinuxFailed, "missing folder");
            default: return "ready\n";
        }
    }
    public long LinuxRoom = 900L << 30;
    /// <summary>The rights of each file as they came to tar. What unpacks them here drops some by itself, the one in Linux does not.</summary>
    public readonly Dictionary<string, UnixFileMode> GivenRights = [];
    public readonly Dictionary<string, int> GivenOwners = [];
    /// <summary>A path of the login as Linux says it, and the real folder of it here.</summary>
    private string Real(Linux linux, string path) => Home(linux) + (path.StartsWith("/home/" + Login(linux), StringComparison.Ordinal) ? path[("/home/" + Login(linux)).Length..] : throw new Exception("Outside of the home: " + path));

    /// <summary>The same as tar does in Linux.</summary>
    public async Task Give(Guid id, IReadOnlyList<string> command, Stream bytes, CancellationToken stop)
    {
        At("before giving");
        var linux = list.First(l => l.Id == id);
        if (Breaks(linux) || command[0] != "tar" && command is not ["podman", "unshare", "tar", ..]) throw new Problem(Problem.LinuxFailed, "not found");
        string into = Real(linux, command.Single(word => word.StartsWith("--directory=", StringComparison.Ordinal))[12..]);
        Directory.CreateDirectory(into);
        await using var tar = new TarReader(bytes, true);
        while (await tar.GetNextEntryAsync(false, stop) is { } entry)
        {
            string place = Path.Combine(into, entry.Name);
            GivenRights[entry.Name] = entry.Mode;
            GivenOwners[entry.Name] = entry.Uid;
            if (entry.EntryType is TarEntryType.Directory) Directory.CreateDirectory(place);
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(place)!);
                if (entry.EntryType is TarEntryType.HardLink) File.Copy(Path.Combine(into, entry.LinkName), place, true);
                else if (entry.EntryType is TarEntryType.SymbolicLink) File.WriteAllText(place, "-> " + entry.LinkName);
                else await entry.ExtractToFileAsync(place, true, stop);
            }
            At("while giving");
        }
        if (EndsIdle) running.Remove(id);
        At("after giving");
    }
    /// <summary>What access.sh finds.</summary>
    public Func<string> AccessTool = () => "ready\n";
    /// <summary>What uses.sh finds in this Linux.</summary>
    public Func<Linux, string> UsesTool = _ => "ready\n";
    /// <summary>In place of the script of "wsl": which tools each Linux has. It says its words as the real one does.</summary>
    public readonly Dictionary<Guid, HashSet<string>> ToolsThere = [];
    public Func<Linux, string> SystemId = _ => "centos:10\nCentOS Stream 10 (Coughlan)";
    public IReadOnlyDictionary<string, byte[]> ToolFiles = new Dictionary<string, byte[]> { ["bootstrap-wsl.sh"] = "echo it"u8.ToArray(), ["system.sh"] = "SYSTEM_NAME='CentOS Stream 10'\nSYSTEM_ID=centos:10\n"u8.ToArray() };
    public int ToolsEnd;
    /// <summary>In place of the note of hold.sh: the versions that are kept in each Linux. What is added takes them.</summary>
    public readonly Dictionary<Guid, SortedDictionary<string, string>> Lines = [];
    /// <summary>A tool that is added in this version, whatever was ordered.</summary>
    public string Added = "";

    /// <summary>Linux systems with old programs: how many are still to download and to put in.</summary>
    public readonly Dictionary<Guid, (int Load, int Install)> Outdated = [];
    public int UpdateEnd;

    /// <summary>The person answers No when Windows asks for permission.</summary>
    public bool SaysNo;

    /// <summary>What mine.sh finds in this Linux.</summary>
    public Func<Linux, string> MineTool = _ => "ready\n";
    /// <summary>The network of WSL, as wslinfo names it. Empty before it had such a word.</summary>
    public string Network = "nat";
    /// <summary>Systemd runs only after the next start of a Linux that was just set up.</summary>
    public bool NeedsStart;
    /// <summary>The account with which GitHub CLI is signed in.</summary>
    public string GitHub = "";
    /// <summary>Whether Node.js and pnpm are in its Linux.</summary>
    public bool HasNode = true;
    public string ProjectsTool = "ready\n", ProgramsTool = "ready\n";
    /// <summary>The scripts of "wsl" for Android, browser tests, Codex and Git: what they were asked, what they did, and with what they end.</summary>
    public readonly List<string> Asked = [];
    public readonly HashSet<string> ExtraThere = [];
    public string ExtraEnd = "0", ExtraSaid = "It did not work";
    /// <summary>What Git of the login knows. Without a version it is not installed.</summary>
    public readonly Dictionary<string, string> GitIs = [];
    public string GitKeys = "";

    /// <summary>The same as volumes.sh does.</summary>
    private string VolumesTool(Linux linux, IReadOnlyList<string> values)
    {
        string root = $"/home/{Login(linux)}/.local/share/containers/storage/volumes";
        if (values[0] == "begin") return ToolsThere.GetValueOrDefault(linux.Id)?.Contains("podman") == true ? $"root {root}\nready\n" : throw new Problem(Problem.LinuxFailed, "podman: not found");
        if (values[0] != "make") return "ready\n";
        string folder = Path.Combine(Real(linux, root), values[1]);
        At("before the volume " + values[1]);
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(Path.Combine(folder, "_data"));
        Asked.Add("volume " + string.Join(' ', values.Skip(1)));
        At("after the volume " + values[1]);
        return "ready\n";
    }

    private string GitTool(IReadOnlyList<string> values)
    {
        if (!GitIs.TryGetValue("version", out string? version)) return "ready\n";
        if (values[0] == "name") { (GitIs["user.name"], GitIs["user.email"]) = (values[1], values[2]); return "ready\n"; }
        return $"git\t{version}\n" + string.Concat(GitIs.Where(one => one.Key != "version").Select(one => $"is\t{one.Key}\t{one.Value}\n")) + (GitIs.GetValueOrDefault("user.signingkey", "").StartsWith('/') ? "there\n" : "") + GitKeys + "ready\n";
    }

    private string ExtraTool(IReadOnlyList<string> values)
    {
        if (values[0] == "stop") return "ended 0\n";
        lock (Asked) Asked.Add(string.Join(' ', values));
        string about = string.Join(' ', values.Where(word => word.StartsWith("--project-dir=", StringComparison.Ordinal)).Prepend(values[0]));
        if (values.Contains("--status")) return $"line sdk_root: /opt/android-sdk\nline compile_sdk: 36\nline build_tools: 36.0.0\nline complete: {(ExtraThere.Contains(about) ? "yes" : "no")}\nended 0\n";
        if (ExtraEnd != "0") return $"line [x][ERR] {ExtraSaid}\nsaid {ExtraSaid}\nended {ExtraEnd}\n";
        if (values.Contains("--install"))
        {
            foreach (int percent in (int[])[40, 100]) { At("before a part of " + values[0]); ExtraThere.Add(about); }
            return "line 40% 12 MB\nline  100%\nended 0\n";
        }
        if (values[0] == Engine.GitScript)
        {
            foreach (string word in values) { if (word.StartsWith("--name=")) GitIs["user.name"] = word[7..]; if (word.StartsWith("--email=")) GitIs["user.email"] = word[8..]; }
            (GitIs["init.defaultbranch"], GitIs["pull.rebase"]) = ("main", "true");
            if (values.Contains("--advanced-defaults")) (GitIs["merge.conflictstyle"], GitIs["diff.algorithm"], GitIs["core.autocrlf"]) = ("zdiff3", "histogram", "input");
        }
        if (values[0] == Engine.SignScript)
        {
            GitIs["commit.gpgsign"] = values.Contains("--none") ? "false" : "true";
            if (values.FirstOrDefault(word => word.StartsWith("--ssh-key=")) is { } key) (GitIs["user.signingkey"], GitIs["gpg.format"]) = (key[10..], "ssh");
            if (values.FirstOrDefault(word => word.StartsWith("--gpg-key=")) is { } own) (GitIs["user.signingkey"], GitIs["gpg.format"]) = (own[10..], "");
        }
        if (values.Contains("--verify") && values[0] is Engine.AndroidScript or Engine.BrowserScript && !ExtraThere.Contains(about)) return "said It is not there\nended 1\n";
        return "line all is well\nended 0\n";
    }

    private string UpdateTool(Linux linux, string what)
    {
        var (load, install) = Outdated.GetValueOrDefault(linux.Id);
        string said = "";
        if (UpdateEnd != 0 && what is ("look" or "load")) return $"said Something\nended {UpdateEnd}\n";
        if (what == "look") return $"count {install}\nbytes {load * 1_000_000L}\n{string.Concat(Enumerable.Range(1, install).Reverse().Select(at => $"new tool{at}\t1.{at}\t2.{at}\n"))}ended 0\n";
        if (what == "check") return install == 0 ? "ended 0\n" : $"said {install} still wait\nended 14\n";
        while (what == "load" && load > 0) { At("before a download"); Outdated[linux.Id] = (--load, install); said += $"at {100 - load * 10}\n"; }
        if (what == "install" && load > 0) return "said It is not downloaded\nended 11\n";
        while (what == "install" && install > 0) { At("before a package"); Outdated[linux.Id] = (load, --install); said += $"at {100 - install * 10}\n"; }
        return said + "ended 0\n";
    }
    private string ToolsTool(Linux linux, string script, IReadOnlyList<string> words)
    {
        if (!script.Contains("sha256sum --quiet -c sums")) throw new Exception("The files are not checked.");
        var there = ToolsThere.TryGetValue(linux.Id, out var known) ? known : ToolsThere[linux.Id] = [];
        string Event(string step, string state, long amount = 0, long total = 0, string code = "", string message = "") => $$"""{"step":"{{step}}","state":"{{state}}","amount":{{amount}},"total":{{total}},"code":"{{code}}","message":"{{message}}"}""" + "\n";
        string[] wanted = words.FirstOrDefault(word => word.StartsWith("--tools="))?[8..].Split(',') ?? [];
        if (words.Contains("--stop")) return "ended 0\n";
        const string start = "--access=";
        if (words.FirstOrDefault(word => word.StartsWith("--remove=")) is { } off) { At("before turning off"); foreach (string name in off[9..].Split(',')) there.Remove(name); return "ended 0\n"; }
        if (words.FirstOrDefault(word => word.StartsWith("--have=")) is { } some)
            return string.Concat(some[7..].Split(',').Select(name => there.Contains(name) ? Event(name, "there", message: Added.Length > 0 ? Added : Lines.GetValueOrDefault(linux.Id)?.GetValueOrDefault(name) is { } held ? held + ".5" : "1.2") : Event(name, "missing", 3_000_000, code: name == "codex" ? "node,pnpm" : "", message: "2.0"))) + "ended 0\n";
        if (words.FirstOrDefault(word => word.StartsWith(start)) is { } access)
        {
            string level = access[start.Length..];
            (string Name, string Text)[] parts = [("login", "alex is the default login in wsl.conf"), ("git", "Git: git version 2.5"), .. level == "linux" ? Array.Empty<(string, string)>() : [("node", "Node.js: v24.1.0"), ("browser", "Browser")]];
            if (words.Contains("--verify")) return string.Concat(parts.Select(part => Event("checks", there.Contains(part.Name) ? "ok" : "wrong", message: part.Text))) + (parts.All(part => there.Contains(part.Name)) ? "ended 0\n" : "ended 14\n");
            string did = "";
            for (int at = 0; at < parts.Length; at++)
            {
                At("before the part " + parts[at].Name);
                if (ToolsEnd != 0) return did + Event(parts[at].Name, "failed", 0, 0, "x", "It did not work") + $"ended {ToolsEnd}\n";
                there.Add(parts[at].Name);
                did += Event(parts[at].Name, "start", at + 1, parts.Length) + Event(parts[at].Name, "progress", 50, 100);
            }
            if (words.Contains("--update")) Asked.Add("update " + level);
            return did + Event("", "finished") + "ended 0\n";
        }
        if (words.Contains("--update")) Asked.Add("update " + string.Join(',', wanted));
        if (words.Contains("--have")) return string.Concat(Engine.ToolNames.Select(name => there.Contains(name) ? Event(name, "there") : Event(name, "missing", 5_000_000))) + "ended 0\n";
        if (words.Contains("--verify")) return string.Concat(wanted.Select(name => Event(name, there.Contains(name) ? "ok" : "wrong"))) + (wanted.All(there.Contains) ? "ended 0\n" : "ended 14\n");
        string said = "";
        foreach (string name in wanted)
        {
            At("before the tool " + name);
            if (ToolsEnd != 0) return said + Event(name, "failed", 0, 0, "x", "It did not work") + $"ended {ToolsEnd}\n";
            there.Add(name);
            said += Event("tools", "progress", there.Count * 20, 100);
        }
        return said + Event("", "finished") + "ended 0\n";
    }
    public Func<Linux, string> RoomTool = _ => "used\t1000\npackages\t300\nready\n";
    /// <summary>The person at the window, with the command that it was opened for.</summary>
    public Func<IReadOnlyList<string>, bool> Person = _ => false;
    public Func<string, string> FolderTool = _ => "yes";
    public Task<bool> Type(Guid id, string user, IReadOnlyList<string> command, CancellationToken stop) => Task.FromResult((command.Contains("gh") ? user.Length == 0 || SshAsked.Count > 0 && user == SshAsked[^1].User : command[0].StartsWith("ssh", StringComparison.Ordinal) ? user.Length > 0 : user == "root") && Person(command));
    public Task SkipFirstQuestions(Guid id, CancellationToken stop) { At("before the first questions"); Quiet.Add(id); At("after the first questions"); return Task.CompletedTask; }
    public async Task<string> Say(Guid id, string user, string script, IReadOnlyList<string> values, CancellationToken stop, Action<string>? tells = null)
    {
        At("before a script");
        if (Hangs(script) || HangsIn.Contains(id)) await Task.Delay(Timeout.Infinite, stop);
        var linux = list.First(l => l.Id == id);
        if (linux.State != LinuxState.Ready || !File.Exists(linux.Disk)) throw new Problem(Problem.DiskMissing);
        if (!running.ContainsKey(id))
        {
            // Word for word what WSL said in Windows on 31 December 2026 while it saved a Linux.
            if (busy.Contains(id)) throw new Problem(Problem.WindowsFailed, "An install, uninstall, or conversion is in progress for this distribution.", ("exit", "-1"), ("code", "Wsl/Service/CreateInstance/E_ILLEGAL_STATE_CHANGE"));
            try { Start(linux); }
            catch (IOException error) { throw new Problem(Problem.WindowsFailed, error.Message); }
            Starts.Add(id);
        }
        string said = "";
        if (Damaged.Contains(id)) throw new Problem(Problem.DiskDamaged, "The distribution failed to start because its virtual disk is corrupted.");
        if (Breaks(linux) || Stuck.Contains(id) || StartsAfterRestart) throw new Problem(Problem.LinuxFailed, "It does not start");
        if (user != "root" && NoLogin.Contains(id)) throw new Problem(Problem.LinuxFailed, "su: user does not exist");
        if (script.StartsWith("if [ -d ", StringComparison.Ordinal)) said = FolderTool(values[0]) + "\n";
        if (script == Engine.Script("first.sh") || script == Engine.Script("login.sh"))
        {
            // A number is the one from the list of Windows. It counts only when Linux names nobody itself, and here it always does.
            string who = values[0].StartsWith('#') ? Login(linux) : values[0];
            Write(linux, Disk(who, Inside(linux)));
            if (values.Count > 1) Rights[values[0]] = values[1];
            said = $"ready 1000 {who}\n";
        }
        else if (script == Engine.Script("config.sh"))
        {
            if (values[0] == "set") Configs[id] = [.. values.Skip(1)];
            var set = Configs.GetValueOrDefault(id, ["true", linux.Name.ToLowerInvariant(), "true", "true", "true"]);
            string Is(int at) => set[at] == "true" ? "on" : "off";
            said = values[0] == "set" ? "ready\n" : $"services\t{Is(0)}\ncomputer\t{set[1]}\ndrives\t{Is(2)}\nprograms\t{Is(3)}\nfinds\t{Is(4)}\nready\n";
        }
        else if (script == Engine.Script("people.sh"))
        {
            if (values[0] == "add" && !People.Add(values[1])) throw new Problem(Problem.LinuxFailed, "taken name", ("exit", "3"));
            if (values[0] == "remove" && !People.Remove(values[1])) throw new Problem(Problem.LinuxFailed, "missing user", ("exit", "3"));
            Asked.Add(string.Join(' ', values));
            said = "ready\n";
        }
        else if (script == Engine.Script("access.sh")) said = AccessTool();
        else if (script == Engine.Script("uses.sh")) said = UsesTool(linux);
        else if (script == Engine.Script("clean.sh")) said = "ready\n";
        else if (script == Engine.Script("room.sh")) said = RoomTool(linux);
        else if (script == Engine.Script("update.sh")) said = UpdateTool(linux, values[0]);
        else if (script.Contains("bootstrap-wsl.sh")) said = ToolsTool(linux, script, values);
        else if (script.StartsWith("id -un; . /etc/os-release")) said = $"{running[id]}\n{SystemId(linux)}\n{string.Concat((Lines.GetValueOrDefault(id) ?? []).Select(line => $"{line.Key}={line.Value}\n"))}";
        else if (script == Engine.Script("hold.sh"))
        {
            if (user != "root") throw new Exception("Only root may write the note.");
            var lines = Lines.TryGetValue(id, out var before) ? before : Lines[id] = [];
            foreach (var choice in values.Select(value => value.Split('='))) if (choice[1].Length > 0) lines[choice[0]] = choice[1]; else lines.Remove(choice[0]);
            said = "held\n";
        }
        else if (script == Engine.Script("right.sh")) { Rights[values[0]] = values[1]; said = "ready\n"; }
        else if (script.Contains("wsl-manager-extra.pid")) said = ExtraTool(values);
        else if (script == Engine.Script("git.sh")) said = GitTool(values);
        else if (script == Engine.Script("ssh-root.sh")) { SshAsked.Add((user, values, "")); said = "ready\n"; }
        else if (script.EndsWith(Engine.Script("ssh.sh"), StringComparison.Ordinal)) { SshAsked.Add((user, values, script[..^Engine.Script("ssh.sh").Length])); said = SshTool(values); }
        else if (script == Engine.Script("mine.sh")) said = MineTool(linux);
        else if (script == Engine.Script("volumes.sh")) said = VolumesTool(linux, values);
        else if (script == Engine.Script("projects.sh")) said = ProjectsTool;
        else if (script == Engine.NodeScript) said = HasNode ? "" : "missing\n";
        else if (script == Engine.Script("programs.sh")) said = ProgramsTool;
        else if (script.Contains("wslinfo --networking-mode")) said = Network + "\n";
        else if (script.StartsWith("[ -d /run/systemd/system ]")) said = NeedsStart ? "again\n" : "";
        else if (script.StartsWith("if command -v gh ")) said = ToolsThere.GetValueOrDefault(linux.Id)?.Contains("gh") != true ? "missing\n" : GitHub.Length > 0 ? $"github.com\n  ✓ Logged in to github.com account {GitHub} (keyring)\n" : "You are not logged into any GitHub hosts.\n";
        else if (script == Engine.Script("put.sh")) said = PutTool(linux, values);
        else if (script == Engine.DiskScript) said = user == "root" ? DiskTool(values) : "";
        else if (script == Checkup.Internet) said = Reaches;
        else if (script == Checkup.Writes) said = OnlyRead.Contains(id) ? "read-only\n" : "";
        else if (script == Engine.Script("usual.sh")) said = LostLogin.Contains(id) ? $"root\ngone {values[0]}\n" : running[id] + "\n";
        else if (script == "id -un") said = running[id] + "\n";
        if (EndsIdle) running.Remove(id);
        foreach (string line in said.Split('\n')) tells?.Invoke(line);
        At("after a script");
        return said;
    }

    // ---- The internet
    private sealed class Net(World world) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage ask, CancellationToken stop)
        {
            // The server of CentOS refuses a request that does not say which program asks.
            if (ask.Headers.UserAgent.Count == 0) return new(HttpStatusCode.Forbidden);
            if (world.Web is not null) return await world.Web(ask);
            return world.Answer(ask);
        }
    }
    public HttpResponseMessage Answer(HttpRequestMessage ask, int end = int.MaxValue)
    {
        string address = ask.RequestUri!.ToString(), sha = Convert.ToHexStringLower(SHA256.HashData(Image));
        if (address.EndsWith("DistributionInfo.json")) return new(HttpStatusCode.OK) { Content = new StringContent("""{"ModernDistributions":{"Ubuntu":[{"Name":"Ubuntu-24.04","Amd64Url":{"Url":"https://example.org/24.wsl","Sha256":"0xSHA"}},{"Name":"Ubuntu-26.04","Amd64Url":{"Url":"https://example.org/u.wsl","Sha256":"0xSHA"}}],"Debian":[{"Name":"Debian","Amd64Url":{"Url":"https://example.org/d.wsl","Sha256":"0xSHA"}}]}}""".Replace("0xSHA", "0x" + sha.ToUpperInvariant())) };
        if (address.EndsWith("SHA256SUM")) return new(HttpStatusCode.OK) { Content = new StringContent($"{new string('0', 64)}  CentOS-Stream-Image-WSL-Base.x86_64-10-202601010000.wsl\n{sha}  CentOS-Stream-Image-WSL-Base.x86_64-10-202612010000.wsl\n") };
        long from = ask.Headers.Range?.Ranges.First().From ?? 0;
        if (from >= Image.Length) return new(HttpStatusCode.RequestedRangeNotSatisfiable);
        var content = new StreamContent(new MemoryStream(Image[(int)from..Math.Min(Image.Length, end)]));
        content.Headers.ContentLength = Image.Length - from;
        return new(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = content };
    }

    public void Dispose()
    {
        foreach (string disk in attached.Keys.ToList()) Eject(disk);
        Directory.Delete(Root, true);
    }
}

/// <summary>A task scheduler in memory.</summary>
internal sealed class NextStart : INextStart
{
    public Dictionary<string, string> All { get; } = [];
    public int Writes;
    public string? Read(string name) => All.GetValueOrDefault(name);
    public void Write(string name, string command) { Writes++; All[name] = command; }
    public void Remove(string name) => All.Remove(name);
}

internal sealed class Tasks : ITasks
{
    public Dictionary<string, string> All { get; } = [];
    public int Writes;
    public bool Refuses;
    public string Person => "S-1-5-21-1-2-3-1001";
    public bool Has(string name) => All.ContainsKey(name);
    public void Write(string name, string xml) { if (Refuses) throw new Problem(Problem.NoTask); Writes++; All[name] = xml; }
    public void Remove(string name) => All.Remove(name);
}

/// <summary>The desk of the person on the PC of the tests: its drives are folders, and a window that would open is only counted.</summary>
internal sealed class Desk(World world) : WslManager.App.IDesk
{
    public List<Guid> Opened { get; } = [];
    public List<string> Shown { get; } = [];
    public int Restarts;
    public IReadOnlyList<WslManager.App.PcDrive> Drives => [.. Directory.GetDirectories(world.Root).Where(folder => Path.GetFileName(folder).Length == 1).Order().Select(folder => new WslManager.App.PcDrive(folder, world.Room, 900L << 30))];
    public string SystemDrive => world.In("C");
    public string Person => "Maria Popescu";
    public string Downloads => world.In("C/Downloads");
    public bool HasVirtualization { get; set; } = true;
    public void Open(Guid linux) => Opened.Add(linux);
    public void Open(Guid linux, string folder, string shell) { Opened.Add(linux); Places.Add((folder, shell)); }
    public List<(string Folder, string Shell)> Places { get; } = [];
    public bool HasPowerShell { get; set; }
    public Task GetPowerShell(CancellationToken stop) { HasPowerShell = true; return Task.CompletedTask; }
    public void Edit(string file) => Shown.Add(file);
    public Dictionary<string, string> Folders { get; } = [];
    public string? FolderOf(string name) => Folders.GetValueOrDefault(name);
    public void Show(string folder) => Shown.Add(folder);
    public void ShowFile(string file) => Shown.Add(file);
    public void OpenBin() => Shown.Add("the recycle bin");
    public bool OpenProgram(string name) { Shown.Add(name); return false; }
    public void Restart() => Restarts++;
}

/// <summary>A drive that takes its time. It counts what still comes after its end, and can break in the middle.</summary>
internal sealed class Slow : MemoryStream
{
    private bool isOver;
    public bool Breaks { get; init; }
    public int Late { get; private set; }
    /// <summary>The number of the write that stays under way until Go. Then a stop falls into it for certain, on every computer.</summary>
    public int Holds { get; init; }
    public int Writes { get; private set; }
    public Task Held => held.Task;
    public void Go() => go.TrySetResult();
    private readonly TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously), go = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>What was written, also after the end.</summary>
    public override long Length => written;
    private long written;

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken stop = default)
    {
        if (++Writes == Holds) { held.SetResult(); await go.Task.ConfigureAwait(false); }
        else await Task.Delay(40, stop).ConfigureAwait(false);
        if (isOver) { Late++; throw new ObjectDisposedException("file"); }
        if (Breaks && written > 0) throw new IOException("The drive is gone.");
        written += data.Length;
    }
    protected override void Dispose(bool disposing) { isOver = true; base.Dispose(disposing); }
}
