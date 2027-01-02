using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using WslManager;

// Everything that the engine can do, without a window. With --json every change is one line of data.
if (!OperatingSystem.IsWindows()) { Console.Error.WriteLine("wsl-manager needs Windows."); return 2; }
Console.OutputEncoding = new System.Text.UTF8Encoding(false);
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
bool json = args.Contains("--json"), log = args.Contains("--log");
var options = args.Where(arg => arg.StartsWith("--") && arg.Contains('=')).Select(arg => arg[2..].Split('=', 2)).ToDictionary(pair => pair[0], pair => pair[1]);
string[] words = [.. args.Where(arg => !arg.StartsWith("--"))];
string Option(string name, string usual = "") => options.GetValueOrDefault(name, usual);
var form = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

var wsl = new WslExe { Log = line => { if (log) Console.Error.WriteLine("  " + line); } };
var engine = new Engine(Option("data", Path.Combine(AppContext.BaseDirectory, "Data")), wsl);
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

try { return await Do(); }
catch (Problem problem) { return Wrong(problem.Code, problem.Detail, problem.Facts); }

async Task<int> Do()
{
    switch (words)
    {
        case ["list"]:
            var running = await wsl.Running(stop.Token);
            foreach (var now in engine.Look())
                Console.WriteLine(json ? JsonSerializer.Serialize(new { linux = now.Linux, runs = running.Contains(now.Linux.Id), isThere = now.IsThere, bytes = now.Bytes, changed = now.Changed }, form)
                    : $"{(now.Linux.IsDefault ? "*" : " ")} {now.Linux.Name,-24} {(now.IsThere ? running.Contains(now.Linux.Id) ? "running" : "stopped" : "disk missing"),-13} {(now.Bytes > 0 ? Size(now.Bytes) : ""),9}  {now.Linux.Folder}");
            return 0;
        case ["check", .. var name]:
            var found = await new Checkup(engine).Run(name is [var one] ? Named(one).Id : null, id => { if (!json) Console.WriteLine("  " + id); }, stop: stop.Token);
            foreach (var finding in found.Found) Console.WriteLine(json ? JsonSerializer.Serialize(finding, form) : $"{finding.IsGood switch { true => "good", false => "WRONG", _ => "not looked at" },-14}{finding.Id} {finding.ProblemCode} {string.Join(" ", finding.Facts?.Select(fact => fact.Key + "=" + fact.Value) ?? [])} {finding.Detail}");
            return found.Found.All(finding => finding.IsGood == true) ? 0 : 1;
        case ["install", var system, var name]:
            return await Run(engine.Install(Enum.Parse<Distro>(system, true), name, Folder(name), Need("user", "the name of your login"), Right(Need("sudo", "asks: it wants the password of the login, free: it asks for nothing")), args.Contains("--default"), Option("version")));
        case ["backup", var name]:
            return await Run(engine.Backup(Target.Of(Named(name)), Need("to", "a folder for the backup"), Option("note"), await Seen(name)));
        case ["plans"]:
            foreach (var plan in engine.Plans(Unreadable)) ShowPlan(plan);
            return 0;
        case ["plan", var name, var day]:
            // "never" turns it off. Windows starts "backups" once an hour as long as one is on.
            var planned = Target.Of(Named(name));
            if (day == "never") engine.EndPlan(planned.Id);
            else ShowPlan(engine.SetPlan(planned, Need("to", "a folder for the backups"), day == "daily" ? null : Enum.Parse<DayOfWeek>(day, true), int.Parse(Option("keep", "3"))));
            Hourly();
            return 0;
        case ["backups"]:
            var looked = await engine.RunPlans(DateTime.Now, Unreadable, stop.Token);
            foreach (var plan in looked) ShowPlan(plan);
            Hourly();
            foreach (var (id, why) in engine.ToTell(DateTime.Now)) { Console.WriteLine($"To tell: {engine.Wsl.List().First(linux => linux.Id == id).Name} {why}"); engine.Told(id, DateTime.Now); }
            return looked.All(plan => plan.ProblemCode.Length == 0) ? 0 : 1;
        case ["go-on"]:
            // Windows starts this once after its restart.
            int worst = 0;
            foreach (var waiting in engine.AfterRestart()) worst = Math.Max(worst, await Run(waiting));
            return worst;
        case ["restore", var file, var name]:
            return await Run(engine.Restore(file, name, Folder(name), args.Contains("--trusted")));
        case ["go-back", var name, var file]:
            return await Run(engine.GoBack(Target.Of(Named(name)), file, Need("folder", "a folder for the restored one"), Need("to", "a folder for the backup"), await Seen(name), isTrusted: args.Contains("--trusted")));
        case ["move", var name]:
            return await Run(engine.Move(Target.Of(Named(name)), Need("folder", "its new folder"), await Seen(name)));
        case ["copy", var name, var second]:
            return await Run(engine.Copy(Target.Of(Named(name)), second, Folder(second), await Seen(name)));
        case ["shrink", var name]:
            return await Run(engine.Shrink(Target.Of(Named(name)), args.Contains("--clean"), await Seen(name)));
        case ["remove", var name]:
            var target = Target.Of(Named(name));
            if (!options.ContainsKey("name")) Console.Error.Write($"This deletes {target.Name} in {target.Folder} for good. Type its name: ");
            return await Run(engine.Remove(target, options.GetValueOrDefault("name") ?? Console.ReadLine() ?? "", await Seen(name)));
        case ["uses", var name]:
            ShowUse(await engine.Uses(Target.Of(Named(name)), stop.Token));
            return 0;
        case ["disk-id", var file]:
            Console.WriteLine($"in the file {Files.Identities(file).InFile}\nfrom Windows {Files.Identities(file).FromWindows}");
            return 0;
        case ["ends"]:
            foreach (var ending in await engine.EndsWithWsl(stop.Token)) { Console.WriteLine($"{ending.Linux.Name}{(ending.Use.IsKnown ? "" : ", it does not say what runs")}"); ShowUse(ending.Use); }
            return 0;
        case ["find-disk", var name]:
            var disks = await engine.FindDisk(Target.Of(Named(name)), stop: stop.Token);
            foreach (var disk in disks) Console.WriteLine(json ? JsonSerializer.Serialize(disk, form) : $"{(disk.IsDeleted ? "in the recycle bin" : disk.Match.ToString().ToLowerInvariant()),-19} {Size(disk.Bytes),9}  {disk.Changed.ToLocalTime():yyyy-MM-dd HH:mm}  {disk.File}  {disk.Name}");
            return disks.Count > 0 ? 0 : 1;
        case ["use-disk", var name, var file]:
            var chosen = (await engine.FindDisk(Target.Of(Named(name)), stop: stop.Token)).FirstOrDefault(disk => string.Equals(disk.File, Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase)) ?? throw new Problem(Problem.DiskMissing, "This is no disk for " + name, ("file", file));
            return await Run(engine.UseDisk(Target.Of(Named(name)), chosen));
        case ["files", var file, .. var where]:
            var inside = await engine.FilesIn(file, stop: stop.Token);
            foreach (var item in inside.In(where.FirstOrDefault() ?? inside.Home)) Console.WriteLine($"{item.Changed.ToLocalTime():yyyy-MM-dd HH:mm} {item.Bytes,14} {(item.IsFolder ? item.Files + " files" : ""),14}  {item.Path}");
            return 0;
        case ["take-out", var file, var folder, .. var paths]:
            return await Run(engine.TakeOut(file, paths, folder));
        case ["put-back", var name, var file, var into, .. var paths]:
            return await Run(engine.PutBack(Target.Of(Named(name)), file, paths, into));
        case ["saved", .. var of]:
            foreach (var backup in of is [var whose] ? engine.BackupsOf(whose) : engine.Backups()) Console.WriteLine(json ? JsonSerializer.Serialize(backup, form) : $"{backup.Made.ToLocalTime():yyyy-MM-dd HH:mm} {Size(backup.Bytes),9}  {backup.Name,-16} {(backup.IsDamaged ? "damaged" : backup.IsAway ? "drive away" : "there"),-10}  {backup.File}  {backup.Remark}");
            return 0;
        case ["check-backup", var file]:
            return await Run(engine.CheckBackup(file));
        case ["save-backup", var file, var folder]:
            return await Run(engine.CopyBackup(file, folder));
        case ["describe-backup", var file, var remark]:
            engine.DescribeBackup(file, Known(file).Number, remark);
            return 0;
        case ["remove-backup", var file]:
            var going = Known(file);
            if (!options.ContainsKey("name")) Console.Error.Write($"This deletes the backup of {going.Name} from {going.Made.ToLocalTime():yyyy-MM-dd HH:mm} for good. Type the name of that Linux: ");
            if ((options.GetValueOrDefault("name") ?? Console.ReadLine() ?? "") != going.Name) { Console.Error.WriteLine("That is another name. Nothing was removed."); return 2; }
            engine.RemoveBackup(file, going.Number);
            return 0;
        case ["look-in", var folder]:
            Console.WriteLine($"{engine.AddBackupPlace(folder)} backups in {folder}");
            return 0;
        case ["backup-folder", .. var to]:
            if (to is [var wanted]) engine.SetBackupFolder(wanted);
            foreach (var linux in engine.Wsl.List()) Console.WriteLine($"{linux.Name}: {engine.BackupFolder(linux.Folder)}");
            return 0;
        case ["other-disks"]:
            await engine.OtherLinuxDisks(disk => Console.WriteLine(json ? JsonSerializer.Serialize(disk, form) : $"{disk.Changed.ToLocalTime():yyyy-MM-dd HH:mm}  {disk.Bytes >> 20} MB  {disk.File}  {disk.Name}"), stop: stop.Token);
            return 0;
        case ["add-disk", var file, var name]:
            return await Run(engine.AddDisk(engine.DiskIn(file) ?? throw new Problem(Problem.NotLinux, "", ("file", file)), name, args.Contains("--trusted")));
        case ["bring-disk", var file, var name, var folder]:
            return await Run(engine.BringDisk(engine.DiskIn(file) ?? throw new Problem(Problem.NotLinux, "", ("file", file)), name, folder, args.Contains("--trusted")));
        case ["take-off", var name]:
            var off = Target.Of(Named(name));
            if (!options.ContainsKey("name")) Console.Error.Write($"This takes {off.Name} off the list. Its disk stays where it is. Type its name: ");
            return await Run(engine.TakeOff(off, options.GetValueOrDefault("name") ?? Console.ReadLine() ?? ""));
        case ["names", var name, .. var known]:
            foreach (var folder in await engine.Names(Target.Of(Named(name)), known, stop.Token)) ShowName(folder);
            return 0;
        case ["free-name", var name, var path]:
            var seen = (await engine.Names(Target.Of(Named(name)), [path], stop.Token)).FirstOrDefault(one => one.Folder == path) ?? throw new Problem(Problem.TargetChanged, "Linux knows no folder " + path);
            ShowName(seen.Removable ? await engine.FreeName(Target.Of(Named(name)), seen, stop.Token) : seen);
            return seen.Removable ? 0 : 1;
        case ["access", var name]:
            ShowAccess(await engine.Access(Target.Of(Named(name)), stop.Token));
            return 0;
        case ["password", var name, var login]:
            return await engine.ChoosePassword(Target.Of(Named(name)), login, stop.Token) ? 0 : 1;
        case ["sudo", var name, var login, var word]:
            ShowAccess(await engine.SetRight(Target.Of(Named(name)), login, Right(word), stop.Token));
            return 0;
        case ["forget-key", var name, var print]:
            var key = (await engine.Access(Target.Of(Named(name)), stop.Token)).Keys.FirstOrDefault(one => one.Fingerprint == print || one.File == print) ?? throw new Problem(Problem.TargetChanged, "No such key");
            ShowAccess(await engine.Forget(Target.Of(Named(name)), key, stop.Token));
            return 0;
        case ["room", var name]:
            var room = await engine.Room(Target.Of(Named(name)), stop.Token);
            Console.WriteLine(json ? JsonSerializer.Serialize(room, form) : $"{Size(room.Disk)} on the drive, {Size(room.Empty)} of it empty, {Size(room.Packages)} packages");
            return 0;
        case ["recognise", var file]:
            Console.WriteLine(json ? JsonSerializer.Serialize(await engine.Recognise(file, stop.Token), form) : (await engine.Recognise(file, stop.Token)).ToString());
            return 0;
        case ["shut-down"]:
            await engine.ShutDown(args.Contains("--close") ? await engine.EndsWithWsl(stop.Token) : [], stop.Token);
            return 0;
        case ["wsl", .. var also]:
            Console.WriteLine($"WSL {await wsl.Version(stop.Token)}, newest {(await engine.NewestWsl(stop.Token))?.ToString() ?? "not known"}");
            if (also is ["update"] && await engine.NewestWsl(stop.Token) is { } newest) return await Run(engine.UpdateWsl(newest, args.Contains("--close") ? await engine.EndsWithWsl(stop.Token) : []));
            return 0;
        case ["jobs"]:
            foreach (var job in engine.Unfinished((path, error) => Console.Error.WriteLine($"Not readable: {path}. {error.Message}"))) Show(job.Progress(), true);
            return 0;
        case ["continue" or "give-up", var id]:
            var open = engine.Unfinished().OrderByDescending(job => job.Note.Begun).FirstOrDefault(job => job.Note.Id == id || id == "last") ?? throw new Problem(Problem.TargetChanged, "No such job");
            return await Run(open, words[0] == "give-up");
        default:
            Console.WriteLine("""
                wsl-manager list
                wsl-manager check [NAME]
                wsl-manager install ubuntu|centos|debian NAME --folder=D:\WSL\NAME --user=alex --sudo=asks|free [--version=24.04] [--default]
                wsl-manager backup NAME --to=E:\Backups [--note=TEXT]
                wsl-manager plan NAME daily|sunday|never --to=E:\Backups [--keep=3]
                wsl-manager plans
                wsl-manager backups
                wsl-manager restore FILE NAME --folder=D:\WSL\NAME
                wsl-manager go-back NAME FILE --folder=D:\WSL\NAME-2 --to=E:\Backups
                wsl-manager move NAME --folder=E:\WSL\NAME
                wsl-manager copy NAME SECOND --folder=D:\WSL\SECOND
                wsl-manager shrink NAME [--clean]
                wsl-manager remove NAME
                wsl-manager uses NAME
                wsl-manager ends
                wsl-manager find-disk NAME
                wsl-manager files BACKUP [FOLDER IN IT]
                wsl-manager take-out BACKUP NEW-FOLDER PATH...
                wsl-manager saved [NAME]
                wsl-manager check-backup FILE
                wsl-manager save-backup FILE FOLDER
                wsl-manager describe-backup FILE TEXT
                wsl-manager remove-backup FILE
                wsl-manager look-in FOLDER
                wsl-manager backup-folder [FOLDER]
                wsl-manager put-back NAME BACKUP NEW-FOLDER-IN-ITS-HOME PATH...
                wsl-manager other-disks
                wsl-manager add-disk FILE NAME
                wsl-manager bring-disk FILE NAME FOLDER
                wsl-manager use-disk NAME FILE
                wsl-manager take-off NAME
                wsl-manager names NAME [FOLDER]
                wsl-manager free-name NAME FOLDER
                wsl-manager access NAME
                wsl-manager password NAME LOGIN
                wsl-manager sudo NAME LOGIN asks|free
                wsl-manager forget-key NAME FINGERPRINT|FILE
                wsl-manager room NAME
                wsl-manager recognise FILE
                wsl-manager shut-down
                wsl-manager wsl [update]
                wsl-manager jobs
                wsl-manager go-on
                wsl-manager continue JOB
                wsl-manager give-up JOB
                A Linux in which programs run is not stopped. With --close you say yes to those that "uses" shows.
                A backup or a disk of another program, and one without a checksum, is used only with --trusted.
                With --json every change is a line of data. With --log the commands of Windows show. --data=FOLDER holds the notes of the jobs.
                """);
            return 2;
    }
}

