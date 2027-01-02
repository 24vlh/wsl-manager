using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using WslManager;
using WslManager.App;
using WslManager.Tests;

// What the rules make of a real answer of uses.sh: Checks --uses FILE
if (args is ["--uses", var answer])
{
    var use = Use.Read(File.ReadAllText(answer));
    foreach (var program in use.Programs) Console.WriteLine($"{program.Name,-34} x{program.Count,-3} {program.Login,-8} since {program.Since.ToLocalTime():ddd HH:mm}  {program.Folder}  {string.Join(' ', program.Ports)}");
    Console.WriteLine($"{use.Terminals} open terminals");
    foreach (var disk in use.Disks) Console.WriteLine($"{disk.Kind} {disk.Folder} from {disk.Source}, {disk.Bytes >> 30} GB, {disk.Free >> 30} free");
    return 0;
}
if (args is ["--ways", var windowFile, var wordsFile, var scriptsFolder, var allowed]) return Ways.Run(windowFile, wordsFile, scriptsFolder, allowed);
if (args is ["--systems", var cache, .. var which]) return await Systems.Run(cache, which.FirstOrDefault(one => one != "--online") ?? "", which.Contains("--online"));

// A fault in work that nobody waits for any more. The app would report it as an unexpected error, long after its cause.
List<string> unheard = [];
TaskScheduler.UnobservedTaskException += (_, e) => { e.SetObserved(); lock (unheard) unheard.Add(e.Exception.InnerException?.ToString() ?? ""); };
void Listen(string when) { GC.Collect(); GC.WaitForPendingFinalizers(); lock (unheard) { var all = unheard.ToArray(); unheard.Clear(); Check(all.Length == 0, $"{when}, {all.Length} faults that nobody heard: {all.FirstOrDefault()}"); } }

var clock = Stopwatch.StartNew();
int passed = 0, failed = 0, cuts = 0, every = 0;
string only = args.FirstOrDefault() ?? "";
// The folders of the invented people in these tests.
const string Alex = "/home/alex", Maria = "/home/maria", Profile = @"C:\Users\a";
// "2/4" is the second of four parts, so that they can run side by side. What stands before the colon of a name stays together, because its later tests use what the first one counted.
int[] share = only.Split('/') is [var mine, var of] && int.TryParse(mine, out int part) && int.TryParse(of, out int parts) ? [part, parts] : [];
if (share.Length > 0) only = "";
List<string> groups = [];
var side = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / Math.Max(2, share.LastOrDefault()), 2, 8) };

void Check(bool right, string wrong) { if (!right) throw new Exception(wrong); }
// "always" is for a test that others need, also when only those were asked for.
async Task Test(string name, Func<Task> test, bool always = false)
{
    if (!always && !name.Contains(only, StringComparison.OrdinalIgnoreCase)) return;
    every++;
    if (share is [var own, var all])
    {
        string group = name.Split(": ")[0];
        if (!groups.Contains(group)) groups.Add(group);
        if (groups.IndexOf(group) % all != own - 1) return;
    }
    try { await test(); passed++; }
    catch (Exception error) { failed++; Console.WriteLine($"FAILED  {name}\n        {error.Message.ReplaceLineEndings("\n        ")}\n        {string.Join("\n        ", (error.StackTrace ?? "").Split('\n').Where(line => line.Contains(".cs:")).Take(4).Select(line => line.Trim()))}"); }
}
async Task<Problem> Refused(Func<Task> work)
{
    try { await work(); }
    catch (Problem problem) { return problem; }
    throw new Exception("It was not refused.");
}

byte[] Bytes(int seed, int size) { var bytes = new byte[size]; new Random(seed).NextBytes(bytes); return bytes; }
byte[] today = Bytes(1, 100_000), old = Bytes(2, 80_000), other = Bytes(3, 9_000);

// A PC with a Linux in use, a neighbour, and a backup from December.
async Task<World> Pc(bool runs = true)
{
    var world = new World();
    var before = world.Put("Before", "D/WSL/Before", "alex", old);
    var engine = world.Boot();
    await engine.Run(engine.Backup(Target.Of(before), world.In("Backups"), "the good one", null, new DateTime(2026, 12, 12, 9, 15, 0)));
    Check(File.Exists(Saved(world)), "The first backup is missing: " + engine.Unfinished().FirstOrDefault()?.Note.ProblemCode);
    await engine.Run(engine.Remove(Target.Of(world.Named("Before")), "before"));
    world.Put("CentOS9", "D/WSL/CentOS9", "alex", today, isDefault: true, runs: runs);
    world.Put("Debian", "D/WSL/Debian", "maria", other);
    Directory.CreateDirectory(world.In("E/Linux")); // Another drive.
    return world;
}
// A PC as one job needs it. For the last two the disk of CentOS9 was seen once, and then its drive got another letter.
async Task<World> PcFor(string job)
{
    var world = await Pc();
    if (job is "use a missing disk" or "take off the list")
    {
        world.Reopen().Look();
        world.Lose("CentOS9", "F/Linux/CentOS9");
    }
    if (job is "add a disk" or "bring a disk in as a copy")
    {
        Directory.CreateDirectory(world.In("G/Found"));
        File.WriteAllBytes(world.In("G/Found/old.vhdx"), World.Disk("alex", old));
    }
    if (job is "repair") world.Stuck.Add(world.Named("CentOS9").Id);
    if (job is "convert") world.MakeOld("CentOS9");
    if (job is "rebuild") Worn(world);
    return world;
}
// A Linux with a volume of Podman, and what its login has in the home folder.
void Worn(World world)
{
    var linux = world.Named("CentOS9");
    world.Write(linux, World.Disk("alex", today, other));
    if (!world.IsRunning(linux)) world.Disconnect(linux.Disk);
    world.MineTool = one => one.Name != "CentOS9" ? "ready\n" : $"user\talex\t1000\nhome\t{World.Me}\nrange\t100000\t65536\nitem\td\t{today.Length}\t{new string('a', 140)}\nitem\td\t50\t.cache\nitem\td\t0\t.local\nodd\nvolume\tdata\t{other.Length}\t{World.Volume}\t{{\"use\":\"shop\"}}\nother\tshared\nready\n";
}
Job Fresh(World world, Engine engine, LinuxUse? seen = null) => engine.Rebuild(Centos(world), Distro.Ubuntu, "Fresh", world.In("D/WSL/Fresh"), world.In("Backups"), engine.DataOf(Centos(world)).GetAwaiter().GetResult(), AdminRight.Asks, seen, new DateTime(2026, 12, 24));
FoundDisk Lost(World world, Engine engine) => engine.FindDisk(Centos(world)).GetAwaiter().GetResult() is [{ Match: DiskMatch.Same } disk, ..] ? disk : throw new Exception("The disk was not found.");
string Saved(World world) => world.In("Backups/Before-20261212-091500.tar.gz");
/// <summary>One of the small disks that make.sh made with the usual tools of Linux.</summary>
string RealDisk(string name, string folder, string file = "ext4.vhdx")
{
    Directory.CreateDirectory(folder);
    using var packed = new GZipStream(typeof(World).Assembly.GetManifestResourceStream(name + ".vhdx.gz")!, CompressionMode.Decompress);
    using var disk = File.Create(Path.Combine(folder, file));
    packed.CopyTo(disk);
    return disk.Name;
}
void NothingAside(World w) => Check(!Directory.Exists(w.In(w.DataFolder + "/Aside")) || !Directory.EnumerateFileSystemEntries(w.In(w.DataFolder + "/Aside")).Any(), "The empty folder is left.");
Target Centos(World world) => Target.Of(world.Named("CentOS9"));

void Moved(World w)
{
    var now = w.Named("CentOS9");
    Check(w.All.Count == 2 && now.Folder == w.In("E/Linux/CentOS9") && w.Inside(now).SequenceEqual(today) && now.IsDefault, "It is not in the new folder: " + w.Picture());
    Check(!Directory.Exists(w.In("D/WSL/CentOS9")), "The old folder is left: " + w.Picture());
}

// ---- Every job, with the power cut at every single effect. Afterwards either it is complete, or everything is as before. There is no third result.
var jobs = new (string Name, Func<World, Engine, Job> Start, Action<World> Complete)[]
{
    ("install", (w, e) => e.Install(Distro.Ubuntu, "Ubuntu-26.04", w.In("D/WSL/Ubuntu-26.04"), "alex", AdminRight.Asks, true), w =>
    {
        var made = w.Named("Ubuntu-26.04");
        Check(w.Login(made) == "alex" && w.Inside(made).SequenceEqual(w.Work) && made.IsDefault && w.Quiet.Contains(made.Id) && w.Rights["alex"] == "asks", "The new Linux is not complete.");
        Check(w.All.Count == 3 && w.Inside(w.Named("CentOS9")).SequenceEqual(today), "The others changed.");
    }),
    ("backup", (w, e) => e.Backup(Centos(w), w.In("Backups"), "before the update", null, new DateTime(2026, 12, 24)), w =>
    {
        string file = w.In("Backups/CentOS9-20261224-000000.tar.gz");
        using var unpacked = new MemoryStream();
        using (var zip = new GZipStream(File.OpenRead(file), CompressionMode.Decompress)) zip.CopyTo(unpacked);
        Check(unpacked.ToArray().SequenceEqual(World.Disk("alex", today)), "The backup is not complete.");
        Check(Description.Read(file + ".json") is { User: "alex", Remark: "before the update", System: "CentOS", Release: "CentOS Stream 10 (Coughlan)" }, "The description is not right: " + File.ReadAllText(file + ".json"));
        Check(!Directory.EnumerateFiles(Path.GetDirectoryName(file)!, "*.unfinished").Any(), "A half file is left.");
        Check(w.All.Count == 2 && w.Inside(w.Named("CentOS9")).SequenceEqual(today), "The Linux changed.");
    }),
    ("back up the whole disk", (w, e) => e.Backup(Centos(w), w.In("Backups"), "before the update", null, new DateTime(2026, 12, 24), true), w =>
    {
        string file = w.In("Backups/CentOS9-20261224-000000.vhdx");
        // It runs again by now, and WSL has its disk.
        Check(File.ReadAllBytes(file).SequenceEqual(w.Raw(w.Named("CentOS9").Disk)), "The backup is not the disk.");
        Check(Description.Read(file + ".json") is { Name: "CentOS9", Remark: "before the update", System: "CentOS", Sha256.Length: 64 } about && about.Bytes == new FileInfo(file).Length, "The description is not right: " + File.ReadAllText(file + ".json"));
        Check(!Directory.EnumerateFiles(Path.GetDirectoryName(file)!, "*.unfinished").Any(), "A half file is left.");
        Check(w.All.Count == 2 && w.Inside(w.Named("CentOS9")).SequenceEqual(today), "The Linux changed.");
    }),
    ("restore", (w, e) => e.Restore(Saved(w), "Old", w.In("D/WSL/Old")), w =>
    {
        Check(w.Login(w.Named("Old")) == "alex" && w.Inside(w.Named("Old")).SequenceEqual(old), "The restored Linux is not complete.");
        Check(w.All.Count == 3 && w.Named("CentOS9").IsDefault, "The others changed.");
    }),
    ("go-back", (w, e) => e.GoBack(Centos(w), Saved(w), w.In("D/WSL/CentOS9-2"), w.In("Backups"), null, new DateTime(2026, 12, 24)), w =>
    {
        var now = w.Named("CentOS9");
        Check(w.All.Count == 2 && w.Inside(now).SequenceEqual(old) && w.Login(now) == "alex" && now.IsDefault, "The old state is not there: " + w.Picture());
        Check(!Directory.Exists(w.In("D/WSL/CentOS9")), "The folder of the one before is left.");
        Check(File.Exists(w.In("Backups/CentOS9-20261224-000000.tar.gz.json")), "Today was not saved.");
    }),
    ("move", (w, e) => e.Move(Centos(w), w.In("E/Linux/CentOS9")), Moved),
    ("move on the same drive", (w, e) => { w.IsOneDrive = true; return e.Move(Centos(w), w.In("E/Linux/CentOS9")); }, Moved),
    ("tools", (w, e) => e.AddTools(Centos(w), ["node", "git"], new Dictionary<string, string> { ["node"] = "22" }), w =>
    {
        Check(w.Lines[w.Named("CentOS9").Id] is { Count: 1 } kept && kept["node"] == "22", "The chosen version is not kept.");
        Check(w.ToolsThere[w.Named("CentOS9").Id].SetEquals(["git", "node"]), "The tools are not there.");
        Check(w.All.Count == 2 && w.Inside(w.Named("CentOS9")).SequenceEqual(today), "The Linux changed.");
    }),
    ("update", (w, e) => { w.Outdated[Centos(w).Id] = (3, 4); return e.Update(Centos(w)); }, w =>
    {
        Check(w.Outdated[w.Named("CentOS9").Id] == (0, 0), "Something is still old: " + w.Outdated[w.Named("CentOS9").Id]);
        Check(w.All.Count == 2 && w.Inside(w.Named("CentOS9")).SequenceEqual(today), "The Linux changed.");
    }),
    ("setup", (w, e) => e.SetUp(Centos(w), SetupLevel.Core), w =>
    {
        Check(w.ToolsThere[w.Named("CentOS9").Id].SetEquals(["login", "git", "node", "browser"]), "It is not set up.");
        Check(w.All.Count == 2 && w.Inside(w.Named("CentOS9")).SequenceEqual(today), "The Linux changed.");
    }),
    ("android", (w, e) => e.AddAndroid(Centos(w)), w => Check(w.ExtraThere.SetEquals([Engine.AndroidScript]) && w.All.Count == 2 && w.Inside(w.Named("CentOS9")).SequenceEqual(today), "Android is not there, or the Linux changed.")),
    ("browser-tests", (w, e) => e.AddBrowserTests(Centos(w), Alex + "/shop", true), w => Check(w.ExtraThere.SetEquals([Engine.BrowserScript + " --project-dir=" + Alex + "/shop"]) && w.All.Count == 2 && w.Inside(w.Named("CentOS9")).SequenceEqual(today), "The browsers are not there, or the Linux changed.")),
    ("rebuild", (w, e) => Fresh(w, e), w =>
    {
        var made = w.Named("Fresh");
        string home = w.Home(made), volume = Path.Combine(home, ".local/share/containers/storage/volumes/data/_data/rows");
        Check(w.Login(made) == "alex" && w.Quiet.Contains(made.Id) && w.Rights["alex"] == "asks", "The new Linux is not complete.");
        Check(File.ReadAllBytes(Path.Combine(home, new string('a', 140), "work")).SequenceEqual(today), "The files of the person did not come.");
        Check(File.ReadAllBytes(volume).SequenceEqual(other) && w.GivenOwners["data/_data/rows"] == 999 && w.GivenOwners["data/_data"] == 0, "The volume did not come, or belongs to somebody else.");
        Check(w.All.Count == 3 && w.Inside(w.Named("CentOS9")).SequenceEqual(today) && w.Named("CentOS9").IsDefault, "The old one changed.");
        Check(Description.Read(w.In("Backups/CentOS9-20261224-000000.tar.gz.json")) is { User: "alex" }, "It is not saved.");
    }),
    ("repair", (w, e) => e.Repair(Centos(w)), w =>
    {
        Check(!w.Stuck.Contains(w.Named("CentOS9").Id) && w.All.Count == 2 && w.Inside(w.Named("CentOS9")).SequenceEqual(today), "It does not start, or it changed.");
    }),
    ("convert", (w, e) => e.ConvertOld(Centos(w)), w =>
    {
        var now = w.Named("CentOS9");
        Check(w.All.Count == 2 && now is { Generation: 2, IsDefault: true, State: LinuxState.Ready } && w.Inside(now).SequenceEqual(today) && w.Login(now) == "alex", "It is not converted: " + w.Picture());
    }),
    ("copy", (w, e) => e.Copy(Centos(w), "Second", w.In("D/WSL/Second")), w =>
    {
        Check(w.All.Count == 3 && w.Inside(w.Named("Second")).SequenceEqual(today) && w.Login(w.Named("Second")) == "alex", "The second one is not complete.");
        Check(w.Inside(w.Named("CentOS9")).SequenceEqual(today) && w.Named("CentOS9").IsDefault, "The first one changed.");
    }),
    ("copy with the rights of the folder", (w, e) => e.Copy(Centos(w), "Second", w.In("D/WSL/Second"), null, true), w =>
    {
        Check(w.All.Count == 3 && w.Inside(w.Named("Second")).SequenceEqual(today) && w.Inside(w.Named("CentOS9")).SequenceEqual(today), "One of them is not complete.");
        Check(w.Given.SequenceEqual([(w.In("D/WSL/CentOS9"), w.In("D/WSL/Second"))]), "The rights: " + string.Join(", ", w.Given));
    }),
    ("move with the rights of the folder", (w, e) => e.Move(Centos(w), w.In("E/Linux/CentOS9"), null, true), w =>
    {
        Moved(w);
        Check(w.Given.SequenceEqual([(w.In("D/WSL/CentOS9"), w.In("E/Linux/CentOS9"))]), "The rights: " + string.Join(", ", w.Given));
    }),
    ("shrink", (w, e) => e.Shrink(Centos(w), true), w => Check(w.Shrinks > 0 && w.All.Count == 2 && w.Inside(w.Named("CentOS9")).SequenceEqual(today), "It is not as it was.")),
    ("remove", (w, e) => e.Remove(Centos(w), "CentOS9"), w =>
    {
        Check(w.All.Count == 1 && !Directory.Exists(w.In("D/WSL/CentOS9")), "It is not gone: " + w.Picture());
    }),
    ("use a missing disk", (w, e) => e.UseDisk(Centos(w), Lost(w, e)), w =>
    {
        var now = w.Named("CentOS9");
        Check(w.All.Count == 2 && now.Disk == w.In("F/Linux/CentOS9/ext4.vhdx") && w.Inside(now).SequenceEqual(today) && now.IsDefault, "It does not lead to its disk: " + w.Picture());
    }),
    ("add a disk", (w, e) => e.AddDisk(e.DiskIn(w.In("G/Found/old.vhdx"))!, "Found", true), w =>
    {
        var now = w.Named("Found");
        Check(w.All.Count == 3 && now.Disk == w.In("G/Found/old.vhdx") && w.Inside(now).SequenceEqual(old) && w.Login(now) == "alex" && !now.IsDefault, "It is not on the list with its disk: " + w.Picture());
        NothingAside(w);
    }),
    ("bring a disk in as a copy", (w, e) => e.BringDisk(e.DiskIn(w.In("G/Found/old.vhdx"))!, "Found", w.In("E/Linux/Found"), true), w =>
    {
        var now = w.Named("Found");
        Check(w.All.Count == 3 && now.Disk == w.In("E/Linux/Found/ext4.vhdx") && w.Inside(now).SequenceEqual(old) && w.Login(now) == "alex" && !now.IsDefault, "The copy is not on the list: " + w.Picture());
        Check(File.ReadAllBytes(w.In("G/Found/old.vhdx")).SequenceEqual(World.Disk("alex", old)) && Directory.GetFileSystemEntries(w.In("G/Found")).Length == 1, "The disk of the person changed.");
    }),
    ("take files out", (w, e) => e.TakeOut(Saved(w), ["home", "etc/passwd"], w.In("E/Taken")), w =>
    {
        Check(File.ReadAllBytes(Directory.GetFiles(w.In("E/Taken/home"), "work", SearchOption.AllDirectories).Single()).SequenceEqual(old), "The file is another one.");
        Check(File.Exists(w.In("E/Taken/passwd")) && Directory.GetFileSystemEntries(w.In("E/Taken")).Length == 2, "Not exactly what was chosen is there.");
        Check(w.All.Count == 2 && w.Inside(w.Named("CentOS9")).SequenceEqual(today), "A Linux changed.");
    }),
    ("put files back", (w, e) => e.PutBack(Centos(w), Saved(w), ["home", "etc/passwd"], "From backup"), w =>
    {
        string into = Path.Combine(w.Home(w.Named("CentOS9")), "From backup");
        Check(File.ReadAllBytes(Directory.GetFiles(Path.Combine(into, "home"), "work", SearchOption.AllDirectories).Single()).SequenceEqual(old), "The file is another one.");
        Check(File.Exists(Path.Combine(into, "passwd")) && Directory.GetFileSystemEntries(into).Length == 2, "Not exactly what was chosen is there.");
        Check(Directory.GetFileSystemEntries(w.Home(w.Named("CentOS9"))).Length == 1, "Something else is in the home.");
        Check(w.All.Count == 2 && w.Inside(w.Named("CentOS9")).SequenceEqual(today), "The Linux itself changed.");
    }),
    ("check a backup", (w, e) => e.CheckBackup(Saved(w)), w =>
    {
        Check(w.All.Count == 2 && w.Inside(w.Named("CentOS9")).SequenceEqual(today), "A Linux changed.");
        Check(w.Reopen().BackupsOf("Before") is [{ Checked: not null, IsDamaged: false }], "It is not remembered when it was checked.");
    }),
    ("rename", (w, e) => e.Rename(Centos(w), "Office"), w =>
    {
        var now = w.Named("Office");
        Check(w.All.Count == 2 && now.Folder == w.In("D/WSL/CentOS9") && now.IsDefault && w.Inside(now).SequenceEqual(today), "It is not the same Linux with another name: " + w.Picture());
    }),
    ("try a backup", (w, e) => e.TryBackup(Saved(w), w.In("E/Linux")), w =>
    {
        Check(w.All.Count == 2 && w.Inside(w.Named("CentOS9")).SequenceEqual(today), "The trial is still there, or a Linux changed: " + w.Picture());
        Check(!Directory.Exists(w.In("E/Linux")) || !Directory.EnumerateFileSystemEntries(w.In("E/Linux")).Any(), "Something of the trial is left: " + w.Picture());
        Check(File.Exists(Saved(w)), "The backup is gone.");
    }),
    ("save a backup to another folder", (w, e) => e.CopyBackup(Saved(w), w.In("E/Kept")), w =>
    {
        string second = w.In("E/Kept/" + Path.GetFileName(Saved(w)));
        Check(File.ReadAllBytes(second).SequenceEqual(File.ReadAllBytes(Saved(w))) && File.ReadAllBytes(second + ".json").SequenceEqual(File.ReadAllBytes(Saved(w) + ".json")), "The second one is another one: " + w.Picture());
        Check(Directory.GetFileSystemEntries(w.In("E/Kept")).Length == 2, "Something else is in the folder: " + w.Picture());
        Check(w.Reopen().BackupsOf("Before") is [{ Proof: Proof.Own, IsForeign: false }, { Proof: Proof.Own, IsForeign: false }], "Not both are on the list.");
    }),
    ("take off the list", (w, e) => e.TakeOff(Centos(w), "centos9"), w =>
    {
        Check(w.All.Count == 1 && w.Whole(w.In("F/Linux/CentOS9/ext4.vhdx")).SequenceEqual(today), "It is on the list still, or its disk is gone: " + w.Picture());
        NothingAside(w);
    })
};

void Neighbour(World world) => Check(world.Named("Debian") is var debian && world.Login(debian) == "maria" && world.Inside(debian).SequenceEqual(other), "The neighbour changed.");
// At every moment the person has a complete Linux of today, or its complete backup, or the job is over.
void Safe(World world, string kind)
{
    bool lives = kind == "convert" && world.InsideOld(world.In("D/WSL/CentOS9")).SequenceEqual(today) || world.All.Any(linux => File.Exists(linux.Disk) && linux.State == LinuxState.Ready && world.Inside(linux).SequenceEqual(today))
        // On one drive the disk is for a moment where the list of Windows does not say it yet. It is whole, and going on finds it.
        || kind == "move on the same drive" && world.Whole(world.In("E/Linux/CentOS9/ext4.vhdx")).SequenceEqual(today)
        || world.Whole(world.In("F/Linux/CentOS9/ext4.vhdx")).SequenceEqual(today);
    bool saved = File.Exists(world.In("Backups/CentOS9-20261224-000000.tar.gz"));
    Check(lives || kind == "remove" || kind == "go-back" && saved, "Nothing complete is left.");
}

foreach (var (name, start, complete) in jobs)
{
    int moments = 0;
    await Test(name + ": works", async () =>
    {
        using var world = await PcFor(name);
        var engine = world.Reopen();
        var job = start(world, engine);
        var seen = new List<JobProgress>();
        job.Changed += progress => { lock (seen) seen.Add(progress); };
        await engine.Run(job);
        moments = world.Moments; // Before anything else is asked, because each new start of the app counts from the beginning.
        Check(job.Note.State == JobState.Done, $"{job.Note.State} {job.Note.ProblemCode} {job.Note.ProblemDetail}");
        complete(world); Neighbour(world);
        Check(engine.Unfinished().Count == 0, "It is still open.");
        Check(seen[^1].State == JobState.Done && seen[^1].Steps.All(step => step.State == StepState.Done), "The progress does not end.");
        if (name is "backup" or "move" or "copy" or "shrink") Check(world.Runs("CentOS9"), "It does not run again.");
    }, always: only.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase));
    await Test(name + ": works when WSL ends every Linux that nobody uses", async () =>
    {
        using var world = await PcFor(name);
        world.EndsIdle = true;
        var job = start(world, world.Reopen());
        world.Starts.Clear();
        await job.Engine.Run(job);
        Check(job.Note.State == JobState.Done, $"{job.Note.State} {job.Note.ProblemCode} {job.Note.ProblemDetail}");
        complete(world); Neighbour(world);
        if (name is "backup") Check(world.Starts is [var one] && one == world.Named("CentOS9").Id, "It was not started again once.");
    });

    foreach (string after in (string[])["goes on", "goes on without a restart", "goes on while WSL ends every idle Linux", "is given up", "is cut again and goes on", "is cut while it is given up", "goes on from a moved folder", "is given up from a moved folder"])
        await Test($"{name}: {after} after a cut at each moment", async () =>
        {
            Check(moments > 0, "No moment to cut at.");
            await Parallel.ForEachAsync(Enumerable.Range(1, moments), side, async (at, _) =>
            {
                using var world = await PcFor(name);
                string before = world.Picture();
                var known = Note.Read(world.In("Data/Jobs")).Select(note => note.Id).ToHashSet();
                world.EndsIdle = after.Contains("idle");
                var engine = world.Reopen(at);
                string where = "";
                try
                {
                    try { await engine.Run(start(world, engine)); }
                    catch (PowerCut) { }
                    where = world.Where[^1];
                    Interlocked.Increment(ref cuts);
                    Safe(world, name); Neighbour(world);

                    for (int more = 1; ; more++)
                    {
                        // The second program is cut too, a little later each time, until one comes through.
                        bool cutsAgain = after.StartsWith("is cut");
                        if (more == 1 && after.Contains("moved")) world.MoveData();
                        engine = after.Contains("without") ? world.Reopen() : world.Boot(cutsAgain ? more * 6 + at % 6 : 0);
                        var open = engine.Unfinished();
                        Check(open.Count <= 1, "More than one job is open.");
                        if (open.Count == 0) break;
                        var job = open[0];
                        // Whoever opens this Linux by its name now may work in the new one. Then giving up must not be possible, because it would delete that work.
                        if (world.All.FirstOrDefault(linux => linux.Name == "CentOS9") is { } used && used.Folder != world.In("D/WSL/CentOS9") && File.Exists(used.Disk)) Check(job.HasSwitched, "Giving up would delete what the person did since.");
                        try
                        {
                            if (after.Contains("given up") && !job.HasSwitched) await engine.GiveUp(job);
                            else await engine.Run(job);
                            Check(job.Note.State is JobState.Done or JobState.GivenUp, $"{job.Note.State} {job.Note.ProblemCode} {job.Note.ProblemDetail}");
                            break;
                        }
                        catch (PowerCut) { Interlocked.Increment(ref cuts); Safe(world, name); Neighbour(world); }
                        Check(more < 500, "It never ends.");
                    }
                    engine = world.Reopen();
                    var note = Note.Read(engine.NotesFolder).LastOrDefault(one => !known.Contains(one.Id));
                    if (after.Contains("moved")) { NothingAside(world); Check(!Directory.Exists(world.In("Data")), "It writes into the folder from before."); }
                    if (note is null) { Check(world.Picture() == before, "Something changed before the job was written down."); return; }
                    if (note.State == JobState.Done) complete(world);
                    else Check(world.Picture() == before, $"It is not as before.\n{before}\n==\n{world.Picture()}");
                    Neighbour(world);
                    Check(!Directory.EnumerateFileSystemEntries(world.Root, "*.unfinished", SearchOption.AllDirectories).Any(path => !path.StartsWith(world.In("Data"))), "A half file is left."); // The app writes over its own.
                }
                catch (Exception error) when (error is not PowerCut) { throw new Exception($"Cut {at} of {moments}, {where}: {error.Message}", error); }
            });
        });

    await Test(name + ": is stopped by the person at each moment, then given up", async () =>
    {
        Check(moments > 0, "No moment to stop at.");
        await Parallel.ForEachAsync(Enumerable.Range(1, moments), side, async (at, _) =>
        {
            using var world = await PcFor(name);
            string before = world.Picture();
            var engine = world.Reopen();
            using var stop = new CancellationTokenSource();
            world.Meanwhile = _ => { if (world.Moments == at) stop.Cancel(); };
            Job job;
            try { job = start(world, engine); } catch (OperationCanceledException) { return; }
            await engine.Run(job, stop.Token);
            Safe(world, name); Neighbour(world);
            if (job.Note.State == JobState.Done) { complete(world); return; }
            Check(job.Note.State == JobState.Stopped, $"Stop at {at}: {job.Note.State} {job.Note.ProblemCode} {job.Note.ProblemDetail}");
            if (name is "backup" or "move" or "copy" or "shrink" && !job.HasSwitched) Check(world.Runs("CentOS9"), $"Stop at {at}: it does not run again.");
            if (job.HasSwitched) { await engine.Run(job); complete(world); return; }
            await engine.GiveUp(job);
            Check(world.Picture() == before, $"Stop at {at}: it is not as before.\n{before}\n==\n{world.Picture()}");
        });
    });
}

// ---- A Linux in use, and work that is done in it meanwhile
await Test("no script of the engine changes anything through sudo", () =>
{
    // The sudo of Ubuntu 26.04 stops for good when a program reads its output and what it runs touches the terminal. So everything runs as root from the start. Asking what sudo allows is no change.
    var all = typeof(Engine).Assembly.GetManifestResourceNames().Where(name => name.EndsWith(".sh")).ToArray();
    Check(all.Length > 3, "The scripts were not found.");
    foreach (string name in all)
    {
        using var text = new StreamReader(typeof(Engine).Assembly.GetManifestResourceStream(name)!);
        foreach (string line in text.ReadToEnd().Split('\n').Where(line => !line.TrimStart().StartsWith('#') && !System.Text.RegularExpressions.Regex.IsMatch(line, @"^\s*(declare -A )?\w+=\("))) // A list of packages names sudo too.
            Check(!System.Text.RegularExpressions.Regex.IsMatch(line, @"(^|[;&|({]|\b(then|do|else|exec|if|!)\b)\s*sudo\s+(?!-l\b|\./)"), $"{name}: {line.Trim()}"); // The help of a script says how a person starts it: sudo ./name.
    }
    return Task.CompletedTask;
});

await Test("programs have the names that a person knows, and what belongs to the system is left out", () =>
{
    // As a real Linux with systemd says it. PID, parent, name, terminal, group, call, script, folder.
    (int Pid, int Parent, string Name, int Terminal, string Group, string Call, string Script, string Folder)[] all =
    [
        (1, 0, "systemd", 0, "/init.scope", "/sbin/init", "", "/"), (2, 1, "init-systemd(Ub", 0, "/non-systemd", "/init", "", "/"), (3, 2, "plan9", 0, "/non-systemd", "plan9", "", "/"),
        (10, 1, "systemd-resolve", 0, "/system.slice/systemd-resolved.service", "/usr/lib/systemd/systemd-resolved", "", "/"), (11, 1, "sshd", 0, "/system.slice/ssh.service", "sshd: /usr/sbin/sshd -D", "", "/"),
        (12, 1, "cron", 0, "/system.slice/cron.service", "/usr/sbin/cron", "", "/"), (13, 1, "postgres", 0, "/system.slice/system-postgresql.slice/postgresql@18-main.service", "/usr/lib/postgresql/18/bin/postgres", "", "/"),
        // The session that WSL opens for the login, with a shell that nobody sees.
        (20, 1, "login", 5, "/user.slice/user-1000.slice/session-c1.scope", "/bin/login -f", "", "/"), (21, 20, "bash", 5, "/user.slice/user-1000.slice/session-c1.scope", "-bash", "", "/home/alex"),
        (22, 1, "systemd", 0, "/user.slice/user-1000.slice/user@1000.service/init.scope", "/usr/lib/systemd/systemd", "", "/"),
        (23, 1, "ssh-agent", 0, "/non-systemd", "ssh-agent", "", "/"),
        // Two windows: one with a server, one in which nothing runs. And one that was left over from a window that is closed.
        (30, 2, "SessionLeader", 0, "/non-systemd", "/init", "", "/"), (31, 30, "Relay(32)", 0, "/non-systemd", "/init", "", "/"), (32, 31, "bash", 6, "/non-systemd", "-bash", "", "/home/alex"),
        (33, 32, "npm run dev", 6, "/non-systemd", "npm run dev", "", "/projects/shop"), (34, 33, "node", 6, "/non-systemd", "node", "vite.js", "/projects/shop"),
        (40, 31, "bash", 7, "/non-systemd", "-bash", "", "/home/alex"), (50, 2, "python3", 0, "/non-systemd", "python3", "train.py", Alex + "/model"), (51, 2, "python3", 0, "/non-systemd", "python3", "train.py", Alex + "/model"),
        (60, 31, "sudo", 8, "/non-systemd", "sudo", "", "/"), (61, 60, "apt", 8, "/non-systemd", "apt", "", "/"),
        (70, 1, "nginx", 0, "/system.slice/docker-0a1b.scope", "nginx: master process", "", "/"),
        (80, 31, "node", 0, "/non-systemd", Alex + "/.vscode-server/bin/1/node", "server-main.js", "/home/alex"),
        // This question.
        (90, 31, "sh", 0, "/non-systemd", "/bin/sh", "", "/"), (91, 90, "awk", 0, "/non-systemd", "awk", "", "/")
    ];
    string said = "me\t90\nboot\t1800000000\n" + string.Concat(all.Select(one => $"stat\t{one.Pid} ({one.Name}) S {one.Parent} 1 1 {one.Terminal} -1 0 0 0 0 0 0 0 0 0 20 0 1 0 {one.Pid * 100} 0 0\ngroup\t{one.Pid}\t{one.Group}\ncall\t{one.Pid}\t{one.Call}\n{(one.Script.Length > 0 ? $"script\t{one.Pid}\t{one.Script}\n" : "")}in\t{one.Pid}\talex\t{one.Folder}\n"))
        + "port\t10\t0035\nport\t11\t0016\nport\t13\t1538\nport\t34\t1435\n"
        + "mount\t80 1 8:48 / / rw - ext4 /dev/sdd rw\nmount\t81 80 8:64 / /projects rw - ext4 /dev/sde rw\nmount\t82 80 8:16 /headers /usr/src/linux ro - ext4 /dev/sdb ro\nmount\t83 80 0:73 / /mnt/c rw - 9p C:\\134 rw\nmount\t84 80 8:48 /srv " + Alex + "/my\\040files rw - ext4 /dev/sdd rw\nmount\t85 80 0:99 / /team rw - nfs4 nas:/team rw\n"
        + "room\t53687091200\t1073741824\t/dev/sde 53687091200 1 1073741824 98% /projects\nready\n";
    var use = Use.Read(said);
    string programs = string.Join(", ", use.Programs.Select(program => $"{program.Name}{(program.Count > 1 ? " x" + program.Count : "")}{string.Concat(program.Ports.Select(port => ":" + port))} {program.Folder}".Trim()));
    Check(programs == "postgresql@18-main:5432, npm run dev:5173 /projects/shop, python3 train.py x2 " + Alex + "/model, apt /, nginx: master process /, Visual Studio Code /home/alex", programs);
    Check(use.Terminals == 1 && !use.IsFree, "Terminals: " + use.Terminals);
    Check(string.Join(", ", use.Disks.Select(disk => $"{disk.Folder} {disk.Kind} {disk.Bytes >> 30}")) == "/projects disk 50, /team network 0", string.Join(", ", use.Disks));
    Check(use.Yes.Split(' ').Length == 7, use.Yes);
    return Task.CompletedTask;
});
await Test("a Linux of another program is named, and no job changes it", async () =>
{
    using var world = await Pc();
    Linux Of(string name, string folder) => new(Guid.NewGuid(), name, folder);
    foreach (var (linux, owner) in ((Linux, string)[])[(Of("docker-desktop", Profile + @"\AppData\Local\Docker\wsl\main"), "Docker Desktop"), (Of("Other", @"D:\Docker\wsl\disk"), "Docker Desktop"), (Of("rancher-desktop-data", @"C:\x"), "Rancher Desktop"), (Of("podman-machine-default", @"C:\x"), "Podman"), (Of("Ubuntu", @"D:\Linux\docker"), ""), (Of("docker", @"D:\wsl\Docker"), "")])
        Check(Engine.Owner(linux) == owner, $"{linux.Name}: {Engine.Owner(linux)}");
    var docker = Target.Of(world.Put("docker-desktop", "C/Docker/wsl/main", "root", other, runs: true));
    var engine = world.Reopen();
    string before = world.Picture();
    foreach (Func<Job> work in (Func<Job>[])[() => engine.Backup(docker, world.In("Backups")), () => engine.Move(docker, world.In("E/Linux/x")), () => engine.Copy(docker, "x", world.In("D/WSL/x")), () => engine.Shrink(docker, true), () => engine.GoBack(docker, Saved(world), world.In("D/WSL/x"), world.In("Backups"))])
        Check((await Refused(() => Task.FromResult(work()))) is { Code: Problem.BelongsTo } problem && problem.Facts["owner"] == "Docker Desktop", "It was not refused.");
    world.UsesTool = linux => linux.Name == "CentOS9" ? Runs((40, "node")) : throw new Exception("Somebody asked " + linux.Name);
    var ends = await engine.EndsWithWsl();
    Check(string.Join(", ", ends.OrderBy(one => one.Linux.Name, StringComparer.Ordinal).Select(one => $"{one.Linux.Name}:{one.Owner}:{string.Join("+", one.Use.Programs.Select(program => program.Name))}")) == "CentOS9::node, docker-desktop:Docker Desktop:Docker Desktop", "Not everything that ends is named.");
    Check(world.Picture() == before, "Something changed.");
    await engine.Run(engine.Remove(docker, "docker-desktop", await engine.Uses(docker)));
    Check(world.All.All(linux => linux.Name != "docker-desktop"), "One that its program has left behind cannot be removed.");
});
await Test("a backup names the folders on other disks that it does not hold", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    world.UsesTool = _ => "mount\t80 1 8:48 / / rw - ext4 /dev/sdd rw\nmount\t81 80 8:64 / /projects rw - ext4 /dev/sde rw\nready\n";
    await engine.Run(engine.Backup(Centos(world), world.In("Backups"), "", null, new DateTime(2026, 12, 24)));
    Check(Description.Read(world.In("Backups/CentOS9-20261224-000000.tar.gz.json"))?.Without is ["/projects"], "The backup does not say it.");
    // It is remembered when nothing runs, and nothing is started to find out.
    world.End(world.Named("CentOS9")); world.Starts.Clear();
    Check((await engine.Uses(Centos(world))) is { Runs: false, Disks: [{ Folder: "/projects" }] } && world.Starts.Count == 0, "It is not remembered.");
});
string Runs(params (int Pid, string Name)[] programs) => "me\t9999\nboot\t1800000000\n" + string.Concat(programs.Select(one => $"stat\t{one.Pid} ({one.Name}) S 1 {one.Pid} {one.Pid} 0 -1 0 0 0 0 0 0 0 0 0 20 0 1 0 {one.Pid * 100} 0 0\ngroup\t{one.Pid}\t/non-systemd\ncall\t{one.Pid}\t{one.Name}\nin\t{one.Pid}\talex\t/projects/shop\n")) + "ready\n";
// The command that holds a Linux open, with the program in which it waits.
string Stays(int pid) => $"stat\t{pid} (sh) S 1 {pid} {pid} 0 -1 0 0 0 0 0 0 0 0 0 20 0 1 0 {pid * 100} 0 0\ngroup\t{pid}\t/non-systemd\ncall\t{pid}\t/bin/sh\ninline\t{pid}\nstays\t{pid}\nstat\t{pid + 1} (sleep) S {pid} {pid} {pid} 0 -1 0 0 0 0 0 0 0 0 0 20 0 1 0 {pid * 100} 0 0\ngroup\t{pid + 1}\t/non-systemd\ncall\t{pid + 1}\tsleep\n";
await Test("a Linux that was started without a window stays open once, and is not in use for that", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    var mine = world.Named("CentOS9");
    world.End(mine);
    world.UsesTool = _ => world.Holds.Count > 0 ? Stays(50) + Runs() : Runs();
    await engine.Start(Centos(world));
    await engine.Start(Centos(world));
    Check(world.Holds.SequenceEqual([mine.Id]) && world.IsRunning(mine), $"Held {world.Holds.Count} times.");
    Check(await engine.Uses(Centos(world)) is { IsHeld: true, IsFree: true }, "It counts as used.");
    world.UsesTool = _ => Stays(50) + Runs((40, "node"));
    Check(await engine.Uses(Centos(world)) is { IsHeld: true, Programs: [{ Name: "node" }] }, "What else runs in it is not seen.");
});
foreach (bool isHeld in (bool[])[true, false])
    await Test(isHeld ? "a Linux that stays open does so again after its backup" : "a Linux that nobody holds open is not held after its backup", async () =>
    {
        using var world = await Pc();
        var engine = world.Reopen();
        var mine = world.Named("CentOS9");
        world.UsesTool = linux => world.Open.Contains(linux.Id) ? Stays(50) + Runs() : Runs();
        if (isHeld) await engine.Start(Centos(world)); else world.Start(mine);
        var job = engine.Backup(Centos(world), world.In("Backups"), "", null);
        await engine.Run(job);
        Check(job.Note.State == JobState.Done, $"{job.Note.State} {job.Note.ProblemCode} {job.Note.ProblemDetail}");
        Check(world.Holds.Count == (isHeld ? 2 : 0) && world.Open.Contains(mine.Id) == isHeld, $"Held {world.Holds.Count} times.");
    });
var closing = new (string Name, Func<World, Engine, LinuxUse?, Job> Start)[]
{
    ("backup", (w, e, seen) => e.Backup(Centos(w), w.In("Backups"), "", seen)),
    ("back up the whole disk", (w, e, seen) => e.Backup(Centos(w), w.In("Backups"), "", seen, asDisk: true)),
    ("go-back", (w, e, seen) => e.GoBack(Centos(w), Saved(w), w.In("D/WSL/CentOS9-2"), w.In("Backups"), seen)),
    ("move", (w, e, seen) => e.Move(Centos(w), w.In("E/Linux/CentOS9"), seen)),
    ("copy", (w, e, seen) => e.Copy(Centos(w), "Second", w.In("D/WSL/Second"), seen)),
    ("shrink", (w, e, seen) => e.Shrink(Centos(w), false, seen)),
    ("rebuild", (w, e, seen) => Fresh(w, e, seen)),
    ("remove", (w, e, seen) => e.Remove(Centos(w), "CentOS9", seen))
};
foreach (var (name, start) in closing)
    await Test(name + ": a Linux in use is stopped only when the person saw every program", async () =>
    {
        using var world = await PcFor(name);
        string before = world.Picture();
        var engine = world.Reopen();
        world.UsesTool = _ => Runs((40, "node"));
        // Nobody was asked.
        var job = start(world, engine, null);
        await engine.Run(job);
        Check(job.Note.ProblemCode == Problem.InUse && job.Note.ProblemFacts["programs"] == "node" && world.Runs("CentOS9"), $"Not asked: {job.Note.State} {job.Note.ProblemCode} {job.Note.ProblemDetail}");
        await engine.GiveUp(job);
        Check(world.Picture() == before && world.Runs("CentOS9"), "It is not as before.");
        // Asked, and then one more was started. The same number with another start is another program.
        var seen = await engine.Uses(Centos(world));
        world.UsesTool = _ => Runs((40, "node"), (41, "python3"));
        job = start(world, engine, seen);
        await engine.Run(job);
        Check(job.Note.ProblemCode == Problem.InUse && job.Note.ProblemFacts["programs"] == "python3" && world.Runs("CentOS9"), $"One more: {job.Note.State} {job.Note.ProblemCode}");
        await engine.GiveUp(job);
        world.UsesTool = _ => Runs((40, "node"));
        job = start(world, engine, seen);
        await engine.Run(job);
        Check(job.Note.State == JobState.Done, $"Asked: {job.Note.State} {job.Note.ProblemCode} {job.Note.ProblemDetail}");
        Neighbour(world);
    });
// After a move or a way back: what the person worked in last is in the Linux, or in the backup of the one from before.
void Kept(World world, string name, byte[] work, string when)
{
    byte[] kept = name == "move" ? world.Inside(world.Named("CentOS9")) : [];
    if (name == "go-back")
    {
        using var disk = new MemoryStream();
        using (var zip = new GZipStream(File.OpenRead(Directory.GetFiles(world.In("Backups"), "CentOS9-*.tar.gz").Single()), CompressionMode.Decompress)) zip.CopyTo(disk);
        string file = world.In("Data/kept"); File.WriteAllBytes(file, disk.ToArray()); kept = world.Whole(file);
        Check(world.Inside(world.Named("CentOS9")).SequenceEqual(old), $"{name} {when}: it is not as it was.");
    }
    Check(kept.SequenceEqual(work), $"{name} {when}: the work of the person is lost.");
}
await Test("one that does not start can go back to its backup, and is saved before, once the person knows that nobody can say what runs in it", async () =>
{
    foreach (bool hangs in new[] { false, true })
    {
        using var world = await Pc();
        world.LinuxPatience = TimeSpan.FromMilliseconds(100);
        var engine = world.Reopen();
        var broken = world.Named("CentOS9");
        if (hangs) world.HangsIn.Add(broken.Id); else world.Breaks = linux => linux.Id == broken.Id;
        var seen = await engine.Uses(Target.Of(broken));
        Check(!seen.IsKnown && !seen.IsFree && seen.Programs.Count == 0, "It is said that nothing runs, or it is refused.");
        // Nobody was asked, so it stays as it is.
        var alone = engine.Backup(Target.Of(broken), world.In("Backups"));
        await engine.Run(alone);
        Check(alone.Note.ProblemCode == (hangs ? Problem.NoAnswer : Problem.LinuxFailed) && world.Runs("CentOS9"), "It was closed without a yes: " + alone.Note.ProblemCode);
        await engine.GiveUp(alone);
        var back = engine.GoBack(Target.Of(broken), Saved(world), world.In("D/WSL/Back"), world.In("Backups"), seen);
        await engine.Run(back);
        Check(back.Note.State == JobState.Done, $"{back.Note.State} {back.Note.ProblemCode} {back.Note.ProblemDetail}");
        Check(world.Named("CentOS9").Id != broken.Id && world.Inside(world.Named("CentOS9")).SequenceEqual(old) && engine.BackupsOf("CentOS9").Count == 1, "It did not go back, or the state of today is not saved.");
        Neighbour(world);
    }
});

await Test("work that the person does while a Linux is moved or taken back is never lost", async () =>
{
    foreach (var (name, start) in closing.Where(one => one.Name is "move" or "go-back"))
    {
        int most = 400, worked = 0;
        for (int at = 1; at <= most; at++)
        {
            using var world = await Pc(false);
            var engine = world.Reopen();
            var mine = world.Named("CentOS9");
            byte[] fresh = Bytes(at + 100, 70_000);
            bool did = false, wrote = false;
            world.Meanwhile = _ =>
            {
                // WSL ends it some time after its window was closed.
                if (did && wrote && world.Moments == at + 8) world.End(mine);
                // A Linux needs a second to start. So the first work in it comes later than the next command of the engine, which takes a tenth of that.
                if (did && !wrote && world.Moments == at + 1 && world.All.Any(linux => linux.Id == mine.Id && linux.State == LinuxState.Ready) && world.IsRunning(mine))
                {
                    var open = world.All.First(linux => linux.Id == mine.Id);
                    world.Write(open, World.Disk("alex", fresh));
                    File.SetLastWriteTimeUtc(open.Disk, DateTime.UtcNow.AddSeconds(at));
                    wrote = true;
                }
                if (did || world.Moments < at) return;
                // The person opens it, also under the other name that it gets for a while, writes and closes it.
                var now = world.All.FirstOrDefault(linux => linux.Id == mine.Id);
                did = true;
                if (now is null || now.State != LinuxState.Ready || now.Folder != mine.Folder || !File.Exists(now.Disk)) return;
                try { world.Start(now); }
                catch (IOException) { } // The job has its disk, or WSL reads it. It cannot start then.
            };
            Job job;
            try { job = start(world, engine, null); } catch (Problem) { continue; }
            await engine.Run(job);
            // Only a run that came to its end says how many moments there are.
            if (job.Note.State == JobState.Done) most = Math.Min(most, world.Moments);
            else { Check(job.Note.ProblemCode == Problem.ChangedMeanwhile && (name == "go-back" || !job.HasSwitched), $"{name} at {at}: {job.Note.ProblemCode} {job.Note.ProblemDetail}"); await engine.Run(job); }
            Check(job.Note.State == JobState.Done, $"{name} at {at}: {job.Note.State} {job.Note.ProblemCode} {job.Note.ProblemDetail}");
            Kept(world, name, wrote ? fresh : today, $"at {at}");
            if (wrote) worked++;
            Interlocked.Increment(ref cuts);
        }
        Check(worked > 20 && most < 400, $"{name}: it was hardly tried, {worked} times, {most} moments.");
    }
});

await Test("work that the person does while this program was gone is never lost", async () =>
{
    foreach (var (name, start) in closing.Where(one => one.Name is "move" or "go-back"))
    {
        int worked = 0, at = 1;
        for (; ; at++)
        {
            using var world = await Pc(false);
            var engine = world.Reopen(at);
            var mine = world.Named("CentOS9");
            Job? job = null;
            try { job = start(world, engine, null); await engine.Run(job); } catch (PowerCut) { }
            if (!world.IsDead) break;
            engine = world.Reopen();
            // The program is gone. The person opens the one from before, by whatever name it has now, works in it and closes it.
            byte[] fresh = Bytes(at + 100, 70_000);
            bool wrote = world.All.FirstOrDefault(linux => linux.Id == mine.Id) is { State: LinuxState.Ready } now && now.Folder == mine.Folder && File.Exists(now.Disk);
            if (wrote) { now = world.All.First(linux => linux.Id == mine.Id); world.Start(now); world.Write(now, World.Disk("alex", fresh)); world.End(now); worked++; }
            if (engine.Unfinished().SingleOrDefault() is not { } open) continue; // It was not written down yet, or it was over.
            await engine.Run(open);
            if (open.Note.ProblemCode == Problem.ChangedMeanwhile) await engine.Run(open);
            Check(open.Note.State == JobState.Done, $"{name} cut at {at}: {open.Note.State} {open.Note.ProblemCode} {open.Note.ProblemDetail}");
            Kept(world, name, wrote ? fresh : today, $"cut at {at}");
            Interlocked.Increment(ref cuts);
        }
        Check(worked > 40, $"{name}: it was hardly tried, {worked} of {at} times.");
    }
});

await Test("a backup that another program made becomes a Linux, and a file that is none is refused", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    string before = world.Picture(), plain = world.In("Backups/mine.tar"), none = world.In("Backups/holiday.tar");
    File.WriteAllBytes(plain, World.Disk("alex", old));
    var job = engine.Restore(plain, "Mine", world.In("D/WSL/Mine"), true);
    await engine.Run(job);
    Check(job.Note.State == JobState.Done, job.Note.State + job.Note.ProblemCode + job.Note.ProblemDetail);
    Check(world.Inside(world.Named("Mine")).SequenceEqual(old) && job.Note.Facts["login"] == "alex", "It is not complete, or its login is not known.");
    await engine.Run(engine.Remove(Target.Of(world.Named("Mine")), "mine"));
    // A picture with another ending.
    File.WriteAllBytes(none, [0xFF, 0xD8, 0xFF, .. Bytes(5, 9_000)]);
    job = engine.Restore(none, "Mine", world.In("D/WSL/Mine"), true);
    await engine.Run(job);
    Check(job.Note.ProblemCode == Problem.NotLinux, job.Note.State + job.Note.ProblemCode);
    await engine.GiveUp(job);
    Check(world.Picture() == before, "It is not as before: " + world.Picture());
});

// ---- What is known about a backup from the day when it was made. Many programs write "FILE.sha256" beside it, others one list for the folder.
string Sum(string file) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)));
/// <summary>The same Linux as in the backup from December, as another program left it.</summary>
string From410(World world, string? checksum = null, string folder = "E/Older", string name = "CentOS9-20261002-081500.tar.gz")
{
    Directory.CreateDirectory(world.In(folder));
    string file = world.In(folder + "/" + name);
    File.Copy(Saved(world), file);
    File.WriteAllText(file + ".sha256", checksum ?? $"{Sum(file)}  {name}\n");
    return file;
}
/// <summary>One bit in the last bytes, as an old stick loses it. It still unpacks.</summary>
void Flip(string file) { var all = File.ReadAllBytes(file); all[^1] ^= 1; File.WriteAllBytes(file, all); }

await Test("a backup of another program is compared with the checksum beside it, and needs a yes", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    string before = world.Picture(), file = From410(world), into = world.In("D/WSL/Mine"), there = world.Picture();
    var no = await Refused(() => Task.FromResult(engine.Restore(file, "Mine", into)));
    Check(no.Code == Problem.NotTrusted && no.Facts["foreign"] == "1" && no.Facts["sum"] == "1", "It was used without a yes: " + no.Code);
    Check((await Refused(() => Task.FromResult(engine.GoBack(Centos(world), file, into, world.In("Backups"))))).Code == Problem.NotTrusted, "It took the place of today without a yes.");
    Check(world.Picture() == there && engine.Unfinished().Count == 0, "Something changed before the yes.");
    var job = engine.Restore(file, "Mine", into, true);
    await engine.Run(job);
    Check(job.Note.State == JobState.Done && world.Inside(world.Named("Mine")).SequenceEqual(old), job.Note.State + job.Note.ProblemCode + job.Note.ProblemDetail);
    await engine.Run(engine.Remove(Target.Of(world.Named("Mine")), "mine"));
    // Other forms of the same: capital letters, a star for binary, the bare digest, a list for the whole folder, and a file that got another name since.
    string sum = Sum(file), name = Path.GetFileName(file);
    foreach (string form in (string[])[$"{sum.ToUpperInvariant()} *{name}\r\n", sum, $"{new string('0', 64)}  other.tar.gz\n{sum}  ./{name}\n", $"{sum}  before-it-got-its-new-name.tar.gz"])
    {
        File.WriteAllText(file + ".sha256", form);
        job = engine.CheckBackup(file);
        await engine.Run(job);
        Check(job.Note.State == JobState.Done && job.Note.Facts["compared"] == "1", $"\"{form}\" was not read: {job.Note.ProblemCode}");
    }
    File.Delete(file + ".sha256");
    File.WriteAllText(world.In("E/Older/SHA256SUM"), $"{new string('0', 64)}  other.tar.gz\n{sum}  {name}\n");
    job = engine.CheckBackup(file);
    await engine.Run(job);
    Check(job.Note.State == JobState.Done && job.Note.Facts["compared"] == "1", "The list of the folder was not read.");
    // A checksum that does not agree. The archive still unpacks, so nothing else would say it.
    File.WriteAllText(world.In("E/Older/SHA256SUM"), $"{new string('0', 64)}  {name}\n");
    there = world.Picture();
    job = engine.Restore(file, "Mine", into, true);
    // It was unpacked before anybody could know, so going on must not take that for the result.
    for (int again = 0; again < 2; again++)
    {
        await engine.Run(job);
        Check(job.Note is { State: JobState.Failed, ProblemCode: Problem.BackupDamaged }, "Another content became a Linux: " + job.Note.State + job.Note.ProblemCode + job.Note.ProblemDetail);
    }
    await engine.GiveUp(job);
    Check(world.Picture() == there, "It is not as before: " + world.Picture());
    Directory.Delete(world.In("E/Older"), true);
    Check(world.Picture() == before, "Something else changed.");
});

await Test("a missing checksum needs a yes, and one that cannot be read stops everything", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    string file = From410(world), into = world.In("D/WSL/Mine");
    // Somebody noted one, and it cannot be read. A yes does not help here, because the person would say it to something else.
    foreach (string bad in (string[])["", "no checksum", new string('0', 63) + "  " + Path.GetFileName(file), $"{Sum(file)}  other.tar.gz\n{new string('0', 64)}  another.tar.gz\n"])
    {
        File.WriteAllText(file + ".sha256", bad);
        foreach (var start in (Func<Job>[])[() => engine.Restore(file, "Mine", into, true), () => engine.CheckBackup(file), () => engine.CopyBackup(file, world.In("G/Kept"))])
            Check((await Refused(() => Task.FromResult(start()))).Code == Problem.ChecksumUnreadable, $"\"{bad}\" counts as a checksum.");
    }
    Check((await engine.Recognise(file)).ProblemCode == Problem.ChecksumUnreadable, "The window would offer it.");
    File.Delete(file + ".sha256");
    var no = await Refused(() => Task.FromResult(engine.Restore(file, "Mine", into)));
    Check(no.Code == Problem.NotTrusted && no.Facts["sum"] == "0", "It was used without a word: " + no.Code);
    var job = engine.CheckBackup(file);
    await engine.Run(job);
    Check(job.Note.State == JobState.Done && job.Note.Facts["compared"] == "0", "It says that it was compared.");
    job = engine.Restore(file, "Mine", into, true);
    await engine.Run(job);
    Check(job.Note.State == JobState.Done, "With a yes it does not work: " + job.Note.ProblemCode);
    // Our own description is there and broken. Before, such a backup passed as one without a checksum.
    File.WriteAllText(Saved(world) + ".json", "{ half");
    Check((await Refused(() => Task.FromResult(engine.Restore(Saved(world), "Other", world.In("D/WSL/Other"), true)))).Code == Problem.ChecksumUnreadable, "A backup with a broken description was used.");
});

await Test("a backup that was exchanged after it was ordered is not used and not called damaged", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    string file = From410(world);
    engine.AddBackupPlace(Path.GetDirectoryName(file)!);
    var job = engine.Restore(file, "Mine", world.In("D/WSL/Mine"), true);
    File.WriteAllBytes(file, World.Disk("alex", today));
    File.WriteAllText(file + ".sha256", Sum(file));
    await engine.Run(job);
    Check(job.Note.ProblemCode == Problem.TargetChanged && world.All.Count == 2, "The other one was used: " + job.Note.State + job.Note.ProblemCode);
    Check(engine.BackupsOf("CentOS9").All(one => !one.IsDamaged), "It is called damaged.");
});

await Test("a copy of a disk is compared with its checksum while it is made", async () =>
{
    using var world = await PcFor("add a disk");
    var engine = world.Reopen();
    string file = world.In("G/Found/old.vhdx"), before = world.Picture();
    Check((await Refused(() => Task.FromResult(engine.BringDisk(engine.DiskIn(file)!, "Mine", world.In("D/WSL/Mine"))))).Code == Problem.NotTrusted
        && (await Refused(() => Task.FromResult(engine.AddDisk(engine.DiskIn(file)!, "Mine")))).Code == Problem.NotTrusted, "The disk of somebody else was used without a yes.");
    File.WriteAllText(file + ".sha256", new string('0', 64));
    var job = engine.BringDisk(engine.DiskIn(file)!, "Mine", world.In("D/WSL/Mine"), true);
    await engine.Run(job);
    Check(job.Note.ProblemCode == Problem.BackupDamaged, "Another content became a Linux: " + job.Note.State + job.Note.ProblemCode);
    await engine.GiveUp(job);
    File.WriteAllText(file + ".sha256", Sum(file));
    job = engine.BringDisk(engine.DiskIn(file)!, "Mine", world.In("D/WSL/Mine"), true);
    await engine.Run(job);
    Check(job.Note.State == JobState.Done && world.Inside(world.Named("Mine")).SequenceEqual(old), "The right one is refused: " + job.Note.ProblemCode);
    await engine.Run(engine.Remove(Target.Of(world.Named("Mine")), "mine"));
    File.Delete(file + ".sha256");
    Check(world.Picture() == before, "Something else changed: " + world.Picture());
});

// ---- What a person does with one backup
await Test("backups are found again in the folder where they lie now, also those of another program", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    string mine = From410(world), clone = world.In("E/Older/Shop.vhdx");
    File.WriteAllBytes(clone, World.Disk("maria", other)); File.WriteAllText(clone + ".sha256", Sum(clone));
    File.WriteAllText(world.In("E/Older/ubuntu.iso"), "a download"); File.WriteAllText(world.In("E/Older/ubuntu.iso.sha256"), Sum(world.In("E/Older/ubuntu.iso")));
    File.WriteAllText(world.In("E/Older/notes.tar"), "no archive"); File.WriteAllText(world.In("E/Older/notes.tar.sha256"), Sum(world.In("E/Older/notes.tar")));
    Check(engine.Backups().Count == 1, "They are known already.");
    Check(engine.AddBackupPlace(world.In("E/Linux")) == 0 && engine.Backups().Count == 1, "An empty folder is kept.");
    Check(engine.AddBackupPlace(world.In("E/Older")) == 2, "Not exactly two were found.");
    var all = world.Reopen().Backups().Where(one => one.IsForeign).OrderBy(one => one.Name).ToArray();
    Check(all is [{ Proof: Proof.Beside, IsDisk: false, Checked: null, Remark: "" } archive, { IsDisk: true, Proof: Proof.Beside } disk] && archive.File == mine && disk.File == clone && archive.Name.StartsWith("CentOS9"), "They are shown wrongly: " + string.Join(", ", all.Select(one => one.ToString())));
    // The stick is away. What was seen stays on the list, and nothing can be done with it.
    world.Unplug("E");
    all = [.. engine.Backups().Where(one => one.IsForeign)];
    Check(all.Length == 2 && all.All(one => one.IsAway), "They are gone from the list.");
    foreach (var call in (Action[])[() => engine.RemoveBackup(all[0].File, all[0].Number), () => engine.DescribeBackup(all[0].File, all[0].Number, "a"), () => engine.CheckBackup(all[0].File), () => engine.CopyBackup(all[0].File, world.In("G/Kept")), () => engine.AddBackupPlace(world.In("E/Older"))])
        Check((await Refused(() => { call(); return Task.CompletedTask; })).Code == Problem.DriveGone, "Nobody says that the drive is away.");
});

await Test("the note of a backup: another one, none, and for one of another program its checksum stays", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    var one = engine.BackupsOf("Before").Single();
    string said = File.ReadAllText(Saved(world) + ".json");
    engine.DescribeBackup(one.File, one.Number, "  before the\r\n big \t update ");
    Check(engine.BackupsOf("Before").Single() is { Remark: "before the big update", IsForeign: false, Proof: Proof.Own }, "It says: " + engine.BackupsOf("Before").Single());
    engine.DescribeBackup(one.File, one.Number, "the good one");
    Check(File.ReadAllText(Saved(world) + ".json") == said, "Something else in the description changed.");
    engine.DescribeBackup(one.File, one.Number, "");
    Check(engine.BackupsOf("Before").Single().Remark == "", "The note is still there.");
    Check((await Refused(() => { engine.DescribeBackup(one.File, "another", "x"); return Task.CompletedTask; })).Code == Problem.TargetChanged, "Another file under this name was described.");
    string file = From410(world);
    engine.AddBackupPlace(world.In("E/Older"));
    one = engine.Backups().Single(one => one.IsForeign);
    engine.DescribeBackup(one.File, one.Number, "from the old computer");
    File.Delete(file + ".sha256");
    Check(engine.Backups().Single(one => one.IsForeign) is { Remark: "from the old computer", Proof: Proof.Beside }, "It lost its checksum, or it counts as made here.");
    Check((await Refused(() => Task.FromResult(engine.Restore(file, "Mine", world.In("D/WSL/Mine"))))).Code == Problem.NotTrusted, "A note made it trusted.");
    Flip(file);
    var job = engine.CheckBackup(file);
    await engine.Run(job);
    Check(job.Note.ProblemCode == Problem.BackupDamaged && engine.Backups().Single(one => one.IsForeign).IsDamaged, "After the note nobody compares it: " + job.Note.State);
    await engine.GiveUp(job);
    // A checksum that cannot be read would be lost for good under a new description.
    File.Delete(file + ".json"); File.WriteAllText(file + ".sha256", "half");
    Check((await Refused(() => { engine.DescribeBackup(file, Files.Number(file), "x"); return Task.CompletedTask; })).Code == Problem.ChecksumUnreadable && !File.Exists(file + ".json"), "The checksum was written over.");
});

await Test("removing a backup takes exactly this one, also when the power goes at any moment", async () =>
{
    for (int cut = 0; ; cut++)
    {
        using var world = await Pc();
        string file = From410(world, folder: "Backups"), neighbour = From410(world, folder: "Backups", name: "CentOS9-20261003-081500.tar.gz");
        var engine = world.Reopen(cut);
        string number = Files.Number(file);
        bool isCut = false;
        try { engine.DescribeBackup(file, number, "old"); engine.RemoveBackup(file, number); }
        catch (PowerCut) { isCut = true; Interlocked.Increment(ref cuts); }
        engine = world.Reopen();
        var left = engine.Backups();
        Check(left.Any(one => one.File == neighbour) && left.Any(one => one.File == Saved(world)) && left.Count == (File.Exists(file) ? 3 : 2), $"Cut {cut}: the list has {left.Count}: {world.Picture()}");
        if (isCut) continue;
        Check(!File.Exists(file) && (cut > 0 || !File.Exists(file + ".json") && !File.Exists(file + ".sha256")), "Something of it is left: " + world.Picture());
        break;
    }
});

await Test("a backup is not removed while a job needs it, or when another file has its name", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    string file = Saved(world), number = Files.Number(file);
    world.Breaks = linux => linux.Name == "Mine";
    var job = engine.Restore(file, "Mine", world.In("D/WSL/Mine"));
    await engine.Run(job);
    Check(job.Note.State == JobState.Failed, "The job did not fail.");
    Check((await Refused(() => { engine.RemoveBackup(file, number); return Task.CompletedTask; })).Code == Problem.TargetBusy && File.Exists(file), "The job lost its backup.");
    await engine.GiveUp(job);
    var same = File.ReadAllBytes(file); File.Move(file, file + ".old"); File.WriteAllBytes(file, same);
    Check((await Refused(() => { engine.RemoveBackup(file, number); return Task.CompletedTask; })).Code == Problem.TargetChanged && File.Exists(file), "Another file was deleted.");
    engine.RemoveBackup(file, Files.Number(file));
    Check(!File.Exists(file) && !File.Exists(file + ".json") && File.Exists(file + ".old"), "Not exactly this one went.");
});

await Test("saving a backup elsewhere: a damaged one, a taken name, a full drive, and one of another program", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    string file = From410(world, folder: "Backups"), kept = world.In("E/Kept");
    Check((await Refused(() => Task.FromResult(engine.CopyBackup(file, world.In("Backups"))))).Code == Problem.BackupThere, "It was saved onto itself.");
    var job = engine.CopyBackup(file, kept);
    await engine.Run(job);
    string second = Path.Combine(kept, Path.GetFileName(file));
    Check(job.Note.State == JobState.Done && File.ReadAllText(second + ".sha256") == $"{Sum(file)}  {Path.GetFileName(file)}\n", "Its checksum did not come along: " + job.Note.ProblemCode);
    Check(engine.Backups().Count(one => one is { IsForeign: true, Proof: Proof.Beside }) == 2, "The second one is not on the list.");
    Check((await Refused(() => Task.FromResult(engine.CopyBackup(file, kept)))).Code == Problem.BackupThere, "The one that is there was written over.");
    string before = world.Picture();
    long room = world.Room; world.Room = 10;
    job = engine.CopyBackup(file, world.In("E/Full"));
    await engine.Run(job);
    Check(job.Note.ProblemCode == Problem.NoSpace, "It began on a full drive: " + job.Note.State + job.Note.ProblemCode);
    await engine.GiveUp(job);
    world.Room = room;
    Flip(Saved(world)); before = world.Picture();
    foreach (var (source, isOwn) in ((string, bool)[])[(Saved(world), true), (file, false)])
    {
        if (!isOwn) { Flip(file); before = world.Picture(); }
        job = engine.CopyBackup(source, world.In("E/Bad"));
        await engine.Run(job);
        Check(job.Note.ProblemCode == Problem.BackupDamaged && engine.Backups().Single(one => one.File == source).IsDamaged, "A damaged one was copied: " + job.Note.State + job.Note.ProblemCode);
        await engine.GiveUp(job);
        Check(world.Picture() == before, "It is not as before: " + world.Picture());
    }
});

foreach (string what in (string[])["a new Linux", "one from its backup", "one from its disk", "a copy of a disk"])
    await Test($"a PC without WSL: {what} goes on by itself after the restart of Windows", async () =>
    {
        // With power cuts at every moment before the restart, and once without any.
        for (int cut = 0; ; cut++)
        {
            using var world = await Pc(runs: false);
            string disk = world.In("E/Old/ext4.vhdx");
            Directory.CreateDirectory(world.In("E/Old"));
            File.Copy(world.Named("Debian").Disk, disk);
            (world.Installed, world.HasPlatform) = (null, false);
            var next = new NextStart();
            var engine = world.Reopen(cut);
            Job job;
            try { job = what switch
            {
                "a new Linux" => engine.Install(Distro.Debian, "Mine", world.In("D/WSL/Mine"), "alex", AdminRight.Free),
                "one from its backup" => engine.Restore(Saved(world), "Mine", world.In("D/WSL/Mine")),
                "one from its disk" => engine.AddDisk(engine.DiskIn(disk)!, "Mine", true),
                _ => engine.BringDisk(engine.DiskIn(disk)!, "Mine", world.In("D/WSL/Mine"), true)
            }; }
            catch (PowerCut) { continue; } // Before it was written down. The person begins anew.
            Check(engine.KeepNextStart(next, "/Apps/WSL Manager.exe") && next.All.Count == 0, "It comes by itself without a reason.");
            bool isCut = false;
            try { await engine.Run(job); } catch (PowerCut) { isCut = true; }
            if (cut > 0 && !isCut) break;
            if (!isCut)
            {
                Check(job.Note is { State: JobState.Failed, ProblemCode: Problem.RestartNeeded } && !world.List().Any(linux => linux.Name == "Mine"), $"It did not wait for the restart: {job.Note.State} {job.Note.ProblemCode} {job.Note.ProblemDetail}");
                engine.KeepNextStart(next, "/Apps/WSL Manager.exe"); engine.KeepNextStart(next, "/Apps/WSL Manager.exe");
                Check(next.All.Values.Single() == "\"/Apps/WSL Manager.exe\"" && next.Writes == 1, "Windows would not open it, or it is written every time.");
                Check(!engine.KeepNextStart(next, "/" + new string('a', 300)) && next.All.Count == 0, "Nobody says that Windows leaves this one out.");
                engine.KeepNextStart(next, "/Apps/WSL Manager.exe");
                world.MoveData(); engine = world.Reopen();
                Check(engine.KeepNextStart(next, "/Moved/WSL Manager.exe") && next.All.Values.Single() == "\"/Moved/WSL Manager.exe\"", "After the folder was moved, Windows would open the program at its old place.");
                // The person opens the program again without a restart.
                engine = world.Reopen();
                await engine.Run(engine.AfterRestart().Single());
                Check(engine.AfterRestart().Count == 1 && world.Permissions == 1, "It asked Windows for permission twice, or it does not wait any more.");
            }
            engine = world.Boot();
            var waits = isCut ? engine.Unfinished() : engine.AfterRestart();
            Check(waits.Count == 1, "Nothing goes on after the restart.");
            await engine.Run(waits[0]);
            if (waits[0].Note.ProblemCode == Problem.RestartNeeded) { engine = world.Boot(); await engine.Run(engine.AfterRestart().Single()); }
            Check(world.List().Any(linux => linux.Name == "Mine" && linux.State == LinuxState.Ready) && engine.Unfinished().Count == 0, $"Cut {cut}: it did not get ready: {waits[0].Note.State} {waits[0].Note.ProblemCode} {waits[0].Note.ProblemDetail}");
            Check(world.Permissions == 1, "Windows asked twice.");
            engine.KeepNextStart(next, "/Apps/WSL Manager.exe");
            Check(next.All.Count == 0, "Windows opens it again though nothing waits.");
        }
    });

await Test("a disk that is not on the list: only one of a Linux is added, and it stays as it is in every other case", async () =>
{
    using var world = await PcFor("add a disk");
    var engine = world.Reopen();
    string file = world.In("G/Found/old.vhdx"), before = world.Picture();
    Check(await engine.OtherLinuxDisks() is [{ Match: DiskMatch.Perhaps } one] && one.File == file, "Not exactly this one was found.");
    // It holds files and no Linux.
    world.DataDisks.Add(file);
    var job = engine.AddDisk(engine.DiskIn(file)!, "Found", true);
    await engine.Run(job);
    Check(job.Note.ProblemCode == Problem.NotLinux, job.Note.State + job.Note.ProblemCode);
    await engine.GiveUp(job);
    Check(world.Picture() == before, "It is not as before: " + world.Picture());
    world.DataDisks.Clear();
    // It does not start.
    world.Breaks = linux => linux.Name == "Found";
    job = engine.AddDisk(engine.DiskIn(file)!, "Found", true);
    await engine.Run(job);
    Check(job.Note.ProblemCode == Problem.LinuxFailed, job.Note.State + job.Note.ProblemCode);
    await engine.GiveUp(job);
    Check(world.Picture() == before, "It is not as before: " + world.Picture());
    world.Breaks = _ => false;
    Check((await Refused(() => Task.FromResult(engine.AddDisk(engine.DiskIn(file)!, "debian", true)))).Code == Problem.NameTaken, "A name that is taken was allowed.");
    Check((await Refused(() => Task.FromResult(engine.AddDisk(engine.DiskIn(world.Named("Debian").Disk)!, "Other", true)))).Code == Problem.FolderUsed, "The disk of another Linux was allowed.");
});

// ---- A path is no proof: drives go away, come back, and another stick can have the letter
var onStick = new (string Name, Func<World, Engine, Job> Start)[]
{
    ("restore", (w, e) => e.Restore(Saved(w), "Fresh", w.In("E/Linux/Fresh"))),
    ("move to it", (w, e) => e.Move(Centos(w), w.In("E/Linux/Fresh"))),
    ("copy to it", (w, e) => e.Copy(Centos(w), "Fresh", w.In("E/Linux/Fresh"))),
    ("bring a disk in", (w, e) => e.BringDisk(e.DiskIn(w.In("G/Found/old.vhdx"))!, "Fresh", w.In("E/Linux/Fresh"), true)),
    ("go back to it", (w, e) => e.GoBack(Centos(w), Saved(w), w.In("E/Linux/Fresh"), w.In("Backups"), null, new DateTime(2026, 12, 24))),
    ("move away from it", (w, e) => e.Move(Target.Of(w.Named("Stick")), w.In("D/WSL/Stick"))),
    ("go back from it", (w, e) => e.GoBack(Target.Of(w.Named("Stick")), Saved(w), w.In("D/WSL/Stick"), w.In("Backups"), null, new DateTime(2026, 12, 24))),
    ("back up to it", (w, e) => e.Backup(Centos(w), w.In("E/Backups"), time: new DateTime(2026, 12, 24))),
    ("go back and save to it", (w, e) => e.GoBack(Centos(w), Saved(w), w.In("D/WSL/Fresh"), w.In("E/Backups"), null, new DateTime(2026, 12, 24))),
    ("remove it", (w, e) => e.Remove(Target.Of(w.Named("Stick")), "Stick")),
    ("save a backup to it", (w, e) => e.CopyBackup(Saved(w), w.In("E/Backups")))
};
// Every name on the stick that a job could want to delete, to replace or to go on with.
string[] onE = [.. ((string[])["Fresh", "Stick"]).SelectMany(folder => ((string[])["ext4.vhdx", "wsl-manager.json"]).Select(file => $"E/Linux/{folder}/{file}")), "E/Backups/CentOS9-20261224-000000.tar.gz", "E/Backups/CentOS9-20261224-000000.tar.gz.json", "E/Backups/Before-20261212-091500.tar.gz", "E/Backups/Before-20261212-091500.tar.gz.json"];
async Task<World> PcWithStick()
{
    var world = await PcFor("bring a disk in as a copy");
    world.Put("Stick", "E/Linux/Stick", "alex", today);
    return world;
}
foreach (var (name, start) in onStick)
foreach (bool isSame in (bool[])[false, true])
    await Test($"a stick, {name}: {(isSame ? "other files under its names are" : "another one with its letter is")} never touched, and the job ends when the right {(isSame ? "ones are" : "one is")} back", async () =>
    {
        int moments;
        using (var world = await PcWithStick()) { var engine = world.Reopen(); await engine.Run(start(world, engine)); moments = world.Moments; }
        byte[] foreign = World.Disk("eve", other);
        await Parallel.ForEachAsync(Enumerable.Range(1, moments), side, async (at, _) =>
        {
            foreach (bool isGivenUp in (bool[])[true, false])
            {
                using var world = await PcWithStick();
                string where = "";
                try
                {
                    var engine = world.Reopen(at);
                    try { await engine.Run(start(world, engine)); } catch (PowerCut) { where = world.Where[^1]; }
                    Interlocked.Increment(ref cuts);
                    world.Boot();
                    world.PlugInOther("E", isSame, [.. onE.Select(path => (path, foreign))]);
                    engine = world.Boot();
                    if (engine.Unfinished() is [var job])
                    {
                        if (isGivenUp && !job.HasSwitched) await engine.GiveUp(job); else await engine.Run(job);
                    }
                    if (onE.FirstOrDefault(path => !File.Exists(world.In(path)) || !File.ReadAllBytes(world.In(path)).SequenceEqual(foreign)) is { } lost) throw new Exception("Gone or changed on the stick of somebody else: " + lost);
                    Neighbour(world);
                    world.TakeOther("E");
                    engine = world.Boot();
                    if (engine.Unfinished() is [var again])
                    {
                        if (isGivenUp && !again.HasSwitched) await engine.GiveUp(again); else await engine.Run(again);
                        Check(again.Note.State is JobState.Done or JobState.GivenUp, $"It does not end: {again.Note.State} {again.Note.ProblemCode} {again.Note.ProblemDetail}");
                    }
                    Neighbour(world);
                    // Whatever happened, today's work is there: in a Linux, on the stick or in the backup.
                    if (!name.Contains("remove"))
                        Check(world.All.Any(linux => File.Exists(linux.Disk) && world.Inside(linux).SequenceEqual(today)) || File.Exists(world.In("Backups/Stick-20261224-000000.tar.gz.json")) || File.Exists(world.In("Backups/CentOS9-20261224-000000.tar.gz.json")) || File.Exists(world.In("E/Backups/CentOS9-20261224-000000.tar.gz.json")), "Today is lost: " + world.Picture());
                }
                catch (Exception error) when (error is not PowerCut) { throw new Exception($"Cut {at} of {moments}, {where}, {(isGivenUp ? "given up" : "goes on")}: {error.Message}", error); }
            }
        });
    });

foreach (var (name, start) in onStick)
    await Test($"a stick, {name}: a file that is exchanged while the job runs is never touched, at whatever moment", async () =>
    {
        int moments, all = 0;
        using (var world = await PcWithStick()) { var engine = world.Reopen(); await engine.Run(start(world, engine)); moments = world.Moments; }
        byte[] foreign = World.Disk("eve", other);
        await Parallel.ForEachAsync(Enumerable.Range(1, moments), side, async (at, _) =>
        {
            using var world = await PcWithStick();
            string where = "";
            try
            {
                var engine = world.Reopen();
                var job = start(world, engine);
                string[] put = [];
                int moment = 0;
                world.Meanwhile = now => { if (++moment == at) (where, put) = (now, [.. onE.Select(world.In).Where(file => world.Exchange(file, foreign))]); };
                await engine.Run(job);
                world.Meanwhile = null;
                if (job.Note.State != JobState.Done && !job.HasSwitched) await engine.GiveUp(job);
                Interlocked.Add(ref all, put.Length);
                if (put.FirstOrDefault(file => !world.Raw(file).SequenceEqual(foreign)) is { } lost) throw new Exception($"Gone or changed: {lost}, {job.Note.State} {job.Note.ProblemCode}");
                Neighbour(world);
            }
            catch (Exception error) { throw new Exception($"Moment {at} of {moments}, {where}: {error.Message}", error); }
        });
        Check(all > 0, "Nothing could be exchanged, so nothing was tried.");
    });

await Test("take off the list: the drive comes back at each moment, and its disk is always there", async () =>
{
    int moments, off = 0, kept = 0;
    async Task<(World, Engine, Job)> Begin()
    {
        var world = await PcWithStick();
        world.Reopen().Look();
        world.Unplug("E");
        var engine = world.Reopen();
        return (world, engine, engine.TakeOff(Target.Of(world.Named("Stick")), "Stick"));
    }
    { var (world, engine, job) = await Begin(); using (world) { await engine.Run(job); Check(job.Note.State == JobState.Done, "It did not come off: " + job.Note.ProblemCode); moments = world.Moments; } }
    for (int at = 1; at <= moments; at++)
    {
        var (world, engine, job) = await Begin();
        using (world)
        {
            int moment = 0;
            world.Meanwhile = _ => { if (++moment == at) world.PlugIn("E"); };
            await engine.Run(job);
            world.Meanwhile = null;
            if (moment < at) world.PlugIn("E");
            Check(File.Exists(world.In("E/Linux/Stick/ext4.vhdx")) && world.Whole(world.In("E/Linux/Stick/ext4.vhdx")).SequenceEqual(today), $"Moment {at}: its disk is gone.");
            if (job.Note.State == JobState.Done) { off++; Check(world.All.Count == 2, "It is on the list still."); continue; }
            Check(job.Note.ProblemCode == Problem.TargetChanged, job.Note.State + job.Note.ProblemCode);
            await engine.GiveUp(job);
            kept++;
            Check(world.Inside(world.Named("Stick")).SequenceEqual(today), "It does not lead to its disk.");
        }
    }
    Check(off > 0 && kept > 0, $"Not both ends were seen: {off} came off, {kept} stayed.");
});

await Test("remove: without its disk it is refused, and a disk that goes away in the middle stays on its drive", async () =>
{
    int went = 0;
    using (var world = await PcWithStick())
    {
        world.Unplug("E");
        var engine = world.Reopen();
        var job = engine.Remove(Target.Of(world.Named("Stick")), "Stick");
        await engine.Run(job);
        Check(job.Note.ProblemCode == Problem.DiskMissing && world.All.Count == 3, job.Note.State + job.Note.ProblemCode);
        await engine.GiveUp(job);
        world.PlugIn("E");
        Check(world.Inside(world.Named("Stick")).SequenceEqual(today), "It is not as before.");
    }
    for (int at = 1; at < 40; at++)
    {
        using var world = await PcWithStick();
        var engine = world.Reopen();
        var job = engine.Remove(Target.Of(world.Named("Stick")), "Stick");
        int moment = 0;
        world.Meanwhile = _ => { if (++moment == at && File.Exists(world.In("E/Linux/Stick/ext4.vhdx"))) { world.Unplug("E"); went++; } };
        await engine.Run(job);
        world.Meanwhile = null;
        if (job.Note.State != JobState.Done) { if (job.HasSwitched) await engine.Run(job); else await engine.GiveUp(job); }
        Check(job.Note.State is JobState.Done or JobState.GivenUp, $"Moment {at}: {job.Note.State} {job.Note.ProblemCode} {job.Note.ProblemDetail}");
        Check(world.All.Count == (job.Note.State == JobState.Done ? 2 : 3), $"Moment {at}: the list is wrong.");
        if (job.Note.State == JobState.Done && Directory.Exists(world.In("~E/Linux/Stick"))) Check(job.Progress().Result!.GetValueOrDefault("left") == world.In("E/Linux/Stick"), $"Moment {at}: nobody says that its disk is still on the drive.");
    }
    Check(went > 3, "The drive hardly ever went away.");
});

await Test("a backup that is a whole disk is on the list, is checked, becomes a Linux again, and a damaged one is refused", async () =>
{
    using var world = await PcFor("backup");
    var engine = world.Reopen();
    var saved = engine.Backup(Centos(world), world.In("Backups"), "whole", asDisk: true);
    await engine.Run(saved);
    Check(saved.Note.State == JobState.Done, $"{saved.Note.State} {saved.Note.ProblemCode} {saved.Note.ProblemDetail}");
    var one = engine.Backups().Single(backup => backup.IsDisk);
    Check(one is { Name: "CentOS9", IsForeign: false, IsDamaged: false, Remark: "whole", Proof: Proof.Own }, "On the list: " + one);
    var check = engine.CheckBackup(one.File);
    await engine.Run(check);
    Check(check.Note.State == JobState.Done && engine.Backups().Single(backup => backup.IsDisk).Checked is not null, $"Checked: {check.Note.State} {check.Note.ProblemCode} {check.Note.ProblemDetail}");
    var back = engine.BringDisk(engine.DiskIn(one.File)!, "Again", world.In("E/Linux/Again"));
    await engine.Run(back);
    Check(back.Note.State == JobState.Done && world.Inside(world.Named("Again")).SequenceEqual(today), $"Again: {back.Note.State} {back.Note.ProblemCode} {back.Note.ProblemDetail}");
    byte[] bytes = File.ReadAllBytes(one.File);
    bytes[^1] ^= 1;
    File.WriteAllBytes(one.File, bytes);
    check = engine.CheckBackup(one.File);
    await engine.Run(check);
    Check(check.Note.ProblemCode == Problem.BackupDamaged && engine.Backups().Single(backup => backup.IsDisk).IsDamaged, $"Damaged: {check.Note.State} {check.Note.ProblemCode}");
});

await Test("a disk in use is copied after WSL was shut down", async () =>
{
    using var world = await PcFor("bring a disk in as a copy");
    var engine = world.Reopen();
    string file = world.In("G/Found/old.vhdx");
    var disk = engine.DiskIn(file)!;
    byte[] first = File.ReadAllBytes(file);
    Check(!engine.IsInUse(file), "A free disk is in use.");
    world.Connect(file);
    Check(engine.IsInUse(file), "A connected disk is free.");
    await engine.ShutDown(await engine.EndsWithWsl());
    Check(world.ShutDowns == 1 && !engine.IsInUse(file), "It is in use after WSL was shut down.");
    var copy = engine.BringDisk(disk, "Found", world.In("E/Linux/Found"), true);
    await engine.Run(copy);
    Check(copy.Note.State == JobState.Done && File.ReadAllBytes(file).SequenceEqual(first) && world.All.Count == 3, $"{copy.Note.State} {copy.Note.ProblemCode} {copy.Note.ProblemDetail}");
});

await Test("a copy of a disk: the disk of the person is only read, also when nothing comes of it", async () =>
{
    using var world = await PcFor("bring a disk in as a copy");
    var engine = world.Reopen();
    string file = world.In("G/Found/old.vhdx"), folder = world.In("E/Linux/Found"), before = world.Picture();
    byte[] first = File.ReadAllBytes(file);
    async Task Fails(string code)
    {
        var job = engine.BringDisk(engine.DiskIn(file)!, "Found", folder, true);
        await engine.Run(job);
        Check(job.Note.ProblemCode == code, $"Not {code}: {job.Note.State} {job.Note.ProblemCode}");
        await engine.GiveUp(job);
        Check(world.Picture() == before && File.ReadAllBytes(file).SequenceEqual(first), "It is not as before: " + world.Picture());
    }
    // It is connected in Windows, or another program keeps it to itself. The job goes on when it is free again.
    var waits = engine.BringDisk(engine.DiskIn(file)!, "Found", folder, true);
    void Waits() => Check(waits.Note.ProblemCode == Problem.DiskInUse, $"It read a disk that somebody writes to: {waits.Note.State} {waits.Note.ProblemCode} {waits.Note.ProblemDetail}");
    using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) await engine.Run(waits);
    Waits();
    world.Connect(file);
    await engine.Run(waits);
    Waits();
    world.Disconnect(file);
    await engine.Run(waits);
    Check(waits.Note.State == JobState.Done && world.Named("Found").Disk == Path.Combine(folder, "ext4.vhdx"), "It did not go on: " + waits.Note.State + waits.Note.ProblemCode);
    var made = Target.Of(world.Named("Found"));
    await engine.Run(engine.Remove(made, "Found"));
    Check(world.Picture() == before && File.ReadAllBytes(file).SequenceEqual(first), "The first disk went with its copy: " + world.Picture());
    // It holds files and no Linux.
    world.DataDisks.Add(Path.Combine(folder, "ext4.vhdx"));
    await Fails(Problem.NotLinux);
    world.DataDisks.Clear();
    // It does not start.
    world.Breaks = linux => linux.Name == "Found";
    await Fails(Problem.LinuxFailed);
    world.Breaks = _ => false;
    // Another disk has its name by then, as with another stick under the same letter.
    var chosen = engine.DiskIn(file)!;
    File.WriteAllBytes(file, World.Disk("eve", other));
    Check((await Refused(() => Task.FromResult(engine.BringDisk(chosen, "Found", folder, true)))).Code == Problem.TargetChanged, "Another disk was taken for the chosen one.");
    File.WriteAllBytes(file, first);
    Check((await Refused(() => Task.FromResult(engine.BringDisk(engine.DiskIn(file)!, "debian", folder, true)))).Code == Problem.NameTaken, "A name that is taken was allowed.");
    Check((await Refused(() => Task.FromResult(engine.BringDisk(engine.DiskIn(world.Named("Debian").Disk)!, "Other", folder, true)))).Code == Problem.FolderUsed, "The disk of a Linux on the list was allowed.");
    Check((await Refused(() => Task.FromResult(engine.BringDisk(engine.DiskIn(file)!, "Other", world.In("G/Found"), true)))).Code == Problem.FolderUsed, "The folder of the disk itself was allowed.");
});

await Test("files out of a backup: names that Windows forbids, links, and what was not chosen", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    string file = world.In("Backups/names.tar");
    using (var tar = new System.Formats.Tar.TarWriter(File.Create(file), System.Formats.Tar.TarEntryFormat.Pax))
    {
        void Put(string path, string content) => tar.WriteEntry(new System.Formats.Tar.PaxTarEntry(System.Formats.Tar.TarEntryType.RegularFile, path) { DataStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(content)), ModificationTime = new DateTimeOffset(2026, 5, 4, 3, 2, 1, TimeSpan.Zero) });
        void Link(System.Formats.Tar.TarEntryType type, string path, string to) => tar.WriteEntry(new System.Formats.Tar.PaxTarEntry(type, path) { LinkName = to });
        tar.WriteEntry(new System.Formats.Tar.PaxTarEntry(System.Formats.Tar.TarEntryType.Directory, "." + Maria + "/empty/"));
        Put("." + Maria + "/shared", "one content");
        Put("." + Maria + "/work/Photo.txt", "large");
        Put("." + Maria + "/work/photo.txt", "small");
        Put("." + Maria + "/work/12:30 what?.txt", "signs");
        Put("." + Maria + "/work/con.txt", "a device");
        Put("." + Maria + "/work/end.", "a dot");
        Put("." + Maria + "/work/../../../../outside.txt", "it stays inside the new folder");
        Link(System.Formats.Tar.TarEntryType.HardLink, "." + Maria + "/work/also", "." + Maria + "/shared");
        Link(System.Formats.Tar.TarEntryType.SymbolicLink, "." + Maria + "/work/link", "/etc/passwd");
        Put("./var/log/big", new string('x', 5000));
    }
    var inside = await engine.FilesIn(file);
    Check(inside.Home == "home/maria" && inside.In("").Select(item => item.Name).SequenceEqual(["home", "var"]), "The top is not right: " + inside.Home);
    Check(inside.In("home/maria") is [{ Name: "empty", IsFolder: true, Files: 0 }, { Name: "work", IsFolder: true }, { Name: "shared", Bytes: 11 }], "The folder of the person is not right.");
    Check(inside.In("var") is [{ Bytes: 5000, Files: 1 }] && inside.In("not there").Count == 0, "A folder is counted wrong.");
    var job = engine.TakeOut(file, ["home/maria/work", "home/maria/empty"], world.In("E/Taken"));
    await engine.Run(job);
    Check(job.Note.State == JobState.Done, job.Note.State + job.Note.ProblemCode + job.Note.ProblemDetail);
    string[] there = [.. Directory.GetFileSystemEntries(world.In("E/Taken"), "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(world.In("E/Taken"), path).Replace('\\', '/')).Order(StringComparer.Ordinal)];
    Check(there.SequenceEqual(["empty", "work", "work/12_30 what_.txt", "work/Photo.txt", "work/_con.txt", "work/also", "work/end_", "work/outside.txt", "work/photo (2).txt"]), "Other files are there: " + string.Join(", ", there));
    Check(File.ReadAllText(world.In("E/Taken/work/photo (2).txt")) == "small" && File.ReadAllText(world.In("E/Taken/work/also")) == "one content", "A content is not right.");
    Check(File.GetLastWriteTimeUtc(world.In("E/Taken/work/Photo.txt")) == new DateTime(2026, 5, 4, 3, 2, 1, DateTimeKind.Utc), "The day is not the one in the backup.");
    Check(job.Progress().Result!["skipped"] == "1" && job.Note.Facts["renamed"] == "4" && job.Note.Facts["files"] == "7", $"skipped {job.Note.Facts["skipped"]}, renamed {job.Note.Facts["renamed"]}, files {job.Note.Facts["files"]}");
    Check((await Refused(() => Task.FromResult(engine.TakeOut(file, ["home"], world.In("E/Taken"))))).Code == Problem.FolderUsed, "It would write into a folder with files.");
    // One byte is wrong. The person gets no files that nobody can vouch for.
    byte[] whole = File.ReadAllBytes(Saved(world)); whole[whole.Length / 2] ^= 1; File.WriteAllBytes(Saved(world), whole);
    job = engine.TakeOut(Saved(world), ["home"], world.In("E/Damaged"));
    await engine.Run(job);
    Check(job.Note.ProblemCode == Problem.BackupDamaged && !Directory.Exists(world.In("E/Damaged")), job.Note.State + job.Note.ProblemCode);
    await engine.GiveUp(job);
    Check(!Directory.EnumerateFileSystemEntries(world.In("E")).Any(path => path.Contains("Damaged")), "Something of it is left.");
});

// ---- A disk that is missing
await Test("a missing disk is found on another drive, and older copies and other disks are told apart", async () =>
{
    using var world = await Pc(false);
    var engine = world.Reopen();
    Check(engine.Look().All(now => now.IsThere && now.Bytes > 0), "Not everything is there.");
    string disk = world.Lose("CentOS9", "F/Linux/Moved/deep/CentOS9");
    // The same disk from two weeks before, one in the recycle bin, one of another Linux, and a file that only has such a name.
    foreach (string folder in (string[])["G/Copies", @"G/$Recycle.Bin/S-1"]) { Directory.CreateDirectory(world.In(folder)); File.Copy(disk, world.In(folder + "/copy.vhdx")); }
    File.SetLastWriteTimeUtc(world.In("G/Copies/copy.vhdx"), DateTime.UtcNow.AddDays(-14));
    File.WriteAllBytes(world.In("G/other.vhdx"), World.Disk("alex", old));
    File.WriteAllText(world.In("G/no-disk.vhdx"), "nothing");
    var gone = engine.Look().Single(now => now.Linux.Name == "CentOS9");
    Check(!gone.IsThere && gone.Bytes > 0 && gone.Changed is not null, "It is not said how it was.");
    var told = new List<string>();
    var found = await engine.FindDisk(Centos(world), one => told.Add(one.File));
    Check(found[0].File == disk && found[0].Match == DiskMatch.Same, "Not the right one is first: " + found[0]);
    Check(found.All(one => !one.File.Contains("other") && !one.File.Contains("no-disk") && !one.File.Contains("Debian")), "Another disk is offered.");
    Check(found.SingleOrDefault(one => one.File.EndsWith("Copies/copy.vhdx"))?.Match == DiskMatch.Older, "The older copy is not told apart.");
    Check(told.Count == found.Count, "Not every find was told.");
    // An app that never saw it cannot know. Then it shows what nobody uses, and the person decides.
    File.Delete(world.In("Data/Disks.json"));
    found = await engine.FindDisk(Centos(world));
    Check(found.Count == 4 && found.All(one => one.Match == DiskMatch.Perhaps), "It claims to know: " + string.Join(", ", found));
    Check((await Refused(() => Task.FromResult(engine.UseDisk(Centos(world), found[0] with { IsDeleted = true })))).Code == Problem.DiskMissing, "One in the recycle bin was taken.");
});
await Test("a missing disk: what is not as the person saw it is not touched", async () =>
{
    using var world = await PcFor("use a missing disk");
    var engine = world.Reopen();
    string before = world.Picture(), file = world.In("F/Linux/CentOS9/ext4.vhdx"), place = world.In("D/WSL/CentOS9");
    var job = engine.UseDisk(Centos(world), Lost(world, engine));
    // The drive comes back before the job runs, so there are two disks now.
    Directory.CreateDirectory(place); File.Copy(file, place + "/ext4.vhdx");
    await engine.Run(job);
    Check(job.Note.ProblemCode == Problem.TargetChanged && job.Note.ProblemFacts["now"] == "there" && !job.HasSwitched, job.Note.State + job.Note.ProblemCode);
    Directory.Delete(place, true);
    // Another disk took the place of the one that was found.
    byte[] whole = File.ReadAllBytes(file);
    File.WriteAllBytes(file, World.Disk("alex", old));
    await engine.Run(job);
    Check(job.Note.ProblemCode == Problem.TargetChanged && job.Note.ProblemFacts["now"] == "other-disk", job.Note.State + job.Note.ProblemCode);
    File.WriteAllBytes(file, whole);
    // It does not start from there: the entry is as before, and giving up is possible.
    world.Breaks = linux => linux.Disk == file;
    await engine.Run(job);
    Check(job.Note.ProblemCode == Problem.LinuxFailed && !job.HasSwitched && world.Picture() == before, job.Note.State + job.Note.ProblemCode + world.Picture());
    world.Breaks = _ => false;
    await engine.Run(job);
    Check(job.Note.State == JobState.Done && world.Named("CentOS9").Disk == file, job.Note.ProblemCode);
});
await Test("taking off the list never deletes the disk, also when its drive comes back at any moment", async () =>
{
    int most = 200;
    for (int at = 1; at <= most; at++)
    {
        using var world = await PcFor("take off the list");
        var engine = world.Reopen();
        string place = world.In("D/WSL/CentOS9");
        world.Meanwhile = _ => { if (world.Moments == at) Directory.Move(world.In("F/Linux/CentOS9"), place); };
        Job job;
        try { job = engine.TakeOff(Centos(world), "CentOS9"); }
        catch (Problem problem) when (problem.Code == Problem.TargetChanged) { continue; }
        await engine.Run(job);
        most = Math.Min(most, world.Moments);
        Check(world.Whole(place + "/ext4.vhdx").SequenceEqual(today), $"The disk is gone after moment {at}.");
        Check(job.Note.State == JobState.Done || job.Note.ProblemCode == Problem.TargetChanged && world.All.Count == 2, $"Moment {at}: {job.Note.State} {job.Note.ProblemCode}");
        Interlocked.Increment(ref cuts);
    }
    Check(most is > 5 and < 200, "It was never tried.");
});
await Test("the ID in a virtual disk is read from its file, and nothing else is taken for one", () =>
{
    string folder = Directory.CreateTempSubdirectory("wsl-manager-").FullName;
    try
    {
        var id = Guid.NewGuid();
        byte[] disk = new byte[3 << 20];
        void Put(int at, params byte[][] parts) { foreach (byte[] part in parts) { part.CopyTo(disk, at); at += part.Length; } }
        void Regions(int at) => Put(at, "regi"u8.ToArray(), new byte[4], BitConverter.GetBytes(2), new byte[4],
            new Guid("2DC27766-F623-4200-9D64-115E9BFD4A08").ToByteArray(), BitConverter.GetBytes(1L << 20), BitConverter.GetBytes(1 << 20), BitConverter.GetBytes(1),
            new Guid("8B7CA206-4790-4B9A-B8FE-575F050F886E").ToByteArray(), BitConverter.GetBytes(2L << 20), BitConverter.GetBytes(1 << 20), BitConverter.GetBytes(1));
        Put(0, "vhdxfile"u8.ToArray());
        Regions(192 << 10); Regions(256 << 10);
        Put(2 << 20, "metadata"u8.ToArray(), new byte[2], BitConverter.GetBytes((ushort)2), new byte[20],
            new Guid("2FA54224-CD1B-4876-B211-5DBED83BF4B8").ToByteArray(), BitConverter.GetBytes(65536), BitConverter.GetBytes(8), new byte[8],
            new Guid("BECA12AB-B2E6-4523-93EF-C309E000C746").ToByteArray(), BitConverter.GetBytes(65544), BitConverter.GetBytes(16), new byte[8]);
        Put((2 << 20) + 65544, id.ToByteArray());
        string file = Path.Combine(folder, "a.vhdx");
        string Read(byte[] bytes) { File.WriteAllBytes(file, bytes); return new Files().Identity(file); }
        Check(Read(disk) == id.ToString(), "The ID is not right.");
        disk[192 << 10] = 0;
        Check(Read(disk) == id.ToString(), "The second table is not used when the first one is damaged.");
        disk[256 << 10] = 0;
        Check(Read(disk) == "" && Read(disk[..1000]) == "" && Read([]) == "" && new Files().Identity(file + "x") == "", "Something else was taken for a virtual disk.");
    }
    finally { Directory.Delete(folder, true); }
    return Task.CompletedTask;
});

// ---- Things that happen
foreach (var (name, start) in ((string, Func<World, Engine, Job>)[])[("move", (w, e) => e.Move(Centos(w), w.In("E/Linux/CentOS9"))), ("move on the same drive", (w, e) => { w.IsOneDrive = true; return e.Move(Centos(w), w.In("E/Linux/CentOS9")); }), ("go-back", (w, e) => e.GoBack(Centos(w), Saved(w), w.In("D/WSL/CentOS9-2"), w.In("Backups")))])
    await Test(name + ": when the new one does not start in its place, the old one is there again and the job can be given up", async () =>
    {
        using var world = await Pc();
        string before = world.Picture();
        var engine = world.Reopen();
        var job = start(world, engine);
        world.Breaks = linux => linux.Name == "CentOS9" && linux.Folder != world.In("D/WSL/CentOS9");
        await engine.Run(job);
        Check(job.Note.ProblemCode == Problem.LinuxFailed && !job.HasSwitched, job.Note.State + job.Note.ProblemCode + job.HasSwitched);
        Check(world.Named("CentOS9").Folder == world.In("D/WSL/CentOS9") && world.Inside(world.Named("CentOS9")).SequenceEqual(today) && world.Runs("CentOS9"), "The old one is not back: " + world.Picture());
        await engine.GiveUp(job);
        Check(world.Picture() == before, $"It is not as before.\n{before}\n==\n{world.Picture()}");
        // The same once more, but now it starts later.
        world.Breaks = _ => false;
        job = start(world, engine);
        world.Breaks = linux => linux.Name == "CentOS9" && linux.Folder != world.In("D/WSL/CentOS9");
        await engine.Run(job);
        world.Breaks = _ => false;
        await engine.Run(job);
        Check(job.Note.State == JobState.Done, job.Note.ProblemCode);
    });
// On 25 December 2026 the test in the VM said "its files are the same: wrong" after a move. It expected the state of the last backup, and the person had worked on since. So that comparison was wrong, and the move was right.
// This is the same order of events: a backup, then more work, then the move. What counts is the disk as it was when the move began.
foreach (var (way, prepare) in ((string, Action<World>)[])[("to another drive", _ => { }), ("on the same drive", w => w.IsOneDrive = true)])
    await Test($"after a move {way} the files are those of the moment before it, and not those of the last backup", async () =>
    {
        byte[] saved = Bytes(21, 60_000), since = Bytes(22, 75_000);
        async Task<(World World, Engine Engine)> Before(int cutAt = 0)
        {
            var world = await Pc();
            prepare(world);
            world.Write(world.Named("CentOS9"), World.Disk("alex", saved));
            var backup = world.Reopen().Backup(Centos(world), world.In("Backups"), "", null, new DateTime(2026, 12, 24));
            await backup.Engine.Run(backup);
            Check(backup.Note.State == JobState.Done, "No backup: " + backup.Note.ProblemCode);
            world.Write(world.Named("CentOS9"), World.Disk("alex", since));
            return (world, world.Reopen(cutAt));
        }
        void After(World world, string when)
        {
            var now = world.Named("CentOS9");
            Check(now.Folder == world.In("E/Linux/CentOS9") && !Directory.Exists(world.In("D/WSL/CentOS9")), when + ": it is not in the new folder.");
            // The comparison of the VM. It has to be wrong here, or this test would not show what happened there.
            Check(!world.Inside(now).SequenceEqual(saved), when + ": the state of the last backup came back.");
            Check(world.Raw(now.Disk).SequenceEqual(World.Disk("alex", since)), when + ": the files are not those from before the move.");
        }
        int moments;
        {
            var (world, engine) = await Before();
            using var pc = world;
            var job = engine.Move(Centos(world), world.In("E/Linux/CentOS9"));
            await engine.Run(job);
            Check(job.Note.State == JobState.Done, job.Note.ProblemCode);
            After(world, "without a cut");
            moments = world.Moments;
        }
        await Parallel.ForEachAsync(Enumerable.Range(1, moments), side, async (at, _) =>
        {
            var (world, engine) = await Before(at);
            using var pc = world;
            try { await engine.Run(engine.Move(Centos(world), world.In("E/Linux/CentOS9"))); }
            catch (PowerCut) { }
            Interlocked.Increment(ref cuts);
            engine = world.Boot();
            var open = engine.Unfinished().SingleOrDefault();
            if (open is not null) await engine.Run(open);
            if (open is null && world.Named("CentOS9").Folder == world.In("D/WSL/CentOS9")) Check(world.Raw(world.Named("CentOS9").Disk).SequenceEqual(World.Disk("alex", since)), $"cut at {at}: nothing was written down, and the files changed.");
            else After(world, $"cut at {at}");
        });
    });
await Test("a copy that differs from the disk never takes its place", async () =>
{
    using var world = await Pc();
    string before = world.Picture();
    var engine = world.Reopen();
    var job = engine.Move(Centos(world), world.In("E/Linux/CentOS9"));
    string half = world.In($"E/Linux/CentOS9/ext4.vhdx.{job.Note.Id}.unfinished");
    world.Meanwhile = where => { if (File.Exists(half) && job.Note.Facts.GetValueOrDefault("copy.bytes", "") != "" && where == "before writing " + job.Note.Id + ".json") { using var file = File.OpenWrite(half); file.Seek(5000, SeekOrigin.Begin); file.WriteByte(7); file.WriteByte(8); } };
    await engine.Run(job);
    world.Meanwhile = null;
    Check(job.Note.ProblemCode == Problem.CopyDamaged, job.Note.State + job.Note.ProblemCode);
    await engine.GiveUp(job);
    Check(world.Picture() == before, "It is not as before: " + world.Picture());
});
await Test("the same step runs once more when WSL is stopped from outside", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    int times = 0;
    world.Meanwhile = where => { if (where.StartsWith("while saving") && times++ == 1) throw new Problem(Problem.StoppedOutside); };
    var job = engine.Backup(Centos(world), world.In("Backups"), "before the update", null, new DateTime(2026, 12, 24));
    await engine.Run(job);
    Check(job.Note.State == JobState.Done, job.Note.ProblemCode);
    jobs[1].Complete(world);
});
await Test("a download stays a week and then goes by itself, unless an unfinished work needs it", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    string folder = world.In("Data/Images");
    void Age(int days) { foreach (string path in Directory.GetFiles(folder)) File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-days)); }
    await engine.Run(engine.Install(Distro.Debian, "Second", world.In("D/WSL/Second"), "alex", AdminRight.Free));
    int all = Directory.GetFiles(folder).Length;
    Age(6);
    await engine.RunPlans(DateTime.Now);
    Check(all > 0 && Directory.GetFiles(folder).Length == all, "It went too early.");
    // This one can't be made yet, so its download has to wait for it.
    var job = engine.Install(Distro.CentOS, "Third", world.In("D/WSL/Third"), "alex", AdminRight.Free);
    world.Breaks = linux => linux.Name == "Third";
    await engine.Run(job);
    Check(job.Note.State == JobState.Failed && job.Note.Facts.ContainsKey("image"), job.Note.State + " " + job.Note.ProblemCode);
    Age(8);
    world.MoveData(); engine = world.Reopen(); folder = world.In(world.DataFolder + "/Images"); job = engine.Unfinished().Single();
    await engine.RunPlans(DateTime.Now);
    Check(Directory.GetFiles(folder).Select(Path.GetFileName).SequenceEqual([Path.GetFileName(job.Note.Facts["image"])]), "Left: " + string.Join(", ", Directory.GetFiles(folder).Select(Path.GetFileName)));
    await engine.GiveUp(job);
    await engine.RunPlans(DateTime.Now);
    Check(Directory.GetFiles(folder).Length == 0, "The last one stays for good.");
});
await Test("no internet: it waits, says so and goes on where it was", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    int asked = 0; var ranges = new List<long?>(); var waits = new List<string>();
    world.Web = ask =>
    {
        if (++asked <= 2) throw new HttpRequestException(HttpRequestError.NameResolutionError, "No such host");
        if (ask.RequestUri!.ToString().EndsWith(".wsl")) ranges.Add(ask.Headers.Range?.Ranges.First().From);
        return Task.FromResult(world.Answer(ask, ranges.Count == 1 ? 20_000 : int.MaxValue));
    };
    var job = engine.Install(Distro.CentOS, "Second", world.In("D/WSL/Second"), "alex", AdminRight.Free);
    job.Changed += progress => { lock (waits) waits.Add(progress.WaitsFor); };
    await engine.Run(job);
    Check(job.Note.State == JobState.Done, job.Note.ProblemCode + job.Note.ProblemDetail);
    Check(waits.Contains("internet"), "It did not say that it waits.");
    Check(ranges is [null, 20_000], "It did not go on where it was: " + string.Join(",", ranges));
    Check(world.Inside(world.Named("Second")).SequenceEqual(world.Work), "The image is damaged.");
});
await Test("two installations of the same system at once: one downloads, and the other waits for it and says so", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    int files = 0; var waits = new List<string>(); var began = new TaskCompletionSource(); var goOn = new TaskCompletionSource();
    world.Web = async ask =>
    {
        if (ask.RequestUri!.ToString().EndsWith(".wsl")) { Interlocked.Increment(ref files); began.TrySetResult(); await goOn.Task; }
        return world.Answer(ask);
    };
    var first = engine.Install(Distro.CentOS, "First", world.In("D/WSL/First"), "alex", AdminRight.Free);
    var second = engine.Install(Distro.CentOS, "Second", world.In("D/WSL/Second"), "alex", AdminRight.Free);
    second.Changed += progress => { lock (waits) waits.Add(progress.WaitsFor); };
    var one = engine.Run(first);
    await began.Task;
    var two = engine.Run(second);
    var watch = Stopwatch.StartNew();
    while (watch.Elapsed < TimeSpan.FromSeconds(20)) { lock (waits) if (waits.Contains("download")) break; await Task.Delay(5); }
    goOn.SetResult();
    await Task.WhenAll(one, two);
    Check(first.Note.State == JobState.Done && second.Note.State == JobState.Done, $"{first.Note.ProblemCode} {first.Note.ProblemDetail} / {second.Note.ProblemCode} {second.Note.ProblemDetail}");
    Check(waits.Contains("download") && waits[^1] == "", "It did not say that it waits for the other download.");
    Check(files == 1, $"The file was loaded {files} times.");
    Check(Directory.GetFiles(world.In("Data/Images")).All(path => path.EndsWith(".wsl")), "Left: " + string.Join(", ", Directory.GetFiles(world.In("Data/Images")).Select(Path.GetFileName)));
});
await Test("a stopped creation is begun again at once: it waits until WSL has tidied up, however long that takes", async () =>
{
    using var world = await Pc();
    world.Tidying = 400;
    var engine = world.Reopen();
    using var stop = new CancellationTokenSource();
    world.Meanwhile = where => { if (where == "while importing Back") stop.Cancel(); };
    var job = engine.Restore(Saved(world), "Back", world.In("D/WSL/Back"));
    var waits = new List<string>();
    job.Changed += progress => { lock (waits) waits.Add(progress.WaitsFor); };
    await engine.Run(job, stop.Token);
    Check(job.Note.State == JobState.Stopped, "It was not stopped: " + job.Note.State);
    world.Meanwhile = null;
    await engine.Run(job);
    Check(job.Note.State == JobState.Done && world.All.Count(linux => linux.Name == "Back") == 1, $"{job.Note.State} {job.Note.ProblemCode} {job.Note.ProblemDetail}");
    Check(waits.Contains("wsl") && waits[^1] == "", "It did not say that it waits for WSL.");
});
await Test("a stopped check keeps the backup, says how large it is, and gives the room back", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    using var stop = new CancellationTokenSource();
    var job = engine.Backup(Centos(world), world.In("Backups"), "", null, DateTime.Now);
    job.Changed += progress => { if (progress.Steps.Any(step => step is { Id: "read", State: StepState.Running })) stop.Cancel(); };
    Check(job.Kept == 0, "It keeps something before it began.");
    await engine.Run(job, stop.Token);
    string[] Half() => Directory.GetFiles(world.In("Backups"), "*" + Files.Unfinished);
    Check(job.Note.State == JobState.Stopped && Half().Length == 1 && job.Kept == new FileInfo(Half()[0]).Length && job.Kept > 0, $"{job.Note.State}, {Half().Length} files, it says {job.Kept}");
    await engine.GiveUp(job);
    Check(Half().Length == 0 && job.Kept == 0, "The file is still there.");
});
foreach (int status in (int[])[500, 503, 429])
    await Test($"a server that is busy ({status}): it waits for the server and goes on", async () =>
    {
        using var world = await Pc();
        var engine = world.Reopen();
        int asked = 0; var waits = new List<string>();
        world.Web = ask => Task.FromResult(++asked is 1 or 3 ? new HttpResponseMessage((HttpStatusCode)status) : world.Answer(ask));
        var job = engine.Install(Distro.CentOS, "Second", world.In("D/WSL/Second"), "alex", AdminRight.Free);
        job.Changed += progress => { lock (waits) waits.Add(progress.WaitsFor); };
        await engine.Run(job);
        Check(job.Note.State == JobState.Done, job.Note.ProblemCode + job.Note.ProblemDetail);
        Check(waits.Contains("server") && !waits.Contains("internet"), "It did not say that it waits for the server.");
    });
foreach (string what in (string[])["the list", "the file"])
    await Test($"a server that refuses {what}: it says so and never waits", async () =>
    {
        using var world = await Pc();
        var engine = world.Reopen();
        string before = world.Picture(); var waits = new List<string>();
        world.Web = ask => Task.FromResult(what == "the list" || ask.RequestUri!.ToString().EndsWith(".wsl") ? new HttpResponseMessage(HttpStatusCode.Forbidden) : world.Answer(ask));
        var job = engine.Install(Distro.CentOS, "Second", world.In("D/WSL/Second"), "alex", AdminRight.Free);
        job.Changed += progress => { lock (waits) waits.Add(progress.WaitsFor); };
        await engine.Run(job).WaitAsync(TimeSpan.FromSeconds(20));
        Check(job.Note.ProblemCode == Problem.ServerRefused && job.Note.ProblemFacts["status"] == "403", job.Note.State + job.Note.ProblemCode);
        Check(waits.All(wait => wait == ""), "It waited.");
        Check(world.Picture() == before, "Something was made.");
    });
await Test("a connection that is not secure is a problem and nothing to wait for", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    world.Web = _ => throw new HttpRequestException(HttpRequestError.SecureConnectionError, "The SSL connection could not be established", new System.Security.Authentication.AuthenticationException("The certificate is not valid"));
    var job = engine.Install(Distro.Debian, "Second", world.In("D/WSL/Second"), "alex", AdminRight.Free);
    await engine.Run(job).WaitAsync(TimeSpan.FromSeconds(20));
    Check(job.Note.ProblemCode == Problem.NotSecure, job.Note.State + job.Note.ProblemCode);
});
await Test("a connection that breaks while it is made is waited for", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    int asked = 0;
    world.Web = ask => ++asked == 1 ? throw new HttpRequestException(HttpRequestError.SecureConnectionError, "It ended", new IOException("The connection was closed")) : Task.FromResult(world.Answer(ask));
    var job = engine.Install(Distro.Debian, "Second", world.In("D/WSL/Second"), "alex", AdminRight.Free);
    await engine.Run(job).WaitAsync(TimeSpan.FromSeconds(20));
    Check(job.Note.State == JobState.Done, job.Note.ProblemCode);
});
await Test("another version of Ubuntu: its own file comes, the note knows it, and one without free updates is refused", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    List<string> files = [];
    world.Web = ask => { if (ask.RequestUri!.ToString().EndsWith(".wsl")) lock (files) files.Add(ask.RequestUri.Segments[^1]); return Task.FromResult(world.Answer(ask)); };
    Check(string.Join(",", Images.Releases(Distro.Ubuntu).Take(2).Select(one => one.Id)) == "26.04,24.04" && Images.Releases(Distro.Debian).Count == 1 && Images.Releases(Distro.CentOS).Count == 1, "Offered: " + string.Join(",", Images.Releases(Distro.Ubuntu)));
    Check(Images.Releases(Distro.Ubuntu).All(one => one.Id == "26.04" || one.Until >= DateOnly.FromDateTime(DateTime.UtcNow)), "One without free updates is offered.");
    Check(engine.Images is not null && new Engine(world.In("Data"), world) is var real && real.HasTools(Distro.Ubuntu, "26.04") && !real.HasTools(Distro.Ubuntu, "24.04") && real.HasTools(Distro.Debian, "13") && real.HasTools(Distro.CentOS, "10"), "It says wrongly for which versions it has tools.");
    var job = engine.Install(Distro.Ubuntu, "Second", world.In("D/WSL/Second"), "alex", AdminRight.Free, release: "24.04");
    await engine.Run(job);
    Check(job.Note.State == JobState.Done && files.SequenceEqual(["24.wsl"]) && job.Note.Facts["release"] == "24.wsl", $"{job.Note.State} {job.Note.ProblemCode} {string.Join(",", files)}");
    job = engine.Install(Distro.Ubuntu, "Third", world.In("D/WSL/Third"), "alex", AdminRight.Free);
    await engine.Run(job);
    Check(job.Note.State == JobState.Done && job.Note.Facts["release"] == "u.wsl", $"{job.Note.State} {job.Note.ProblemCode} {string.Join(",", files)}");
    try { engine.Install(Distro.Ubuntu, "Old", world.In("D/WSL/Old"), "alex", AdminRight.Free, release: "20.04"); Check(false, "One that gets no free updates was accepted."); } catch (ArgumentException) { }
});
await Test("a file that the publisher has just replaced: the list is read once more", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    int files = 0;
    world.Web = ask => Task.FromResult(ask.RequestUri!.ToString().EndsWith(".wsl") && ++files == 1 ? new HttpResponseMessage(HttpStatusCode.NotFound) : world.Answer(ask));
    var job = engine.Install(Distro.Ubuntu, "Second", world.In("D/WSL/Second"), "alex", AdminRight.Free);
    await engine.Run(job).WaitAsync(TimeSpan.FromSeconds(20));
    Check(job.Note.State == JobState.Done && files == 2, job.Note.State + job.Note.ProblemCode);
});
await Test("a wrong image is refused and nothing is made", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    string before = world.Picture();
    world.Web = ask => { var answer = world.Answer(ask); if (ask.RequestUri!.ToString().EndsWith(".wsl")) answer.Content = new ByteArrayContent(Bytes(9, 50_000)); return Task.FromResult(answer); };
    var job = engine.Install(Distro.Debian, "Second", world.In("D/WSL/Second"), "alex", AdminRight.Free);
    await engine.Run(job);
    Check(job.Note.ProblemCode == Problem.ImageDamaged, job.Note.State + job.Note.ProblemCode);
    Check(world.Picture() == before, "Something was made.");
});
await Test("a damaged backup never becomes a Linux", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    string before = world.Picture();
    // One byte inside, so that the size is right and only the SHA-256 tells it.
    byte[] file = File.ReadAllBytes(Saved(world)); file[file.Length / 2] ^= 1; File.WriteAllBytes(Saved(world), file);
    var job = engine.GoBack(Centos(world), Saved(world), world.In("D/WSL/CentOS9-2"), world.In("Backups"));
    await engine.Run(job);
    Check(job.Note.ProblemCode == Problem.BackupDamaged, job.Note.State + job.Note.ProblemCode + job.Note.ProblemDetail);
    await engine.GiveUp(job);
    Check(world.Picture() == before, "It is not as before: " + world.Picture());
    Check(world.Runs("CentOS9"), "It does not run again.");
});
await Test("files back into a Linux: names, links, a taken folder, a full drive and a damaged backup", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    var linux = Centos(world);
    string file = world.In("Backups/links.tar"), home = world.Home(world.Named("CentOS9"));
    using (var tar = new System.Formats.Tar.TarWriter(File.Create(file), System.Formats.Tar.TarEntryFormat.Pax))
    {
        void Put(string path, string content, UnixFileMode mode = (UnixFileMode)420) => tar.WriteEntry(new System.Formats.Tar.PaxTarEntry(System.Formats.Tar.TarEntryType.RegularFile, path) { DataStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(content)), Mode = mode });
        void Link(System.Formats.Tar.TarEntryType type, string path, string to) => tar.WriteEntry(new System.Formats.Tar.PaxTarEntry(type, path) { LinkName = to });
        Put("." + Maria + "/shared", "one content");
        Put("." + Maria + "/work/Photo.txt", "large");
        Put("." + Maria + "/work/photo.txt", "small");
        Put("." + Maria + "/work/12:30 what?.txt", "signs");
        Put("." + Maria + "/work/../../../../outside.txt", "it stays inside the new folder");
        Put("./usr/bin/work", "another thing with this name", (UnixFileMode)0b100_111_101_101);
        Link(System.Formats.Tar.TarEntryType.HardLink, "." + Maria + "/work/also", "." + Maria + "/shared");
        Link(System.Formats.Tar.TarEntryType.HardLink, "." + Maria + "/work/third", "." + Maria + "/shared");
        Link(System.Formats.Tar.TarEntryType.SymbolicLink, "." + Maria + "/work/link", "../shared");
        tar.WriteEntry(new System.Formats.Tar.PaxTarEntry(System.Formats.Tar.TarEntryType.Fifo, "." + Maria + "/work/pipe"));
    }
    Directory.CreateDirectory(Path.Combine(home, "From backup"));
    var job = engine.PutBack(linux, file, ["home/maria/work", "usr/bin/work"], "From backup");
    await engine.Run(job);
    Check(job.Note.State == JobState.Done, job.Note.State + job.Note.ProblemCode + job.Note.ProblemDetail);
    Check(job.Note.Facts["into"] == Alex + "/From backup (2)" && !Directory.EnumerateFileSystemEntries(Path.Combine(home, "From backup")).Any(), "It went into the folder of the person: " + job.Note.Facts["into"]);
    string into = Path.Combine(home, "From backup (2)");
    string[] there = [.. Directory.GetFileSystemEntries(into, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(into, path)).Order(StringComparer.Ordinal)];
    Check(there.SequenceEqual(["work", "work (2)", "work/12:30 what?.txt", "work/Photo.txt", "work/also", "work/link", "work/outside.txt", "work/photo.txt", "work/third"]), "Other files are there: " + string.Join(", ", there));
    Check(File.ReadAllText(Path.Combine(into, "work/third")) == "one content" && File.ReadAllText(Path.Combine(into, "work/link")) == "-> ../shared", "A link is not right.");
    Check(world.GivenRights["work (2)"] == (UnixFileMode)0b111_101_101, "It would run as somebody else: " + world.GivenRights["work (2)"]);
    Check(job.Progress().Result!["skipped"] == "1" && job.Note.Facts["renamed"] == "1" && job.Note.Facts["files"] == "8", $"skipped {job.Note.Facts["skipped"]}, renamed {job.Note.Facts["renamed"]}, files {job.Note.Facts["files"]}");

    async Task Fails(string code, string backup)
    {
        string before = world.Picture();
        var bad = engine.PutBack(linux, backup, ["home"], "From backup");
        await engine.Run(bad);
        Check(bad.Note.State == JobState.Failed && bad.Note.ProblemCode == code && !bad.HasSwitched, $"{code}: {bad.Note.State} {bad.Note.ProblemCode} {bad.Note.ProblemDetail}");
        await engine.GiveUp(bad);
        Check(bad.Note.State == JobState.GivenUp && world.Picture() == before, $"{code}: something of it is left.");
    }
    world.LinuxRoom = Files.Reserve + 100;
    await Fails(Problem.NoSpace, Saved(world));
    (world.LinuxRoom, world.Room) = (900L << 30, Files.Reserve + 100);
    await Fails(Problem.NoSpace, Saved(world));
    world.Room = 500L << 30;
    byte[] whole = File.ReadAllBytes(Saved(world)); whole[whole.Length / 2] ^= 1; File.WriteAllBytes(Saved(world), whole);
    await Fails(Problem.BackupDamaged, Saved(world));
    // It breaks while the files come. Then it cannot be asked to clean up, and it must not stand in the way of the repair.
    world.Meanwhile = where => { if (where == "while giving") world.Breaks = one => one.Id == linux.Id; };
    job = engine.PutBack(linux, file, ["home"], "Third");
    await engine.Run(job);
    world.Meanwhile = null;
    Check(job.Note.ProblemCode == Problem.LinuxFailed, job.Note.State + job.Note.ProblemCode);
    await engine.GiveUp(job);
    Check(job.Note.State == JobState.GivenUp && engine.Unfinished().Count == 0, "A Linux that does not start is held by this job: " + job.Note.State);
    foreach (string name in (string[])["", ".hidden", "a/b", ".."])
        try { engine.PutBack(linux, file, ["home"], name); throw new Exception("This name was allowed: " + name); } catch (ArgumentException) { }
});
await Test("the list of backups: what is there, what lies on a drive that is away, and what is damaged", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    var linux = Centos(world);
    Check(engine.BackupsOf("before") is [{ Remark: "the good one", IsDamaged: false, IsAway: false, Bytes: > 1000 } one] && one.File == Saved(world), "The first backup is not on the list.");
    await engine.Run(engine.Backup(linux, world.In("E/Saved"), "on the stick", null, new DateTime(2026, 12, 24)));
    string stick = world.In("E/Saved/CentOS9-20261224-000000.tar.gz");
    // Something half and something else are no backups.
    File.WriteAllText(stick + ".1.unfinished", "half"); File.WriteAllText(world.In("E/Saved/notes.json"), "{}"); File.WriteAllText(world.In("E/Saved/other.tar.gz"), "of somebody");
    Check(engine.Backups().Select(b => b.Name).SequenceEqual(["CentOS9", "Before"]) && engine.BackupsOf("CentOS9") is [{ Remark: "on the stick", IsAway: false }], "Not exactly the two are on the list: " + string.Join(", ", engine.Backups().Select(b => b.File)));

    // The stick goes, and another one comes with the same letter and a backup of somebody else under the same name.
    world.Unplug("E");
    Check(engine.BackupsOf("CentOS9") is [{ IsAway: true, Remark: "on the stick" }], "Nobody names the backup on the drive that is away.");
    world.PlugInOther("E", false, ("E/Saved/CentOS9-20261224-000000.tar.gz", [1, 2, 3]));
    Check(world.Reopen().BackupsOf("CentOS9") is [{ IsAway: true, Remark: "on the stick" }], "The file on the wrong stick was taken for it.");
    world.TakeOther("E");
    engine = world.Reopen();
    Check(engine.BackupsOf("CentOS9") is [{ IsAway: false, IsDamaged: false }], "It is not back with its stick.");

    // One byte is wrong. Who reads it finds that, and it stays known, also in the next program and while the drive is away.
    byte[] good = File.ReadAllBytes(stick), bad = [.. good]; bad[bad.Length / 2] ^= 1; File.WriteAllBytes(stick, bad);
    Check(engine.BackupsOf("CentOS9") is [{ IsDamaged: false }], "Nobody has read it yet.");
    await Refused(() => engine.FilesIn(stick));
    Check(engine.BackupsOf("CentOS9") is [{ IsDamaged: true }] && world.Reopen().BackupsOf("CentOS9") is [{ IsDamaged: true, IsAway: false }], "The damage was forgotten.");
    world.Unplug("E"); Check(engine.BackupsOf("CentOS9") is [{ IsDamaged: true, IsAway: true }], "The damage is forgotten while its drive is away."); world.PlugIn("E");
    Check(engine.BackupsOf("Before") is [{ IsDamaged: false }], "Another backup got the mark.");
    File.WriteAllBytes(stick, good); await engine.FilesIn(stick);
    Check(engine.BackupsOf("CentOS9") is [{ IsDamaged: false }], "It was read well, and the mark is still there.");
    // A copy that was cut off is smaller, and nobody has to read it for that. When the rest comes, all is well.
    File.WriteAllBytes(stick, good[..^100]); Check(engine.BackupsOf("CentOS9") is [{ IsDamaged: true }], "A backup that is too small counts as good.");
    File.WriteAllBytes(stick, good); Check(engine.BackupsOf("CentOS9") is [{ IsDamaged: false }], "It is whole again.");

    // The person deletes one, then its whole folder.
    File.Delete(stick); Check(engine.BackupsOf("CentOS9").Count == 0, "A deleted one is on the list.");
    Directory.Delete(world.In("E/Saved"), true); Check(engine.Backups() is [{ Name: "Before" }], "The folder is gone.");
    // A list that nobody can read stops nobody.
    File.WriteAllText(world.In("Data/Backups.json"), "broken"); Check(engine.Backups().Count == 0, "It was read all the same.");
    await engine.Run(engine.Backup(linux, world.In("Backups"), "", null, new DateTime(2026, 12, 25))); Check(engine.Backups().Count == 2, "The folder did not come back with the next backup.");
});
await Test("one folder for all backups: proposed on another drive, or chosen", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    string own = world.Named("CentOS9").Folder, proposed = engine.BackupFolder(own);
    Check(!proposed.StartsWith(world.In("D")) && proposed.EndsWith("Linux"), "It is proposed on the drive of the Linux: " + proposed);
    world.Room = 1L << 30;
    Check(engine.BackupFolder(own).EndsWith("Backups"), "A drive without room is proposed: " + engine.BackupFolder(own));
    world.Room = 500L << 30;
    engine.SetBackupFolder(world.In("E/Mine"));
    Check(engine.BackupFolder(own) == world.In("E/Mine") && world.Reopen().BackupFolder(own) == world.In("E/Mine"), "The choice was not kept.");
    world.Unplug("E");
    Check(engine.BackupFolder(own) == world.In("E/Mine"), "The choice of the person was changed because the drive is away.");
    Check((await Refused(() => { engine.SetBackupFolder(world.In("E/Other")); return Task.CompletedTask; })).Code == Problem.DriveGone && engine.BackupFolder(own) == world.In("E/Mine"), "A folder on a drive that is away was allowed.");
});
await Test("a damaged backup is found before a program is closed", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    byte[] file = File.ReadAllBytes(Saved(world)); file[file.Length / 2] ^= 1; File.WriteAllBytes(Saved(world), file);
    bool wasClosed = false;
    var job = engine.GoBack(Centos(world), Saved(world), world.In("D/WSL/CentOS9-2"), world.In("Backups"));
    job.Changed += _ => wasClosed |= !world.Runs("CentOS9");
    await engine.Run(job);
    Check(job.Note.ProblemCode == Problem.BackupDamaged, job.Note.State + job.Note.ProblemCode + job.Note.ProblemDetail);
    Check(!wasClosed && world.Runs("CentOS9"), "It was closed for a backup that can't be used.");
    Check(job.Progress().Steps.Single(step => step.Id == "stop").State == StepState.Waiting, "The step that closes it has begun.");
});
await Test("a drive that gets full ends the backup in time", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    world.Room = Files.Reserve + 100;
    var job = engine.Backup(Centos(world), world.In("Backups"), "", null, new DateTime(2026, 12, 24));
    await engine.Run(job);
    Check(job.Note.ProblemCode == Problem.NoSpace && job.Note.ProblemFacts.ContainsKey("needed"), job.Note.State + job.Note.ProblemCode);
    Check(world.Runs("CentOS9") && Directory.GetFiles(world.In("Backups")).Length == 2, "Something is left.");
});
await Test("a Linux that changed since the yes is not touched", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    var target = Centos(world);
    var job = engine.Remove(target, "centos9");
    await world.Stop("CentOS9", default);
    await world.Rename(target.Id, "Work", default);
    await engine.Run(job);
    Check(job.Note.ProblemCode == Problem.TargetChanged && job.Note.ProblemFacts["now"] == "Work", job.Note.ProblemCode);
    Check(world.Inside(world.Named("Work")).SequenceEqual(today), "It was touched.");
    Check((await Refused(() => Task.FromResult(engine.Remove(target, "CentOS9")))).Code == Problem.TargetChanged, "It was accepted.");
});
await Test("files beside the disk stop the removal", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    File.WriteAllText(world.In("D/WSL/CentOS9/my notes.txt"), "mine");
    var job = engine.Remove(Centos(world), "CentOS9");
    await engine.Run(job);
    Check(job.Note.ProblemCode == Problem.OtherFiles && job.Note.ProblemFacts["files"] == "my notes.txt" && !job.HasSwitched, job.Note.ProblemCode);
    Check(world.Inside(world.Named("CentOS9")).SequenceEqual(today), "It was touched.");
    File.Delete(world.In("D/WSL/CentOS9/my notes.txt"));
    await engine.Run(job);
    Check(job.Note.State == JobState.Done, "It does not go on.");
});
await Test("a Linux that never answers ends the step, and the job goes on later", async () =>
{
    using var world = await Pc();
    world.LinuxPatience = TimeSpan.FromMilliseconds(80);
    world.Hangs = script => script == "true";
    var engine = world.Reopen();
    var job = engine.Backup(Centos(world), world.In("Backups"), "before the update", null, new DateTime(2026, 12, 24));
    await engine.Run(job).WaitAsync(TimeSpan.FromSeconds(20));
    Check(job.Note.State == JobState.Failed && job.Note.ProblemCode == Problem.NoAnswer, job.Note.State + job.Note.ProblemCode);
    world.Hangs = _ => false;
    await engine.Run(job);
    Check(job.Note.State == JobState.Done, job.Note.ProblemCode);
    jobs[1].Complete(world);
});

// ---- Folder names in Linux
string Left(string folder, string state = "left", string more = "") => $$"""{"folder": "{{folder}}", "state": "{{state}}", "sure": {{(state == "unfinished" ? "true" : "false")}}, "by": "unknown", "removable": {{(state is "left" or "unfinished" ? "true" : "false")}}, "why": "empty", "message": "It is empty.", "image": null, "path": null, "locked": false, "owner": "root", "born": 1766600000, "files": [], "count": 0, "folders": 0, "size": 0, "complete": true, "line": null{{more}}}""";
await Test("folder names come as data, and only the chosen one is freed", async () =>
{
    using var world = await Pc();
    var asked = new List<string>(); var folders = new Dictionary<string, string> { ["/data"] = Left("/data"), ["/old"] = Left("/old", "unfinished") };
    world.DiskTool = values =>
    {
        asked.Add(string.Join(" ", values));
        if (values[0] == "names") return "{\"result\": {\"names\": [" + string.Join(",", folders.Values) + "]}}\n";
        folders.Remove(values[1]);
        return "{\"result\": " + Left(values[1], "free") + "}\n";
    };
    var engine = world.Reopen();
    var names = await engine.Names(Centos(world));
    Check(names is [{ Folder: "/data", State: "left", Sure: false, Removable: true, Owner: "root", Born: 1766600000 }, { Folder: "/old", Sure: true }], "They are not read right.");
    var after = await engine.FreeName(Centos(world), names[1]);
    Check(after is { State: "free", Removable: false } && folders.Keys.Single() == "/data", "Not the chosen one.");
    Check(asked is ["names", "names /old", "free /old"], "It did not look again: " + string.Join(", ", asked));
});
await Test("the window: a folder that the person names is only looked at, and stands in the list with what can be done", async () =>
{
    using var world = await Pc();
    var asked = new List<string>();
    // The tool says of a named folder what it says of every other one, also when it has to stay.
    world.DiskTool = values => { asked.Add(string.Join(" ", values)); return "{\"result\": {\"names\": [" + string.Join(",", values.Skip(1).Select(folder => Left(folder, folder == "/projects" ? "files" : "left")).Prepend(Left("/data"))) + "]}}"; };
    var (window, _) = Window(world, world.Reopen(), new NextStart());
    var names = await window.Names(Target.Of(world.Named("CentOS9")), ["/projects", "/old-disk"], default);
    Check(names.Select(name => $"{name.Folder} {name.State}").SequenceEqual(["/data left", "/projects files", "/old-disk left"]), "The named folders are not in the list: " + string.Join(", ", names));
    Check(asked is ["names /projects /old-disk"], "It did more than look: " + string.Join(", ", asked));
    // The refusal: a tool that says no names the Linux, and nothing is freed either.
    world.DiskTool = values => { asked.Add(string.Join(" ", values)); return "{\"error\": \"locked\", \"message\": \"Another\"}"; };
    Check((await Refused(() => window.Names(Target.Of(world.Named("CentOS9")), ["/projects"], default))) is { Code: Problem.TargetBusy } problem && problem.Facts["name"] == "CentOS9" && !asked.Any(what => what.StartsWith("free")), "A refusal is not said.");
});
await Test("a folder name that changed since the yes is not freed", async () =>
{
    using var world = await Pc();
    string now = Left("/data"); bool freed = false;
    world.DiskTool = values => { freed |= values[0] == "free"; return "{\"result\": {\"names\": [" + now + "]}}"; };
    var engine = world.Reopen();
    var seen = (await engine.Names(Centos(world)))[0];
    foreach (string other in (string[])[Left("/data", "files"), Left("/data", "used"), Left("/data").Replace("1766600000", "1766600001"), Left("/data").Replace("\"empty\"", "\"returns\"")])
    {
        now = other;
        Check((await Refused(() => engine.FreeName(Centos(world), seen))).Code == Problem.TargetChanged && !freed, "It was freed: " + other);
    }
});
await Test("names: no Python, a refusal, no sense and a job on the same Linux are told apart", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    foreach (var (answer, code) in ((string, string)[])[("{\"error\": \"python\"}", Problem.ToolMissing), ("{\"error\": \"locked\", \"message\": \"Another\"}", Problem.TargetBusy), ("{\"error\": \"timeout\", \"message\": \"x\"}", Problem.NoAnswer), ("{\"error\": \"linux\", \"message\": \"x\"}", Problem.LinuxFailed), ("nothing", Problem.LinuxFailed)])
    {
        world.DiskTool = _ => answer;
        Check((await Refused(() => engine.Names(Centos(world)))) is var problem && problem.Code == code, answer + " is " + problem.Code);
    }
    engine.Backup(Centos(world), world.In("Backups"));
    Check((await Refused(() => engine.Names(Centos(world)))).Code == Problem.TargetBusy, "It disturbs a job.");
});
await Test("the disk tool reaches a shell unchanged, and a changed one does not run", async () =>
{
    // Without one of its actions the file only defines its functions. It reads and changes nothing on this PC.
    async Task<(int Code, string Out, string Wrong)> Shell(string script)
    {
        var how = new ProcessStartInfo("/bin/sh") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string value in (string[])["-s", "--", "nothing"]) how.ArgumentList.Add(value);
        using var shell = Process.Start(how)!;
        var (said, wrong) = (shell.StandardOutput.ReadToEndAsync(), shell.StandardError.ReadToEndAsync());
        await shell.StandardInput.WriteAsync(script + "\necho end\n"); shell.StandardInput.Close();
        await shell.WaitForExitAsync();
        return (shell.ExitCode, await said, await wrong);
    }
    var right = await Shell(Engine.DiskScript);
    Check(right is (0, "end\n", ""), $"{right}");
    var changed = await Shell(Engine.DiskScript.Replace("class Refusal(Exception)", "class Refusal(ValueError)"));
    Check(changed.Code == 3 && changed.Out == "" && changed.Wrong.Contains("arrived changed"), $"{changed}");
});

// ---- SSH
const string SshHome = "/home/alex", SshHere = "ssh\tOpenSSH_10.0p2\nopenssl\ngit\nsystemd\nhome\t" + SshHome + "\n";
const string SshFull = SshHere + "ssh-manager\nkey\tid_ed25519\tlocked\tthere\tright\tstart\tyes\tno\t1766600000\t256 SHA256:aaa alex at home (ED25519)\npublic\tid_ed25519\tssh-ed25519 AAAA alex at home\n"
    + "key\told\topen\tmissing\twide\teach\tno\tno\t1766600000\t2048 SHA256:bbb no comment (RSA)\nkey\tsecret.pem\tlocked\tmissing\tright\teach\tno\tno\t1766600000\t\nkey\tauto\tlocked\tthere\tright\tautoadd\tno\tyes\t1766600000\t256 SHA256:ddd x (ED25519)\nloaded\tSHA256:aaa\nloaded\tSHA256:ccc\n"
    + "foreign\tSHA256:ccc\tcamera\nserver\tweb-1\t203.0.113.10\tdeploy\t2222\tid_ed25519\t-\nserver\tweb-2\t10.0.0.12\t-\t22\t-\tweb-1\nown\tmine\t192.0.2.9\talex\t22\t~/.ssh/old\t-\n"
    + "tunnel\t1\tShop database\tlocal\tweb-1\t5433\tdb.internal:5432\ton\truns\t1766600000\ntunnel\t3\tBrowse\tsocks\tweb-1\t1080\t-\toff\tstopped\t\naccount\t" + SshHome + "/work\tAlex W\talex@work.example\told\ton\nready\n";
await Test("everything about SSH of one login, read as Linux says it", async () =>
{
    using var world = await Pc();
    world.SshTool = _ => SshFull;
    var ssh = await world.Reopen().Ssh(Centos(world), "alex");
    Check(ssh is { IsThere: true, CanKeep: true, HasGit: true, HasSystemd: true, HasManager: true, ManagerSigns: false, Home: "/home/alex", Keys.Count: 4, Servers.Count: 3, Tunnels.Count: 2 }, $"{ssh}");
    Check(ssh.Keys.Single(key => key.Name == "id_ed25519") is { Type: "ED25519", Bits: 256, Fingerprint: "SHA256:aaa", Comment: "alex at home", IsLocked: true, IsLoaded: true, IsKept: true, IsBroken: false, Opens: KeyOpens.Start, Public: "ssh-ed25519 AAAA alex at home" }, $"{ssh.Keys[1]}");
    Check(ssh.Keys.Single(key => key.Name == "old") is { Type: "RSA", Comment: "", IsLocked: false, IsLoaded: false, IsBroken: true, Half: PublicHalf.Missing, IsOpenToOthers: true }, "The broken key.");
    Check(ssh.Keys.Single(key => key.Name == "secret.pem") is { Type: "", Fingerprint: "", IsLoaded: false } && ssh.Keys.Single(key => key.Name == "auto") is { Opens: KeyOpens.Elsewhere, HasTrouble: true }, "What can't be read, and what another tool opens.");
    Check(ssh.Vault is [{ Name: "camera", IsLoaded: true }], "The key of SSH Manager.");
    Check(ssh.Servers[0] == new SshServer("web-1", "203.0.113.10", "deploy", 2222, "id_ed25519", "") && ssh.Servers[1] == new SshServer("web-2", "10.0.0.12", "", 22, "", "web-1") && !ssh.Servers[2].IsOwn, "The servers.");
    Check(ssh.Tunnels[0] is { Number: 1, Kind: TunnelKind.Local, Goal: "db.internal:5432", Starts: true, Now: TunnelNow.Runs, Since: not null } && ssh.Tunnels[1] is { Kind: TunnelKind.Socks, Goal: "", Starts: false, Now: TunnelNow.Stopped, Since: null }, "The tunnels.");
    Check(ssh.Accounts is [{ Folder: SshHome + "/work", Key: "old", Signs: true }], "The account of a folder.");
});
await Test("without a name SSH of the usual login of a Linux is read, and the answer says who it is", async () =>
{
    using var world = await Pc();
    world.SshTool = _ => SshFull.Replace("home\t", "login\talex\nhome\t");
    await world.Reopen().Ssh(Centos(world), "");
    Check(world.SshAsked.Count == 1 && world.SshAsked[0].User.Length == 0, $"It asked as \"{world.SshAsked.FirstOrDefault().User}\".");
});
await Test("a passphrase reaches Linux through the input and never as a value", async () =>
{
    using var world = await Pc();
    world.SshTool = words => words[0] == "look" ? SshHere + "ready\n" : "ready\n";
    const string word = "it's a \"long\" $word \\ `id`";
    var engine = world.Reopen();
    await engine.MakeKey(Centos(world), "alex", "ed25519", 256, "id_new", "alex@pc", KeyOpens.Start, word);
    await engine.ChangePassphrase(Centos(world), "alex", "id_new", word, word + "2");
    Check(world.SshAsked.All(one => one.Words.All(value => !value.Contains("long"))), "A passphrase stands in the list of running programs.");
    var make = world.SshAsked.Single(one => one.Words[0] == "make");
    Check(make.User == "alex" && make.Words.SequenceEqual(["make", "ed25519", "256", "id_new", "alex@pc", "start"]), string.Join(' ', make.Words));
    // A real shell reads it back. It gets only the words before the script, so it touches nothing.
    var how = new ProcessStartInfo("/bin/sh") { RedirectStandardInput = true, RedirectStandardOutput = true };
    using var shell = Process.Start(how)!;
    await shell.StandardInput.WriteAsync(world.SshAsked.Single(one => one.Words[0] == "change").Before + "printf '%s\\n' \"$secret\" \"$fresh\" \"${#run_text}\"\n"); shell.StandardInput.Close();
    string[] back = (await shell.StandardOutput.ReadToEndAsync()).Split('\n');
    Check(back[0] == word && back[1] == word + "2" && int.Parse(back[2]) > 1000, string.Join('|', back));
    Check(await Refused(() => engine.LoadKey(Centos(world), "alex", "id_new", "two\nlines")) is { Code: Problem.SshRefused }, "Two lines are two answers for ssh-keygen.");
});
await Test("what SSH needs comes first, and only what it needs", async () =>
{
    using var world = await Pc();
    world.SshTool = words => words[0] == "look" ? "systemd\nhome\t" + SshHome + "\nready\n" : "ready\n";
    await world.Reopen().MakeKey(Centos(world), "alex", "ed25519", 256, "id_new", "", KeyOpens.Start, "a long word");
    Check(world.SshAsked.Select(one => one.User + " " + string.Join(' ', one.Words.Take(2))).SequenceEqual(["alex look", "root alex get", "root alex stay", "alex make ed25519"]), string.Join(", ", world.SshAsked.Select(one => string.Join(' ', one.Words))));
    world.SshAsked.Clear(); world.SshTool = words => words[0] == "look" ? SshHere + "ready\n" : "ready\n";
    await world.Reopen().SaveServer(Centos(world), "alex", new SshServer("web-1", "203.0.113.10", "", 22, "", ""));
    Check(world.SshAsked.All(one => one.User == "alex") && world.SshAsked[^1].Words.SequenceEqual(["server", "web-1", "203.0.113.10", "-", "22", "-", "-", "-"]), "It asked the administrator for nothing, or said it in another way.");
});
await Test("a no of SSH is a problem, and the no of a server is an answer", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    world.SshTool = _ => "no passphrase-wrong\nready\n";
    Check(await Refused(() => engine.LoadKey(Centos(world), "alex", "work", "x")) is { Code: Problem.SshRefused } wrong && wrong.Facts["reason"] == "passphrase-wrong", "A wrong passphrase.");
    world.SshTool = _ => "said\trefused\nssh\tPermission denied (publickey).\nready\n";
    Check(await engine.TestServer(Centos(world), "alex", "web-1") is { IsGood: false, Reason: "refused", Words: "Permission denied (publickey)." }, "A server that refuses.");
    world.SshTool = _ => "said\trefused\nssh\tPermission denied (publickey).\nno not-led\nready\n";
    Check(await engine.TestServer(Centos(world), "alex", "web-1") is { Reason: "refused" }, "What the server said is lost when the work stopped over it.");
    world.SshTool = _ => "said\tin\nsees\talex-pop\nready\n";
    Check(await engine.TestServer(Centos(world), "alex", "github.com", true) is { IsGood: true, Account: "alex-pop" }, "A Git site.");
    world.SshTool = _ => "shows\tSHA256:new\t(ED25519)\nknown\tSHA256:old\t(ED25519)\nready\n";
    Check(await engine.Identity(Centos(world), "alex", "web-1") is { Shows: "SHA256:new", Known: "SHA256:old", Kind: "ED25519" }, "Another identity.");
    world.SshTool = _ => "half";
    Check(await Refused(() => engine.UnloadKeys(Centos(world), "alex")) is { Code: Problem.LinuxFailed }, "Half an answer counts.");
});
await Test("Linux goes on while a tunnel runs, and not for one that did not start", async () =>
{
    using var world = await Pc();
    world.SshTool = _ => "said\tport-busy\nno not-started\nready\n";
    Check(await world.Reopen().StartTunnel(Centos(world), "alex", 1) is { Reason: "port-busy" } && world.Holds.Count == 0, "It holds Linux for nothing.");
    world.SshTool = words => words[0] == "look" ? SshFull : "ready\n";
    Check((await world.Reopen().StartTunnel(Centos(world), "alex", 1)).IsGood && world.Holds.Count == 1, "Nothing holds Linux.");
    Check(await world.Reopen().SaveTunnel(Centos(world), "alex", new SshTunnel(0, "New", TunnelKind.Remote, "web-1", 8080, "localhost:3000", false)) == 4, "A new one takes a number that is there.");
});
await Test("a key from another Linux keeps its bytes", async () =>
{
    using var world = await Pc();
    byte[] key = [.. "any bytes, with a line end\r\nand one more\n"u8];
    world.SshTool = words => words[0] switch { "look" => SshHere + "ready\n", "give" => "bytes\t" + Convert.ToBase64String(key) + "\nready\n", _ => "ready\n" };
    await world.Reopen().BringKey(Centos(world), "alex", "work", Centos(world), "maria", "id_work", KeyOpens.Each, "");
    Check(world.SshAsked.Single(one => one.Words[0] == "take") is { User: "alex" } take && take.Before.Contains("bytes='" + Convert.ToBase64String(key) + "'") && world.SshAsked.Single(one => one.Words[0] == "give").User == "maria", "It arrived changed or as somebody else.");
});

await Test("keys in a folder of Windows, with and without their public half", () =>
{
    string folder = Directory.CreateTempSubdirectory("keys").FullName;
    try
    {
        static byte[] Part(byte[] bytes) => [(byte)(bytes.Length >> 24), (byte)(bytes.Length >> 16), (byte)(bytes.Length >> 8), (byte)bytes.Length, .. bytes];
        static string Armour(string kind, byte[] bytes) => $"-----BEGIN {kind}PRIVATE" + " KEY-----\n" + Convert.ToBase64String(bytes, Base64FormattingOptions.InsertLineBreaks) + $"\n-----END {kind}PRIVATE" + " KEY-----\n";
        byte[] half = [.. Part("ssh-ed25519"u8.ToArray()), .. Part(new byte[32])], rsa = [.. Part("ssh-rsa"u8.ToArray()), .. Part([1, 0, 1]), .. Part([0, 0x80, .. new byte[511]])];
        byte[] Open(string cipher, byte[] of) => [.. "openssh-key-v1\0"u8, .. Part(System.Text.Encoding.ASCII.GetBytes(cipher)), .. Part("none"u8.ToArray()), .. Part([]), 0, 0, 0, 1, .. Part(of), .. Part(new byte[64])];
        void Write(string name, string text) => File.WriteAllText(Path.Combine(folder, name), text);
        Write("github", Armour("OPENSSH ", Open("none", half))); Write("locked", Armour("OPENSSH ", Open("aes256-ctr", half)).Replace("\n", "\r\n")); Write("locked.pub", "ssh-ed25519 " + Convert.ToBase64String(half) + " me");
        Write("old", Armour("RSA ", new byte[40])); Write("old.pub", "ssh-rsa " + Convert.ToBase64String(rsa) + " me"); Write("other", Armour("OPENSSH ", Open("none", half))); Write("other.pub", "ssh-rsa " + Convert.ToBase64String(rsa));
        Write("config", "Host a\n  User b\n  Port 1\n"); Write("half", $"-----BEGIN OPENSSH PRIVATE" + " KEY-----\nAAAA\n-----END\n");
        var found = Engine.KeysIn(folder).ToDictionary(key => Path.GetFileName(key.File));
        string print = "SHA256:" + Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(half)).TrimEnd('=');
        Check(found.Keys.Order().SequenceEqual(["github", "half", "locked", "old", "other"]), string.Join(", ", found.Keys));
        Check(found["github"] is { Type: "ED25519", Bits: 256, IsLocked: false, HasPublic: false } && found["github"].Fingerprint == print, $"{found["github"]}");
        Check(found["locked"] is { IsLocked: true, HasPublic: true } && found["locked"].Fingerprint == print, $"{found["locked"]}");
        Check(found["old"] is { Type: "RSA", Bits: 4096, HasPublic: true }, $"{found["old"]}");
        Check(found["other"] is { Type: "ED25519", HasPublic: false }, "The half of another key counts as its own.");
        Check(found["half"] is { Type: "", Fingerprint: "" } && Engine.KeysIn(Path.Combine(folder, "none")).Count == 0, "A damaged file or a folder that is not there.");
    }
    finally { Directory.Delete(folder, true); }
    return Task.CompletedTask;
});
await Test("the fingerprint of a Git site is trusted by itself only when the site publishes it", async () =>
{
    using var world = await Pc();
    string shows = Engine.GitSites["github.com"][0];
    world.SshTool = words => words[0] switch { "identity" => $"shows\t{shows}\t(ED25519)\nready\n", "trust" => "trusted\nready\n", _ => "ready\n" };
    Check((await world.Reopen().TrustSite(Centos(world), "alex", "github.com")).IsGood && world.SshAsked[^1].Words.SequenceEqual(["trust", "github.com", shows]), "The true one is not trusted.");
    world.SshAsked.Clear(); shows = Engine.GitSites["gitlab.com"][0];
    Check(await world.Reopen().TrustSite(Centos(world), "alex", "github.com") is { IsGood: false, Reason: "changed" } && world.SshAsked.All(one => one.Words[0] != "trust"), "Somebody else was trusted as GitHub.");
});
await Test("Git of a login, and the same project over SSH", async () =>
{
    using var world = await Pc();
    world.SshTool = _ => "is\tname\tMaria P\nis\tmail\tmaria@example.com\nis\tsigns\ttrue\nis\tformat\tssh\nis\tkey\t" + SshHome + "/.ssh/work.pub\nproject\t" + SshHome + "/b\thttps://github.com/maria-pop/notes\nproject\t" + SshHome + "/a\tgit@github.com:maria-pop/site.git\nready\n";
    var git = await world.Reopen().GitOf(Centos(world), "alex");
    Check(git is { Name: "Maria P", Address: "maria@example.com", Signs: true, Key: "work", Projects.Count: 2 }, $"{git}");
    Check(git.Projects[0] is { OverSsh: "", Host: "github.com" } && git.Projects[1] is { OverSsh: "git@github.com:maria-pop/notes.git", Host: "github.com" }, string.Join(", ", git.Projects));
    Check(new GitProject("/a", "https://user:" + "secret@example.com/a.git").OverSsh == "git@example.com:a.git" && new GitProject("/a", "/srv/a").OverSsh == "" && new GitProject("/a", "http://example.com/a").OverSsh == "", "Another address.");
});
await Test("GitHub learns a key, and asks for the right only when it is missing", async () =>
{
    using var world = await Pc();
    bool mayAdd = false; world.Person = command => mayAdd = command is ["env", _, "gh", "auth", "refresh", ..];
    world.SshTool = words => words[0] switch { "register" => mayAdd ? "registered\nready\n" : "no needs-right\nready\n", "github" => "sees\tmaria-pop\naccess\tssh-ed25519 AAAA\nknows-access\nready\n", _ => "ready\n" };
    await world.Reopen().RegisterAtGitHub(Centos(world), "alex", "work", "alex at pc", true);
    Check(world.SshAsked.Count(one => one.Words.SequenceEqual(["register", "work", "alex at pc", "signing"])) == 2, "It was not tried again.");
    var keys = await world.Reopen().GitHub(Centos(world), "alex");
    Check(keys is { Account: "maria-pop", Signing: null } && GitHubKeys.Has(keys.Access, "ssh-ed25519 AAAA a comment") && !GitHubKeys.Has(keys.Access, "ssh-ed25519 BBBB") && !GitHubKeys.Has(keys.Signing, "ssh-ed25519 AAAA"), $"{keys}");
    world.SshTool = _ => "no needs-gh\nready\n";
    Check((await world.Reopen().GitHub(Centos(world), "alex")).Account is null, "Without GitHub CLI nobody is signed in, and that is no fault.");
});

// ---- Who can open and administer a Linux
await Test("the rules of sudo: the last one that fits counts", () =>
{
    foreach (var (right, rules) in ((AdminRight, string[])[])
    [
        (AdminRight.No, []), (AdminRight.Asks, ["(ALL : ALL) ALL"]), (AdminRight.Free, ["(ALL) NOPASSWD: ALL"]), (AdminRight.Free, ["(ALL : ALL) ALL", "(ALL) NOPASSWD: ALL"]),
        (AdminRight.Asks, ["(ALL) NOPASSWD: ALL", "(ALL : ALL) PASSWD: ALL"]), (AdminRight.Asks, ["(ALL) NOPASSWD: ALL", "(ALL : ALL) ALL"]), (AdminRight.Some, ["(root) NOPASSWD: /usr/bin/apt"]),
        (AdminRight.Asks, ["(root) NOPASSWD: /usr/bin/apt, PASSWD: ALL"]), (AdminRight.Free, ["(root) NOPASSWD: /usr/bin/apt, ALL"]), (AdminRight.Free, ["(ALL) SETENV: NOPASSWD: ALL"]),
        (AdminRight.Some, ["(maria) ALL"]), (AdminRight.No, ["(ALL) ALL", "(ALL) !ALL"]), (AdminRight.Asks, ["(ALL) ALL", "(ALL) NOPASSWD: /usr/bin/apt", "(ALL) !/usr/bin/su"])
    ])
        Check(Engine.Right(rules, false) == right, $"{string.Join(" / ", rules)} is {Engine.Right(rules, false)}, not {right}");
    Check(Engine.Right(["(ALL) ALL"], true) == AdminRight.Free, "!authenticate asks for nothing.");
    return Task.CompletedTask;
});
// What the script says on a PC with two people, as sudo and the files have it.
string Said(string right = "NOPASSWD: ALL", string password = "none", string own = "alex", string keys = "") => string.Join("\n",
    "own\t" + own, "tool\tpasswd", "login\troot\t0\tnone\t/bin/bash", "may\troot\tUser root may run the following commands on PC:", "may\troot\t    (ALL : ALL) ALL",
    $"login\talex\t1000\t{password}\t/bin/bash", "may\talex\tMatching Defaults entries for alex on PC:", "may\talex\t    env_reset, mail_badpass", "may\talex\t", "may\talex\tUser alex may run the following commands on PC:", "may\talex\t    (ALL : ALL) ALL", "may\talex\t    (ALL : ALL) " + right,
    "login\tmaria\t1001\tset\t/bin/zsh", "may\tmaria\tUser maria is not allowed to run sudo on PC.", "rule\t/etc/sudoers\t%sudo\tALL=(ALL:ALL) ALL", "rule\t/etc/sudoers.d/99-alex\talex ALL=(ALL:ALL) " + right) + "\n" + keys + "server\toff\nready\n";
const string Public = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIAABAgMEBQYHCAkKCwwNDg8QERITFBUWFxgZGhscHR4f";
await Test("one list says who can open and administer a Linux, without any secret", async () =>
{
    using var world = await Pc();
    world.AccessTool = () => Said(keys: $"opens\talex\t{Alex}/.ssh/authorized_keys\tfrom=\"10.0.0.1,10.0.0.2\",no-pty {Public} work laptop\nprivate\talex\t{Alex}/.ssh/id_ed25519\tlocked\t1766600000\t{Public} alex\nprivate\talex\t{Alex}/.ssh/old\topen\t1766600000\t\n");
    var access = await world.Reopen().Access(Centos(world));
    Check(access.Logins is [{ Name: "root", Right: AdminRight.Free }, { Name: "alex", IsDefault: true, Right: AdminRight.Free, Password: PasswordState.None }, { Name: "maria", IsDefault: false, Right: AdminRight.No, Password: PasswordState.Set, Shell: "/bin/zsh" }], "The logins: " + string.Join(", ", access.Logins));
    Check(access.Rules is [{ File: "/etc/sudoers", Text: "%sudo\tALL=(ALL:ALL) ALL" }, { File: "/etc/sudoers.d/99-alex" }] && access.Server == false && access.CanChoosePassword, "The rules.");
    Check(access.Keys is [{ OpensThis: true, Options: "from=\"10.0.0.1,10.0.0.2\",no-pty", Comment: "work laptop", Type: "ssh-ed25519" }, { OpensThis: false, IsLocked: true, Comment: "alex" }, { IsLocked: false, Fingerprint: "" }], "The keys: " + string.Join(", ", access.Keys));
    // The same as ssh-keygen -lf says.
    Check(access.Keys[0].Fingerprint == "SHA256:" + Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Convert.FromBase64String(Public.Split(' ')[1]))).TrimEnd('=') && access.Keys[0].Fingerprint == access.Keys[1].Fingerprint, access.Keys[0].Fingerprint);
    world.AccessTool = () => Said(own: "");
    Check((await world.Reopen().Access(Centos(world))).Logins.Single(login => login.IsDefault).Name == "root", "Without a word of Linux the number in the list of Windows counts.");
});
await Test("asking for a password needs one first, and is looked up afterwards", async () =>
{
    using var world = await Pc();
    string password = "none"; world.Rights["alex"] = "free";
    world.AccessTool = () => Said(world.Rights["alex"] == "free" ? "NOPASSWD: ALL" : "PASSWD: ALL", password);
    var engine = world.Reopen();
    Check((await Refused(() => engine.SetRight(Centos(world), "alex", AdminRight.Asks))).Code == Problem.PasswordMissing && world.Rights["alex"] == "free", "It locks the person out.");
    Check(!await engine.ChoosePassword(Centos(world), "alex"), "A closed window counts as a password.");
    world.Person = command => { password = "set"; return command is ["passwd", "--", "alex"]; };
    Check(await engine.ChoosePassword(Centos(world), "alex"), "No window for it.");
    Check((await engine.SetRight(Centos(world), "alex", AdminRight.Asks)).Logins[1].Right == AdminRight.Asks && world.Rights["alex"] == "asks", "It does not ask.");
    Check((await engine.SetRight(Centos(world), "alex", AdminRight.Free)).Logins[1].Right == AdminRight.Free, "It still asks.");
    // A rule of somebody else that is read later wins. Then the engine does not claim it.
    world.AccessTool = () => Said("NOPASSWD: ALL", "set");
    Check((await Refused(() => engine.SetRight(Centos(world), "alex", AdminRight.Asks))).Code == Problem.NotProved, "It says so without a look.");
    Check((await Refused(() => engine.SetRight(Centos(world), "bob", AdminRight.Free))).Code == Problem.TargetChanged, "A login that is not there.");
});
await Test("without the program for passwords no window opens", async () =>
{
    using var world = await Pc();
    world.AccessTool = () => Said().Replace("tool\tpasswd\n", "");
    world.Person = _ => throw new Exception("A window opened.");
    var problem = await Refused(() => world.Reopen().ChoosePassword(Centos(world), "alex"));
    Check(problem.Code == Problem.ToolMissing && problem.Facts["tool"] == "passwd", problem.Code);
});
await Test("what cannot work is refused before anything is written", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    int notes = Directory.GetFiles(engine.NotesFolder).Length;
    async Task Is(string code, Func<Task> work) { var problem = await Refused(work); Check(problem.Code == code, $"{problem.Code} in place of {code}"); }
    await Is(Problem.NameTaken, () => { engine.Install(Distro.Debian, "debian", world.In("D/New"), "alex", AdminRight.Free); return Task.CompletedTask; });
    await Is(Problem.NameWrong, () => { engine.Install(Distro.Debian, "my linux", world.In("D/New"), "alex", AdminRight.Free); return Task.CompletedTask; });
    await Is(Problem.NameWrong, () => { engine.Install(Distro.Debian, "New\n", world.In("D/New"), "alex", AdminRight.Free); return Task.CompletedTask; });
    await Is(Problem.NameWrong, () => { engine.Install(Distro.Debian, "New", world.In("D/New"), "Alex; rm", AdminRight.Free); return Task.CompletedTask; });
    await Is(Problem.FolderUsed, () => { engine.Install(Distro.Debian, "New", world.In("D/WSL/Debian"), "alex", AdminRight.Free); return Task.CompletedTask; });
    await Is(Problem.FolderUsed, () => { engine.Install(Distro.Debian, "New", world.In("D/WSL/Debian/inside"), "alex", AdminRight.Free); return Task.CompletedTask; });
    await Is(Problem.FolderUsed, () => { engine.Install(Distro.Debian, "New", world.In("D/WSL"), "alex", AdminRight.Free); return Task.CompletedTask; });
    await Is(Problem.FolderUsed, () => Task.FromResult(engine.Restore(Saved(world), "New", world.In("Backups"))));
    await Is(Problem.NameWrong, () => Task.FromResult(engine.Remove(Centos(world), "CentOS")));
    Check(Directory.GetFiles(engine.NotesFolder).Length == notes, "A note was written.");
    var job = engine.Backup(Centos(world), world.In("Backups"));
    var other = await Refused(() => Task.FromResult(engine.Remove(Centos(world), "CentOS9")));
    Check(other.Code == Problem.TargetBusy && other.Facts["name"] == "CentOS9" && other.Facts["waits"] == "yes", "It doesn't say what is busy, or that this waits for the person.");
    using (File.Open(Path.Combine(engine.NotesFolder, job.Note.Id + ".lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        Check((await Refused(() => Task.FromResult(engine.Remove(Centos(world), "CentOS9")))).Facts["waits"].Length == 0, "It sends the person to a button although the other program works on it.");
    File.Delete(Path.Combine(engine.NotesFolder, job.Note.Id + ".lock"));
    await engine.GiveUp(job);
    engine.Remove(Centos(world), "CentOS9");
});
await Test("two programs never work on the same job", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    var job = engine.Backup(Centos(world), world.In("Backups"));
    using (File.Open(Path.Combine(engine.NotesFolder, job.Note.Id + ".lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        Check((await Refused(() => engine.Run(job))).Code == Problem.TargetBusy, "Both work.");
    await engine.Run(job);
    Check(job.Note.State == JobState.Done, job.Note.ProblemCode);
});
await Test("a note that cannot be read stops nothing and stays", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    File.WriteAllText(Path.Combine(engine.NotesFolder, "20260101-broken.json"), "{ half");
    var wrong = new List<string>();
    Check(engine.Unfinished((path, _) => wrong.Add(path)).Count == 0 && wrong.Count == 1 && File.Exists(wrong[0]), "It is not named.");
    await engine.Run(engine.Backup(Centos(world), world.In("Backups")));
});
await Test("a large backup is packed by all processors and any gzip reads it", async () =>
{
    var bytes = Bytes(5, 40_000_000); Array.Clear(bytes, 5_000_000, 20_000_000);
    using var target = new MemoryStream();
    using var pack = new Pack(target);
    foreach (var part in bytes.Chunk(1_000_003)) await pack.WriteAsync(part);
    var (inside, outside) = await pack.Finish(default);
    Check(outside == Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(target.ToArray())) && inside == Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), "The SHA-256 is wrong.");
    string path = Path.GetTempFileName();
    File.WriteAllBytes(path, target.ToArray());
    using var gzip = Process.Start(new ProcessStartInfo("sh", ["-c", $"gzip -dc '{path}' | sha256sum"]) { RedirectStandardOutput = true })!;
    Check((await gzip.StandardOutput.ReadToEndAsync()).StartsWith(inside), "gzip reads something else.");
    File.Delete(path);
});

await Test("a backup is read in large pieces, because Windows needs fifty times as long for small ones", async () =>
{
    // Linux counts the readings of a program. A backup of 32 MB takes some 32 of them, and 4,000 when each piece is as small as unpacking asks for.
    if (!File.Exists("/proc/self/io")) return;
    static long Readings() => long.Parse(File.ReadLines("/proc/self/io").First(line => line.StartsWith("syscr")).Split(' ')[1]);
    string path = Path.GetTempFileName();
    using (var packed = new GZipStream(File.Create(path), CompressionLevel.NoCompression)) packed.Write(Bytes(7, 32 << 20));
    long before = Readings();
    using (var unpacked = new GZipStream(new Counted(Pack.Read(path)), CompressionMode.Decompress)) await unpacked.CopyToAsync(Stream.Null);
    long took = Readings() - before;
    File.Delete(path);
    Check(took < 400, took + " readings");
});

await Test("a backup that is stopped lets go of its file at once, and nothing is written any more", async () =>
{
    for (int full = 0; full < 2; full++)
    {
        using var target = new Slow { Breaks = full == 1 };
        async Task Half()
        {
            await using var pack = new Pack(target);
            foreach (var part in Bytes(6, 30_000_000).Chunk(1_000_003)) await pack.WriteAsync(part);
        }
        // The person stops, so nobody calls Finish. The same when the drive broke meanwhile.
        try { await Half(); } catch (IOException) when (full == 1) { }
        long then = target.Length;
        target.Close();
        await Task.Delay(300);
        Check(target.Late == 0 && then < 30_000_000, $"{target.Late} parts came after the end.");
        // The same while a part is on its way to the drive. The end has to wait for this one, and the two behind it stay away. Without a certain moment a slow computer stops between two parts, and nobody would notice a file that is closed too early.
        using var drive = new Slow { Holds = 2, Breaks = full == 1 };
        var whole = new Pack(drive);
        await whole.WriteAsync(Bytes(6, 4 << 22));
        await drive.Held;
        var end = whole.DisposeAsync().AsTask();
        bool waits = !end.IsCompleted;
        drive.Go();
        await end;
        drive.Close();
        Check(waits, "The end did not wait for the part that was on its way.");
        Check(drive.Late == 0 && drive.Writes == 2, $"{drive.Late} parts came after the end, {drive.Writes} in all.");
    }
    Listen("After a stop");
});

// ---- Backups by themselves
DateTime sunday = new(2026, 12, 27, 0, 0, 0);
string[] Tars(World w, string folder = "Backups") => [.. Directory.EnumerateFiles(w.In(folder), "CentOS9-*.tar.gz").Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal)];
// The person's own backup, and one of each week that the plan made. All of it is on the list and nothing else.
void Holds(World w, Engine e, params string[] weeks)
{
    string[] mine = [.. weeks.Select(week => $"CentOS9-{week}.tar.gz")], there = Tars(w);
    Check(there.SequenceEqual(((string[])["CentOS9-20261201-080000.tar.gz", .. mine]).Order(StringComparer.Ordinal)), "Other backups are there: " + string.Join(", ", there));
    Check(there.All(name => File.Exists(w.In("Backups/" + name + ".json"))) && Directory.EnumerateFiles(w.In("Backups"), "CentOS9-*").Count() == there.Length * 2, "A description or a half file is left: " + string.Join(", ", Directory.EnumerateFiles(w.In("Backups")).Select(Path.GetFileName)));
    var plan = e.PlanOf(w.Named("CentOS9").Id)!;
    Check(plan.Made.Select(one => Path.GetFileName(one.File)).SequenceEqual(mine), "The list says something else: " + string.Join(", ", plan.Made.Select(one => Path.GetFileName(one.File))));
    Check(plan.Made.All(one => Files.Number(one.File) == one.Number && one.Described.Length > 0), "A number is not right.");
}
async Task<World> PcWithPlan(int weeks, int keep = 2)
{
    var world = await Pc(runs: false);
    var engine = world.Boot();
    await engine.Run(engine.Backup(Centos(world), world.In("Backups"), "mine", null, new DateTime(2026, 12, 1, 8, 0, 0)));
    engine.SetPlan(Centos(world), world.In("Backups"), DayOfWeek.Sunday, keep, sunday.AddDays(-7 * weeks - 3));
    for (int week = weeks; week > 0; week--) await engine.RunPlans(sunday.AddDays(-7 * week).AddHours(9));
    return world;
}

await Test("a backup by itself is due from midnight of its day until it is made", () =>
{
    var plan = new Plan(Guid.NewGuid(), "D", "D", DayOfWeek.Sunday, 3, sunday.AddDays(-3));
    Check(!plan.IsDue(sunday.AddSeconds(-1)) && plan.IsDue(sunday) && plan.IsDue(sunday.AddDays(4)), "The first one is due at another time.");
    Check(!(plan with { Last = sunday.AddHours(1) }).IsDue(sunday.AddDays(6).AddHours(23)) && (plan with { Last = sunday.AddHours(1) }).IsDue(sunday.AddDays(7)), "The next one is due at another time.");
    Check(!(plan with { Since = sunday.AddHours(10) }).IsDue(sunday.AddHours(11)), "The day on which it was turned on counts as missed.");
    var daily = plan with { Day = null, Last = sunday.AddHours(20) };
    Check(!daily.IsDue(sunday.AddHours(23)) && daily.IsDue(sunday.AddDays(1)), "Every day is something else.");
    Check((plan with { Last = sunday.AddYears(3) }).IsDue(sunday), "A clock that was wrong stops the backups for years.");
    return Task.CompletedTask;
});

await Test("only its own backups go, and never before the new one is there", async () =>
{
    using var world = await PcWithPlan(0);
    var engine = world.Reopen();
    for (int week = 0; week < 4; week++)
    {
        await engine.RunPlans(sunday.AddDays(7 * week).AddHours(9));
        // A second look on the same day has nothing to do.
        await engine.RunPlans(sunday.AddDays(7 * week).AddHours(10));
    }
    Holds(world, engine, "20270110-090000", "20270117-090000");
    Check(File.Exists(Saved(world)), "The backup of another Linux went.");
});

await Test("an automatic backup with a note stays, and the others still go", async () =>
{
    using var world = await PcWithPlan(2);
    var engine = world.Reopen();
    var first = engine.Backups().Single(one => one.File.Contains("20261213"));
    // Nothing is written when nothing changes, so it is still one of many.
    engine.DescribeBackup(first.File, first.Number, "");
    Check(engine.PlanOf(world.Named("CentOS9").Id)!.Made.Count == 2, "It left the automatic ones without a note.");
    engine.DescribeBackup(first.File, first.Number, "before the big update");
    for (int week = 0; week < 3; week++) await engine.RunPlans(sunday.AddDays(7 * week).AddHours(9));
    Check(File.Exists(first.File) && engine.Backups().Single(one => one.File == first.File).Remark == "before the big update", "The one with a note went.");
    Check(Tars(world).SequenceEqual(["CentOS9-20261201-080000.tar.gz", "CentOS9-20261213-090000.tar.gz", "CentOS9-20270103-090000.tar.gz", "CentOS9-20270110-090000.tar.gz"]), "Others are there: " + string.Join(", ", Tars(world)));
});

await Test("the power goes at every moment of a backup by itself", async () =>
{
    int moments;
    using (var world = await PcWithPlan(2))
    {
        await world.Reopen().RunPlans(sunday.AddHours(9));
        moments = world.Moments;
        Holds(world, world.Reopen(), "20261220-090000", "20261227-090000");
    }
    Check(moments > 20, "Only " + moments);
    await Parallel.ForEachAsync(Enumerable.Range(1, moments), side, async (at, _) =>
    {
        using var world = await PcWithPlan(2);
        Interlocked.Increment(ref cuts);
        try { await world.Reopen(at).RunPlans(sunday.AddHours(9)); } catch (PowerCut) { }
        string where = world.Where.LastOrDefault() ?? "";
        var engine = world.Boot();
        await engine.RunPlans(sunday.AddHours(10));
        try
        {
            // It went on with the one that was begun, or begins a new one.
            string newest = Tars(world)[^1]["CentOS9-".Length..^".tar.gz".Length];
            Check(newest is "20261227-090000" or "20261227-100000", "There is no new one: " + newest);
            Holds(world, engine, "20261220-090000", newest);
            Check(engine.Unfinished().Count == 0, "A job is left.");
            Check(world.Inside(world.Named("CentOS9")).SequenceEqual(today), "The Linux changed.");
        }
        catch (Exception error) { throw new Exception($"Cut {at} {where}: {error.Message}"); }
    });
});

await Test("a Linux in use waits, and says since when", async () =>
{
    using var world = await PcWithPlan(1);
    var engine = world.Reopen();
    world.Start(world.Named("CentOS9"));
    world.UsesTool = _ => Runs((40, "node"));
    int jobs = Directory.GetFiles(world.In("Data/Jobs")).Length;
    await engine.RunPlans(sunday.AddHours(9));
    await engine.RunPlans(sunday.AddDays(2));
    var id = world.Named("CentOS9").Id;
    Check(Directory.GetFiles(world.In("Data/Jobs")).Length == jobs, "Every look begins a job and gives it up again.");
    Check(engine.PlanOf(id) is { WaitsSince: var since, ProblemCode: "" } && since == sunday.AddHours(9), "It does not wait since the first look.");
    Holds(world, engine, "20261220-090000");
    Check(engine.Unfinished().Count == 0 && (await world.Running(default)).Contains(id), "It was stopped, or a job is left.");
    world.UsesTool = _ => "ready\n";
    await engine.RunPlans(sunday.AddDays(2).AddHours(1));
    Holds(world, engine, "20261220-090000", "20261229-010000");
    Check(engine.PlanOf(id)!.WaitsSince is null, "It says still that it waits.");
});

await Test("missing automatic backups are a question after three days, and Windows says so once a week", async () =>
{
    using var world = await PcWithPlan(1);
    var engine = world.Reopen();
    var (centos, debian) = (world.Named("CentOS9").Id, world.Named("Debian").Id);
    DateTime first = sunday.AddHours(9);
    BackupQuestion Asks(Guid linux, DateTime now) => world.Reopen().Questions(now).GetValueOrDefault(linux);
    Check(Asks(debian, first) == BackupQuestion.NoBackup && Asks(centos, first) == BackupQuestion.None && engine.ToTell(first).Count == 0, "Only Debian has no backup, and nobody is interrupted for that.");
    engine.LeaveQuestion(debian, first);
    Check(Asks(debian, first.AddYears(1)) == BackupQuestion.None, "It came again after Leave it.");

    // In use for days. The third day asks, Windows says it once, and again a week later.
    world.Start(world.Named("CentOS9"));
    world.UsesTool = _ => Runs((40, "node"));
    await engine.RunPlans(first); await engine.RunPlans(first.AddDays(2));
    Check(Asks(centos, first.AddDays(3).AddMinutes(-1)) == BackupQuestion.None, "It asks too early.");
    DateTime third = first.AddDays(3);
    Check(Asks(centos, third) == BackupQuestion.AlwaysInUse && engine.ToTell(third).Keys.Single() == centos, "It does not ask on the third day.");
    Check(engine.ToTell(third).Count == 1, "It counts as said, and nobody has shown it yet.");
    engine.Told(centos, third);
    Check(world.Reopen().ToTell(third.AddDays(6)).Count == 0 && Asks(centos, third.AddDays(6)) == BackupQuestion.AlwaysInUse, "It is said every hour, or the window is quiet too.");
    Check(engine.ToTell(third.AddDays(7)).Count == 1, "Somebody who did not see it never hears it again.");
    engine.LeaveQuestion(centos, third.AddDays(8));
    Check(Asks(centos, third.AddDays(30)) == BackupQuestion.None && engine.ToTell(third.AddDays(30)).Count == 0, "It came again after Leave it.");

    // Another reason is another question, and the days of waiting count on.
    world.UsesTool = _ => "ready\n";
    world.Unplug("Backups");
    await engine.RunPlans(third.AddDays(9));
    Check(engine.PlanOf(centos) is { ProblemCode: Problem.DriveGone } late && late.WaitsSince == first && Asks(centos, third.AddDays(9)) == BackupQuestion.Failed, "A failure is no question: " + engine.PlanOf(centos));
    // A good one ends it. What was left alone before doesn't silence the next time.
    world.PlugIn("Backups");
    await engine.RunPlans(third.AddDays(9).AddHours(1));
    Check(engine.PlanOf(centos)!.WaitsSince is null && Asks(centos, third.AddDays(9).AddHours(1)) == BackupQuestion.None, "It asks after a good backup.");
    world.UsesTool = _ => Runs((40, "node"));
    DateTime next = engine.PlanOf(centos)!.Last!.Value.AddDays(8);
    await engine.RunPlans(next);
    Check(Asks(centos, next.AddDays(4)) == BackupQuestion.AlwaysInUse, "The answer to the old question silences the new one.");

    // The clock was wrong, and is right again.
    await engine.RunPlans(next.AddDays(1));
    Check(engine.PlanOf(centos)!.WaitsSince == next, "It begins to wait anew at every look.");
    engine.SetPlan(Centos(world), world.In("Backups"), DayOfWeek.Sunday, 2);
    Check(engine.PlanOf(centos)!.WaitsSince == next, "Another setting made it forget that it waits.");
    await engine.RunPlans(next.AddDays(-1));
    Check(engine.PlanOf(centos)!.WaitsSince == next.AddDays(-1), "It waits since a moment that has not come.");

    // Settings that nobody can read are asked about at once. A list of answers that nobody can read stops nobody.
    File.WriteAllText(world.In($"Data/Plans/{centos}.json"), "broken");
    File.WriteAllText(world.In("Data/Heard.json"), "broken");
    Check(Asks(centos, next) == BackupQuestion.Failed && engine.ToTell(next).ContainsKey(centos) && Asks(debian, next) == BackupQuestion.NoBackup, "Nobody says that the plan is broken.");
});

await Test("somebody opens the Linux in the moment of the backup, and it waits", async () =>
{
    using var world = await PcWithPlan(1);
    var engine = world.Reopen();
    int asked = 0;
    world.Start(world.Named("CentOS9"));
    world.UsesTool = _ => Interlocked.Increment(ref asked) == 1 ? "ready\n" : Runs((40, "node"));
    await engine.RunPlans(sunday.AddHours(9));
    Check(asked > 1, "Nobody looked a second time.");
    Holds(world, engine, "20261220-090000");
    Check(engine.PlanOf(world.Named("CentOS9").Id)!.WaitsSince == sunday.AddHours(9) && engine.Unfinished().Count == 0, "It does not wait.");
});

await Test("what the person moved or exchanged is not of the plan any more", async () =>
{
    using var world = await PcWithPlan(2);
    var engine = world.Reopen();
    string first = world.In("Backups/CentOS9-20261213-090000.tar.gz"), second = world.In("Backups/CentOS9-20261220-090000.tar.gz"), kept = world.In("D/Safe/first.tar.gz");
    Directory.CreateDirectory(world.In("D/Safe"));
    File.Move(first, kept);
    File.Delete(second);
    File.WriteAllText(second, "Something of the person");
    string List() => string.Join(", ", engine.PlanOf(world.Named("CentOS9").Id)!.Made.Select(one => Path.GetFileName(one.File)));
    await engine.RunPlans(sunday.AddHours(9));
    Check(List() == "CentOS9-20261227-090000.tar.gz", "The two of the person count still: " + List());
    for (int week = 1; week < 3; week++) await engine.RunPlans(sunday.AddDays(7 * week).AddHours(9));
    Check(File.Exists(kept) && File.ReadAllText(second) == "Something of the person", "A file of the person went.");
    Check(engine.PlanOf(world.Named("CentOS9").Id)!.Made.Select(one => Path.GetFileName(one.File)).SequenceEqual(["CentOS9-20270103-090000.tar.gz", "CentOS9-20270110-090000.tar.gz"]), "The list is another one.");
});

await Test("another stick with the same letter gets no backup by itself", async () =>
{
    using var world = await PcWithPlan(0);
    var engine = world.Reopen();
    engine.SetPlan(Centos(world), world.In("S/Linux"), DayOfWeek.Sunday, 2, sunday.AddDays(-3));
    Directory.CreateDirectory(world.In("S/Linux"));
    world.PlugInOther("S", false, ("S/Linux/holiday.jpg", [1, 2, 3]));
    await engine.RunPlans(sunday.AddHours(9));
    var id = world.Named("CentOS9").Id;
    Check(Directory.EnumerateFiles(world.In("S"), "*", SearchOption.AllDirectories).Single().EndsWith("holiday.jpg"), "Something was written to the other stick.");
    Check(engine.PlanOf(id) is { ProblemCode: Problem.DriveGone } && engine.Unfinished().Count == 0, "It does not say why: " + engine.PlanOf(id)!.ProblemCode);
});

await Test("while the stick is away the day and the number can change, but not to another folder that is away", async () =>
{
    using var world = await PcWithPlan(2);
    var before = world.Reopen().PlanOf(world.Named("CentOS9").Id)!;
    world.Unplug("Backups");
    var engine = world.Reopen();
    var now = engine.SetPlan(Centos(world), before.Folder, null, 5);
    Check(now is { Day: null, Keep: 5 } && now.Drive == before.Drive && now.Made.Count == 2, $"It is {now.Day}, {now.Keep}, {now.Drive}, {now.Made.Count} on the list.");
    Check((await Refused(() => Task.FromResult(engine.SetPlan(Centos(world), Path.Combine(before.Folder, "Other"), null, 5)))).Code == Problem.DriveGone, "It was refused for another reason.");
    Check(engine.PlanOf(before.Linux)!.Folder == before.Folder, "The refused folder is in the plan.");
    world.PlugIn("Backups");
    await engine.RunPlans(sunday.AddHours(9));
    Check(engine.PlanOf(before.Linux) is { ProblemCode: "", Made.Count: 3 }, "Nothing was saved when the stick was there again.");
});

await Test("while the stick with the backups is away, its backups stay on the list", async () =>
{
    using var world = await PcWithPlan(2);
    world.Unplug("Backups");
    var engine = world.Reopen();
    var id = world.Named("CentOS9").Id;
    await engine.RunPlans(sunday.AddHours(9));
    Check(engine.PlanOf(id) is { ProblemCode: Problem.DriveGone, Made.Count: 2 } && engine.Unfinished().Count == 0, $"{engine.PlanOf(id)!.ProblemCode}, {engine.PlanOf(id)!.Made.Count} on the list.");
    Check(!Directory.Exists(world.In("Backups")), "A folder was made where the stick was.");
    world.PlugIn("Backups");
    await engine.RunPlans(sunday.AddDays(1));
    Holds(world, engine, "20261220-090000", "20261228-000000");
    Check(engine.PlanOf(id)!.ProblemCode == "", "It says still that the stick is away.");
});

await Test("a clock that was wrong never takes the newest backup", async () =>
{
    using var world = await PcWithPlan(1, keep: 1);
    var engine = world.Reopen();
    await engine.RunPlans(sunday.AddYears(3));
    Check(Tars(world)[^1].Contains("-20291227-"), "The clock was not wrong.");
    await engine.RunPlans(sunday.AddHours(9));
    Holds(world, engine, "20261227-090000");
    await engine.RunPlans(sunday.AddDays(7));
    Holds(world, engine, "20270103-000000");
});

await Test("a plan that cannot be read says so, and the others go on", async () =>
{
    using var world = await PcWithPlan(1);
    var engine = world.Reopen();
    var (centos, debian) = (world.Named("CentOS9").Id, Target.Of(world.Named("Debian")));
    engine.SetPlan(debian, world.In("Backups"), null, 1, sunday.AddDays(-1));
    File.WriteAllText(world.In($"Data/Plans/{centos}.json"), "{ half");
    var wrong = new List<string>();
    var plans = await engine.RunPlans(sunday.AddHours(9), (path, _) => wrong.Add(Path.GetFileNameWithoutExtension(path)));
    Check(plans.Single() is { Made.Count: 1, ProblemCode: "" } one && one.Linux == debian.Id, "The other one got no backup.");
    Check(wrong.Count > 0 && wrong.All(name => name == centos.ToString()), "Nobody was told.");
    Check((await Refused(() => Task.FromResult(engine.PlanOf(centos)))).Code == Problem.PlanBroken, "It counts as turned off.");
    // Going back works all the same, and the yes of the person begins a new one.
    await engine.Run(engine.GoBack(Centos(world), Saved(world), world.In("D/WSL/CentOS9-2"), world.In("D/Safe"), null, new DateTime(2026, 12, 28)));
    Check(engine.Unfinished().Count == 0 && (await Refused(() => Task.FromResult(engine.PlanOf(world.Named("CentOS9").Id)))).Code == Problem.PlanBroken, "It did not go along.");
    Check(engine.SetPlan(Centos(world), world.In("Backups"), null, 1, sunday).Made.Count == 0, "It is not new.");
});

await Test("a backup of the person that failed keeps no automatic one away, and other unfinished work is named as the reason", async () =>
{
    using var world = await PcWithPlan(1);
    var engine = world.Reopen();
    var centos = world.Named("CentOS9").Id;
    // Their own one has no room, and the page with "Try again" stays open.
    long room = world.Room; world.Room = 10;
    var own = engine.Backup(Centos(world), world.In("Backups/Mine"));
    await engine.Run(own);
    Check(own.Note is { State: JobState.Failed, ProblemCode: Problem.NoSpace }, own.Note.ProblemCode);
    world.Room = room;
    // The program without a window makes the automatic one. Meanwhile the person presses "Try again" in the window.
    Problem? busy = null;
    world.Meanwhile = where => { if (busy is null && where.StartsWith("while saving")) busy = Refused(() => engine.Run(own)).GetAwaiter().GetResult(); };
    await world.Reopen().RunPlans(sunday.AddHours(9));
    world.Meanwhile = null;
    Holds(world, engine, "20261220-090000", "20261227-090000");
    Check(engine.PlanOf(centos) is { ProblemCode: "", WaitsSince: null } && engine.Unfinished().Count == 0, "It says that something is missing: " + engine.PlanOf(centos));
    Check(busy is { Code: Problem.TargetBusy }, "Two backups of one Linux ran at once: " + busy);
    // Afterwards it still can be tried again.
    await engine.Run(own);
    Check(own.Note.State == JobState.Done && Directory.GetFiles(world.In("Backups/Mine"), "*.tar.gz").Length == 1, "It can't be tried again: " + own.Note.ProblemCode);

    // One that is written already and could not be read back is a file of the person. It is not theirs to lose without a word.
    var written = engine.Backup(Centos(world), world.In("Backups/Written"));
    string half = ""; byte[] right = [];
    written.Changed += _ =>
    {
        if (right.Length > 0 || written.Note.Facts.GetValueOrDefault("file.bytes", "").Length == 0) return;
        half = Directory.GetFiles(world.In("Backups/Written")).Single();
        right = File.ReadAllBytes(half);
        File.WriteAllBytes(half, [.. right[..^20], .. new byte[20]]);
    };
    await engine.Run(written);
    Check(written.Note is { State: JobState.Failed } && written.Note.Facts.GetValueOrDefault("file.bytes", "").Length > 0, "It did not fail after the writing: " + written.Note.State + " " + written.Note.ProblemCode);
    await world.Reopen().RunPlans(sunday.AddDays(7));
    Check(engine.PlanOf(centos) is { ProblemCode: Problem.TargetBusy } && File.Exists(half), "Its file is gone: " + engine.PlanOf(centos));
    File.WriteAllBytes(half, right);
    await engine.Run(written);
    Check(written.Note.State == JobState.Done, "It can't be finished: " + written.Note.ProblemCode);
    await world.Reopen().RunPlans(sunday.AddDays(7).AddHours(1));
    Check(engine.PlanOf(centos) is { ProblemCode: "", WaitsSince: null }, "Afterwards no automatic one came: " + engine.PlanOf(centos));

    // A move that was stopped is of the person. Nothing takes its place, and they hear why no backup comes.
    using var stop = new CancellationTokenSource();
    var move = engine.Move(Centos(world), world.In("D/Other/CentOS9"));
    world.Meanwhile = where => stop.Cancel();
    await engine.Run(move, stop.Token);
    world.Meanwhile = null;
    Check(move.Note.State == JobState.Stopped, "The move is " + move.Note.State);
    await world.Reopen().RunPlans(sunday.AddDays(14));
    Check(engine.PlanOf(centos) is { ProblemCode: Problem.TargetBusy } late && late.WaitsSince == sunday.AddDays(14) && engine.Unfinished().Single().Note.Id == move.Note.Id, "Nobody hears why: " + engine.PlanOf(centos));
    Check(engine.Questions(sunday.AddDays(17)).GetValueOrDefault(centos) == BackupQuestion.Failed && engine.ToTell(sunday.AddDays(17)).ContainsKey(centos), "Windows doesn't say it.");
    Check(engine.IsWaitedFor(move.Note.Id) && !engine.IsWaitedFor(written.Note.Id), "Nobody knows what the backup waits for.");
    await engine.Run(move);
    await world.Reopen().RunPlans(sunday.AddDays(14).AddHours(1));
    Check(move.Note.State == JobState.Done && engine.PlanOf(centos) is { ProblemCode: "", WaitsSince: null }, "After the move no backup came: " + engine.PlanOf(centos));
});
await Test("the reason of a late backup goes with the work that it waited for, also before the next look", async () =>
{
    foreach (bool isLeft in (bool[])[true, false])
    {
        using var world = await PcWithPlan(3);
        var engine = world.Reopen();
        var centos = Centos(world).Id;
        using var stop = new CancellationTokenSource();
        var move = engine.Move(Centos(world), world.In("D/Other/CentOS9"));
        world.Meanwhile = where => stop.Cancel();
        await engine.Run(move, stop.Token);
        world.Meanwhile = null;
        await engine.RunPlans(sunday.AddDays(14));
        Check(engine.PlanOf(centos) is { ProblemCode: Problem.TargetBusy } && engine.Questions(sunday.AddDays(17)).ContainsKey(centos), "It does not wait for the move: " + engine.PlanOf(centos));
        if (isLeft) await engine.GiveUp(move); else await engine.Run(move);
        Check(move.Note.State == (isLeft ? JobState.GivenUp : JobState.Done), "The move is " + move.Note.State);
        foreach (var program in (Engine[])[engine, world.Reopen()])
            Check(program.PlanOf(centos) is { ProblemCode: "", WaitsSince: null } plan && plan.IsDue(sunday.AddDays(14)) && !program.Questions(sunday.AddDays(17)).ContainsKey(centos) && program.ToTell(sunday.AddDays(17)).Count == 0,
                "The reason stays: " + program.PlanOf(centos));
        Check(engine.IsWaitedFor(move.Note.Id), "The window doesn't look at the plans at once.");
        await engine.RunPlans(sunday.AddDays(14).AddMinutes(1));
        Check(engine.PlanOf(centos) is { ProblemCode: "", WaitsSince: null } after && after.Last == sunday.AddDays(14).AddMinutes(1) && !after.IsDue(sunday.AddDays(14).AddMinutes(2)) && !engine.IsWaitedFor(move.Note.Id), "No backup came: " + engine.PlanOf(centos));
    }
});

await Test("one plan that fails keeps no other one from its backup", async () =>
{
    using var world = await PcWithPlan(1);
    var engine = world.Reopen();
    var debian = Target.Of(world.Named("Debian"));
    Directory.CreateDirectory(world.In("S/Linux"));
    engine.SetPlan(debian, world.In("S/Linux"), null, 1, sunday.AddDays(-9));
    world.Unplug("S");
    async Task Fails(DateTime when, string code)
    {
        // The one that fails comes first.
        Check(engine.Plans()[0].Linux == debian.Id, "The order is another one.");
        Check((await engine.RunPlans(when)).Single(plan => plan.Linux == debian.Id).ProblemCode == code, "It does not say why.");
    }
    await Fails(sunday.AddHours(9), Problem.DriveGone);
    Holds(world, engine, "20261220-090000", "20261227-090000");
    // This one fails before there is a job.
    world.Start(world.Named("Debian"));
    world.UsesTool = linux => linux.Id == debian.Id ? throw new Problem(Problem.NoAnswer) : "ready\n";
    await Fails(sunday.AddDays(7), Problem.NoAnswer);
    Holds(world, engine, "20261227-090000", "20270103-000000");
});

await Test("Windows starts the look as long as there is a plan, and not longer", async () =>
{
    using var world = await PcWithPlan(0);
    var engine = world.Reopen();
    var tasks = new Tasks();
    var id = world.Named("CentOS9").Id;
    engine.KeepTask(tasks, @"/Apps/Ușor & bun/WSL Manager.exe", "--backups", sunday);
    var (name, xml) = tasks.All.Single();
    var task = System.Xml.Linq.XElement.Parse(xml);
    string Value(string what) => task.Descendants().Single(one => one.Name.LocalName == what).Value;
    Check(Value("Command") == "/Apps/Ușor & bun/WSL Manager.exe" && Value("Arguments") == "--backups" && Value("Interval") == "PT1H" && Value("RunLevel") == "LeastPrivilege" && Value("UserId") == tasks.Person, "The task is another one: " + xml);
    Check(DateTime.Parse(Value("StartBoundary")) <= sunday && DateTime.Parse(Value("EndBoundary")) > sunday.AddYears(1), "It begins too late or ends too early.");
    // Nothing to do, then a moved folder, a month later, and somebody who deleted it.
    engine.KeepTask(tasks, @"/Apps/Ușor & bun/WSL Manager.exe", "--backups", sunday.AddHours(5));
    Check(tasks.Writes == 1, "It is written every time.");
    engine.KeepTask(tasks, @"/Moved/WSL Manager.exe", "--backups", sunday);
    Check(tasks.All.Single() is { Key: var same } moved && same == name && moved.Value.Contains("/Moved/"), "The path is not corrected.");
    engine.KeepTask(tasks, @"/Moved/WSL Manager.exe", "--backups", sunday.AddMonths(1));
    Check(tasks.Writes == 3 && tasks.All[name].Contains("2028-02-01"), "The end does not move on: " + tasks.All[name]);
    tasks.All.Clear();
    engine.KeepTask(tasks, @"/Moved/WSL Manager.exe", "--backups", sunday.AddMonths(1));
    Check(tasks.All.Count == 1, "It does not come back.");
    // A plan that cannot be read is one still.
    File.WriteAllText(world.In($"Data/Plans/{id}.json"), "{ half");
    engine.KeepTask(tasks, @"/Moved/WSL Manager.exe", "--backups", sunday.AddMonths(1));
    Check(tasks.All.Count == 1, "It goes although a plan is there.");
    engine.EndPlan(id);
    engine.KeepTask(tasks, @"/Moved/WSL Manager.exe", "--backups", sunday.AddMonths(1));
    engine.KeepTask(tasks, @"/Moved/WSL Manager.exe", "--backups", sunday.AddMonths(1));
    Check(tasks.All.Count == 0 && !Directory.EnumerateFiles(world.In("Data/Plans"), "task.t*").Any() && !File.Exists(world.In("Data/Plans/task.xml")), "Something is left.");
});

await Test("Windows refuses the task, and the plan stays", async () =>
{
    using var world = await PcWithPlan(0);
    var engine = world.Reopen();
    var tasks = new Tasks { Refuses = true };
    Check((await Refused(() => { engine.KeepTask(tasks, "/a/b.exe", "", sunday); return Task.CompletedTask; })).Code == Problem.NoTask, "Nobody is told.");
    tasks.Refuses = false;
    engine.KeepTask(tasks, "/a/b.exe", "", sunday);
    Check(tasks.All.Count == 1, "It does not try again.");
});

await Test("a full drive makes no backup and takes none away", async () =>
{
    using var world = await PcWithPlan(2);
    world.Room = 10;
    var engine = world.Reopen();
    await engine.RunPlans(sunday.AddHours(9));
    Holds(world, engine, "20261213-090000", "20261220-090000");
    Check(engine.PlanOf(world.Named("CentOS9").Id) is { ProblemCode: Problem.NoSpace } && engine.Unfinished().Count == 0, "It does not say why.");
});

await Test("two programs look at the same time, and one backup is made", async () =>
{
    using var world = await PcWithPlan(1);
    var one = world.Reopen();
    var two = new Engine(world.In("Data"), world, one.Files);
    // The window has the job in its list, and the other program finishes it.
    await Task.WhenAll(one.RunPlans(sunday.AddHours(9)), two.RunPlans(sunday.AddHours(9)));
    Holds(world, one, "20261220-090000", "20261227-090000");
    Check(one.Unfinished().Count == 0 && two.Unfinished().Count == 0, "One of them still has the job.");
    await two.Run(two.Backup(Centos(world), world.In("Backups"), "", null, new DateTime(2026, 12, 28)));
});

await Test("while one program looks at the plans, another one does nothing to them", async () =>
{
    using var world = await PcWithPlan(2);
    var one = world.Reopen();
    var two = new Engine(world.In("Data"), world, one.Files);
    string oldest = world.In("Backups/CentOS9-20261213-090000.tar.gz");
    bool looked = false;
    world.Meanwhile = where =>
    {
        if (looked || where != "before deleting " + Path.GetFileName(oldest)) return;
        looked = true;
        two.RunPlans(sunday.AddHours(9)).GetAwaiter().GetResult();
        Check(File.Exists(oldest), "The other program removed it.");
    };
    await one.RunPlans(sunday.AddHours(9));
    Check(looked, "The moment did not come.");
    Holds(world, one, "20261220-090000", "20261227-090000");
});

await Test("a window sees what another program finished", async () =>
{
    using var world = await PcWithPlan(0);
    var window = world.Reopen();
    var behind = new Engine(world.In("Data"), world, window.Files);
    var job = behind.Backup(Centos(world), world.In("Backups"), "", null, new DateTime(2026, 12, 28));
    Check(window.Unfinished().Count == 1, "The window does not see the job.");
    await behind.Run(job);
    Check(window.Unfinished().Count == 0, "The window still has the job.");
    window.Backup(Centos(world), world.In("Backups"), "", null, new DateTime(2026, 12, 29));
});

await Test("the plan goes along when the Linux goes back, at every cut", async () =>
{
    async Task<(World World, Job Job)> Going(int at)
    {
        var world = await PcWithPlan(2);
        var engine = world.Reopen(at);
        return (world, engine.GoBack(Centos(world), Saved(world), world.In("D/WSL/CentOS9-2"), world.In("D/Safe"), null, new DateTime(2026, 12, 24)));
    }
    var (whole, going) = await Going(0);
    using (whole) { await going.Engine.Run(going); Holds(whole, going.Engine, "20261213-090000", "20261220-090000"); }
    int moments = whole.Moments;
    await Parallel.ForEachAsync(Enumerable.Range(1, moments), side, async (at, _) =>
    {
        World? world = null;
        Interlocked.Increment(ref cuts);
        try
        {
            world = await PcWithPlan(2);
            var old = world.Named("CentOS9").Id;
            try
            {
                var first = world.Reopen(at);
                await first.Run(first.GoBack(Centos(world), Saved(world), world.In("D/WSL/CentOS9-2"), world.In("D/Safe"), null, new DateTime(2026, 12, 24)));
            }
            catch (PowerCut) { }
            var engine = world.Boot();
            // Whenever somebody looks, also between two names, the list has the names that the person gave.
            var unready = engine.Unready();
            string[] seen = [.. engine.Look().Where(one => !unready.Contains(one.Linux.Id)).Select(one => one.Linux.Name)];
            Check(seen.Count(name => name == "CentOS9") == 1 && !seen.Any(name => name.Contains("-new-") || name.Contains("-old-")), $"Cut {at}: the list says {string.Join(", ", seen)}.");
            Check(!engine.Questions(new DateTime(2026, 12, 24)).Any(ask => ask.Value == BackupQuestion.NoBackup && engine.Look().First(one => one.Linux.Id == ask.Key).Linux.Name == "CentOS9"), $"Cut {at}: it is said to have no backup.");
            foreach (var job in engine.Unfinished()) { await engine.Run(job); Check(job.Note.State == JobState.Done, $"Cut {at}: it did not go on, {job.Note.ProblemCode}"); }
            Holds(world, engine, "20261213-090000", "20261220-090000");
            var now = world.Named("CentOS9").Id;
            Check(now == old || engine.PlanOf(old) is null, $"Cut {at}: two plans.");
            await engine.RunPlans(sunday.AddHours(9));
            Holds(world, engine, "20261220-090000", "20261227-090000");
        }
        finally { world?.Dispose(); }
    });
});

await Test("removing a Linux ends its plan, and its backups stay", async () =>
{
    using var world = await PcWithPlan(2);
    var engine = world.Reopen();
    var id = world.Named("CentOS9").Id;
    await engine.Run(engine.Remove(Centos(world), "CentOS9"));
    Check(engine.PlanOf(id) is null && Tars(world).Length == 3, "The plan is there still, or a backup went.");
    await engine.RunPlans(sunday.AddHours(9));
    Check(Tars(world).Length == 3 && engine.Unfinished().Count == 0, "It went on without the Linux.");
});

await Test("turned off, everything stays and counts as of the person", async () =>
{
    using var world = await PcWithPlan(2);
    var engine = world.Reopen();
    var id = world.Named("CentOS9").Id;
    engine.EndPlan(id);
    engine.SetPlan(Centos(world), world.In("Backups"), DayOfWeek.Sunday, 1, sunday.AddDays(-1));
    for (int week = 0; week < 3; week++) await engine.RunPlans(sunday.AddDays(7 * week).AddHours(9));
    Check(Tars(world).SequenceEqual(["CentOS9-20261201-080000.tar.gz", "CentOS9-20261213-090000.tar.gz", "CentOS9-20261220-090000.tar.gz", "CentOS9-20270110-090000.tar.gz"]), "Something else is there: " + string.Join(", ", Tars(world)));
});

// ---- The connection to the window, against the same WSL in memory

(Manager Manager, Desk Desk) Window(World world, Engine engine, NextStart next) { var desk = new Desk(world); return (new Manager(engine, desk, new Tasks(), next, "/Apps/WSL Manager.exe") { Glance = TimeSpan.FromSeconds(30) }, desk); }

await Test("the window: while an automatic backup is written its Linux is closed and never called broken, and it opens as soon as the file is there", async () =>
{
    using var world = await PcWithPlan(1);
    var engine = world.Reopen();
    var (window, desk) = Window(world, engine, new NextStart());
    var (other, _) = Window(world, world.Reopen(), new NextStart());
    var linux = Target.Of(world.Named("CentOS9"));
    async Task<RowNow> Now(Manager one) => (await one.Look(default)).Linux.Single(row => row.Linux.Id == linux.Id).Now;
    var said = new List<string>();
    // Written, and not at its end yet: from here on it opens.
    bool isWritten = false, isOpen = true;
    world.Meanwhile = where =>
    {
        if (engine.Unfinished().Any(job => job.Note.Facts.GetValueOrDefault("file.bytes", "").Length > 0)) { isWritten = true; isOpen &= engine.SavedNow().Count == 0; }
        if (said.Count > 0 || !where.StartsWith("while saving")) return;
        said.Add("");
        foreach (var one in new[] { window, other })
        {
            var refused = Refused(() => one.Open(linux)).GetAwaiter().GetResult();
            said.Add($"{refused.Code} {refused.Facts.GetValueOrDefault("name")} {refused.Facts.GetValueOrDefault("saves")} {Now(one).GetAwaiter().GetResult()}");
        }
        said.Add(engine.SavedNow().SetEquals([linux.Id]) ? "saved" : "nothing");
        // Its health is unknown now, and the list keeps saying what is true.
        var starts = window.CheckHealth(linux, _ => { }, _ => { }, default).GetAwaiter().GetResult().Of("starts");
        said.Add($"{starts?.IsGood?.ToString() ?? "unknown"} {starts?.ProblemCode} {Now(window).GetAwaiter().GetResult()}");
    };
    await engine.RunPlans(sunday.AddHours(9));
    world.Meanwhile = null;
    Check(isWritten && isOpen, isWritten ? "It is called closed although the file is written." : "No moment came after the file was written.");
    Check(said is ["", "target-busy CentOS9 1 Saving", "target-busy CentOS9 1 Saving", "saved", "unknown target-busy Saving"], string.Join(" | ", said));
    Check(desk.Opened.Count == 0 && engine.SavedNow().Count == 0 && await Now(window) is RowNow.Ready or RowNow.Running && await Now(other) is RowNow.Ready or RowNow.Running, "Afterwards the list says " + await Now(window) + ", " + await Now(other));
    await window.Open(linux);
    Check(desk.Opened.Count == 1, "It can't be opened afterwards.");
});

await Test("an automatic backup that was cut off while it was written keeps no Linux closed", async () =>
{
    using var world = await PcWithPlan(1);
    var engine = world.Reopen();
    var linux = Target.Of(world.Named("CentOS9"));
    using var stop = new CancellationTokenSource();
    world.Meanwhile = where => { if (where.StartsWith("while saving")) stop.Cancel(); };
    try { await engine.RunPlans(sunday.AddHours(9), stop: stop.Token); } catch (OperationCanceledException) { }
    world.Meanwhile = null;
    Check(engine.Unfinished().Any(job => job.Note["due"].Length > 0), "It was not cut off.");
    Check(engine.SavedNow().Count == 0, "It counts as being written: " + string.Join(", ", Directory.GetFiles(world.In("Data"), "*.lock", SearchOption.AllDirectories)));
    await engine.Home(linux);
    var (window, _) = Window(world, world.Reopen(), new NextStart());
    Check((await window.Look(default)).Linux.Single(row => row.Linux.Id == linux.Id).Now is RowNow.Ready or RowNow.Running, "The list calls it closed.");
});

await Test("the window: another program saves a Linux, and that is no fault of the Linux", async () =>
{
    using var world = await PcWithPlan(0);
    var engine = world.Reopen();
    var (window, _) = Window(world, engine, new NextStart());
    var linux = Target.Of(world.Named("CentOS9"));
    Problem? refused = null; RowNow? now = null; Finding? starts = null;
    world.Meanwhile = where =>
    {
        if (refused is not null || !where.StartsWith("while saving")) return;
        refused = Refused(() => window.Open(linux)).GetAwaiter().GetResult();
        starts = window.CheckHealth(linux, _ => { }, _ => { }, default).GetAwaiter().GetResult().Of("starts");
        now = window.Look(default).GetAwaiter().GetResult().Linux.Single(row => row.Linux.Id == linux.Id).Now;
    };
    await world.Export("CentOS9", Stream.Null, default);
    world.Meanwhile = null;
    Check(refused is { Code: Problem.TargetBusy } && refused.Facts["name"] == "CentOS9" && !refused.Facts.ContainsKey("saves") && now is RowNow.Ready, $"{refused} {now}");
    Check(starts is { IsGood: null, ProblemCode: Problem.TargetBusy }, "Its health: " + starts);
    await window.Open(linux);
});

await Test("the window looks on while an automatic backup is made", async () =>
{
    using var world = await PcWithPlan(1);
    var engine = world.Reopen();
    var (window, _) = Window(world, engine, new NextStart());
    using var end = window;
    var id = world.Named("CentOS9").Id;
    using var seen = new ManualResetEventSlim();
    window.Changed += () => { if (window.Look(default).GetAwaiter().GetResult().Linux.Single(row => row.Linux.Id == id).Now == RowNow.Saving) seen.Set(); };
    bool isSaved = false, wasSeen = false;
    world.Meanwhile = where => { if (!isSaved && where.StartsWith("while saving")) { isSaved = true; wasSeen = seen.Wait(TimeSpan.FromSeconds(30)); } };
    window.Watch(() => true);
    for (int tries = 0; tries < 400 && !(isSaved && engine.Unfinished().Count == 0); tries++) await Task.Delay(100);
    world.Meanwhile = null;
    Check(isSaved && wasSeen, isSaved ? "The list said nothing while the backup was written." : "No backup was made.");
});

await Test("the window: a No to the question of Windows changes nothing, and the next try asks again", async () =>
{
    using var world = new World { SaysNo = true };
    (world.Installed, world.HasPlatform) = (null, false);
    var next = new NextStart();
    var (window, _) = Window(world, world.Reopen(), next);
    var work = window.Install(new Wish(Distro.Ubuntu, "Ubuntu", world.In("C/Linux/Ubuntu"), "maria", false));
    await work.Run(default);
    Check(work.Now is { State: JobState.Failed, ProblemCode: Problem.PermissionDeclined } && world.Installed is null && world.All.Count == 0 && !Directory.Exists(world.In("C/Linux/Ubuntu")), "A No left something: " + work.Now);
    Check(!work.GoesOn && next.All.Count == 0, "It would ask again without a press.");
    // Opened again: it waits for the person, who said No a moment ago.
    (window, _) = Window(world, world.Reopen(), next);
    work = window.Unfinished().Single();
    Check(!work.GoesOn && world.Permissions == 1, "It asked by itself.");
    world.SaysNo = false;
    await work.Run(default);
    Check(work.Now.ProblemCode == Problem.RestartNeeded && world.Permissions == 2, "The Yes was not taken: " + work.Now);
});

await Test("the window: a new Linux becomes the default only when the person says so, and not before it is ready", async () =>
{
    using var world = await Pc();
    var (window, _) = Window(world, world.Reopen(), new NextStart());
    Check((await window.Look(default)).Linux.Single(row => row.Linux.IsDefault).Name == "CentOS9", "Nobody says which one is the default.");
    string Default() => world.All.Single(linux => linux.IsDefault).Name;
    async Task<IWork> Make(string name, bool isFirst, bool stops = false)
    {
        var work = window.Install(new Wish(Distro.Debian, name, world.In("D/WSL/" + name), "maria", false, isFirst));
        using var stop = new CancellationTokenSource();
        if (stops) work.Changed += now => { if (now.Steps.Any(step => step.Id == "try" && step.State == StepState.Running)) stop.Cancel(); };
        await work.Run(stop.Token);
        return work;
    }
    Check((await Make("Second", false)).Now.State == JobState.Done && Default() == "CentOS9", "A new one took the place without a word.");
    var stopped = await Make("Third", true, stops: true);
    Check(stopped.Now.State != JobState.Done && Default() == "CentOS9", "One that is not ready is the default: " + stopped.Now);
    await stopped.GiveUp(default);
    Check(Default() == "CentOS9" && world.All.Count == 3, "Giving up left another default.");
    Check((await Make("Fourth", true)).Now.State == JobState.Done && Default() == "Fourth", "The one that was chosen is not the default.");
    // And back, as the window offers it.
    await window.MakeFirst((await window.Look(default)).Linux.Single(row => row.Name == "CentOS9").Target);
    Check(Default() == "CentOS9", "The way back does not work.");
    Check((await Refused(() => window.MakeFirst(new Target(Guid.NewGuid(), "Gone", world.In("D/WSL/Gone"))))).Code == Problem.TargetChanged && Default() == "CentOS9", "One that is gone became the default.");
});

await Test("the window: a PC whose virtualization is off says so before anything is made, and one that already has WSL does not", async () =>
{
    using var world = new World();
    (world.Installed, world.HasPlatform) = (null, false);
    var (window, desk) = Window(world, world.Reopen(), new NextStart());
    desk.HasVirtualization = false;
    Check((await window.Look(default)).Proposal is { NeedsWindows: true, Blocked: "virtualization" } && world.Permissions == 0, "Nobody says that it is off.");
    desk.HasVirtualization = true;
    Check((await window.Look(default)).Proposal is { NeedsWindows: true, Blocked: "" }, "It says so although it is on.");
    // Where WSL runs, the processor can hide the setting from Windows. What works needs no answer.
    using var other = new World();
    (window, desk) = Window(other, other.Reopen(), new NextStart());
    desk.HasVirtualization = false;
    Check((await window.Look(default)).Proposal is { NeedsWindows: false, Blocked: "" }, "A PC with WSL is told that it can't have it.");
});

await Test("the window: the first Linux of a PC, with the restart in between, and it goes on without a press", async () =>
{
    using var world = new World();
    (world.Installed, world.HasPlatform) = (null, false);
    var next = new NextStart();
    var (window, _) = Window(world, world.Reopen(), next);
    var pc = await window.Look(default);
    Check(pc is { Linux.Count: 0, Proposal: { NeedsWindows: true, Blocked: "", User: "maria", Systems: [Distro.Ubuntu, ..] } } && pc.Proposal.Folder == world.In("C/Linux"), "The proposal is wrong: " + pc.Proposal);
    Check((await window.Others(default)).Count == 0 && window.Unfinished().Count == 0, "Something was found on an empty PC.");
    var work = window.Install(new Wish(Distro.Ubuntu, "Ubuntu", world.In("C/Linux/Ubuntu"), "maria", false));
    var seen = new List<string>();
    work.Changed += now => { lock (seen) seen.Add(now.State + " " + now.ProblemCode); };
    await work.Run(default);
    Check(work.Now is { State: JobState.Failed, ProblemCode: Problem.RestartNeeded } && !work.GoesOn && window.OpensAgain && next.All.Count == 1, "It does not wait for the restart: " + work.Now);
    Check(seen[^1] == "Failed " + Problem.RestartNeeded, "The window did not hear it.");
    Check(await window.Look(default) is { IsEmpty: true, Linux: [{ Now: RowNow.Making, Name: "Ubuntu", Work: { IsRunning: false } }] }, "The list does not say that it is not finished.");

    // Opened again without a restart. Nobody is asked, and it waits as before.
    (window, _) = Window(world, world.Reopen(), next);
    work = window.Unfinished().Single();
    Check(work.GoesOn, "It does not go on by itself.");
    await work.Run(default);
    Check(work.Now.ProblemCode == Problem.RestartNeeded && !work.GoesOn && world.Permissions == 1 && next.All.Count == 1, "It asked twice, or it forgot to wait.");

    (window, _) = Window(world, world.Boot(), next);
    work = window.Unfinished().Single();
    string inside = "";
    world.Meanwhile = where => { if (where.StartsWith("before the first questions")) { world.Meanwhile = null; inside = string.Join(", ", window.Look(default).GetAwaiter().GetResult().Linux.Select(row => $"{row.Name} {row.Now} {row.Work?.IsRunning}")); } };
    Check(work is { GoesOn: true, User: "maria" } && work.Folder == world.In("C/Linux/Ubuntu"), "The restart brought another work.");
    await work.Run(default);
    Check(work.Now.State == JobState.Done, "It did not get ready: " + work.Now.ProblemCode + " " + work.Now.ProblemDetail);
    Check(inside == "Ubuntu Making True", "While it was made the list had: " + inside);
    Check((await window.Look(default)).Linux is [{ Name: "Ubuntu", Now: RowNow.Ready or RowNow.Running, Linux.IsDefault: true, Asks: BackupQuestion.NoBackup }] && next.All.Count == 0 && window.Unfinished().Count == 0, "The list is not right afterwards.");
});

await Test("the window: Windows is asked again only when it has restarted since", async () =>
{
    foreach (var (asked, ran, runs, isAgain) in new (int, int, int, bool)[] { (7, 2, 9, false), (7, 2, 5, true), (600, 60, 660, false), (600, 60, 3, true), (0, 60, 60, false) })
    {
        using var world = new World();
        (world.Installed, world.HasPlatform) = (null, false);
        world.Booted = DateTime.UtcNow.AddMinutes(-runs);
        Directory.CreateDirectory(world.In("Data"));
        File.WriteAllText(world.In("Data/Restart.txt"), $"{DateTime.UtcNow.AddMinutes(-asked).Ticks} {ran * 60_000L}");
        var engine = world.Reopen();
        await engine.Run(engine.Install(Distro.Debian, "Mine", world.In("D/Mine"), "alex", AdminRight.Free));
        Check(world.Permissions == (isAgain ? 1 : 0), $"Asked {asked} minutes ago after {ran}, and Windows runs for {runs}: {world.Permissions} requests.");
    }
});

await Test("the window: what lies on the drives from before stands there once for each Linux", async () =>
{
    using var world = await Pc(runs: false);
    var engine = world.Reopen();
    // An old backup and a disk of the same one, a second backup of another one that is damaged, and one of a Linux that is there.
    await engine.Run(engine.Backup(Centos(world), world.In("Backups"), time: new DateTime(2026, 12, 13)));
    await engine.Run(engine.Copy(Target.Of(world.Named("Debian")), "Office", world.In("E/Linux/Office")));
    await engine.Run(engine.Backup(Target.Of(world.Named("Office")), world.In("E/Saved")));
    engine = world.Boot();
    Directory.CreateDirectory(world.In("G/Old"));
    foreach (string file in Directory.GetFiles(world.In("E/Linux/Office"))) File.Copy(file, world.In("G/Old/" + Path.GetFileName(file)));
    await engine.Run(engine.Remove(Target.Of(world.Named("Office")), "Office"));
    // Another PC, or a fresh Windows: this app has never seen the drives.
    foreach (string folder in (string[])["Data"]) Directory.Delete(world.In(folder), true);
    using (var cut = File.OpenWrite(Saved(world))) cut.SetLength(cut.Length - 5);
    var (window, _) = Window(world, world.Reopen(), new NextStart());
    var found = await window.Others(default);
    Check(found is [{ Name: "Office", IsDisk: true, Problem: "" }, { Name: "Before", IsDisk: false, Problem: Problem.BackupDamaged }], "Found: " + string.Join(", ", found.Select(one => $"{one.Name} {one.IsDisk} {one.Problem}")));
    var work = window.Add(found[0], "Office", asCopy: true);
    await work.Run(default);
    Check(work.Now.State == JobState.Done && world.Named("Office").Folder == world.In("C/Linux/Office") && File.Exists(found[0].File), "It was not brought back as a copy: " + work.Now.ProblemCode);
    Check((await window.Others(default)).All(one => one.Name != "Office"), "It still stands there though it is on the list.");
});

await Test("the window: a Linux of another program is offered with a name that is free, and a disk without a system is not", async () =>
{
    using var world = await Pc(runs: false);
    string store = RealDisk("debian", world.In("G/Packages/Debian_1/LocalState")), second = RealDisk("debian", world.In("G/Packages/Debian_2/LocalState")), old = RealDisk("old", world.In("G/Debian"));
    RealDisk("data", world.In("G/Projects")); RealDisk("parts", world.In("G/Windows")); RealDisk("ubuntu", world.In("G/Docker/wsl/main")); RealDisk("ubuntu", world.In("G/$Recycle.Bin/S-1"));
    byte[] before = SHA256.HashData(File.ReadAllBytes(store));
    var (window, _) = Window(world, world.Reopen(), new NextStart());
    var found = (await window.Others(default)).Where(one => one.IsForeign).ToList();
    string all = string.Join(", ", found.Select(one => $"{one.Name} {one.System}"));
    // The list has a Debian already, and that is another Linux.
    Check(all == "Debian-13 Debian 13, Debian-13-2 Debian 13, Debian-2 CentOS 7" && found[0].File == store && found[1].File == second && found[2].File == old, "Offered: " + all);
    Check(before.AsSpan().SequenceEqual(SHA256.HashData(File.ReadAllBytes(store))), "Looking changed the disk.");
});

await Test("the window: one that does not start says so in the list, and it is well again once it starts", async () =>
{
    using var world = await Pc(runs: false);
    var (window, desk) = Window(world, world.Reopen(), new NextStart());
    world.Breaks = linux => linux.Name == "Debian";
    Check((await Refused(() => window.Open(Target.Of(world.Named("Debian"))))).Code == Problem.LinuxFailed && desk.Opened.Count == 0, "A window opened for one that does not start.");
    Check((await window.Look(default)).Linux.Single(row => row.Name == "Debian") is { Now: RowNow.Broken, Cause.Code: Problem.LinuxFailed }, "The list says nothing.");
    world.Breaks = _ => false;
    await window.Open(Target.Of(world.Named("Debian")));
    Check(desk.Opened.Count == 1 && (await window.Look(default)).Linux.Single(row => row.Name == "Debian").Now != RowNow.Broken, "It is still called broken.");
});

await Test("the window: the button that repairs one that does not start ends it and starts it, and one that never starts keeps saying so", async () =>
{
    using var world = await Pc();
    var (window, desk) = Window(world, world.Reopen(), new NextStart());
    var linux = Target.Of(world.Named("CentOS9"));
    async Task<LinuxRow> Row() => (await window.Look(default)).Linux.Single(row => row.Name == "CentOS9");
    world.Stuck.Add(linux.Id);
    Check((await Refused(() => window.Open(linux))).Code == Problem.LinuxFailed, "It started.");
    var work = window.Repair(linux, (await Row()).Cause!);
    await work.Run(default);
    Check(work.Now.State == JobState.Done && (await Row()).Now == RowNow.Running, $"{work.Now.State} {work.Now.ProblemCode}, the list says {(await Row()).Now}");
    // It works again already, for example because the person did something. Then nothing in it is closed.
    world.Where.Clear();
    await window.Repair(linux, new Problem(Problem.NoAnswer)).Run(default);
    Check(!world.Where.Any(where => where.Contains("stopping")) && world.Runs("CentOS9"), "A healthy one was closed.");
    // This one never starts. Each try ends it anew, and after it the way back to a backup is free.
    world.Breaks = one => one.Id == linux.Id;
    await Refused(() => window.Open(linux));
    for (int tries = 1; tries <= 2; tries++)
    {
        await window.TakeBack(linux);
        work = window.Repair(linux, (await Row()).Cause!);
        await work.Run(default);
        Check(work.Now is { State: JobState.Failed, ProblemCode: Problem.LinuxFailed } && (await Row()) is { Now: RowNow.Broken, Cause.Code: Problem.LinuxFailed }, $"Try {tries}: {work.Now.State} {work.Now.ProblemCode}");
        await work.Run(default);
        Check(world.Where.Count(where => where == "before stopping CentOS9") == tries * 2, "It was not ended again: " + world.Where.Count(where => where == "before stopping CentOS9"));
    }
    await window.TakeBack(linux);
    Check(window.Unfinished().Count == 0, "The failed repair is in the way.");
    // Its disk is damaged. The list says it, and it stays there after another try, with the way back to a backup.
    world.Breaks = _ => false;
    world.Damaged.Add(linux.Id);
    Check((await Refused(() => window.Open(linux))).Code == Problem.DiskDamaged && (await Row()) is { Now: RowNow.Broken, Cause.Code: Problem.DiskDamaged }, "A damaged disk: the list says " + (await Row()).Now);
    work = window.Repair(linux, (await Row()).Cause!);
    await work.Run(default);
    Check(work.Now is { State: JobState.Failed, ProblemCode: Problem.DiskDamaged } && (await Row()).Cause!.Code == Problem.DiskDamaged, "A damaged disk after another try: " + work.Now.ProblemCode);
    await window.TakeBack(linux);
    world.Damaged.Clear();
    // The drive is full. Nothing is closed, and it says how much is missing.
    world.Room = 1;
    work = window.Repair(linux, new Problem(Problem.NoSpace));
    await work.Run(default);
    Check(work.Now is { State: JobState.Failed, ProblemCode: Problem.NoSpace } && (await Row()).Cause!.Code == Problem.NoSpace, "A full drive: " + work.Now.ProblemCode);
});

await Test("the window: a Linux of the first generation is converted by its button", async () =>
{
    using var world = await Pc();
    world.MakeOld("CentOS9");
    var (window, _) = Window(world, world.Reopen(), new NextStart());
    async Task<LinuxRow> Row() => (await window.Look(default)).Linux.Single(row => row.Name == "CentOS9");
    var row = await Row();
    Check(row is { Now: RowNow.OldKind, Cause.Code: Problem.FirstGeneration }, "The list says " + row.Now);
    // A disk with this name that is not from Windows' conversion stays, and the old one too.
    File.WriteAllText(row.Linux.Disk, "of the person");
    var work = window.Repair(row.Target, row.Cause!);
    await work.Run(default);
    Check(work.Now is { State: JobState.Failed, ProblemCode: Problem.FolderUsed } && File.ReadAllText(row.Linux.Disk) == "of the person", work.Now.ProblemCode);
    await window.TakeBack(row.Target);
    Check(File.Exists(row.Linux.Disk), "The file of the person is gone.");
    File.Delete(row.Linux.Disk);
    work = window.Repair(row.Target, row.Cause!);
    await work.Run(default);
    Check(work.Now.State == JobState.Done && (await Row()).Now is RowNow.Ready or RowNow.Running && world.Inside(world.Named("CentOS9")).SequenceEqual(today), $"{work.Now.State} {work.Now.ProblemCode}");
});

// "Two records have the identity ...": the row of a copy had the ID of the Linux that it came from. The window of 25 December ended each look with it, as long as the copy ran.
var orders = new Dictionary<string, (string Pc, Func<Manager, World, LinuxUse, IWork> Order)>
{
    ["copy"] = ("copy", (m, w, seen) => m.Copy(Centos(w), "Second", w.In("D/WSL/Second"), seen)),
    ["beside"] = ("restore", (m, w, _) => m.Beside(new Saved(Saved(w), new DateTime(2026, 12, 12), 1), "Second", w.In("D/WSL/Second"))),
    ["install"] = ("install", (m, w, _) => m.Install(new Wish(Distro.Ubuntu, "Second", w.In("D/WSL/Second"), "alex", false))),
    ["add a disk"] = ("add a disk", (m, w, _) => m.Add(m.Recognise(w.In("G/Found/old.vhdx"), default).GetAwaiter().GetResult(), "Second", false)),
    ["add a copy of a disk"] = ("bring a disk in as a copy", (m, w, _) => m.Add(m.Recognise(w.In("G/Found/old.vhdx"), default).GetAwaiter().GetResult(), "Second", true)),
    ["add a backup"] = ("restore", (m, w, _) => m.Add(m.Recognise(Saved(w), default).GetAwaiter().GetResult(), "Second", false)),
    ["go back"] = ("go-back", (m, w, seen) => m.GoBack(Centos(w), new Saved(Saved(w), new DateTime(2026, 12, 12), 1), seen)),
    ["backup"] = ("backup", (m, w, seen) => m.Backup(Centos(w), seen)),
    ["move"] = ("move", (m, w, seen) => m.Move(Centos(w), w.In("E/Linux/CentOS9"), seen)),
    ["shrink"] = ("shrink", (m, w, seen) => m.Shrink(Centos(w), true, seen)),
    ["remove"] = ("remove", (m, w, seen) => m.Remove(Centos(w), "CentOS9", seen)),
    ["take off the list"] = ("take off the list", (m, w, _) => m.TakeOff(Centos(w), "CentOS9")),
    ["repair"] = ("repair", (m, w, _) => m.Repair(Centos(w), new Problem(Problem.NoAnswer))),
    ["tools"] = ("tools", (m, w, _) => m.AddTools(Centos(w), [new Tool("git", "Git", 1, false)])),
    ["update"] = ("update", (m, w, _) => m.Update(Centos(w))),
    ["setup"] = ("setup", (m, w, _) => m.SetUp(Centos(w), SetupLevel.Core, false)),
    ["android"] = ("android", (m, w, _) => m.AddAndroid(Centos(w), false)),
    ["browser tests"] = ("browser-tests", (m, w, _) => m.AddBrowserTests(Centos(w), Alex + "/shop", true)),
    ["rebuild"] = ("rebuild", (m, w, seen) => m.Rebuild(Centos(w), new Wish(Distro.Ubuntu, "Second", w.In("D/WSL/Second"), "alex", false), m.DataOf(Centos(w), default).GetAwaiter().GetResult(), seen)),
};
foreach (var (kind, (pc, order)) in orders)
    await Test($"the window: at every moment of every job each row of the list has an ID of its own, {kind}", async () =>
    {
        bool makes = kind is "copy" or "beside" or "install" or "rebuild" || kind.StartsWith("add ");
        using var world = await PcFor(pc);
        var (window, _) = Window(world, world.Reopen(), new NextStart());
        var seen = kind is "copy" or "go back" or "backup" or "move" or "shrink" or "remove" or "rebuild" ? await window.Uses(Centos(world), default) : LinuxUse.None;
        var work = order(window, world, seen);
        int making = 0, looked = 0;
        string twice = "";
        bool looks = false;
        world.Meanwhile = where =>
        {
            if (looks) return;
            looks = true;
            IReadOnlyList<LinuxRow> rows;
            try { rows = window.Look(default).GetAwaiter().GetResult().Linux; looked++; }
            // The job holds the list of backups at this moment. Any other thread waits for it, only this one can't.
            catch (IOException error) when (error.Message.Contains("backups.lock")) { return; }
            finally { looks = false; }
            if (rows.Any(row => row.Now == RowNow.Making)) making++;
            if (rows.GroupBy(row => row.Id).FirstOrDefault(same => same.Count() > 1) is { } same) twice = $"{where}: {string.Join(", ", same.Select(row => $"{row.Name} {row.Now}"))}";
            else if (rows.GroupBy(row => row.Name).FirstOrDefault(same => same.Count() > 1) is { } named) twice = $"{where}: {named.Key} stands there twice, {string.Join(" and ", named.Select(row => row.Now))}";
        };
        await work.Run(default);
        world.Meanwhile = null;
        Check(work.Now.State == JobState.Done, $"{work.Now.State} {work.Now.ProblemCode} {work.Now.ProblemDetail}");
        Check(twice.Length == 0, twice);
        Check(looked > 5 && making > 0 == makes, $"The one that is being made was in the list {making} of {looked} times.");
        if (!makes) return;
        // The same after the power went at each moment. The window is new then and knows the job only from its note.
        int moments = world.Moments;
        await Parallel.ForEachAsync(Enumerable.Range(1, moments), side, async (at, _) =>
        {
            using var world = await PcFor(pc);
            var (window, _) = Window(world, world.Reopen(at), new NextStart());
            try { await order(window, world, LinuxUse.None with { Runs = true }).Run(default); }
            catch (PowerCut) { }
            Interlocked.Increment(ref cuts);
            (window, var _) = Window(world, world.Boot(), new NextStart());
            var rows = (await window.Look(default)).Linux;
            Check(rows.DistinctBy(row => row.Id).Count() == rows.Count && rows.DistinctBy(row => row.Name).Count() == rows.Count, $"cut at {at}: {string.Join(", ", rows.Select(row => $"{row.Name} {row.Now} {row.Id}"))}");
        });
    });

await Test("the window: after a refusal or a stop the next order begins, and only half results go", async () =>
{
    using var world = await Pc();
    var (window, _) = Window(world, world.Reopen(), new NextStart());
    // Something was started since the person looked.
    world.UsesTool = _ => Runs((40, "node"));
    var linux = Centos(world);
    var none = LinuxUse.None with { Runs = true };
    string before = world.Picture();
    var work = window.Backup(linux, none);
    await work.Run(default);
    Check(work.Now.ProblemCode == Problem.InUse && (await window.Look(default)).Linux.Single(row => row.Name == linux.Name).Work == work, "The row does not know its work: " + work.Now.ProblemCode);
    Check((await Refused(() => Task.FromResult(window.Backup(linux, none)))).Code == Problem.TargetBusy, "Two at once were allowed.");
    await window.TakeBack(linux);
    Check(world.Picture() == before && window.Unfinished().Count == 0, "Something else went as well.");
    world.UsesTool = _ => "ready\n";
    work = window.Backup(linux, none);
    await work.Run(default);
    Check(work.Now.State == JobState.Done && (await window.Look(default)).Linux.Single(row => row.Name == linux.Name) is { Work: null, Last: not null, Asks: BackupQuestion.None }, "The next one did not work: " + work.Now.ProblemCode);
});

await Test("the window: a copy that was cut off stands on the list until it goes on or is left", async () =>
{
    foreach (bool goesOn in (bool[])[true, false])
    {
        using var world = await Pc(runs: false);
        var (window, _) = Window(world, world.Reopen(), new NextStart());
        using var stop = new CancellationTokenSource();
        world.Meanwhile = where => { if (where.StartsWith("while copying")) stop.Cancel(); };
        var work = window.Copy(Centos(world), "Second", world.In("E/Linux/Second"), LinuxUse.None);
        await work.Run(stop.Token);
        world.Meanwhile = null;
        Check(work.Now.State == JobState.Stopped, "It was not stopped: " + work.Now.State);
        (window, _) = Window(world, world.Boot(), new NextStart());
        var rows = (await window.Look(default)).Linux;
        Check(rows.Single(row => row.Now == RowNow.Making) is { Name: "Second", Work: { IsRunning: false, GoesOn: false } cut } && rows.Count(row => row.Name == "Second") == 1, "It is not on the list, or twice.");
        work = rows.Single(row => row.Now == RowNow.Making).Work!;
        if (goesOn) await work.Run(default); else await work.GiveUp(default);
        rows = (await window.Look(default)).Linux;
        Check(rows.Any(row => row.Name == "Second" && row.Now != RowNow.Making) == goesOn && rows.All(row => row.Work is null) && Directory.Exists(world.In("E/Linux/Second")) == goesOn, $"Afterwards it is wrong, goes on: {goesOn}.");
    }
});

await Test("the window: every backup is in one list, and a person checks, describes, saves and removes one", async () =>
{
    using var world = await Pc(runs: false);
    var (window, desk) = Window(world, world.Reopen(), new NextStart());
    async Task<Saved> One(string file) => (await window.AllBackups(default)).Single(one => one.File == file);
    string file = Saved(world), name = Path.GetFileName(file);
    int before = (await window.AllBackups(default)).Count;
    // Those of a Linux that is gone are there too, found on another drive. The second search finds nothing new.
    Directory.CreateDirectory(world.In("E/Older"));
    foreach (string end in (string[])["", ".json"]) File.Copy(file + end, world.In("E/Older/Gone-20260101-101010.tar.gz" + end));
    Check(await window.FindBackups(default) == 1 && await window.FindBackups(default) == 0 && (await window.AllBackups(default)).Count == before + 1, "The search of all drives is wrong.");
    Check(await window.LookIn(world.In("E/Older")) == 1 && (await window.AllBackups(default)).Count == before + 1, "The folder has one, and it is in the list twice or not at all.");

    // The check says when it was, on the row of this file.
    var one = await One(file);
    var work = window.Check(one);
    Check(work.Linux == one.Id && one.Checked is null, "The row of the backup does not follow it.");
    await work.Run(default);
    Check(work.Now.State == JobState.Done && (await One(file)).Checked > DateTime.Now.AddMinutes(-5), "It was not checked: " + work.Now.ProblemCode);

    // One that was stopped stands there until it goes on, or until the person begins something else with this file.
    using (var stop = new CancellationTokenSource())
    {
        world.Meanwhile = _ => stop.Cancel();
        stop.Cancel();
        work = window.SaveTo(one, world.In("E/Kept"));
        await work.Run(stop.Token);
        world.Meanwhile = null;
    }
    (window, desk) = Window(world, world.Boot(), new NextStart());
    Check((await window.Look(default)).Loose is [{ Now.Kind: "copy-backup", IsRunning: false } cut] && cut.Linux == one.Id, "Nobody sees that it was stopped.");
    await window.TakeBack(one);
    Check((await window.Look(default)).Loose is [], "It is still there.");
    work = window.SaveTo(one, world.In("E/Kept"));
    await work.Run(default);
    Check(work.Now.State == JobState.Done && (await One(world.In("E/Kept/" + name))).Bytes == one.Bytes, "The second file is not in the list: " + work.Now.ProblemCode);

    await window.Describe(await One(file), "the good one");
    Check((await One(file)).Remark == "the good one", "The note is not there.");
    await window.ShowFile(file);
    Check(desk.Shown is [var shown] && shown == file, "Its file was not shown.");

    // Damage is an answer and no work that waits. It stands with the backup.
    string bad = world.In("E/Kept/" + name);
    var bytes = File.ReadAllBytes(bad);
    bytes[bytes.Length / 2] ^= 4;
    File.WriteAllBytes(bad, bytes);
    work = window.Check(await One(bad));
    await work.Run(default);
    Check(work.Now is { State: JobState.Failed, ProblemCode: Problem.BackupDamaged } && (await window.Look(default)).Loose is [] && (await One(bad)).Problem == Problem.BackupDamaged, "The damage is not told: " + work.Now.ProblemCode);

    // What was put there under the same name since is another backup, and stays.
    var seen = await One(bad);
    await window.TakeBack(seen);
    File.Delete(bad); File.Copy(file, bad);
    Check((await Refused(() => window.RemoveBackup(seen))) is { Code: Problem.TargetChanged } problem && problem.Facts["name"] == name && File.Exists(bad), "Another file was removed.");
    await window.RemoveBackup(await One(bad));
    Check(!File.Exists(bad) && File.Exists(file) && (await window.AllBackups(default)).All(left => left.File != bad), "It is still there, or more is gone.");

    // Its files can be taken out also when its Linux is gone.
    var gone = await One(world.In("E/Older/Gone-20260101-101010.tar.gz"));
    work = window.TakeOut(gone, ["/etc"], world.In("C/Downloads/Gone"));
    await work.Run(default);
    Check(work.Now.State == JobState.Done && Directory.Exists(world.In("C/Downloads/Gone")), "Nothing was taken out: " + work.Now.ProblemCode);
    // A note that was written before the backup is with it afterwards.
    work = window.Backup(Centos(world), LinuxUse.None, "before the update");
    await work.Run(default);
    Check(work.Now.State == JobState.Done && (await window.AllBackups(default)).Any(made => made.Remark == "before the update" && made.Linux == "CentOS9"), "The note is lost: " + work.Now.ProblemCode);
});

await Test("the window: Windows hears of missing automatic backups while the app is closed, and only once a week", async () =>
{
    using var world = await Pc(runs: false);
    var engine = world.Reopen();
    var now = DateTime.Now;
    engine.SetPlan(Centos(world), world.In("Backups"), null, 2);
    world.Unplug("Backups");
    await engine.RunPlans(now.AddDays(-5));
    await engine.RunPlans(now.AddDays(-1));
    var (window, _) = Window(world, engine, new NextStart());
    List<string> told = [], over = [];
    bool takes = false;
    Task Tell() => window.TellLate(row => { told.Add($"{row.Name} {row.Asks} {row.Plan?.Cause?.Code}"); return takes; }, row => over.Add(row.Name), default);
    await Tell();
    Check(told is ["CentOS9 Failed drive-gone"] && over is ["Debian"], "It says: " + string.Join(", ", told) + ". Over: " + string.Join(", ", over));
    takes = true;
    await Tell();
    Check(told.Count == 2, "Windows did not take it, and it is not said again.");
    await Tell();
    Check(told.Count == 2, "It comes every hour.");
    // Once it works again the message goes.
    world.PlugIn("Backups");
    await engine.RunPlans(now);
    over.Clear();
    await Tell();
    Check(told.Count == 2 && over.Contains("CentOS9"), "The old message stays.");
});

await Test("shutting down and updating WSL end only what the person saw, and never the work of this app", async () =>
{
    using var world = await Pc();
    world.Start(world.Named("Debian"));
    world.Offered = new Version(3, 0, 9);
    var engine = world.Reopen();
    world.UsesTool = linux => linux.Name == "Debian" ? Runs((40, "node")) : "ready\n";
    var seen = await engine.EndsWithWsl();
    world.UsesTool = linux => linux.Name == "Debian" ? Runs((40, "node"), (41, "python3")) : "ready\n";
    Check((await Refused(() => engine.ShutDown(seen))) is { Code: Problem.InUse } problem && problem.Facts["name"] == "Debian" && problem.Facts["programs"] == "python3" && world.ShutDowns == 0, "A program that was started since would have ended.");
    var update = engine.UpdateWsl(world.Offered, seen);
    await engine.Run(update);
    Check(update.Note is { State: JobState.Failed, ProblemCode: Problem.InUse } && world.ShutDowns == 0 && world.Installed != world.Offered, "The update did not ask again.");
    await engine.GiveUp(update);
    seen = await engine.EndsWithWsl();
    // A backup runs meanwhile.
    Problem? busy = null;
    world.Meanwhile = where => { if (busy is null && where.StartsWith("before stopping")) busy = Refused(() => engine.ShutDown(seen)).GetAwaiter().GetResult(); };
    await engine.Run(engine.Backup(Centos(world), world.In("Backups"), seen: await engine.Uses(Centos(world))));
    world.Meanwhile = null;
    Check(busy is { Code: Problem.TargetBusy } && busy.Facts["name"] == "CentOS9" && world.ShutDowns == 0, "A backup would have been cut off.");
    seen = await engine.EndsWithWsl();
    update = engine.UpdateWsl(world.Offered, seen);
    await engine.Run(update);
    Check(update.Note.State == JobState.Done && world.Installed == world.Offered && world.ShutDowns == 1, "It is not up to date: " + update.Note.ProblemCode);
    await engine.ShutDown(await engine.EndsWithWsl());
    Check(world.ShutDowns == 2 && world.All.All(linux => !world.IsRunning(linux)), "It still runs.");
});

await Test("repairing WSL puts back the same version, ends only what the person saw, and goes on after each cut", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    var version = world.Installed;
    world.UsesTool = _ => Runs((40, "node"));
    var repair = engine.RepairWsl([]);
    await engine.Run(repair);
    Check(repair.Note is { State: JobState.Failed, ProblemCode: Problem.InUse } && world.Repairs == 0 && world.ShutDowns == 0, "It did not ask: " + repair.Note.ProblemCode);
    await engine.GiveUp(repair);
    var seen = await engine.EndsWithWsl();
    // The person answers No to Windows, and then tries again.
    world.SaysNo = true;
    repair = engine.RepairWsl(seen);
    await engine.Run(repair);
    Check(repair.Note is { State: JobState.Failed, ProblemCode: Problem.PermissionDeclined } && world.Repairs == 0, "A No is another thing: " + repair.Note.ProblemCode);
    world.SaysNo = false;
    await engine.Run(repair);
    Check(repair.Note.State == JobState.Done && world.Repairs == 1 && world.Installed == version, $"{repair.Note.State} {repair.Note.ProblemCode}");
    // Windows does not have the package any more, or WSL is gone. Then Windows gets it anew.
    world.HasPackage = false; world.Installed = null; world.Offered = new Version(3, 0, 9);
    repair = engine.RepairWsl(await engine.EndsWithWsl());
    await engine.Run(repair);
    Check(repair.Note.State == JobState.Done && world.Repairs == 1 && world.Installed == world.Offered, $"Without the package: {repair.Note.State} {repair.Note.ProblemCode}");
    for (int at = 1; ; at++)
    {
        using var one = await Pc(runs: false);
        engine = one.Reopen(at);
        try { await engine.Run(engine.RepairWsl([])); break; }
        catch (PowerCut) { Interlocked.Increment(ref cuts); }
        engine = one.Boot();
        foreach (var open in engine.Unfinished()) { await engine.Run(open); Check(open.Note.State == JobState.Done && one.Repairs > 0, $"cut at {at}: {open.Note.State} {open.Note.ProblemCode}"); }
        Check(one.Inside(one.Named("CentOS9")).SequenceEqual(today), "A Linux changed.");
    }
});

await Test("another version of WSL is installed, also an earlier one, only from Microsoft, and goes on after each cut", async () =>
{
    byte[] package = Encoding.UTF8.GetBytes("WSL 3.0.6.0"), old = Encoding.UTF8.GetBytes("WSL 3.0.3.0"), wrong = Encoding.UTF8.GetBytes("something else");
    string Of(string version, byte[] file, bool isPreview, string day) => $$"""{"tag_name":"{{version}}","draft":false,"prerelease":{{(isPreview ? "true" : "false")}},"published_at":"{{day}}T10:00:00Z","assets":[{"name":"Microsoft.WSL_{{version}}.msixbundle","size":9,"browser_download_url":"https://github.com/microsoft/WSL/releases/download/{{version}}/x.msixbundle","digest":"sha256:{{new string('a', 64)}}"},{"name":"wsl.{{version}}.0.x64.msi","size":{{file.Length}},"browser_download_url":"https://github.com/microsoft/WSL/releases/download/{{version}}/wsl.{{version}}.0.x64.msi","digest":"sha256:{{Convert.ToHexStringLower(SHA256.HashData(file))}}"}]}""";
    Task<HttpResponseMessage> Net(World world, HttpRequestMessage ask)
    {
        string address = ask.RequestUri!.ToString();
        byte[]? file = address.Contains("3.0.6.0.x64") ? package : address.Contains("3.0.3.0.x64") ? old : address.Contains("3.0.1.0.x64") ? wrong : null;
        if (file is not null) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file) });
        // The newest stands last and one has no checksum: neither the order nor the gap may confuse anybody.
        return Task.FromResult(address.Contains("/releases") ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[" + Of("3.0.3", old, false, "2026-10-09") + "," + Of("3.0.1", wrong, false, "2026-09-29") + "," + Of("2.0.0", old, false, "2023-01-01").Replace("sha256:", "md5:") + "," + Of("3.0.6", package, false, "2026-12-20") + "," + Of("3.1.0", package, true, "2026-12-21") + "]") } : world.Answer(ask));
    }
    using var world = await Pc();
    world.Web = ask => Net(world, ask);
    var engine = world.Reopen();
    var all = await engine.WslReleases();
    Check(string.Join(" ", all.Select(one => one.Version)) == "3.1.0 3.0.6 3.0.3 3.0.1" && all[0].IsPreview && !all[1].IsPreview && all[1].Bytes == package.Length, "The versions: " + string.Join(" ", all.Select(one => one.Version)));
    Check(!all[1].IsTooOld && all[2].IsTooOld, "It does not say which one is too old for this program.");
    // A program runs that the person has not seen.
    world.UsesTool = _ => Runs((40, "node"));
    var job = engine.InstallWsl(all[1], []);
    await engine.Run(job);
    Check(job.Note is { State: JobState.Failed, ProblemCode: Problem.InUse } && world.Installed != new Version(3, 0, 6, 0), "It did not ask: " + job.Note.ProblemCode);
    await engine.GiveUp(job);
    foreach (var (one, version) in (IEnumerable<(WslRelease, Version)>)[(all[1], new(3, 0, 6, 0)), (all[2], new(3, 0, 3, 0))])
    {
        job = engine.InstallWsl(one, await engine.EndsWithWsl());
        await engine.Run(job);
        Check(job.Note.State == JobState.Done && world.Installed == version, $"{one.Version}: {job.Note.State} {job.Note.ProblemCode} {world.Installed}");
    }
    // The file has the right checksum and is no installer of Microsoft.
    job = engine.InstallWsl(all[3], await engine.EndsWithWsl());
    await engine.Run(job);
    Check(job.Note is { State: JobState.Failed, ProblemCode: Problem.NotInstaller } && world.Installed == new Version(3, 0, 3, 0), "It took another file: " + job.Note.ProblemCode);
    await engine.GiveUp(job);

    // Saved for later, and installed from there.
    job = engine.SaveInstaller(all[1], world.In("E/Kept"));
    await engine.Run(job);
    string saved = world.In("E/Kept/wsl.3.0.6.0.x64.msi");
    Check(job.Note.State == JobState.Done && File.ReadAllBytes(saved).SequenceEqual(package) && Directory.GetFiles(world.In("E/Kept")).Length == 1, "It is not saved: " + job.Note.ProblemCode);
    Check((await Refused(() => Task.FromResult(engine.SaveInstaller(all[1], world.In("E/Kept"))))).Code == Problem.BackupThere, "It would write over a file.");
    job = engine.InstallWsl(saved, await engine.EndsWithWsl());
    await engine.Run(job);
    Check(job.Note.State == JobState.Done && world.Installed == new Version(3, 0, 6, 0), "Not from the file: " + job.Note.ProblemCode);
    File.WriteAllText(world.In("E/Kept/other.msi"), "no");
    Check((await Refused(() => Task.FromResult(engine.InstallWsl(world.In("E/Kept/other.msi"), [])))).Code == Problem.NotInstaller, "Any file will do.");

    foreach (bool saves in (bool[])[false, true])
        for (int at = 1; ; at++)
        {
            using var one = await Pc(runs: false);
            one.Web = ask => Net(one, ask);
            engine = one.Reopen(at);
            string file = one.In("E/Kept/wsl.3.0.3.0.x64.msi");
            try { await engine.Run(saves ? engine.SaveInstaller(all[2], one.In("E/Kept")) : engine.InstallWsl(all[2], [])); break; }
            catch (PowerCut) { Interlocked.Increment(ref cuts); }
            engine = one.Boot();
            foreach (var open in engine.Unfinished()) { await engine.Run(open); Check(open.Note.State == JobState.Done && (saves ? File.ReadAllBytes(file).SequenceEqual(old) && Directory.GetFiles(one.In("E/Kept")).Length == 1 : one.Installed == new Version(3, 0, 3, 0)), $"{saves}, cut at {at}: {open.Note.State} {open.Note.ProblemCode}"); }
            Check(one.Inside(one.Named("CentOS9")).SequenceEqual(today), "A Linux changed.");
        }
});

await Test("turning on the part of Windows for Linux asks once, and says that a restart is needed", async () =>
{
    using var world = await Pc(runs: false);
    var engine = world.Reopen();
    int asked = world.Permissions;
    await engine.TurnOn();
    Check(world.Permissions == asked, "Everything is on and it asked.");
    world.HasPlatform = false; world.SaysNo = true;
    Check((await Refused(() => engine.TurnOn())).Code == Problem.PermissionDeclined, "A No is another thing.");
    world.SaysNo = false; asked = world.Permissions;
    Check((await Refused(() => engine.TurnOn())).Code == Problem.RestartNeeded && world.Permissions == asked + 1, "It did not ask exactly once.");
    engine = world.Boot();
    Check(world.HasPlatform, "It is not on after the restart.");
    world.IsPlatformOn = false;
    Check((await Refused(() => engine.TurnOn())).Code == Problem.RestartNeeded, "Turned off by another program, it stays off.");
});

await Test("a folder of Linux is found as a person writes it, and the small choices stay", async () =>
{
    using var world = await Pc(runs: false);
    var engine = world.Reopen();
    var target = Centos(world);
    string asked = "";
    world.FolderTool = folder => { asked = folder; return folder == "/none" ? "no" : "yes"; };
    foreach (var (written, full) in (IEnumerable<(string, string)>)[("~", Maria), ("", Maria), ("~/work", Maria + "/work"), ("work", Maria + "/work"), (" /var/www ", "/var/www"), (@"\\wsl.localhost\CentOS9\var\www", "/var/www"), (@"\\wsl$\centos9", "/")])
        Check(await engine.FolderIn(target, written, Maria) == full && asked == full, $"{written} became {asked}");
    Check((await Refused(() => engine.FolderIn(target, "/none", Maria))).Code == Problem.NoFolder, "A folder that is not there opens.");
    Check((await Refused(() => engine.FolderIn(target, @"\\wsl.localhost\Other\var", Maria))).Code == Problem.NoFolder, "The folder of another Linux opens in this one.");

    Check(engine.Choice("shell") == "", "It chose by itself.");
    engine.SetChoice("shell", "powershell"); engine.SetChoice("newer", "1"); engine.SetChoice("newer", "");
    engine = world.Reopen();
    Check(engine.Choice("shell") == "powershell" && engine.Choice("newer") == "", "The choice is lost.");

    string list = world.In("E/disks.json");
    File.WriteAllText(list, $$"""[{"Path":"D:\\Disks\\Data.vhdx","DistributionId":"{{target.Id}}","Title":"Photos"},{"Path":"D:\\Disks\\Old.vhdx","DistributionId":"{{target.Id}}","Title":null},{"Path":"D:\\Disks\\Free.vhdx","DistributionId":null},{"Path":"D:\\Disks\\Else.vhdx","DistributionId":"{{Guid.NewGuid()}}"}]""");
    Check(Engine.DisksOf(list, target.Id).Count == 2 && Engine.DisksOf(list, target.Id)[0].Name == "Photos", "The disks of WSL Disk Manager: " + Engine.DisksOf(list, target.Id).Count);
    File.WriteAllText(list, "[{"); Check(Engine.DisksOf(list, target.Id).Count == 0 && Engine.DisksOf(world.In("E/no.json"), target.Id).Count == 0, "A broken list is a problem.");
});

await Test("a repair or an update of WSL takes the place of one that failed, and never of one that runs", async () =>
{
    using var world = await Pc(runs: false);
    var engine = world.Reopen();
    world.SaysNo = true;
    var first = engine.RepairWsl([]);
    await engine.Run(first);
    Check(first.Note.State == JobState.Failed, first.Note.State.ToString());
    engine = world.Reopen();
    var second = engine.UpdateWsl(new Version(3, 0, 9), []);
    Check(engine.Unfinished().Single().Note.Id == second.Note.Id, "The failed one is still there.");
    using (File.Open(Path.Combine(engine.NotesFolder, second.Note.Id + ".lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
    {
        var busy = await Refused(() => Task.FromResult(engine.RepairWsl([])));
        Check(busy.Code == Problem.TargetBusy && busy.Facts["name"] == "WSL" && busy.Facts["waits"].Length == 0 && engine.Unfinished().Single().Note.Id == second.Note.Id, "Two install WSL at once.");
    }
    File.Delete(Path.Combine(engine.NotesFolder, second.Note.Id + ".lock"));
    world.SaysNo = false;
    var third = engine.RepairWsl([]);
    await engine.Run(third);
    Check(third.Note.State == JobState.Done && engine.Unfinished().Count == 0, $"{third.Note.State} {third.Note.ProblemCode}");
});

await Test("a command that is stopped, or whose result cannot be written, lets go of its pipe, so what still writes there ends", async () =>
{
    // Like WSL: not the command writes, but something that lives on when it ends.
    foreach (bool isFull in (bool[])[false, true])
    {
        string free = Path.Combine(Path.GetTempPath(), "pipe-" + Guid.NewGuid().ToString("N"));
        using var command = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/bin/sh", ["-c", $"(setsid sh -c 'cat /dev/zero 2>/dev/null; touch {free}' &); sleep 60"]) { RedirectStandardOutput = true })!;
        using var stop = new CancellationTokenSource();
        using Stream into = isFull ? new FileStream("/dev/full", FileMode.Open, FileAccess.Write) : Stream.Null;
        var takes = WslExe.Take(command, into, stop.Token);
        if (!isFull) { await Task.Delay(300); Check(!takes.IsCompleted, "Nothing was taken."); stop.Cancel(); }
        try { await takes; Check(false, "It ended well."); } catch (Exception error) when (error is OperationCanceledException or IOException) { }
        for (int look = 0; look < 100 && !File.Exists(free); look++) await Task.Delay(50);
        Check(File.Exists(free) && command.HasExited, isFull ? "The disk is full, and it still waits for a reader." : "It was stopped, and it still waits for a reader.");
        File.Delete(free);
    }
});

await Test("a repair of WSL that needs a restart of Windows says so, never begins one, and goes on after it when Linux needs it", async () =>
{
    // "/f" ignores "norestart", and then Windows restarts with everything that the person has open.
    string order = WslExe.Repairs(Guid.Parse("e2f2df19-7be3-4ec0-b8ba-6ee74e83c7ae"));
    Check(order.StartsWith("/i {e2f2df19-7be3-4ec0-b8ba-6ee74e83c7ae} ") && order.Contains("REINSTALL=ALL") && order.EndsWith("/norestart") && !order.Contains("/f"), order);
    using var world = await Pc(runs: false);
    var engine = world.Reopen();
    world.RepairWaits = true;
    var repair = engine.RepairWsl(await engine.EndsWithWsl());
    await engine.Run(repair);
    Check(repair.Note.State == JobState.Done && repair.Progress().Result?.GetValueOrDefault("restart") is { Length: > 0 }, $"{repair.Note.State} {repair.Note.ProblemCode}: nobody hears of the restart.");
    world.StartsAfterRestart = true;
    repair = engine.RepairWsl(await engine.EndsWithWsl());
    await engine.Run(repair);
    Check(repair.Note is { State: JobState.Failed, ProblemCode: Problem.RestartNeeded } && engine.AfterRestart().Count == 1, $"{repair.Note.State} {repair.Note.ProblemCode}: it does not wait for the restart.");
    // Pressing again, or opening the app again, is no restart. It neither repairs once more nor says that Linux is broken.
    engine = world.Reopen();
    await engine.Run(engine.AfterRestart().Single());
    Check(engine.AfterRestart().Count == 1 && world.Repairs == 2, "Without a restart it took the error of Linux for a result.");
    engine = world.Boot();
    var after = engine.AfterRestart().Single();
    await engine.Run(after);
    Check(engine.Unfinished().Count == 0 && world.Repairs == 2 && after.Progress() is { State: JobState.Done, Result: var said } && said?.GetValueOrDefault("restart") is null or "", "After the restart it is not done, it was repaired once more, or it asks for another restart.");
    // When Linux does not start after the restart either, the restart was not the reason. Windows has run for a while before it: two restarts within one minute look like one.
    world.Booted = DateTime.UtcNow.AddHours(-2);
    world.StartsAfterRestart = true;
    repair = engine.RepairWsl(await engine.EndsWithWsl());
    await engine.Run(repair);
    engine = world.Boot();
    world.StartsAfterRestart = true;
    var again = engine.AfterRestart().Single();
    await engine.Run(again);
    Check(again.Note is { State: JobState.Failed, ProblemCode: Problem.LinuxFailed }, $"{again.Note.State} {again.Note.ProblemCode}: it asks for a restart again and again.");
});

await Test("a folder that Windows protects is told apart from a file that is missing", () =>
{
    using var world = new World();
    string open = world.In("D/Open"), closed = world.In("D/Closed");
    Directory.CreateDirectory(open); Directory.CreateDirectory(closed);
    // Windows says "could not find file" when its protection stops a program from making one. So here the same error comes from both folders.
    Problem Said(string file, string about = "") => Files.Explain(new FileNotFoundException($"Could not find file '{file}'.", file), about);
    File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserExecute);
    try
    {
        var problem = Said(Path.Combine(closed, "new.tar.gz.half"));
        Check(problem.Code == Problem.AccessRefused && problem.Facts["folder"] == closed, $"{problem.Code} {problem.Facts.GetValueOrDefault("folder")}");
        Check(Said(Path.Combine(open, "gone.tar.gz")).Code == Problem.WindowsFailed && Directory.GetFileSystemEntries(open).Length == 0, "A missing file is called protected, or something stayed in the folder.");
        Check(Said(Path.Combine(open, "no", "where.txt")).Code == Problem.WindowsFailed, "A missing folder is called protected.");
        // Without a name in it only the folder of the job is known.
        Check(Files.Explain(new FileNotFoundException("Unable to find the specified file."), closed).Code == Problem.AccessRefused, "Without a name nobody finds the reason.");
    }
    finally { File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
    return Task.CompletedTask;
});

await Test("the window: in a folder where nothing can be saved the app opens, shows everything and begins no work", async () =>
{
    using var world = await Pc();
    string data = world.In("Closed");
    Directory.CreateDirectory(data);
    File.SetUnixFileMode(data, UnixFileMode.UserRead | UnixFileMode.UserExecute);
    try
    {
        var engine = new Engine(Path.Combine(data, "Linux"), world, new Files(world.At));
        var (window, _) = Window(world, engine, new NextStart());
        var linux = Centos(world);
        string before = world.Picture();
        Check((await window.Look(default)).Linux.Any(row => row.Name == linux.Name), "The list is not there.");
        await window.AllBackups(default);
        await window.RunPlans(default);
        foreach (var begin in (Func<Task>[])[() => Task.FromResult(window.Backup(linux, LinuxUse.None)), () => Task.FromResult(window.Remove(linux, linux.Name, LinuxUse.None)), () => window.SetPlan(linux, BackupPlan.Usual(world.In("Backups")))])
        {
            var problem = await Refused(begin);
            Check(problem.Code == Problem.AccessRefused && problem.Facts.GetValueOrDefault("own") == "1", $"{problem.Code}: it doesn't say that its own folder is the reason.");
        }
        Check(world.Picture() == before && window.Unfinished().Count == 0 && Directory.GetFileSystemEntries(data).Length == 0, "Something began without a note.");
    }
    finally { File.SetUnixFileMode(data, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
});

await Test("a new version of this app is only looked for, and a try-out hears of try-outs", async () =>
{
    using var world = await Pc(runs: false);
    var engine = world.Reopen();
    string said = "[]";
    var status = HttpStatusCode.OK;
    int asked = 0;
    world.Web = ask => { asked++; Check(ask.RequestUri!.ToString().StartsWith("https://api.github.com/repos/24vlh/wsl-manager/releases"), "It asks " + ask.RequestUri); return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(said) }); };
    Check(await engine.NewestApp("1.0.0-rc.1-preview") is null && asked == 1, "Nothing is there, and it names something.");
    string One(string tag, bool isTry = false, bool isDraft = false) => $$"""{"tag_name":"{{tag}}","prerelease":{{(isTry ? "true" : "false")}},"draft":{{(isDraft ? "true" : "false")}}}""";
    said = $"[{One("v1.0.0-rc.2", true)},{One("v1.0.0-rc.10", true)},{One("v9.0.0", isDraft: true)},{One("nightly")}]";
    Check(await engine.NewestApp("1.0.0-rc.1-preview") == new AppRelease("1.0.0-rc.10", true), "Newest: " + await engine.NewestApp("1.0.0-rc.1-preview"));
    Check(await engine.NewestApp("1.0.0") is null, "A finished one hears of a try-out.");
    said = $"[{One("v1.0.0")},{One("v1.0.0-rc.10", true)}]";
    Check(await engine.NewestApp("1.0.0-rc.10") == new AppRelease("1.0.0", true) && await engine.NewestApp("1.0.0") == new AppRelease("1.0.0", false) && await engine.NewestApp("1.1.0") == new AppRelease("1.0.0", false), "The order is wrong.");
    string[] order = ["1.0.0-alpha", "1.0.0-rc.1-preview", "1.0.0-rc.1-preview.2", "1.0.0-rc.1", "1.0.0-rc.1.build.8", "1.0.0-rc.2", "1.0.0-rc.10", "1.0.0", "1.0.1", "1.10.0"];
    for (int at = 1; at < order.Length; at++) Check(Engine.Compare(order[at - 1], order[at]) < 0 && Engine.Compare(order[at], order[at - 1]) > 0 && Engine.Compare(order[at], order[at]) == 0, order[at - 1] + " and " + order[at]);
    status = HttpStatusCode.NotFound;
    Check(await engine.NewestApp("1.0.0") is null, "A project that shows nothing yet.");
    status = HttpStatusCode.OK; said = "<html>";
    Check((await Refused(() => engine.NewestApp("1.0.0"))).Code == Problem.ServerRefused, "No list, and it says something.");
    (status, said) = (HttpStatusCode.ServiceUnavailable, "[]");
    Check(await Refused(() => engine.NewestApp("1.0.0")) is { Code: Problem.ServerRefused } busy && busy.Facts.ContainsKey("busy"), "A server that is only busy.");
    world.Web = _ => throw new HttpRequestException(HttpRequestError.NameResolutionError);
    Check((await Refused(() => engine.NewestApp("1.0.0"))).Code == Problem.NoInternet, "Without internet.");
});

await Test("the room of a Linux: what is empty and what can be loaded again", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    long disk = new FileInfo(world.Named("CentOS9").Disk).Length;
    Check(await engine.Room(Centos(world)) == new LinuxRoom(disk, disk - 1000, 300), "The room is wrong: " + await engine.Room(Centos(world)));
    world.RoomTool = _ => $"used\t{disk * 2}\npackages\t0\nready\n";
    Check(await engine.Room(Centos(world)) == new LinuxRoom(disk, 0, 0), "Less than nothing is empty.");
    world.RoomTool = _ => "ready\n";
    Check((await Refused(() => engine.Room(Centos(world)))).Code == Problem.LinuxFailed, "Without an answer it says something.");
});

await Test("a disk says which Linux is in it, and a data disk is none, without a start", () =>
{
    using var world = new World();
    string folder = world.In("G/Disks");
    Directory.CreateDirectory(folder);
    foreach (var (name, holds, system, release) in new[] { ("debian", DiskHolds.Linux, "debian", "13"), ("ubuntu", DiskHolds.Linux, "ubuntu", "24.04"), ("old", DiskHolds.Linux, "centos", "7"), ("spread", DiskHolds.Linux, "centos", "7"), ("data", DiskHolds.Other, "", ""), ("parts", DiskHolds.Other, "", "") })
    {
        string file = RealDisk(name, folder);
        byte[] before = SHA256.HashData(File.ReadAllBytes(file));
        Check(LinuxDisk.Look(file) == (holds, system, release), $"{name}: {LinuxDisk.Look(file)}");
        Check(new Files().Identity(file).Length == 36, "It has no ID.");
        Check(before.AsSpan().SequenceEqual(SHA256.HashData(File.ReadAllBytes(file))), "It was written to.");
        // Cut off or damaged anywhere: it says something or nothing, but it never ends the app.
        byte[] all = File.ReadAllBytes(file);
        var chance = new Random(1);
        for (int i = 0; i < 60; i++)
        {
            byte[] worse = i % 3 == 0 ? all[..chance.Next(all.Length)] : [.. all];
            for (int j = 0; j < 40 && worse.Length > 0 && i % 3 != 0; j++) worse[i % 3 == 1 ? chance.Next(worse.Length) : chance.Next(Math.Min(worse.Length, 4 << 20))] = (byte)chance.Next(256);
            File.WriteAllBytes(file, worse);
            var watch = Stopwatch.StartNew();
            _ = LinuxDisk.Look(file);
            Check(watch.Elapsed < TimeSpan.FromSeconds(3), $"{name} {i}: it took {watch.Elapsed}");
        }
        File.Delete(file);
    }
    Check(LinuxDisk.Look(world.In("G/none.vhdx")).Holds == DiskHolds.Unreadable, "A file that is gone.");
    return Task.CompletedTask;
});

await Test("a disk whose end is missing is called damaged, is not offered and is refused, and a thin one is well", async () =>
{
    using var world = await Pc(runs: false);
    var engine = world.Reopen();
    var (window, _) = Window(world, engine, new NextStart());
    int damaged = 0;
    foreach (string name in (string[])["debian", "ubuntu", "old", "spread", "data", "parts"])
    {
        string file = RealDisk(name, world.In("G/Cut/" + name));
        byte[] all = File.ReadAllBytes(file);
        var whole = LinuxDisk.Look(file);
        Check(whole.Holds != DiskHolds.Damaged, name + ": a whole one is called damaged.");
        // Only the last part is away, and its names can still be read. Windows refuses it all the same.
        File.WriteAllBytes(file, all[..^(1 << 20)]);
        var cut = LinuxDisk.Look(file);
        Check(cut.Holds == (whole.Holds == DiskHolds.Linux ? DiskHolds.Damaged : DiskHolds.Other), $"{name} cut: {cut}");
        if (cut.Holds != DiskHolds.Damaged) continue;
        damaged++;
        Check((await window.Recognise(file, default)).Problem == Problem.DiskDamaged, "The person is not told.");
        var disk = engine.DiskIn(file)!;
        Check((await Refused(() => { engine.AddDisk(disk, "Cut", true); return Task.CompletedTask; })).Code == Problem.DiskDamaged && (await Refused(() => { engine.BringDisk(disk, "Cut", world.In("D/Cut"), true); return Task.CompletedTask; })).Code == Problem.DiskDamaged, "It is taken.");
        // A file that is longer than it has to be lost nothing.
        File.WriteAllBytes(file + ".long.vhdx", [.. all, .. new byte[3 << 20]]);
        Check(LinuxDisk.Look(file + ".long.vhdx") == whole, "A longer one: " + LinuxDisk.Look(file + ".long.vhdx"));
        File.Delete(file + ".long.vhdx");
    }
    Check(damaged == 4, "Damaged: " + damaged);
    Check((await window.Others(default)).All(one => !one.File.Contains("Cut")), "One of them is offered.");
    var lost = (await window.LostDisks(default)).Where(one => one.File.Contains("Cut")).ToArray();
    Check(lost.Length == 4 && lost.All(one => one.IsDamaged), "Health says: " + string.Join(", ", lost.Select(one => $"{one.Name} {one.IsDamaged}")));
});

await Test("a disk of another account is named with it, and only a copy can be made", async () =>
{
    using var world = await Pc(runs: false);
    string file = RealDisk("debian", world.In("G/Theirs")), mine = RealDisk("ubuntu", world.In("G/Mine"));
    world.Account = one => one.Contains("Theirs") ? "Maria" : "";
    var engine = world.Reopen();
    var (window, _) = Window(world, engine, new NextStart());
    var found = await window.Others(default);
    Check(found.Single(one => one.File == file).Account == "Maria" && found.Single(one => one.File == mine).Account == "" && (await window.Recognise(file, default)).Account == "Maria", "It is not named.");
    Check((await Refused(() => { engine.AddDisk(engine.DiskIn(file)!, "Theirs", true); return Task.CompletedTask; })).Code == Problem.OtherAccount, "It is used where it lies.");
    engine.BringDisk(engine.DiskIn(file)!, "Theirs", world.In("D/Theirs"), true);
});

await Test("developer tools: which are there, only what was ticked comes, and what ended it has a name", async () =>
{
    using var world = await Pc(runs: false);
    var engine = world.Reopen();
    world.ToolsThere[Centos(world).Id] = ["git"];
    string List(IReadOnlyList<LinuxTool> all) => string.Join(" ", all.Select(tool => $"{tool.Id}:{(tool.IsThere ? "there" : tool.Bytes)}"));
    Check(List(await engine.Tools(Centos(world))) == "git:there node:5000000 python:5000000 podman:5000000 build:5000000", "Named: " + List(await engine.Tools(Centos(world))));
    var job = engine.AddTools(Centos(world), ["podman", "node"]);
    await engine.Run(job);
    Check(job.Note.State == JobState.Done && world.ToolsThere[Centos(world).Id].SetEquals(["git", "node", "podman"]), "Added: " + string.Join(" ", world.ToolsThere[Centos(world).Id]) + " " + job.Note.ProblemCode);
    foreach (var (end, code) in new[] { (10, Problem.NoInternet), (11, Problem.ServerRefused), (12, Problem.LinuxFull), (13, Problem.ToolsBusy), (14, Problem.NotProved), (1, Problem.LinuxFailed) })
    {
        world.ToolsEnd = end;
        job = engine.AddTools(Centos(world), ["build"]);
        await engine.Run(job);
        Check(job.Note is { State: JobState.Failed } && job.Note.ProblemCode == code, $"{end}: {job.Note.State} {job.Note.ProblemCode}");
        world.ToolsEnd = 0;
        await engine.Run(job);
        Check(job.Note.State == JobState.Done, "It did not go on after " + code);
        world.ToolsThere[Centos(world).Id].Remove("build");
    }
    // Another system, and an older version of the same one.
    foreach (var (system, called) in new[] { ("arch:", "Arch Linux"), ("centos:9", "CentOS Stream 9") })
    {
        world.SystemId = _ => $"{system}\n{called}";
        Check((await Refused(() => engine.Tools(Centos(world)))) is { Code: Problem.NoTools } none && none.Facts["system"] == called && none.Facts["systems"].Split(", ").Order().SequenceEqual(["CentOS Stream 10", "Debian", "Ubuntu"]), "It has scripts for " + called);
    }
    // The program itself holds the scripts of "wsl" for the three systems that it installs.
    foreach (var system in Enum.GetValues<Distro>())
        Check(new Engine(world.In("Data"), world).ToolFiles(system) is { Count: 5 } own && Encoding.UTF8.GetString(own["system.sh"]).Contains($"SYSTEM_ID={system.ToString().ToLowerInvariant()}:") && Encoding.UTF8.GetString(own["bootstrap-wsl.sh"]).Contains("--tools="), "The scripts are missing for " + system);
});

await Test("developer tools: more of them, their versions, what comes along, newer ones, and the two settings", async () =>
{
    using var world = await Pc(runs: false);
    var engine = world.Reopen();
    var linux = Centos(world);
    world.ToolsThere[linux.Id] = ["gh"];
    var all = await engine.MoreTools(linux);
    Check(all.Select(tool => tool.Id).SequenceEqual([.. Engine.MoreToolNames, .. Engine.ToolSettings]), "Named: " + string.Join(" ", all.Select(tool => tool.Id)));
    Check(all.Single(tool => tool.Id == "codex") is { IsThere: false, Version: "2.0", Bytes: 3_000_000, Brings: ["node", "pnpm"] } && all.Single(tool => tool.Id == "gh") is { IsThere: true, Version: "1.2", Brings.Count: 0 }, "What comes along is not said.");
    var job = engine.UpdateTools(linux, ["gh", "node"]);
    await engine.Run(job);
    Check(job.Note.State == JobState.Done && world.Asked.SequenceEqual(["update node,gh"]), "Asked: " + string.Join(" / ", world.Asked));
    job = engine.AddTools(linux, ["guard", "prompt"]);
    await engine.Run(job);
    Check(job.Note.State == JobState.Done && world.ToolsThere[linux.Id].Contains("guard"), job.Note.ProblemCode);
    await engine.TurnOff(linux, "guard");
    Check(!world.ToolsThere[linux.Id].Contains("guard") && world.ToolsThere[linux.Id].Contains("prompt"), "It is still on, or both are off.");
    foreach (Action wrong in (Action[])[() => engine.AddTools(linux, ["vim"]), () => engine.AddTools(linux, []), () => engine.TurnOff(linux, "node").GetAwaiter().GetResult()])
        try { wrong(); Check(false, "Something else was accepted."); } catch (ArgumentException) { }
});

await Test("versions: each maker's own way to say them becomes at most three lines, the recommended one first", () =>
{
    string Said(IReadOnlyList<ToolVersion> all) => string.Join(", ", all.Select(one => one.Id == one.Name ? one.Id : $"{one.Id}={one.Name}"));
    foreach (var (versions, isExact, said) in new (string, bool, string)[]
    {
        ("20.3.1 21.2.0 21.10.4 22.3.0 22.4.0-rc.1 23.0.0-next.2", false, "22=22.3, 21=21.10, 20=20.3"),
        ("0.178.0 0.179.1 0.179.0 0.180.0 0.177.2", false, "0.180, 0.179, 0.178"),
        ("2.1.332-1 2.1.345-1 2.1.352-1 2.1.9-1", false, "2.1.352, 2.1.345, 2.1.332"),
        ("2.108.0 2.107.0 2.106.1 2.106.0", true, "2.108.0, 2.107.0, 2.106.1"),
        ("7.6.11-1.deb 7.7.0-1.deb 7.7.1-1.deb", false, "7.7, 7.6"),
        ("5.1.0", false, "5.1.0"), ("", false, ""), ("what 1.2", false, "")
    })
        Check(Said(Versions.Lines(versions.Split(' '), isExact)) == said, $"{versions}: {Said(Versions.Lines(versions.Split(' '), isExact))}");
    const string nodes = """{"v0.12":{"start":"2015-02-06","end":"2016-12-31"},"v20":{"start":"2023-04-18","lts":"2023-10-24","end":"2026-04-30"},"v22":{"start":"2024-04-24","lts":"2024-10-29","end":"2027-04-30"},"v24":{"start":"2025-05-06","lts":"2025-10-28","end":"2028-04-30"},"v26":{"start":"2026-04-22","lts":"2026-10-28","end":"2029-04-30"},"v27":{"start":"2027-04-20","end":"2030-04-30"}}""";
    Check(Said(Versions.Node(nodes, new DateTime(2027, 1, 2))) == "26=26 LTS, 24=24 LTS, 22=22 LTS", Said(Versions.Node(nodes, new DateTime(2027, 1, 2))));
    Check(Said(Versions.Node(nodes, new DateTime(2026, 6, 1))) == "24=24 LTS, 26, 22=22 LTS", "Before its long support: " + Said(Versions.Node(nodes, new DateTime(2026, 6, 1))));
    return Task.CompletedTask;
});

await Test("versions of tools: what each maker has is offered, without one of them the page still comes, and the chosen one is kept", async () =>
{
    using var world = await Pc(runs: false);
    var linux = Centos(world);
    static HttpResponseMessage Text(string text, bool isPacked = false)
    {
        if (!isPacked) return new(HttpStatusCode.OK) { Content = new StringContent(text) };
        using var packed = new MemoryStream();
        using (var pack = new System.IO.Compression.GZipStream(packed, System.IO.Compression.CompressionLevel.Fastest)) pack.Write(Encoding.UTF8.GetBytes(text));
        return new(HttpStatusCode.OK) { Content = new ByteArrayContent(packed.ToArray()) };
    }
    bool isSlow = false, isOff = false;
    int asked = 0;
    world.Web = async ask =>
    {
        Interlocked.Increment(ref asked);
        if (isOff) throw new HttpRequestException(HttpRequestError.NameResolutionError, "No such host");
        if (isSlow) await Task.Delay(Timeout.Infinite, default(CancellationToken)).WaitAsync(TimeSpan.FromSeconds(3));
        return ask.RequestUri!.ToString() switch
        {
            var at when at.EndsWith("schedule.json") => Text("""{"v24":{"start":"2025-05-06","lts":"2025-10-28","end":"2099-04-30"},"v26":{"start":"2026-04-22","lts":"2026-10-28","end":"2099-04-30"}}"""),
            var at when at.EndsWith("releases.atom") => Text("<title>Release notes from cli</title><title>GitHub CLI 2.108.0</title><title>GitHub CLI 2.107.0</title><title>GitHub CLI 2.109.0-pre</title>"),
            var at when at.EndsWith("repomd.xml") => Text("""<data type="primary"><location href="repodata/1-primary.xml.gz"/></data>"""),
            var at when at.Contains("rhel/10") => Text("""<name>powershell</name><arch>x86_64</arch><version epoch="0" ver="7.6.3" rel="1.rh"/><name>powershell</name><arch>x86_64</arch><version epoch="0" ver="7.7.1" rel="1.rh"/><name>powershell-lts</name><arch>x86_64</arch><version epoch="0" ver="7.6.3" rel="1.rh"/>""", true),
            var at when at.Contains("downloads.claude.ai") => Text("""<name>claude-code</name><arch>x86_64</arch><version epoch="0" ver="2.1.352" rel="1"/><name>claude-code</name><arch>x86_64</arch><version epoch="0" ver="2.1.345" rel="1"/>""", true),
            var at when at.EndsWith("/typescript") => new(HttpStatusCode.InternalServerError),
            _ => Text("""{"dist-tags":{"latest":"22.3.0"},"versions":{"21.2.0":{},"21.3.0":{"deprecated":"broken"},"22.3.0":{},"23.0.0":{}}}""", true)
        };
    };
    string Offered(IReadOnlyList<LinuxTool> all) => string.Join("; ", all.Where(tool => tool.Versions.Count > 0).Select(tool => $"{tool.Id} {string.Join(",", tool.Versions.Select(one => one.Name))}"));
    var engine = world.Reopen();
    Check(Offered(await engine.Tools(linux)) == "node 26 LTS,24 LTS", "Offered: " + Offered(await engine.Tools(linux)));
    string more = Offered(await engine.MoreTools(linux));
    Check(more == "pnpm 22.3,21.2; angular 22.3,21.2; nest 22.3,21.2; powershell 7.7,7.6 LTS; gh 2.108.0,2.107.0; codex 22.3,21.2; claude 2.1.352,2.1.345", "Offered: " + more);
    world.ToolsThere[linux.Id] = ["node"];
    Check(Offered(await engine.Tools(linux)).Length == 0, "One that is there is offered in another version.");
    world.ToolsThere[linux.Id] = [];
    int before = asked;
    await engine.Tools(linux);
    Check(asked == before, "The same maker is asked again at once.");
    isOff = true;
    Check(await world.Reopen().Tools(linux) is { Count: 5 } none && Offered(none).Length == 0, "Without internet the page does not come.");
    (isOff, isSlow) = (false, true);
    var patient = world.Reopen();
    patient.VersionPatience = TimeSpan.FromMilliseconds(100);
    var clock = Stopwatch.StartNew();
    Check((await patient.Tools(linux)).Count == 5 && clock.Elapsed < TimeSpan.FromSeconds(2), "The page waits for a maker that does not answer.");
    isSlow = false;

    var job = engine.AddTools(linux, ["node", "angular", "gh"], new Dictionary<string, string> { ["node"] = "24", ["angular"] = "21" });
    await engine.Run(job);
    string Kept() => string.Join(",", world.Lines[linux.Id].Select(line => $"{line.Key}={line.Value}"));
    Check(job.Note.State == JobState.Done && Kept() == "angular=21,node=24", $"{job.Note.State} {job.Note.ProblemCode} {job.Note.ProblemDetail} {Kept()}");
    await engine.Run(engine.UpdateTools(linux, ["node", "angular"]));
    Check(Kept() == "angular=21,node=24", "An update forgets the choice: " + Kept());
    world.ToolsThere[linux.Id].Remove("angular");
    await engine.Run(engine.AddTools(linux, ["angular"]));
    Check(Kept() == "node=24", "The newest was wanted, and the old choice still counts: " + Kept());
    (world.Added, _) = ("7.7.1", world.ToolsThere[linux.Id].Remove("powershell"));
    job = engine.AddTools(linux, ["powershell"], new Dictionary<string, string> { ["powershell"] = "7.6" });
    await engine.Run(job);
    Check(job.Note is { State: JobState.Failed, ProblemCode: Problem.NotProved }, $"Another version than the chosen one counts as good: {job.Note.State} {job.Note.ProblemCode}");
    foreach (var (tool, version) in new[] { ("git", "2"), ("python", "3.13"), ("node", "24; reboot"), ("node", "lts"), ("gh", "2.1.0") })
        try { engine.AddTools(linux, ["git", "python", "node"], new Dictionary<string, string> { [tool] = version }); Check(false, $"{tool} {version} was accepted."); } catch (ArgumentException) { }

    // The scripts of "wsl" are as they are. Each place where they order a version has to be found, or the newest would come without a word.
    foreach (var system in Enum.GetValues<Distro>())
    {
        var files = new Engine(world.In("Data"), world).ToolFiles(system);
        Check(ReferenceEquals(Engine.Held(files, []), files) && ReferenceEquals(Engine.Held(files, ["vim=1", "node=$(id)", ""]), files), $"{system}: the files change without a choice.");
        var held = Engine.Held(files, ["node=22", "pnpm=11", "typescript=6", "angular=21", "nest=11", "codex=0.179"]);
        string script = Encoding.UTF8.GetString(held["bootstrap-wsl.sh"]), own = Encoding.UTF8.GetString(held["system.sh"]);
        Check(!script.Contains("pnpm@latest") && Regex.Count(script, "pnpm@11 --activate") == 2 && Regex.IsMatch(script, "(?m)^ *run_node su - .*pnpm@11") && Regex.Count(script, @"pnpm --version.*\. != 11\.\*") == 1, $"{system}: pnpm is not ordered in its version.");
        Check(script.Contains("pnpm add -g typescript@6 @nestjs/cli@11 @angular/cli@21\n") && script.Contains("pnpm add -g @openai/codex@0.179\n") && script.Contains("pnpm add -g \"${node_packages[$tool]}${lines[$tool]:+@${lines[$tool]}}\""), $"{system}: a tool of pnpm is not ordered in its version.");
        Check(script.Contains("registry.npmjs.org/${node_packages[$1]}/latest"), $"{system}: the look for the newest changed.");
        Check(own.Contains("[node]=22") && own.EndsWith(Engine.Script("versions.sh")[Engine.Script("common.sh").Length..]), $"{system}: the lines are not there.");
        Check(system == Distro.CentOS || own.Contains("add_node_source() {") && own.Contains("/node_24.x "), $"{system}: the source of Node.js has another form, so versions.sh does not find it.");
    }
});

await Test("a complete setup: what is wrong is named, it is done, checked and brought up to date, and a person logs in", async () =>
{
    using var world = await Pc(runs: false);
    var engine = world.Reopen();
    var linux = Centos(world);
    var found = await engine.CheckSetup(linux, SetupLevel.Core);
    Check(found is [{ Id: "login", IsGood: false, Detail: "alex" }, { Id: "git", IsGood: false, Detail: "git version 2.5" }, { Id: "node" }, { Id: "browser", Detail: "" }], "Found: " + string.Join(", ", found));
    world.NeedsStart = true;
    var job = engine.SetUp(linux, SetupLevel.Core);
    await engine.Run(job);
    Check(job.Note.State == JobState.Done && job.Note.Facts.GetValueOrDefault("again", "") == "again" && (await engine.CheckSetup(linux, SetupLevel.Core)).All(part => part.IsGood), $"{job.Note.State} {job.Note.ProblemCode} {job.Note.Facts.GetValueOrDefault("again", "")}");
    world.NeedsStart = false;
    job = engine.SetUp(linux, SetupLevel.Core, update: true);
    await engine.Run(job);
    Check(job.Note.State == JobState.Done && job.Note.Facts.GetValueOrDefault("again", "").Length == 0 && world.Asked.SequenceEqual(["update core"]), "Asked: " + string.Join(" / ", world.Asked));
    world.ToolsEnd = 10;
    job = engine.SetUp(linux, SetupLevel.Full);
    await engine.Run(job);
    Check(job.Note is { State: JobState.Failed, ProblemCode: Problem.NoInternet }, job.Note.ProblemCode);
    world.ToolsEnd = 0;
    await engine.Run(job);
    Check(job.Note.State == JobState.Done, "It did not go on.");
    // One that only has the administrator needs a login first.
    var bare = world.Put("Bare", "D/WSL/Bare", "root", other);
    Check((await Refused(() => engine.CheckSetup(Target.Of(bare), SetupLevel.Linux))).Code == Problem.NeedsLogin, "It is set up for nobody.");
    // Each thing that the scripts of "wsl" check has a name here, so that the window can say it.
    foreach (var system in Enum.GetValues<Distro>())
    {
        string script = Encoding.UTF8.GetString(new Engine(world.In("Data"), world).ToolFiles(system)["bootstrap-wsl.sh"]);
        var texts = Regex.Matches(script, "^ *(?:! \\$verify \\|\\| |.*do )?check (?:'([^']+)'|\"([^\"]+)\")", RegexOptions.Multiline).Select(match => match.Groups[1].Value + match.Groups[2].Value.Replace("$user", "alex").Replace("$unit", "x.service")).ToList();
        Check(texts.Count > 15, $"{system}: only {texts.Count} are found.");
        foreach (string text in texts) Check(Engine.Part(text + ": 1.2.3", true) is { Id.Length: > 0 } part && Engine.SetupParts.Contains(part.Id), $"{system}: nothing is called \"{text}\"");
        foreach (string name in Engine.ToolNames.Concat(Engine.MoreToolNames).Concat(Engine.ToolSettings)) Check(Regex.IsMatch(script, $"\\b{name}\\b"), $"{system}: the script does not know {name}");
    }
});

await Test("Android and browser tests: what is there, what is asked, and what ended it has a name", async () =>
{
    using var world = await Pc(runs: false);
    var engine = world.Reopen();
    var linux = Centos(world);
    Check(await engine.Android(linux) == new AndroidTools(false, "/opt/android-sdk", "36", "36.0.0"), "Found: " + await engine.Android(linux));
    foreach (var (end, said, code) in new[] { ("10", "x", Problem.NoInternet), ("11", "x", Problem.ServerRefused), ("12", "x", Problem.LinuxFull), ("13", "x", Problem.ToolsBusy), ("1", "x", Problem.LinuxFailed), ("3", "Supported here: CentOS Stream 10, Ubuntu 24.04 and Debian 13 or newer. Found arch 0.", Problem.NoTools) })
    {
        (world.ExtraEnd, world.ExtraSaid) = (end, said);
        var job = engine.AddAndroid(linux);
        await engine.Run(job);
        Check(job.Note is { State: JobState.Failed } && job.Note.ProblemCode == code, $"{end}: {job.Note.State} {job.Note.ProblemCode}");
        if (code == Problem.NoTools) Check(job.Note.ProblemFacts["system"] == "arch 0" && job.Note.ProblemFacts["systems"] == "CentOS Stream 10, Ubuntu 24.04 and Debian 13", string.Join(" / ", job.Note.ProblemFacts));
        world.ExtraEnd = "0";
        await engine.Run(job);
        Check(job.Note.State == JobState.Done && (await engine.Android(linux)).IsThere, "It did not go on after " + code);
        world.ExtraThere.Clear();
    }
    world.Asked.Clear();
    await engine.Run(engine.AddAndroid(linux, update: true));
    Check(world.Asked.Contains(Engine.AndroidScript + " --install --update"), string.Join(" / ", world.Asked));
    world.ProjectsTool = "project\t" + Alex + "/shop\tshop\t@playwright/test\nproject\t/data/site\t\t\nready\n";
    Check(await engine.Projects(linux) is [{ Folder: "/data/site", Playwright: "" }, { Folder: Alex + "/shop", Name: "shop", Playwright: "@playwright/test" }], "The projects are others.");
    world.Asked.Clear();
    await engine.Run(engine.AddBrowserTests(linux, Alex + "/shop"));
    Check(world.Asked.SequenceEqual([$"{Engine.BrowserScript} --install --project-dir={Alex}/shop --browsers=chromium", $"{Engine.BrowserScript} --verify --project-dir={Alex}/shop --browsers=chromium"]), string.Join(" / ", world.Asked));
    // Without Node.js and pnpm it says so at once, and nothing is installed before.
    world.HasNode = false; world.Asked.Clear();
    Check(await Refused(() => engine.Projects(linux)) is { Code: Problem.ToolMissing } missing && missing.Facts["tool"] == "pnpm", "It offers projects that it cannot serve.");
    var late = engine.AddBrowserTests(linux, Alex + "/shop");
    await engine.Run(late);
    Check(late.Note.ProblemCode == Problem.ToolMissing && world.Asked.All(asked => !asked.StartsWith(Engine.BrowserScript)), late.Note.ProblemCode + " " + string.Join(" / ", world.Asked));
    world.HasNode = true;
    await engine.Run(late);
    Check(late.Note.State == JobState.Done, "It did not go on with Node.js.");
    foreach (string bad in (string[])["shop", "/a\nb"]) Check((await Refused(() => Task.FromResult(engine.AddBrowserTests(linux, bad)))).Code == Problem.NameWrong, "Accepted: " + bad);
});

await Test("Codex, GitHub, Git and the programs of a Linux", async () =>
{
    using var world = await Pc(runs: false);
    var engine = world.Reopen();
    var linux = Centos(world);
    Check(await engine.CheckCodex(linux) is { IsGood: true, Said: "all is well" }, "Codex is well.");
    (world.ExtraEnd, world.ExtraSaid) = ("1", "Not signed in");
    Check(await engine.CheckCodex(linux) is { IsGood: false, Problem: "Not signed in" }, "It does not say what is wrong.");
    world.ExtraEnd = "0";

    Check((await Refused(() => engine.GitHubAccount(linux))) is { Code: Problem.ToolMissing } without && without.Facts["tool"] == "gh", "Without GitHub CLI nobody can be signed in, and that is something else than signed out.");
    world.ToolsThere[linux.Id] = ["gh"];
    Check(await engine.GitHubAccount(linux) == "", "Somebody is signed in.");
    world.Person = command => { world.GitHub = "maria-p"; return command is ["env", "GH_BROWSER=/mnt/c/Windows/explorer.exe", "gh", "auth", "login", ..]; };
    Check(await engine.SignInToGitHub(linux) && await engine.GitHubAccount(linux) == "maria-p", "Nobody is signed in.");
    world.GitHub = ""; world.Person = _ => false;
    Check(!await engine.SignInToGitHub(linux), "A closed window counts.");

    Check((await engine.Git(linux)).Version == "" && (await Refused(() => engine.SetGit(linux, "Maria", "maria@example.org", null))) is { Code: Problem.ToolMissing } none && none.Facts["tool"] == "git", "Without Git.");
    world.GitIs["version"] = "2.51.0";
    world.GitKeys = "key\t" + Alex + "/.ssh/id_ed25519\tSHA256:abc\tmaria@pc (ED25519)\n";
    Check(await engine.Git(linux) is { Version: "2.51.0", Name: "", Signs: false, IsUsual: false, HasKey: false, Keys: [{ File: Alex + "/.ssh/id_ed25519", Fingerprint: "SHA256:abc", About: "maria@pc (ED25519)" }] }, "Before: " + await engine.Git(linux));
    var now = await engine.SetGit(linux, " Maria Popescu ", "maria@example.org", null);
    Check(now is { Name: "Maria Popescu", Address: "maria@example.org", Signs: false, IsUsual: false } && world.Asked.All(asked => !asked.StartsWith("git-")), "Only the name: " + now);
    now = await engine.SetGit(linux, "Maria", "12+maria@users.noreply.github.com", Alex + "/.ssh/id_ed25519", GitSettings.Usual);
    Check(now is { Name: "Maria", Signs: true, Format: "ssh", Key: Alex + "/.ssh/id_ed25519", HasKey: true, IsUsual: true, IsClear: false }, "All of it: " + now);
    now = await engine.SetGit(linux, "Maria", "maria@example.org", "");
    Check(!now.Signs && now.IsUsual, "It still signs: " + now);
    world.GitKeys += "key\tgpg:89ABCDEF01234567\t0123456789ABCDEF0123456789ABCDEF01234567\tMaria Popescu <maria@example.org>\n";
    now = await engine.SetGit(linux, "Maria", "maria@example.org", "gpg:89ABCDEF01234567", GitSettings.Clear);
    Check(now is { Signs: true, Key: "gpg:89ABCDEF01234567", HasKey: true, IsUsual: true, IsClear: true }, "With a key of GnuPG: " + now);
    // Git may hold its whole fingerprint, or a key that is gone.
    world.GitIs["user.signingkey"] = "0x0123456789abcdef0123456789abcdef01234567!";
    Check(await engine.Git(linux) is { Key: "gpg:89ABCDEF01234567", HasKey: true }, "The same key by its fingerprint.");
    world.GitIs["user.signingkey"] = "FFFFFFFFFFFFFFFF";
    Check(await engine.Git(linux) is { Signs: true, Key: "FFFFFFFFFFFFFFFF", HasKey: false }, "A key that is gone.");
    foreach (var (name, address) in new[] { ("", "a@b"), ("Maria\nx", "a@b"), ("Maria <x>", "a@b"), ("Maria", "maria"), ("Maria", "a b@c") }) Check((await Refused(() => engine.SetGit(linux, name, address, null))).Code == Problem.NameWrong, $"Accepted: {name} {address}");
    Check((await Refused(() => engine.SetGit(linux, "Maria", "a@b", Alex + "/.ssh/other"))).Code == Problem.TargetChanged, "A key that is not there.");

    world.ProgramsTool = "program\t1\tgit\t2.51-1\t5000\tfast revision control\nprogram\t0\tbash\t5.3\t9000\tthe shell\nnode\t1\ttypescript\t6.1.0\t0\t\nready\n";
    Check(await engine.Programs(linux) is [{ Name: "bash", IsChosen: false, Bytes: 9000 }, { Name: "git", Version: "2.51-1", IsChosen: true, About: "fast revision control" }, { Name: "typescript", IsNode: true }], "The programs are others.");
    world.ProgramsTool = "missing apt or dnf\n";
    Check((await Refused(() => engine.Programs(linux))).Code == Problem.LinuxFailed, "A Linux without a list has no programs.");
});

await Test("folders that the person chose: they stay, belong to one Linux each, and go along after going back", async () =>
{
    using var world = await Pc(runs: false);
    var engine = world.Reopen();
    var linux = Centos(world);
    Check(engine.NewFolder is null && engine.BackFolder(linux.Id) is null, "Something is chosen already.");
    engine.SetNewFolder(world.In("E/Linux"));
    engine.SetBackFolder(linux, world.In("E/Back"));
    engine = world.Reopen();
    Check(engine.NewFolder == world.In("E/Linux") && engine.BackFolder(linux.Id) == world.In("E/Back") && engine.BackFolder(world.Named("Debian").Id) is null, "It is not remembered.");
    File.WriteAllText(world.In("E/file"), "x");
    Check((await Refused(() => { engine.SetNewFolder(world.In("E/file")); return Task.CompletedTask; })).Code == Problem.FolderUsed, "A file is no folder.");
    world.Unplug("E");
    Check((await Refused(() => { engine.SetNewFolder(world.In("E/Other")); return Task.CompletedTask; })).Code == Problem.DriveGone && engine.NewFolder == world.In("E/Linux"), "A drive that is away.");
    world.PlugIn("E");
    var back = engine.GoBack(linux, Saved(world), world.In("E/Back/CentOS9"), world.In("Backups"));
    await engine.Run(back);
    var now = world.Named("CentOS9");
    Check(back.Note.State == JobState.Done && now.Id != linux.Id && engine.BackFolder(now.Id) == world.In("E/Back") && engine.BackFolder(linux.Id) is null, "The folder did not go along: " + back.Note.ProblemCode);
    engine.SetBackFolder(Target.Of(now), null);
    engine.SetNewFolder(null);
    Check(engine.NewFolder is null && engine.BackFolder(now.Id) is null, "It is chosen still.");
    File.WriteAllText(Path.Combine(engine.Data, "Folders.json"), "{");
    Check(engine.NewFolder is null, "A broken file ends the app.");
});

await Test("a new Linux with the data of an old one: what there is, what is refused, and what is left out", async () =>
{
    using var world = await PcFor("rebuild");
    var engine = world.Reopen();
    var linux = Centos(world);
    var data = await engine.DataOf(linux);
    Check(data is { User: "alex", Uid: 1000, Home: "/home/me", Range: "100000:65536", Unnamed: 1, Others: ["shared"], Volumes: [{ Name: "data", Place: World.Volume }] } && data.Volumes[0].Labels["use"] == "shop", "Found: " + data);
    Check(data.Items is [{ IsUsual: true, IsFolder: true }, { Name: ".cache", IsUsual: false }, { Name: ".local", IsUsual: true }], "Items: " + string.Join(", ", data.Items));
    string before = world.Picture();
    // The name, the folder and the login are looked at before anything begins.
    async Task<string> No(Func<Job> order) => (await Refused(() => Task.FromResult(order()))).Code;
    var time = new DateTime(2026, 12, 24);
    Job Order(string name = "Fresh", string folder = "D/WSL/Fresh", LinuxData? some = null) => engine.Rebuild(linux, Distro.Ubuntu, name, world.In(folder), world.In("Backups"), some ?? data, AdminRight.Asks, null, time = time.AddHours(1));
    Check(await No(() => Order(name: "Debian")) == Problem.NameTaken && await No(() => Order(name: "a b")) == Problem.NameWrong && await No(() => Order(folder: "D/WSL/Debian")) == Problem.FolderUsed && await No(() => Order(some: data with { User = "root" })) == Problem.NeedsLogin && world.Picture() == before, "It was accepted, or something began.");
    // Only what was chosen comes. Without a volume Podman is not needed.
    var job = Order(some: data with { Items = [data.Items[1]], Volumes = [] });
    await engine.Run(job);
    Check(job.Note.State == JobState.Done && !Directory.EnumerateFiles(world.Home(world.Named("Fresh")), "*", SearchOption.AllDirectories).Any() && !world.ToolsThere.ContainsKey(world.Named("Fresh").Id), $"{job.Note.State} {job.Note.ProblemCode} {job.Note.ProblemDetail}: more came than was chosen.");
    // Another login has its containers in another range, and nobody else in them becomes the login.
    await engine.Run(engine.Remove(Target.Of(world.Named("Fresh")), "Fresh"));
    job = Order(some: data with { Items = [data.Items[0], data.Items[2]], Range = "" });
    await engine.Run(job);
    Check(job.Note.State == JobState.Done && world.GivenOwners["data/_data/rows"] == 0 && !world.GivenOwners.Keys.Any(name => name.StartsWith(".local")) && world.Asked.Contains("volume data use=shop"), $"{job.Note.State} {job.Note.ProblemCode}: " + string.Join(" ", world.GivenOwners.Keys) + " / " + string.Join(", ", world.Asked));
    Check(job.Note.Facts.GetValueOrDefault("files", "") == "1" && job.Note.Facts.GetValueOrDefault("bytes", "") == today.Length.ToString() && job.Note.Facts.GetValueOrDefault("volumes.done", "") == "1", $"It says {job.Note.Facts.GetValueOrDefault("files", "")} files, {job.Note.Facts.GetValueOrDefault("bytes", "")} bytes");
    // Without room for the data nothing begins.
    await engine.Run(engine.Remove(Target.Of(world.Named("Fresh")), "Fresh"));
    before = world.Picture();
    world.Room = 4L << 30;
    job = Order(some: data with { Items = [data.Items[0] with { Bytes = 50L << 30 }] });
    await engine.Run(job);
    Check(job.Note.ProblemCode == Problem.NoSpace && world.Runs("CentOS9"), "A full drive: " + job.Note.ProblemCode);
    await engine.GiveUp(job);
    Check(world.Picture() == before, "Something is left.");
    // It is stopped while the files come. The backup is whole and stays, and the new one goes.
    world.Room = 500L << 30;
    using var stop = new CancellationTokenSource();
    world.Meanwhile = where => { if (where == "while giving") stop.Cancel(); };
    job = Order();
    await engine.Run(job, stop.Token);
    world.Meanwhile = null;
    Check(job.Note.State == JobState.Stopped, "After a stop: " + job.Note.State);
    await engine.GiveUp(job);
    Check(world.Picture() == before && File.Exists(job.Note["file"]), "Something is left, or the backup is gone.");
});

await Test("updates inside Linux: what waits is counted, and what ended it has a name", async () =>
{
    using var world = await Pc(runs: false);
    var engine = world.Reopen();
    world.Outdated[Centos(world).Id] = (2, 5);
    Check(await engine.Updates(Centos(world)) is { Count: 5, Bytes: 2_000_000, Programs: [{ Name: "tool1", Old: "1.1", New: "2.1" }, _, _, _, { Name: "tool5" }] }, "Counted: " + await engine.Updates(Centos(world)));
    foreach (var (end, code) in new[] { (3, Problem.NoUpdates), (10, Problem.NoInternet), (11, Problem.ServerRefused), (12, Problem.LinuxFull), (13, Problem.ToolsBusy), (1, Problem.LinuxFailed) })
    {
        world.UpdateEnd = end;
        Check((await Refused(() => engine.Updates(Centos(world)))).Code == code, "The look does not say " + code);
        var job = engine.Update(Centos(world));
        await engine.Run(job);
        Check(job.Note.State == JobState.Failed && job.Note.ProblemCode == code, $"{end}: {job.Note.State} {job.Note.ProblemCode}");
        world.UpdateEnd = 0;
        await engine.Run(job);
        Check(job.Note.State == JobState.Done && await engine.Updates(Centos(world)) is { Count: 0, Bytes: 0, Programs.Count: 0 }, "It did not go on after " + code);
        world.Outdated[Centos(world).Id] = (2, 5);
    }
});

const string never = "[general]\r\ninstanceIdleTimeout=-1\r\n[wsl2]\r\nvmIdleTimeout=-1\r\n";
// The same cases as in the tests of the scripts of "wsl": the text before, what it means, the text with it on, and with it off again.
foreach (var (name, before, state, on, off) in new (string, string?, bool?, string, string?)[]
{
    ("no file", null, false, never, null),
    ("an empty file", "", false, never, null),
    ("other settings and comments", "# mine\n[wsl2]\nmemory = 8GB # half\n\n[experimental]\nsparseVhd=true", false,
        "# mine\n[wsl2]\nvmIdleTimeout=-1\nmemory = 8GB # half\n\n[experimental]\nsparseVhd=true\n[general]\ninstanceIdleTimeout=-1\n", "# mine\n[wsl2]\nmemory = 8GB # half\n\n[experimental]\nsparseVhd=true\n"),
    ("a value and its comment", "[WSL2]\r\n VMIdleTimeout = 9000   # nine\r\n[General]\r\ninstanceidletimeout=\"-1\"\r\n", true, "[WSL2]\r\n VMIdleTimeout = -1   # nine\r\n[General]\r\ninstanceidletimeout=-1\r\n", null),
    ("the same setting twice", "[wsl2]\nvmIdleTimeout=100\nvmIdleTimeout=-1\nmemory=4GB\n[wsl2]\nvmIdleTimeout=5\n", null, "[wsl2]\nvmIdleTimeout=-1\nmemory=4GB\n[wsl2]\n[general]\ninstanceIdleTimeout=-1\n", "[wsl2]\nmemory=4GB\n[wsl2]\n"),
    ("a comment keeps its section", "[general]\n# note\ninstanceIdleTimeout=60000\n", null, "[general]\n# note\ninstanceIdleTimeout=-1\n[wsl2]\nvmIdleTimeout=-1\n", "[general]\n# note\n"),
    ("a line that is off", "[wsl2]\n#vmIdleTimeout=-1\n", false, "[wsl2]\nvmIdleTimeout=-1\n#vmIdleTimeout=-1\n[general]\ninstanceIdleTimeout=-1\n", "[wsl2]\n#vmIdleTimeout=-1\n"),
    ("another section", "[other]\nvmIdleTimeout=-1\n[wsl2]", false, "[other]\nvmIdleTimeout=-1\n[wsl2]\nvmIdleTimeout=-1\n[general]\ninstanceIdleTimeout=-1\n", "[other]\nvmIdleTimeout=-1\n"),
    ("a setting without a value", "[wsl2]\r\nvmIdleTimeout=\r\nmemory=4GB\r\n", null, "[wsl2]\r\nvmIdleTimeout=-1\r\nmemory=4GB\r\n[general]\r\ninstanceIdleTimeout=-1\r\n", "[wsl2]\r\nmemory=4GB\r\n")
})
    await Test("Linux keeps running, " + name + ": everything else in the file stays", async () =>
    {
        using var world = await Pc(runs: false);
        string file = world.In("Profile/.wslconfig");
        Directory.CreateDirectory(world.In("Profile"));
        var engine = new Engine(world.In("Data"), world) { WslSettings = file };
        string? Now() => File.Exists(file) ? File.ReadAllText(file) : null;
        string[] Copies() => Directory.GetFiles(world.In("Data"), ".wslconfig.backup-*");
        void Clear() { foreach (string copy in Copies()) File.Delete(copy); }
        if (before is not null) File.WriteAllText(file, before);
        Check(engine.KeepsRunning() == state, $"Read as {engine.KeepsRunning()}");
        engine.KeepRunning(true);
        Check(Now() == on && engine.KeepsRunning() == true, "On: " + Now());
        Check(before is null ? Copies().Length == 0 : File.ReadAllText(Copies().Single()) == before, "The file before is not kept.");
        Clear(); engine.KeepRunning(true);
        Check(Now() == on && Copies().Length == 0, "A second time changed something.");
        engine.KeepRunning(false);
        Check(Now() == off && engine.KeepsRunning() == false && Copies().Length == 1, "Off: " + Now());
        Clear(); engine.KeepRunning(false);
        Check(Now() == off && Copies().Length == 0, "Off a second time changed something.");
        Check(Directory.GetFileSystemEntries(world.In("Profile")).All(path => path == file), "Something else is left in the folder of the person.");
    });
await Test("Linux keeps running: a file that belongs to something else, or in another encoding, is left alone", async () =>
{
    using var world = await Pc(runs: false);
    string file = world.In("Data/.wslconfig");
    var engine = new Engine(world.In("Data"), world) { WslSettings = file };
    File.WriteAllText(file, "[wsl2]\r\nkernel=\u00dcb\r\n", new UTF8Encoding(true));
    engine.KeepRunning(true);
    Check(File.ReadAllBytes(file) is [0xEF, 0xBB, 0xBF, (byte)'[', ..] && File.ReadAllText(file).Contains("\u00dcb"), "The mark of the encoding is gone.");
    foreach (byte[] odd in new[] { [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("[wsl2]")], new byte[] { 91, 0xDC, 93 } })
    {
        File.WriteAllBytes(file, odd);
        Check((await Refused(async () => engine.KeepRunning(true))).Code == Problem.SettingsForeign && File.ReadAllBytes(file).SequenceEqual(odd), "Another encoding was changed.");
    }
    File.Delete(file); File.WriteAllText(world.In("Data/real"), "[wsl2]"); File.CreateSymbolicLink(file, world.In("Data/real"));
    Check((await Refused(async () => engine.KeepRunning(true))).Code == Problem.SettingsForeign && File.ReadAllText(world.In("Data/real")) == "[wsl2]", "A link was followed.");
    File.Delete(file); Directory.CreateDirectory(file);
    Check((await Refused(async () => engine.KeepsRunning().ToString())).Code == Problem.SettingsForeign, "A folder was read.");
    Check(Directory.GetFiles(world.In("Data"), "*.tmp").Length == 0, "A file is left.");
});

foreach (var (name, before, change, after) in new (string, string?, Func<WslConfig, WslConfig>, string?)[]
{
    ("no file", null, now => now with { Memory = 12, Processors = 8 }, "[wsl2]\r\nprocessors=8\r\nmemory=12GB\r\n"),
    ("nothing wanted", null, now => now, null),
    ("comments and other settings", "# mine\n[wsl2]\nmemory = 8GB # half\nkernel=C:\\\\k\n[experimental]\nsparseVhd=true\n", now => now with { Memory = 16, Swap = 0, Network = "mirrored" }, "# mine\n[wsl2]\nnetworkingMode=mirrored\nswap=0\nmemory = 16GB # half\nkernel=C:\\\\k\n[experimental]\nsparseVhd=true\n"),
    ("a value back to WSL", "[wsl2]\nmemory=8GB\nswap=4GB\n", now => now with { Memory = null }, "[wsl2]\nswap=4GB\n"),
    ("the last value back to WSL", "[wsl2]\nmemory=8GB\n", now => now with { Memory = null }, null),
    ("a size that is no whole number of GB stays", "[wsl2]\nmemory=6500MB\nprocessors=4\n", now => now with { Processors = 2 }, "[wsl2]\nmemory=6500MB\nprocessors=2\n"),
    ("the same size in other words stays", "[wsl2]\nmemory=8192MB\n", now => now with { Memory = 8 }, "[wsl2]\nmemory=8192MB\n"),
    ("a network that this app doesn't know stays", "[wsl2]\nnetworkingMode=virtioproxy\n", now => now with { Memory = 4 }, "[wsl2]\nmemory=4GB\nnetworkingMode=virtioproxy\n"),
})
    await Test("the settings of all Linux systems, " + name, async () =>
    {
        using var world = await Pc(runs: false);
        string file = world.In("Data/.wslconfig");
        var engine = new Engine(world.In("Data"), world) { WslSettings = file };
        if (before is not null) File.WriteAllText(file, before);
        Check(engine.Settings().IsThere == before is not null && engine.Settings().PcMemory > 0 && engine.Settings().PcProcessors > 0, "Read: " + engine.Settings());
        var wanted = change(engine.Settings());
        engine.SetSettings(wanted);
        string? now = File.Exists(file) ? File.ReadAllText(file) : null;
        Check(now == after, "Written: " + now);
        var read = engine.Settings();
        Check((read.Memory, read.Processors, read.Swap, read.Network) == (wanted.Memory, wanted.Processors, wanted.Swap, wanted.Network), "Read again: " + read);
        foreach (var wrong in new[] { wanted with { Memory = 0 }, wanted with { Swap = -1 }, wanted with { Network = "nat\n[x]" } })
        {
            bool isRefused = false;
            try { engine.SetSettings(wrong); } catch (ArgumentOutOfRangeException) { isRefused = true; }
            Check(isRefused, "Taken: " + wrong);
        }
    });
await Test("the settings of one Linux are read, written and count after it was closed", async () =>
{
    using var world = await Pc();
    var engine = new Engine(world.In("Data"), world);
    var now = await engine.SettingsOf(Centos(world));
    Check(now is { Services: true, Drives: true, Programs: true, FindsPrograms: true }, "Read: " + now);
    await engine.SetSettingsOf(Centos(world), now with { Computer = "shop-2", Drives = false }, await engine.Uses(Centos(world)));
    Check(await engine.SettingsOf(Centos(world)) is { Computer: "shop-2", Drives: false, Services: true }, "Written: " + await engine.SettingsOf(Centos(world)));
    foreach (string wrong in new[] { "", "-a", "a b", "a;b", new string('a', 64) })
        Check((await Refused(() => engine.SetSettingsOf(Centos(world), now with { Computer = wrong }))).Code == Problem.NameWrong, "Taken: " + wrong);
});
await Test("a login is added, made the usual one and removed", async () =>
{
    using var world = await Pc();
    var engine = new Engine(world.In("Data"), world);
    await engine.AddLogin(Centos(world), "deploy", isAdministrator: true, isUsual: false);
    Check((await Refused(() => engine.AddLogin(Centos(world), "deploy", false, false))).Code == Problem.NameTaken, "The same name was taken twice.");
    await engine.RemoveLogin(Centos(world), "deploy", withFiles: true);
    Check((await Refused(() => engine.RemoveLogin(Centos(world), "deploy", false))).Code == Problem.TargetChanged, "It was removed twice.");
    Check(world.Asked.SequenceEqual(["add deploy asks", "remove deploy 0 files"]), string.Join(" | ", world.Asked));
    foreach (string wrong in new[] { "", "Ana", "1a", "a b", "-r", new string('a', 33) })
        Check((await Refused(() => engine.AddLogin(Centos(world), wrong, false, false))).Code == Problem.NameWrong, "Taken: " + wrong);
});
await Test("a Linux gets another name and keeps its number and its disk", async () =>
{
    using var world = await Pc();
    var engine = new Engine(world.In("Data"), world);
    var old = Centos(world);
    string other = world.List().First(linux => linux.Id != old.Id).Name;
    Check((await Refused(async () => engine.Rename(old, other))).Code == Problem.NameTaken, "A name was given twice.");
    Check((await Refused(async () => engine.Rename(old, "a b"))).Code == Problem.NameWrong, "A wrong name was taken.");
    var job = engine.Rename(old, "Office", await engine.Uses(old));
    await engine.Run(job);
    var now = world.List().First(linux => linux.Id == old.Id);
    Check(job.Note.State == JobState.Done && now.Name == "Office" && now.Folder == old.Folder, $"{job.Note.State} {job.Note.ProblemCode} {now.Name}");
});

await Test("a trial says how many files are as they were, and names the first one that is not", async () =>
{
    using var world = await Pc();
    var engine = new Engine(world.In("Data"), world);
    var job = engine.TryBackup(Saved(world), world.In("E/Linux"));
    await engine.Run(job);
    Check(job.Note.State == JobState.Done && job.Note.Facts["same"] == "4", $"{job.Note.State} {job.Note.ProblemCode} {job.Note.Facts.GetValueOrDefault("same")}");
    world.Exported = bytes => World.Disk("alex", [.. old[..^1], (byte)(old[^1] + 1)]);
    job = engine.TryBackup(Saved(world), world.In("E/Linux"));
    await engine.Run(job);
    Check(job.Note.ProblemCode == Problem.BackupDiffers && job.Note.ProblemFacts["count"] == "1" && job.Note.ProblemFacts["path"].EndsWith("/work", StringComparison.Ordinal), $"{job.Note.State} {job.Note.ProblemCode} " + string.Join(" ", job.Note.ProblemFacts));
    await engine.GiveUp(job);
    Check(world.All.Count == 2 && !Directory.Exists(world.In("E/Linux/Before-trial")), "The trial is still there: " + world.Picture());
});
await Test("the likeness of two archives does not depend on their order, and sees owner, rights and links", () =>
{
    static Likeness Of(Likeness? with, params TarEntry[] entries) => Read(with, entries.Select(entry => (entry, "the same")).ToArray());
    static Likeness Read(Likeness? with, (TarEntry Entry, string Words)[] entries)
    {
        using var bytes = new MemoryStream();
        using (var tar = new System.Formats.Tar.TarWriter(bytes, System.Formats.Tar.TarEntryFormat.Gnu, true))
            foreach (var (entry, words) in entries)
            {
                var one = new System.Formats.Tar.GnuTarEntry((System.Formats.Tar.TarEntryType)entry.Kind, entry.Path) { Uid = (int)entry.User, Mode = (UnixFileMode)entry.Mode };
                if (entry.Kind == '0') one.DataStream = new MemoryStream(Encoding.UTF8.GetBytes(words));
                if (entry.Link.Length > 0) one.LinkName = entry.Link;
                tar.WriteEntry(one);
            }
        var like = new Likeness(with);
        foreach (byte[] part in bytes.ToArray().Chunk(777)) like.Feed(part);
        like.NeedWhole("");
        return like;
    }
    static TarEntry Entry(string path, char kind = '0', string link = "", int mode = 420, long user = 1000) => new(path, kind, 0, default, link, mode, user);
    string far = "./" + new string('x', 180);
    var before = Of(null, Entry("./a"), Entry("./b", '1', "./a"), Entry("./c", '2', far), Entry(far));
    Check(Of(before, Entry(far), Entry("./b"), Entry("./c", '2', far), Entry("./a", '1', "./b")).Others == 0, "Another order is another Linux.");
    Check(Of(before, Entry("./a", user: 1001)).FirstOther == "a", "Another owner was not seen.");
    Check(Of(before, Entry("./a", mode: 493)).Others == 1, "Other rights were not seen.");
    Check(Of(before, Entry("./c", '2', far + "y")).Others == 1, "Another target was not seen.");
    Check(Of(before, Entry("./new")).Others == 1, "A file that is missing was not seen.");
    Check(Read(before, [(Entry("./a"), "other")]).Others == 1, "Another content was not seen.");
    return Task.CompletedTask;
});

await Test("the words of WSL are read in both ways in which it writes them", () =>
{
    foreach (string words in new[] { "The Windows Subsystem for Linux is not installed.\r\n", "Ubuntu-26.04\r\nDebian\r\n", "Pornește România\n", "", "a" })
        foreach (var way in new[] { System.Text.Encoding.UTF8, System.Text.Encoding.Unicode })
            Check(WslExe.Words(way.GetBytes(words)) == words, $"{way.WebName}: {WslExe.Words(way.GetBytes(words))}");
    return Task.CompletedTask;
});

await Test("an answer of the installer with both ways of writing behind each other, and with the codes of a console, is still read", () =>
{
    // What Windows really gave on 29 December 2026 on a PC without WSL, while the server of WSL did not answer.
    byte[] said = [.. "\x1b[?9001h\x1b[?1004h\x1b[?25l\x1b[2J\x1b[m\x1b[HG\x1b]0;C:\\Windows\\System32\\wsl.exe\a\x1b[?25h\x1b[?9001l\x1b[?1004lateway timeout (504).\r\n"u8, .. System.Text.Encoding.Unicode.GetBytes("The requested operation requires elevation.\r\n")];
    string words = WslExe.Plain(WslExe.Words(said));
    Check(words == "Gateway timeout (504).\r\nThe requested operation requires elevation.\r\n", words);
    byte[] other = [.. System.Text.Encoding.Unicode.GetBytes("上海 Ċ\r\n"), .. "Pornește\r\n"u8, .. System.Text.Encoding.Unicode.GetBytes("上\r\n")];
    Check(WslExe.Words(other) == "上海 Ċ\r\nPornește\r\n上\r\n", WslExe.Words(other));
    Check(WslExe.Plain("one\x1b[5;1Htwo\x1b[32m!") == "one\ntwo!", "A new place is no new line.");
    // What the log of 30 December 2026 had as unreadable signs: codes of the console without a line end, and right behind them a sentence in the other way.
    foreach (string codes in (string[])["\x1b[?9001l\x1b[?1004l", "\x1b[?9001h\x1b[?1004h\x1b[?25l", "\x1b[m", "\x1b[2J", "Installing the platform now: ", "1%2%3"])
        foreach (string sentence in (string[])["The requested operation requires elevation.\r\n", "Operația necesită drepturi.\r\n", "A\r\n"])
        {
            byte[] both = [.. System.Text.Encoding.UTF8.GetBytes(codes), .. System.Text.Encoding.Unicode.GetBytes(sentence)], turned = [.. System.Text.Encoding.Unicode.GetBytes(sentence.TrimEnd()), .. System.Text.Encoding.UTF8.GetBytes(" plain and narrow\r\n")];
            Check(WslExe.Words(both) == codes + sentence, $"{codes.Replace("\x1b", "ESC")}: {WslExe.Words(both)}");
            if (sentence.Length > 5) Check(WslExe.Words(turned) == sentence.TrimEnd() + " plain and narrow\r\n", "The other way round: " + WslExe.Words(turned));
        }
    return Task.CompletedTask;
});

#pragma warning disable CA1416 // It only reads text and runs nothing.
await Test("the last words of a script that failed come into the log, without names, folders of a person, addresses and keys", () =>
{
    string Last(int code, string wrong, string text = "", params string[] values) => WslExe.LastWords(code, wrong, text, values);
    Check(Last(0, "a warning\n", "ready\n") == "", "A script that went well: " + Last(0, "a warning\n", "ready\n"));
    Check(Last(1, "one\ntwo\nthree\nfour\nfive\n") == "two / three / four / five", Last(1, "one\ntwo\nthree\nfour\nfive\n"));
    // The scripts of "wsl" end well in any case and say how it ended.
    Check(Last(0, "", "said npm ERR! no such package\nsaid see the log\nended 1\n") == "npm ERR! no such package / see the log / ended 1", Last(0, "", "said npm ERR! no such package\nsaid see the log\nended 1\n"));
    Check(Last(0, "", "said all good\nended 0\n") == "", "One that ended with 0.");
    string secret = Last(1, "cp: /home/" + "maria/Work: denied for maria, mail maria@example.org, C:\\Users\\" + "Maria Pop\\x, key " + "ghp_" + new string('7', 40) + " \x1b[31mred\n", "", "maria");
    foreach (string gone in (string[])["maria", "example.org", "ghp_", "\x1b"]) Check(!secret.Contains(gone, StringComparison.OrdinalIgnoreCase) , $"It says {gone}: {secret}");
    Check(secret.Contains("cp: /home/") && secret.Contains("denied for"), "It lost what it is about: " + secret);
    return Task.CompletedTask;
});
#pragma warning restore CA1416

await Test("WSL can't be downloaded: the reason is named, in every language of Windows", () =>
{
    // The sentences of a Windows in another language for its numbers. Two parts of it have each their own, and not for every number.
    static IEnumerable<string> Says(int code) => code switch { 12007 => ["The server name or address could not be resolved\r\n", "Numele serverului nu a fost găsit.\r\n"], 12175 => ["Eroare de securitate."], 12031 => [" \r\n"], _ => [] };
    foreach (var (words, code, meaning, isBusy) in new (string, string, string?, bool)[]
    {
        ("Gateway timeout (504).\r\nThe requested operation requires elevation.", "", Problem.ServerRefused, true), ("Prea multe cereri (429).", "", Problem.ServerRefused, true), ("Forbidden (403).", "Wsl/InstallDistro/0x80190193", Problem.ServerRefused, false),
        ("Numele serverului nu a fost găsit.\r\nx", "", Problem.NoInternet, false), ("The server name or address could not be resolved\r\r\n", "", Problem.NoInternet, false), ("x", "Wsl/UpdatePackage/WININET_E_CANNOT_CONNECT", Problem.NoInternet, false), ("x", "Wsl/UpdatePackage/0x80072efd", Problem.NoInternet, false),
        ("eroare de securitate", "", Problem.NotSecure, false), ("x", "Wsl/InstallDistro/0x80072f8f", Problem.NotSecure, false),
        ("The operation was canceled by the user.", "", null, false), ("Something else (5040).", "Wsl/Service/E_UNEXPECTED", null, false), ("", "", null, false)
    })
    {
        var why = WslExe.NoDownload(words, code, Says);
        Check(why?.Code == meaning && (why?.Facts.ContainsKey("busy") ?? false) == isBusy, $"{words} {code}: {why}");
    }
    return Task.CompletedTask;
});

await Test("a file that the person chose: what is in it, and why it can't be used", async () =>
{
    using var world = await Pc(runs: false);
    var engine = world.Reopen();
    string folder = world.In("G/Found");
    Directory.CreateDirectory(folder);
    string Tar(string name, params (string Path, string Text)[] files)
    {
        string path = Path.Combine(folder, name);
        using var file = File.Create(path);
        using var zip = name.EndsWith(".gz") ? (Stream)new GZipStream(file, CompressionLevel.Fastest) : file;
        using var tar = new System.Formats.Tar.TarWriter(zip);
        foreach (var (inside, text) in files) tar.WriteEntry(new System.Formats.Tar.PaxTarEntry(System.Formats.Tar.TarEntryType.RegularFile, inside) { DataStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)) });
        return path;
    }
    const string Said = "PRETTY_NAME=\"Debian GNU/Linux 13 (trixie)\"\nID=debian\nVERSION_ID=\"13\"\n";
    async Task Is(string file, string name, string system, string release, string problem = "", bool isDisk = false)
    {
        var found = await engine.Recognise(file);
        Check((found.Name, found.System, found.Release, found.ProblemCode, found.IsDisk) == (name, system, release, problem, isDisk), $"{Path.GetFileName(file)}: {found}");
    }
    await Is(Tar("My work 2026-12.tar.gz", ("./bin/sh", "x"), ("./etc/os-release", Said), ("./home/a", "y")), "My-work-2026-12", "debian", "13");
    await Is(Tar("Office-20261220-190000.tar", ("usr/lib/os-release", Said)), "Office", "debian", "13");
    await Is(Tar("old.tar.gz", ("etc/passwd", "root:x:0:0")), "old", "", "");
    await Is(Tar("photos.tar.gz", ("summer/1.jpg", "x")), "photos", "", "", Problem.NotLinux);
    File.WriteAllText(Path.Combine(folder, "letter.tar.gz"), "Dear Maria");
    await Is(Path.Combine(folder, "letter.tar.gz"), "letter", "", "", Problem.NotLinux);
    string cut = Tar("cut.tar.gz", ("a", new string('x', 5000)), ("etc/os-release", Said));
    using (var file = File.OpenWrite(cut)) file.SetLength(file.Length / 2);
    await Is(cut, "cut", "", "", Problem.BackupDamaged);
    File.WriteAllBytes(Path.Combine(folder, "other.tar.xz"), [0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00, 1, 2, 3]);
    await Is(Path.Combine(folder, "other.tar.xz"), "other", "", "");
    var own = await engine.Recognise(Saved(world));
    Check(own is { Name: "Before", ProblemCode: "", IsDisk: false }, "Our own backup: " + own);
    Check((await engine.Recognise(world.Named("Debian").Disk)).ProblemCode == Problem.OnList, "A disk of the list can be added.");
    Directory.CreateDirectory(world.In("G/Blog")); File.WriteAllBytes(world.In("G/Blog/ext4.vhdx"), World.Disk("alex", old));
    await Is(world.In("G/Blog/ext4.vhdx"), "Blog", "", "", isDisk: true);
    await Is(RealDisk("debian", world.In("G/Store/LocalState")), "Debian-13", "debian", "13", isDisk: true);
    await Is(RealDisk("spread", world.In("G/wsl/{0d7a3f0c-5c0e-4a7e-9d0b-3f1c2a4b5c6d}")), "CentOS-7", "centos", "7", isDisk: true);
    await Is(RealDisk("data", world.In("G/Projects")), "Projects", "", "", Problem.NotLinux, isDisk: true);
    File.WriteAllText(world.In("G/Blog/notes.vhdx"), "no disk");
    await Is(world.In("G/Blog/notes.vhdx"), "notes", "", "", Problem.NotLinux, isDisk: true);
    Check((await Refused(() => engine.Recognise(world.In("G/gone.tar")))).Code == Problem.DriveGone, "A file that is gone.");
    foreach (var (file, name) in new[] { ("/x/LocalState/ext4.vhdx", "Linux"), ("/x/Ubuntu 24.04/ext4.vhdx", "Ubuntu-24.04"), ("/x/山.tar", "Linux"), ("/x/backup.wsl", "backup") }) Check(Engine.NameFrom(file) == name, $"{file}: {Engine.NameFrom(file)}");
});

// ---- How WSL is
// One line for each part: + good, ! wrong with its code, - left out with its code when there is one.
string Says(Checked all) => string.Join(" ", all.Found.Select(one => one.Id + (one.IsGood switch { true => "+", false => "!", _ => "-" }) + one.ProblemCode));
const string allGood = "wsl+ disks+ space+ starts+ login+ internet+ network+";

await Test("health: a good check names each part in its order, starts only the default Linux and changes nothing", async () =>
{
    using var world = await Pc(runs: false);
    var engine = world.Reopen();
    world.Starts.Clear();
    string before = world.Picture();
    Check(engine.LastCheck is null, "It says that it looked before.");
    List<string> begun = [], ended = [];
    var all = await new Checkup(engine).Run(null, begun.Add, one => ended.Add(one.Id));
    Check(Says(all) == allGood && all.IsGood && all.Name == "CentOS9" && all.Of("login")!.Fact("user") == "alex", Says(all));
    Check(begun.SequenceEqual(Checkup.All) && ended.SequenceEqual(Checkup.All), string.Join(" ", begun) + " / " + string.Join(" ", ended));
    Check(world.Starts.SequenceEqual([Centos(world).Id]) && world.Picture() == before, "It started or changed something else.");
    // It is known again after the app was closed.
    var last = world.Reopen().LastCheck;
    Check(last is not null && Says(last) == allGood && last.At == all.At && last.Linux == Centos(world).Id && last.Of("space")!.Fact("free") == all.Of("space")!.Fact("free"), "It is not remembered.");
    all = await new Checkup(world.Reopen()).Run(world.Named("Debian").Id);
    Check(all.Name == "Debian" && all.Of("login")!.Fact("user") == "maria" && world.Starts.Last() == world.Named("Debian").Id, "The one that was chosen is not the one that was started.");
    Check(all.Of("network")!.Fact("mode") == "nat", "The network has no name.");
    // An older WSL doesn't know this question.
    world.Network = "";
    Check(Says(await new Checkup(world.Reopen()).Run()) == allGood, "Without an answer something is wrong.");
});

await Test("health: each part says what is wrong with it, and what does not depend on it is looked at all the same", async () =>
{
    foreach (var (name, spoil, expected) in new (string, Action<World>, string)[]
    {
        ("no WSL", world => world.Installed = null, "wsl!" + Problem.NoWsl + " disks+ space+ starts- login- internet- network-"),
        ("no platform", world => world.HasPlatform = false, "wsl!" + Problem.NoWsl + " disks+ space+ starts- login- internet- network-"),
        ("an old WSL", world => world.Installed = new Version(2, 0, 1), "wsl!" + Problem.OldWsl + " disks+ space+ starts- login- internet- network-"),
        ("another disk away", world => world.Lose("Debian", "G/Debian"), "wsl+ disks!" + Problem.DiskMissing + " space+ starts+ login+ internet+ network+"),
        ("its own disk away", world => world.Lose("CentOS9", "G/CentOS9"), "wsl+ disks!" + Problem.DiskMissing + " space+ starts-" + Problem.DiskMissing + " login- internet- network-"),
        ("a full drive", world => world.Room = 0, "wsl+ disks+ space!" + Problem.NoSpace + " starts+ login+ internet+ network+"),
        ("no start", world => world.Breaks = linux => linux.Name == "CentOS9", "wsl+ disks+ space+ starts!" + Problem.LinuxFailed + " login- internet- network-"),
        ("a full drive and no start", world => { world.Room = 0; world.Breaks = _ => true; }, "wsl+ disks+ space!" + Problem.NoSpace + " starts!" + Problem.LinuxFailed + " login- internet- network-"),
        ("a damaged disk", world => world.Damaged.Add(Centos(world).Id), "wsl+ disks+ space+ starts!" + Problem.DiskDamaged + " login- internet- network-"),
        ("nothing can be saved in it", world => world.OnlyRead.Add(Centos(world).Id), "wsl+ disks+ space+ starts!" + Problem.ReadOnly + " login- internet- network-"),
        ("no login", world => world.NoLogin.Add(Centos(world).Id), "wsl+ disks+ space+ starts+ login!" + Problem.LinuxFailed + " internet+ network+"),
        ("a login that is gone", world => world.LostLogin.Add(Centos(world).Id), "wsl+ disks+ space+ starts+ login!" + Problem.LinuxFailed + " internet+ network+"),
        ("no internet", world => world.Reaches = "", "wsl+ disks+ space+ starts+ login+ internet!" + Problem.NoInternet + " network+"),
        ("a substitute network", world => world.Network = "consomme", "wsl+ disks+ space+ starts+ login+ internet+ network!" + Problem.SubstituteNetwork),
        ("an answer that never comes", world => world.Hangs = script => script.Contains("wslinfo"), "wsl+ disks+ space+ starts+ login+ internet+ network!" + Problem.NoAnswer)
    })
    {
        using var world = await Pc(runs: false);
        var engine = world.Reopen();
        spoil(world);
        if (name == "an answer that never comes") { world.LinuxPatience = TimeSpan.FromMilliseconds(200); engine = world.Reopen(); }
        var all = await new Checkup(engine).Run();
        Check(Says(all) == expected && !all.IsGood, $"{name}: {Says(all)}");
        Check(Says(engine.LastCheck!) == expected, name + ": remembered as " + Says(engine.LastCheck!));
        if (name == "another disk away") Check(all.Of("disks")!.Fact("name") == "Debian" && all.Of("disks")!.Fact("count") == "1", "It does not say whose disk.");
        if (name == "a login that is gone") Check(all.Of("login")!.Fact("gone") == world.Named("CentOS9").Uid.ToString() && all.Of("login")!.Fact("user") == "root", "It does not say who is gone.");
        if (name == "an old WSL") Check(all.Of("wsl")!.Fact("version") == "2.0.1" && all.Of("wsl")!.Fact("needed").Length > 0, "It does not say which version.");
    }
});

await Test("health: the internet is out, only its names are, or only the way to it, and a Linux without bash is not called bad", async () =>
{
    foreach (var (said, why) in new[] { ("", "none"), ("addresses\n", "names"), ("names\n", "blocked"), ("names\naddresses\n", "blocked"), ("unknown\n", "none"), ("names\nunknown\n", ""), ("names\nboth\n", ""), ("both\nnames\naddresses\n", "") })
    {
        using var world = await Pc();
        world.Reaches = said;
        var found = (await new Checkup(world.Reopen()).Run()).Of("internet")!;
        Check(found.IsGood == (why.Length == 0) && found.Fact("why") == why, $"{said.Replace("\n", " ")}: {found.IsGood} {found.Fact("why")}");
    }
});

await Test("health: a Linux with unfinished work is not started, and one of another program neither", async () =>
{
    using var world = await Pc(runs: false);
    var engine = world.Reopen();
    // The backup waits for room.
    world.Room = 0;
    var job = engine.Backup(Centos(world), world.In("Backups"), "", null, DateTime.Now);
    await engine.Run(job);
    Check(job.Note.State == JobState.Failed, "The test needs unfinished work: " + job.Note.State);
    world.Room = 500L << 30;
    world.Starts.Clear();
    var all = await new Checkup(engine).Run();
    Check(Says(all) == "wsl+ disks+ space+ starts-" + Problem.TargetBusy + " login- internet- network-" && all.IsGood && world.Starts.Count == 0, Says(all));
    // Nobody works on it, so waiting would never help.
    Check(all.Of("starts")!.Fact("waits") == "yes", "It says to wait for work that does not run.");
    await engine.GiveUp(job);
    Check(Says(await new Checkup(engine).Run()) == allGood, "It stays left out.");
    var held = new TaskCompletionSource(); var saves = new TaskCompletionSource();
    job = engine.Backup(Centos(world), world.In("Backups"), "", null, DateTime.Now);
    world.Meanwhile = where => { if (where.StartsWith("before saving")) { saves.TrySetResult(); held.Task.Wait(); } };
    var runs = Task.Run(() => engine.Run(job));
    await saves.Task;
    world.Meanwhile = null;
    all = await new Checkup(engine).Run();
    held.SetResult();
    await runs;
    Check(all.Of("starts") is { ProblemCode: Problem.TargetBusy } busy && busy.Fact("waits") == "", "Work that runs: " + all.Of("starts")!.Fact("waits"));

    using var other = new World();
    Check(Says(await new Checkup(other.Reopen()).Run()) == "wsl+ disks+ space+ starts- login- internet- network-", "A PC without a Linux.");
    other.Put("docker-desktop", "C/Docker/main", "root", today, isDefault: true);
    all = await new Checkup(other.Reopen()).Run();
    Check(Says(all) == "wsl+ disks+ space+ starts- login- internet- network-" && all.Name.Length == 0 && other.Starts.Count == 0, "Docker was asked: " + Says(all));
    other.Put("Debian", "D/WSL/Debian", "maria", today, runs: false);
    all = await new Checkup(other.Reopen()).Run();
    Check(Says(all) == allGood && all.Name == "Debian", "The one of the person was not asked: " + all.Name);
});

await Test("health: a check that is stopped leaves the one before it, and a broken memory is none", async () =>
{
    using var world = await Pc();
    var engine = world.Reopen();
    var first = await new Checkup(engine).Run();
    world.HangsIn.Add(Centos(world).Id);
    using (var stop = new CancellationTokenSource())
    {
        var second = new Checkup(engine).Run(null, part => { if (part == "starts") stop.CancelAfter(50); }, null, stop.Token);
        try { await second; Check(false, "It came to an end."); } catch (OperationCanceledException) { }
    }
    Check(engine.LastCheck!.At == first.At && Says(engine.LastCheck!) == allGood, "The one that was stopped counts.");
    world.HangsIn.Clear();
    string file = Path.Combine(engine.Data, "Check.json");
    foreach (string bad in (string[])["", "{", "null", "[]", "{\"At\":\"2026-12-01T08:00:00\"}"])
    {
        File.WriteAllText(file, bad);
        Check(engine.LastCheck is null, "Taken as a check: " + bad);
    }
    Check(Says(await new Checkup(engine).Run()) == allGood && engine.LastCheck is not null, "It is not kept any more.");
});

// What Windows keeps beside a deleted file. Until Windows 8 the path had a fixed length.
void Deleted(string beside, string from, bool isOld = false)
{
    byte[] path = System.Text.Encoding.Unicode.GetBytes(from + "\0");
    byte[] all = new byte[isOld ? 24 + 520 : 28 + path.Length];
    all[0] = (byte)(isOld ? 1 : 2);
    if (!isOld) BitConverter.TryWriteBytes(all.AsSpan(24), from.Length + 1);
    path.CopyTo(all, isOld ? 24 : 28);
    File.WriteAllBytes(beside, all);
}

await Test("the window: disks in the recycle bin say where they were, those that nobody can read are named, and data disks are not", async () =>
{
    using var world = await Pc(runs: false);
    string bin = world.In("G/$Recycle.Bin/S-1-5-21");
    // A whole folder that was deleted, one file, one of an old Windows, and one of which nobody says where it was.
    string folder = RealDisk("debian", bin + "/$RAAAAA"), alone = RealDisk("ubuntu", bin, "$RBBBBB.vhdx"), old = RealDisk("old", bin, "$RCCCCC.vhdx"), unknown = RealDisk("debian", bin + "/$RDDDDD");
    Deleted(bin + "/$IAAAAA", @"G:\Linux\Photos"); Deleted(bin + "/$IBBBBB.vhdx", @"G:\Linux\Shop\ext4.vhdx"); Deleted(bin + "/$ICCCCC.vhdx", @"G:\Old\Mail\ext4.vhdx", isOld: true);
    Directory.CreateDirectory(world.In("G/Machines/Server"));
    string closed = world.In("G/Machines/Server/server.vhdx"), broken = world.In("G/Machines/broken.vhdx");
    File.WriteAllBytes(closed, new byte[2 << 20]);
    File.SetUnixFileMode(closed, UnixFileMode.None);
    File.WriteAllBytes(broken, [.. "vhdxfile"u8, .. new byte[2 << 20]]);
    // This one can be read, and it surely is no disk.
    File.WriteAllText(world.In("G/Machines/notes.vhdx"), "nothing");
    try { using (File.OpenRead(closed)) { } throw new InvalidOperationException("The test needs a file that it may not read. Do not run it as root."); } catch (UnauthorizedAccessException) { }
    RealDisk("data", world.In("G/Projects")); RealDisk("debian", world.In("G/Usable"));
    var (window, desk) = Window(world, world.Reopen(), new NextStart());
    var lost = await window.LostDisks(default);
    string all = string.Join("\n", lost.Select(one => $"{one.File} {one.IsDeleted} {one.From} {one.Name}"));
    Check(lost.Count == 6 && lost.Take(4).All(one => one.IsDeleted) && lost.Skip(4).All(one => !one.IsDeleted) && lost.Skip(4).Select(one => one.File).ToHashSet().SetEquals([closed, broken]), all);
    string From(string file) => lost.Single(one => one.File == file).From;
    Check(From(folder) == @"G:\Linux\Photos\ext4.vhdx" && From(alone) == @"G:\Linux\Shop\ext4.vhdx" && From(old) == @"G:\Old\Mail\ext4.vhdx" && From(unknown) == "", all);
    string Name(string file) => lost.Single(one => one.File == file).Name;
    Check(Name(folder) == "Photos" && Name(alone) == "Shop" && Name(old) == "Mail" && Name(unknown) == "Debian-13" && Name(closed) == "server" && Name(broken) == "broken" && lost.All(one => one.Bytes > 0), all);
    // Who tries them all the same hears why not.
    Check((await window.Recognise(closed, default)).Problem == Problem.DiskInUse && (await window.Recognise(broken, default)).Problem == Problem.NotLinux, "They are said to be something else.");
    // None of them is offered as one that can be added, and the usable one is.
    Check((await window.Others(default)).Where(one => one.IsDisk).Select(one => one.File).SequenceEqual([world.In("G/Usable/ext4.vhdx")]), "Offered: " + string.Join(", ", (await window.Others(default)).Select(one => one.File)));
    await window.OpenBin();
    Check(desk.Shown.Last() == "the recycle bin", "The recycle bin was not opened.");
    Directory.CreateDirectory(world.In("G/Linux/Shop"));
    File.Move(alone, world.In("G/Linux/Shop/ext4.vhdx"));
    Check((await window.StillLost(lost)).Select(one => one.File).SequenceEqual(lost.Select(one => one.File).Where(file => file != alone)), "One that was restored is still called lost.");
});

await Test("the window: a disk that the person deleted is seen in the recycle bin, and back in its place it is well again", async () =>
{
    using var world = await Pc(runs: false);
    world.Reopen().Look();
    string home = world.Named("CentOS9").Disk, gone = world.Lose("CentOS9", "D/$Recycle.Bin/S-1-5-21/$RAAAAA");
    var (window, _) = Window(world, world.Reopen(), new NextStart());
    LinuxRow Row() => window.Look(default).Result.Linux.Single(row => row.Name == "CentOS9");
    var row = Row();
    for (int i = 0; i < 100 && row.Found is null; i++) { await Task.Delay(50); row = Row(); }
    Check(row is { Now: RowNow.DiskMissing, Found: { IsDeleted: true } found, IsDriveAway: false } && found.File == gone, $"{row.Now} {row.Found}");
    Directory.CreateDirectory(Path.GetDirectoryName(home)!);
    File.Move(gone, home);
    Check(Row().Now == RowNow.Ready, "It is back, and the list says " + Row().Now);
    async Task<LinuxRow> Until(Func<LinuxRow, bool> so, string what)
    {
        var last = Row();
        for (int i = 0; i < 100 && !so(last); i++) { await Task.Delay(50); last = Row(); }
        Check(so(last), $"{what} {last.Now} {last.IsSought} {last.Found}");
        return last;
    }
    // The same person deletes it once more. No drive came or went since the first time.
    string again = world.In("D/$Recycle.Bin/S-1-5-21/$RBBBBB/ext4.vhdx"), other = world.In("D/Other place/ext4.vhdx");
    Directory.CreateDirectory(Path.GetDirectoryName(again)!); Directory.CreateDirectory(Path.GetDirectoryName(other)!);
    File.Move(home, again);
    await Until(row => row is { Now: RowNow.DiskMissing, Found: { IsDeleted: true } found } && found.File == again, "The second time it is not found.");
    // It leaves the recycle bin for another folder.
    File.Move(again, other);
    await Until(row => row is { Now: RowNow.DiskMoved, Found: { } found } && found.File == other, "In another folder it is not found.");
    // Now no drive has it, and later it comes to one that was searched before.
    string away = Path.Combine(Path.GetTempPath(), "wslm-away-" + Guid.NewGuid());
    using var goesOn = new ManualResetEventSlim();
    string strange = world.In("D/Strange/ext4.vhdx");
    Directory.CreateDirectory(Path.GetDirectoryName(strange)!); File.WriteAllBytes(strange, [1]);
    world.Waits = (strange, goesOn);
    File.Move(other, away);
    try
    {
        Check(Row() is { Now: RowNow.DiskMissing, Found: null, IsSought: true }, "It does not say that it looks.");
        goesOn.Set();
        await Until(row => row is { Now: RowNow.DiskMissing, Found: null, IsSought: false }, "The search does not end.");
        // The person brings it back in another way, and later it goes again.
        File.Move(away, home);
        Check(Row().Now == RowNow.Ready, "It is back, and the list says " + Row().Now);
        File.Move(home, again);
        await Until(row => row is { Now: RowNow.DiskMissing, Found: { IsDeleted: true } found } && found.File == again, "After a search without a result it is not found.");
        File.Move(again, away);
        await Until(row => row is { Now: RowNow.DiskMissing, Found: null, IsSought: false }, "The next search does not end.");
        File.Move(away, other);
        Check(window.Seek(Row()).IsSought, "It does not look when the person asks.");
        await Until(row => row is { Now: RowNow.DiskMoved, Found: { } found } && found.File == other, "When the person asks it is not found.");
    }
    finally { File.Delete(away); }
});

await Test("the window: the list says the same as the check, and the check that repairs nothing takes a good one off it", async () =>
{
    using var world = await Pc(runs: false);
    var (window, _) = Window(world, world.Reopen(), new NextStart());
    async Task<LinuxRow> Row() => (await window.Look(default)).Linux.Single(row => row.Name == "CentOS9");
    world.Breaks = linux => linux.Name == "CentOS9";
    var said = new List<string>();
    var all = await window.CheckHealth(null, _ => { }, one => said.Add(one.Id), default);
    Check(all.Of("starts") is { IsGood: false } && said.Count == 7 && (await Row()) is { Now: RowNow.Broken, Cause.Code: Problem.LinuxFailed }, "The list says " + (await Row()).Now);
    world.Breaks = _ => false;
    all = await window.CheckHealth(Centos(world), _ => { }, _ => { }, default);
    Check(all.IsGood && (await Row()).Now is RowNow.Ready or RowNow.Running && window.LastCheck!.At == all.At, "The list still says " + (await Row()).Now);
});

await Test("the window: a new Linux gets a free folder, also when that of its name holds something else", async () =>
{
    using var world = await Pc(runs: false);
    var engine = world.Reopen();
    var (window, _) = Window(world, engine, new NextStart());
    async Task<LinuxRow> Done(IWork work, string name)
    {
        await work.Run(default);
        Check(work.Now.State == JobState.Done, $"{name}: {work.Now.State} {work.Now.ProblemCode}");
        return (await window.Look(default)).Linux.Single(row => row.Name == name);
    }
    void Lies(LinuxRow row, string folder) => Check(Engine.SameFolder(row.Linux.Folder, world.In(folder)), $"{row.Name} lies in {row.Linux.Folder}, not in {folder}");
    // Going back puts CentOS9 into "CentOS9-2", and the window proposes just this name for its copy.
    await engine.Run(engine.Backup(Centos(world), world.In("Backups"), "", null, new DateTime(2026, 12, 20)));
    var saved = (await window.Look(default)).Linux.Single(row => row.Name == "CentOS9").Last!;
    Lies(await Done(window.GoBack(Centos(world), saved, LinuxUse.None), "CentOS9"), "D/WSL/CentOS9-2");
    Lies(await Done(window.Copy(Centos(world), "CentOS9-2", world.In("D/WSL/CentOS9-2"), LinuxUse.None), "CentOS9-2"), "D/WSL/CentOS9-3");
    // The other drive has a folder of the person with this name.
    Directory.CreateDirectory(world.In("E/Linux/Debian")); File.WriteAllText(world.In("E/Linux/Debian/mine.txt"), "mine");
    Lies(await Done(window.Move(Target.Of(world.Named("Debian")), world.In("E/Linux/Debian"), LinuxUse.None), "Debian"), "E/Linux/Debian-2");
    Check(File.ReadAllText(world.In("E/Linux/Debian/mine.txt")) == "mine", "The file of the person is gone.");
    // And going back once more takes the first folder again.
    await Task.Delay(1100); // Each saves what is there today, under its own second.
    Lies(await Done(window.GoBack(Centos(world), saved, LinuxUse.None), "CentOS9"), "D/WSL/CentOS9");
});

await Test("the window: names of systems and logins", () =>
{
    foreach (var (system, release, words) in new[] { ("ubuntu", "26.04", "Ubuntu 26.04"), ("debian", "Debian GNU/Linux 13 (trixie)", "Debian 13"), ("centos", "CentOS Stream 10 (Coughlan)", "CentOS Stream 10"), ("Debian", "Debian_WSL_AMD64_v1.25.0.0.wsl", "Debian"), ("Ubuntu", "ubuntu-26.04-wsl-amd64.wsl", "Ubuntu 26.04"), ("centos", "7", "CentOS 7"), ("centos", "10", "CentOS Stream 10"), ("arch", "", "Arch"), ("", "", "") })
        Check(Called.Words(system, release) == words, $"{system}, {release}: {Called.Words(system, release)}");
    foreach (var (person, login) in new[] { ("Maria Popescu", "maria"), ("Ștefan", "stefan"), ("maria.p@example.com", "maria"), ("7up", "up"), ("山田", "user") })
        Check(Called.Login(person) == login, $"{person}: {Called.Login(person)}");
    return Task.CompletedTask;
});

// The last test runs in one of the parts only. Each of the others listens for itself.
if (share.Length > 0) try { Listen("At the end of this part"); } catch (Exception error) { failed++; Console.WriteLine($"FAILED  {error.Message}"); }

await Test("no fault in work of its own went unheard in all these tests", () => { Listen("At the end"); return Task.CompletedTask; }, always: true);

Console.WriteLine($"{passed} passed, {failed} failed, {cuts} cuts of the power, {clock.Elapsed.TotalSeconds:0.0} s{(share is [var number, var many] ? $", part {number} of {many}, {every} tests in all" : "")}");
return failed;