void ShowName(FolderName name) => Console.WriteLine(json ? JsonSerializer.Serialize(name, form) : $"{name.State,-11} {(name.Sure ? "sure" : "probable"),-9} {name.Folder}  {name.Message}");
SavedBackup Known(string file) => engine.Backups().FirstOrDefault(one => one.File.Equals(Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase)) ?? throw new Problem(Problem.BackupUnknown, "", ("file", file));
Linux Named(string name) => wsl.List().FirstOrDefault(linux => linux.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new Problem(Problem.TargetChanged, "There is no " + name);
async Task<LinuxUse?> Seen(string name) => args.Contains("--close") ? await engine.Uses(Target.Of(Named(name)), stop.Token) : null;
void ShowUse(LinuxUse use)
{
    if (json) { Console.WriteLine(JsonSerializer.Serialize(use, form)); return; }
    foreach (var program in use.Programs) Console.WriteLine($"  program  {program.Name}{(program.Count > 1 ? " x" + program.Count : "")}  {program.Folder}  since {program.Since.ToLocalTime():yyyy-MM-dd HH:mm}{(program.Ports.Count > 0 ? "  port " + string.Join(", ", program.Ports) : "")}");
    if (use.Terminals > 0) Console.WriteLine($"  {use.Terminals} open terminals");
    foreach (var disk in use.Disks) Console.WriteLine($"  other {disk.Kind}  {disk.Folder}  {disk.Source}");
}
string Need(string option, string what) { if (options.GetValueOrDefault(option) is { Length: > 0 } value) return value; Console.Error.WriteLine($"Say it with --{option}=VALUE, {what}."); Environment.Exit(2); return ""; }
AdminRight Right(string word) { if (Enum.TryParse<AdminRight>(word, true, out var right) && right is AdminRight.Asks or AdminRight.Free) return right; Console.Error.WriteLine("asks or free, not " + word); Environment.Exit(2); return default; }
void ShowAccess(Access all)
{
    if (json) { Console.WriteLine(JsonSerializer.Serialize(all, form)); return; }
    foreach (var login in all.Logins) Console.WriteLine($"login    {login.Name,-16} {(login.IsDefault ? "default" : ""),-8} password {login.Password.ToString().ToLowerInvariant(),-6} administers {login.Right.ToString().ToLowerInvariant()}");
    foreach (var key in all.Keys) Console.WriteLine($"key      {key.Login,-16} {(key.OpensThis ? "opens this Linux" : key.IsLocked ? "private, with a passphrase" : "private, without a passphrase"),-30} {key.Type} {key.Fingerprint} {key.Comment}  {key.File}");
    foreach (var rule in all.Rules) Console.WriteLine($"rule     {rule.File}  {rule.Text}");
    Console.WriteLine($"server   {all.Server switch { null => "no SSH server", true => "the SSH server starts with this Linux", _ => "the SSH server is there and off" }}");
}
void Unreadable(string path, Exception error) => Console.Error.WriteLine($"Not readable: {path}. {error.Message}");
void Hourly() => engine.KeepTask(new WindowsTasks(engine.Data), Environment.ProcessPath!, options.ContainsKey("data") ? $"backups \"--data={engine.Data}\"" : "backups", DateTime.Now);
void ShowPlan(Plan plan) => Console.WriteLine(json ? JsonSerializer.Serialize(plan, form)
    : $"{wsl.List().FirstOrDefault(linux => linux.Id == plan.Linux)?.Name ?? plan.Linux.ToString()}  {(plan.Day is { } day ? "every " + day : "every day")} to {plan.Folder}, {plan.Made.Count} of at most {plan.Keep}, last {plan.Last?.ToString("yyyy-MM-dd HH:mm") ?? "none"}{(plan.WaitsSince is { } since ? $", waits since {since:yyyy-MM-dd HH:mm}" : "")}  {plan.ProblemCode}");
string Folder(string name) => Option("folder", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "wsl", name));

async Task<int> Run(Job job, bool givesUp = false)
{
    Lock gate = new();
    job.Changed += progress => { lock (gate) Show(progress, false); };
    if (givesUp) await engine.GiveUp(job, stop.Token);
    else await engine.Run(job, stop.Token);
    if (OperatingSystem.IsWindows()) engine.KeepNextStart(new WindowsNextStart(), Environment.ProcessPath!, options.ContainsKey("data") ? $"go-on \"--data={engine.Data}\"" : "go-on");
    return job.Note.State switch { JobState.Done or JobState.GivenUp => 0, JobState.Stopped => 3, _ => Wrong(job.Note.ProblemCode, job.Note.ProblemDetail, job.Note.ProblemFacts) };
}

void Show(JobProgress now, bool always)
{
    if (json) { Console.WriteLine(JsonSerializer.Serialize(now, form)); return; }
    var step = now.Steps.LastOrDefault(one => one.State is not StepState.Waiting);
    if (always || now.State is not (JobState.Running or JobState.GivingUp)) Console.WriteLine($"{now.Job}  {now.Kind} {now.Name}: {now.State} {now.ProblemCode}, {now.Steps.Count(one => one.State == StepState.Done)} of {now.Steps.Count} steps");
    else if (step is not null) Console.WriteLine($"{now.Kind} {now.Name}  {step.Id,-12} {step.State,-8} {(step.Total > 0 ? $"{Size(step.Done)} of {(step.IsAbout ? "at most " : "")}{Size(step.Total)}" : "")} {(now.WaitsFor.Length > 0 ? "waits for " + now.WaitsFor : "")} {step.Seconds:0.0} s");
}

int Wrong(string code, string detail, IReadOnlyDictionary<string, string> facts)
{
    Console.Error.WriteLine(json ? JsonSerializer.Serialize(new { problem = code, detail, facts }, form) : $"{code}  {string.Join("  ", facts.Select(fact => $"{fact.Key}={fact.Value}"))}\n{detail}");
    return 1;
}

static string Size(double bytes) => bytes >= 1L << 30 ? $"{bytes / (1L << 30):0.0} GB" : $"{bytes / (1L << 20):0} MB";
