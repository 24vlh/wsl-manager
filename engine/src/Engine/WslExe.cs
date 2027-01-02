using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace WslManager;

/// <summary>
/// The real WSL: wsl.exe, and the list that Windows keeps in the registry. Every argument is passed on its own and never as one line of text.
/// The words of wsl.exe have the language of Windows, so only codes, numbers and names are read from them.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class WslExe : IWsl
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Lxss";
    private const string Mark = "wsl-manager-end";
    private static readonly UTF8Encoding Utf8 = new(false);
    private readonly string program = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "wsl.exe");
    private readonly ProcessGroup group = new();

    public WslExe()
    {
        // The tests of the engine run in Linux, where wsl.exe would reach the real Windows.
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
    }

    /// <summary>Every command with its result, for the log.</summary>
    public Action<string>? Log { get; init; }

    // ---- What there is

    public IReadOnlyList<Linux> List()
    {
        using var all = Registry.CurrentUser.OpenSubKey(Key);
        if (all is null) return [];
        string first = all.GetValue("DefaultDistribution") as string ?? "";
        var list = new List<Linux>();
        foreach (string name in all.GetSubKeyNames())
        {
            if (!Guid.TryParse(name, out var id)) continue;
            using var one = all.OpenSubKey(name);
            if (one?.GetValue("DistributionName") is not string title || one.GetValue("BasePath") is not string folder) continue;
            list.Add(new Linux(id, title, folder.StartsWith(@"\\?\", StringComparison.Ordinal) ? folder[4..] : folder, name.Equals(first, StringComparison.OrdinalIgnoreCase),
                one.GetValue("State") switch { 1 or 2 => LinuxState.Ready, 3 => LinuxState.Installing, 4 => LinuxState.Removing, 5 => LinuxState.Converting, 6 => LinuxState.Exporting, 7 => LinuxState.Compacting, _ => LinuxState.Unknown },
                one.GetValue("VhdFileName") as string is { Length: > 0 } disk ? disk : "ext4.vhdx", one.GetValue("DefaultUid") as int? ?? 0,
                one.GetValue("Flavor") as string ?? "", one.GetValue("OsVersion") as string ?? "", ((one.GetValue("Flags") as int? ?? 8) >> 3 & 1) == 1 ? 2 : 1));
        }
        return list;
    }

    public async Task<IReadOnlySet<Guid>> Running(CancellationToken stop)
    {
        // Without a running one it says so with an error, and that is no error.
        var said = await Quick(["--list", "--running", "--quiet"], stop).ConfigureAwait(false);
        var names = said.Out.Split('\n').Select(line => line.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return List().Where(linux => names.Contains(linux.Name)).Select(linux => linux.Id).ToHashSet();
    }

    public async Task<Version?> Version(CancellationToken stop)
    {
        if (!File.Exists(program)) return null;
        var said = await Quick(["--version"], stop).ConfigureAwait(false);
        return said.Code == 0 && Number().Match(said.Out) is { Success: true } number && System.Version.TryParse(number.Value, out var version) ? version : null;
    }

    public async Task Update(CancellationToken stop)
    {
        bool isThere = HasPlatform && await Version(stop).ConfigureAwait(false) is not null;
        // Before WSL is there, Windows has only a small program with its name. It refuses to install anything when its input comes from another program, and says "not installed".
        var said = await Run(isThere ? ["--update"] : ["--install", "--no-distribution"], stop, hasConsole: true).ConfigureAwait(false);
        if (said.Code != 0 && NoDownload(said.Wrong + "\n" + said.Out, said.Problem, OfConnections) is { } why) throw why;
        Good(said);
        // WSL says "restart Windows" only in words, in the language of Windows, and ends as if all was done.
        if (!HasPlatform || await Version(stop).ConfigureAwait(false) is null) throw new Problem(Problem.RestartNeeded);
    }

    /// <summary>
    /// The installer of WSL is a package of Windows Installer, and Windows keeps a copy of it. That puts back every file and setting of the version that is there, without a download.
    /// WSL writes down itself which package it is.
    /// </summary>
    public async Task<Repaired> Repair(CancellationToken stop)
    {
        return Installed() is { } code ? await RunInstaller(Repairs(code)).ConfigureAwait(false) : Repaired.Nothing;
    }

    /// <summary>The installer that put WSL in, by the number that WSL itself writes down.</summary>
    private static Guid? Installed()
    {
        using var all = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var package = all.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Lxss\MSI");
        return Guid.TryParse(package?.GetValue("ProductCode") as string, out var code) ? code : null;
    }

    public WslPackage? Look(string file) => Package.VersionOfWsl(file) is { } version ? new WslPackage(file, version) : null;

    public async Task<Repaired> Install(string file, CancellationToken stop)
    {
        // As long as it is open here nobody can put another file in its place after it was looked at.
        using var kept = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Look(file) is null) throw new Problem(Problem.NotInstaller, "", ("file", file));
        // Windows does nothing at all with an installer that is there already, unless somebody asks for it in these words.
        string again = Guid.TryParse(Package.Says(file)?.GetValueOrDefault("ProductCode"), out var code) && code == Installed() ? " REINSTALL=ALL REINSTALLMODE=va" : "";
        var done = await RunInstaller($"/i \"{file}\"{again} /passive /norestart").ConfigureAwait(false);
        return done == Repaired.Nothing ? throw new Problem(Problem.WindowsFailed, "", ("code", "msiexec")) : done;
    }

    /// <summary>A program of Windows with the rights of an administrator. Windows asks the person first. It can't be stopped half way, so this waits for its end.</summary>
    private async Task<int> RunAsAdministrator(string program, string arguments, bool isHidden)
    {
        var how = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), program), arguments) { UseShellExecute = true, Verb = "runas", WindowStyle = isHidden ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal };
        Process running;
        try { running = Process.Start(how) ?? throw new Problem(Problem.WindowsFailed, "", ("code", program)); }
        catch (System.ComponentModel.Win32Exception error) when (error.NativeErrorCode == Cancelled) { throw new Problem(Problem.PermissionDeclined, error.Message); }
        using (running)
        {
            await running.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            Log?.Invoke($"{program} {arguments}, exit {running.ExitCode}");
            return running.ExitCode;
        }
    }

    /// <summary>The window of Windows Installer shows how far it is.</summary>
    private async Task<Repaired> RunInstaller(string arguments) => await RunAsAdministrator("msiexec.exe", arguments, false).ConfigureAwait(false) switch
    {
        0 => Repaired.Whole,
        1641 or 3010 => Repaired.AfterRestart,
        1602 => throw new Problem(Problem.PermissionDeclined, new System.ComponentModel.Win32Exception(1602).Message),
        // The package is not known any more, or its copy is gone.
        1605 or 1612 or 1619 or 1620 => Repaired.Nothing,
        var other => throw new Problem(Problem.WindowsFailed, new System.ComponentModel.Win32Exception(other).Message, ("code", "msiexec " + other.ToString(CultureInfo.InvariantCulture)))
    };

    /// <summary>The hypervisor of Windows says itself that this Windows may make machines with it. In a guest without that right, or with another hypervisor, WSL 2 can't run.</summary>
    public bool IsPlatformOn
    {
        get
        {
            if (!X86Base.IsSupported) return HasPlatform; // Windows on ARM has no setting for it.
            if ((X86Base.CpuId(1, 0).Ecx >> 31 & 1) == 0) return false;
            var (_, one, two, three) = X86Base.CpuId(0x40000000, 0);
            return (one, two, three) == (0x7263694D, 0x666F736F, 0x76482074) && (X86Base.CpuId(0x40000003, 0).Ebx & 1) == 1;
        }
    }

    /// <summary>One question for both. bcdedit comes first, because DISM ends with 3010 when all went well.</summary>
    public async Task TurnOn(CancellationToken stop)
    {
        string folder = Environment.GetFolderPath(Environment.SpecialFolder.System);
        int exit = await RunAsAdministrator("cmd.exe", $"/d /c \"\"{folder}\\bcdedit.exe\" /set hypervisorlaunchtype auto && \"{folder}\\dism.exe\" /online /enable-feature /featurename:VirtualMachinePlatform /all /norestart /quiet\"", true).ConfigureAwait(false);
        if (exit is not (0 or 3010)) throw new Problem(Problem.WindowsFailed, "", ("code", "DISM " + exit.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// "net stop" would leave off what hangs on this service and has to stop with it. Restart-Service starts that again too.
    /// Another PowerShell can have put its own folders first in the environment, and with those this one doesn't find the command.
    /// </summary>
    public async Task RenewNetwork(CancellationToken stop)
    {
        int exit = await RunAsAdministrator(@"WindowsPowerShell\v1.0\powershell.exe", "-NoProfile -NonInteractive -Command \"$env:PSModulePath = $PSHOME + '\\Modules'; Restart-Service -Name hns -Force -ErrorAction Stop\"", true).ConfigureAwait(false);
        if (exit != 0) throw new Problem(Problem.WindowsFailed, "", ("code", "hns " + exit.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// The short way to repair is /fa, but it ignores every property on the command line, and "norestart" is one. On a clean Windows 11 it restarted the PC without a question, because the service of WSL was in use.
    /// Installing the package again over itself puts back the same files and listens to it.
    /// </summary>
    internal static string Repairs(Guid package) => $"/i {package:B} REINSTALL=ALL REINSTALLMODE=a /passive /norestart";

    /// <summary>WSL itself looks for the same services. The third one is needed from Windows 11 22H2 on.</summary>
    public bool HasPlatform => HasService("vmcompute") && HasService("HNS") && (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) || HasService("vfpext"));

    private static bool HasService(string name)
    {
        nint all = OpenSCManagerW(null, null, 1);
        if (all == 0) throw new Problem(Problem.WindowsFailed, "", ("code", Marshal.GetLastPInvokeError().ToString()));
        nint one = OpenServiceW(all, name, 1);
        // Everything but "no such service" means that it is there.
        bool isThere = one != 0 || Marshal.GetLastPInvokeError() != 1060;
        if (one != 0) CloseServiceHandle(one);
        CloseServiceHandle(all);
        return isThere;
    }
    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)] private static partial nint OpenSCManagerW(string? computer, string? database, uint rights);
    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)] private static partial nint OpenServiceW(nint all, string name, uint rights);
    [LibraryImport("advapi32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseServiceHandle(nint handle);

    // ---- What it does

    public async Task Create(string name, string folder, string image, Action made, CancellationToken stop) =>
        Good(await Watch(Run(["--install", "--from-file", image, "--name", name, "--location", folder, "--no-launch"], stop), made).ConfigureAwait(false));

    public async Task Import(string name, string folder, Stream files, Action made, CancellationToken stop) =>
        Good(await Watch(Run(["--import", name, folder, "-", "--version", "2"], stop, input: files), made).ConfigureAwait(false));

    /// <summary>WSL says nothing while it makes the disk, and that takes minutes. So somebody has to look now and then.</summary>
    private static async Task<T> Watch<T>(Task<T> work, Action look)
    {
        while (await Task.WhenAny(work, Task.Delay(100)).ConfigureAwait(false) != work) look();
        look();
        return await work.ConfigureAwait(false);
    }

    public async Task Export(string name, Stream files, CancellationToken stop)
    {
        try { Good(await Run(["--export", name, "-"], stop, output: files).ConfigureAwait(false)); }
        // WSL lets go of the Linux a moment after its command ended. Nobody could open it before that.
        catch { for (int look = 0; look < 100 && List().Any(linux => linux.Name == name && linux.State == LinuxState.Exporting); look++) await Task.Delay(100, CancellationToken.None).ConfigureAwait(false); throw; }
    }

    public async Task Stop(string name, CancellationToken stop) => Good(await Quick(["--terminate", name], stop).ConfigureAwait(false));

    /// <summary>A command that waits in Linux. It is the only one that is not in the group, because it has to outlive this program. Its word at the end is how uses.sh knows it.</summary>
    public async Task Hold(Guid id, CancellationToken stop)
    {
        var how = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System) };
        foreach (string argument in (string[])["--distribution-id", id.ToString("B"), "--cd", "/", "--exec", "/bin/sh", "-c", "while sleep 86400; do :; done", "wsl-manager-stays"]) how.ArgumentList.Add(argument);
        how.Environment.Remove("WSLENV");
        using var process = Process.Start(how) ?? throw new Problem(Problem.NoWsl);
        // One that can't wait there ends at once.
        try { await process.WaitForExitAsync(stop).WaitAsync(TimeSpan.FromSeconds(1), stop).ConfigureAwait(false); }
        catch (TimeoutException) { Log?.Invoke($"wsl.exe holds {id:B}"); return; }
        throw new Problem(Problem.WindowsFailed, "It does not stay open", ("code", "wsl.exe " + process.ExitCode.ToString(CultureInfo.InvariantCulture)));
    }

    public async Task ShutDown(CancellationToken stop) => Good(await Quick(["--shutdown"], stop).ConfigureAwait(false));
    public async Task Unregister(string name, CancellationToken stop) => Good(await Run(["--unregister", name], stop).ConfigureAwait(false));
    public async Task MakeDefault(string name, CancellationToken stop) => Good(await Quick(["--set-default", name], stop).ConfigureAwait(false));

    public async Task Adopt(string name, string disk, CancellationToken stop)
    {
        var said = await Run(["--import-in-place", name, disk], stop).ConfigureAwait(false);
        // WSL looks for a Linux in the disk before it adds it. It leaves the disk as it is then.
        if (said.Problem.EndsWith("WSL_E_IMPORT_FAILED", StringComparison.OrdinalIgnoreCase)) throw new Problem(Problem.NotLinux, "", ("file", disk));
        try { Good(said); }
        catch (Problem problem) when (problem.Code == Problem.DiskDamaged) { throw new Problem(problem.Code, problem.Detail, ("file", disk)); }
    }
    public async Task ConvertOld(string name, Action made, CancellationToken stop) => Good(await Watch(Run(["--set-version", name, "2"], stop), made).ConfigureAwait(false));
    public async Task Shrink(string name, CancellationToken stop) => Good(await Run(["--manage", name, "--compact"], stop).ConfigureAwait(false));

    /// <summary>The same as WSL does for --move: it writes the folder into its list. The picture of the Start menu and of Windows Terminal lies beside the disk, so both learn its new place.</summary>
    public async Task Relocate(Guid id, string disk, CancellationToken stop)
    {
        string folder = Path.GetDirectoryName(disk)!, file = Path.GetFileName(disk);
        if ((await Running(stop).ConfigureAwait(false)).Contains(id)) throw new Problem(Problem.WindowsFailed, "It is running");
        using var one = Registry.CurrentUser.OpenSubKey($@"{Key}\{id:B}", true) ?? throw new Problem(Problem.TargetChanged, "", ("now", "gone"));
        string picture = Path.Combine(folder, "shortcut.ico");
        if (File.Exists(picture))
        {
            try { ChangeProfile(one.GetValue("TerminalProfilePath") as string, profile => { if (profile["icon"] is null) return false; profile["icon"] = picture; return true; }); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { Log?.Invoke("The Terminal profile keeps its picture: " + error.Message); }
            try { if (one.GetValue("ShortcutPath") is string { Length: > 0 } link && File.Exists(link)) Shortcut.Picture(link, picture); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or COMException) { Log?.Invoke("The Start menu keeps its picture: " + error.Message); }
        }
        // Without a value WSL takes the usual name of the file.
        if ((one.GetValue("VhdFileName") as string is { Length: > 0 } now ? now : "ext4.vhdx") != file) one.SetValue("VhdFileName", file, RegistryValueKind.String);
        // WSL writes some folders in the long form. It stays the form that was there.
        bool isLong = (one.GetValue("BasePath") as string)?.StartsWith(@"\\?\", StringComparison.Ordinal) == true;
        one.SetValue("BasePath", isLong ? @"\\?\" + folder : folder, RegistryValueKind.String);
        one.Flush();
    }

    public Task SkipFirstQuestions(Guid id, CancellationToken stop)
    {
        using var one = Registry.CurrentUser.OpenSubKey($@"{Key}\{id:B}", true) ?? throw new Problem(Problem.TargetChanged, "", ("now", "gone"));
        if (one.GetValue("RunOOBE") is int and not 0) one.SetValue("RunOOBE", 0, RegistryValueKind.DWord);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Windows has no command for it. It reads the name from its list at every use, so the name is changed there while the Linux is stopped.
    /// The entry in the Start menu and the profile of Windows Terminal find a Linux by its ID and only show the name. They come first, so that everything is done once the name is there.
    /// </summary>
    public async Task Rename(Guid id, string name, CancellationToken stop)
    {
        if ((await Running(stop).ConfigureAwait(false)).Contains(id)) throw new Problem(Problem.WindowsFailed, "It is running");
        if (List().Any(linux => linux.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new Problem(Problem.NameTaken, "", ("name", name));
        using var one = Registry.CurrentUser.OpenSubKey($@"{Key}\{id:B}", true) ?? throw new Problem(Problem.TargetChanged, "", ("now", "gone"));
        string before = one.GetValue("DistributionName") as string ?? "";
        try { ChangeProfile(one.GetValue("TerminalProfilePath") as string, profile => { if (profile["name"] is not JsonValue title || !title.TryGetValue(out string? text) || text != before) return false; profile["name"] = name; return true; }); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { Log?.Invoke("The Terminal profile keeps its name: " + error.Message); }
        try { RenameShortcut(one, name); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log?.Invoke("The Start menu keeps the name: " + error.Message); }
        one.SetValue("DistributionName", name, RegistryValueKind.String);
        one.Flush();
    }

    private static void RenameShortcut(RegistryKey one, string name)
    {
        if (one.GetValue("ShortcutPath") is not string { Length: > 0 } now) return;
        string next = Path.Combine(Path.GetDirectoryName(now)!, name + ".lnk");
        if (File.Exists(now) && !File.Exists(next)) File.Move(now, next);
        // When the program ended in between, the file has its new name already.
        if (!File.Exists(now) && File.Exists(next)) one.SetValue("ShortcutPath", next, RegistryValueKind.String);
    }

    private static void ChangeProfile(string? path, Func<JsonNode, bool> change)
    {
        if (path is null || !File.Exists(path) || JsonNode.Parse(File.ReadAllText(path)) is not { } all) return;
        bool isChanged = false;
        foreach (var profile in all["profiles"] as JsonArray ?? [])
            if (profile is not null && change(profile)) isChanged = true;
        if (isChanged) new Files().Write(path, JsonSerializer.SerializeToUtf8Bytes(all));
    }

    public async Task<string> Say(Guid id, string user, string script, IReadOnlyList<string> values, CancellationToken stop, Action<string>? tells = null)
    {
        using var lines = tells is null ? null : new Lines(tells);
        string[] who = user.Length > 0 ? ["--user", user] : [];
        using var input = new MemoryStream(Utf8.GetBytes(script.Replace("\r\n", "\n") + $"\necho {Mark}\n"));
        var said = await Run(["--distribution-id", id.ToString("B"), .. who, "--cd", "/", "--exec", "/bin/sh", "-s", "--", .. values], stop, input: input, output: lines).ConfigureAwait(false);
        if (lines is not null) said = said with { Out = lines.All };
        if (LastWords(said.Code, said.Wrong, said.Out, [user, .. values]) is { Length: > 0 } last) Log?.Invoke("Linux said: " + last);
        int end = said.Out.LastIndexOf(Mark, StringComparison.Ordinal);
        if (said.Code == 0 && end >= 0) return said.Out[..end];
        if (said.Problem.Length > 0) Good(said);
        // The script itself ended with an error, or something took Linux away under it.
        throw said.Code == 0 ? new Problem(Problem.StoppedOutside) : new Problem(Problem.LinuxFailed, (said.Wrong + "\n" + said.Out).Trim(), ("exit", said.Code.ToString()));
    }

    public async Task Give(Guid id, IReadOnlyList<string> command, Stream bytes, CancellationToken stop)
    {
        // wsl.exe can lose why a command ended before it had read everything. So the command also leaves it in Linux, under this name.
        string name = "wsl-manager-" + Guid.NewGuid().ToString("N");
        var said = await Run(["--distribution-id", id.ToString("B"), "--cd", "/", "--exec", "/bin/sh", "-c", Engine.Text("give.sh"), name, .. command], stop, input: bytes).ConfigureAwait(false);
        if (said.Problem.Length > 0 || said.Code == -1) Good(said);
        if (said.Code == 0) return;
        var (exit, words) = await Given(id, name, stop).ConfigureAwait(false) ?? (said.Code.ToString(CultureInfo.InvariantCulture), (said.Wrong + "\n" + said.Out).Trim());
        throw new Problem(Problem.LinuxFailed, words, ("exit", exit));
    }

    /// <summary>Why the command of <see cref="Give"/> ended, in its own words. Null when Linux doesn't say it any more. Then what came through has to do.</summary>
    private async Task<(string Exit, string Words)?> Given(Guid id, string name, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            string[] said = (await Say(id, "", Engine.Text("given.sh"), [name], limit.Token).ConfigureAwait(false)).Split('\n', 2);
            return said is [['e', 'x', 'i', 't', ' ', .. var exit], var words] ? (exit.Trim(), words.Trim()) : null;
        }
        catch (Problem) { return null; }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { return null; }
    }

    public async Task<bool> Type(Guid id, string user, IReadOnlyList<string> command, CancellationToken stop)
    {
        // Without a redirection Windows gives the command a window of its own, or the one that this program runs in.
        var how = new ProcessStartInfo(program) { UseShellExecute = false, WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System) };
        foreach (string argument in (string[])["--distribution-id", id.ToString("B"), .. user.Length > 0 ? ["--user", user] : Array.Empty<string>(), "--cd", "/", "--exec", .. command]) how.ArgumentList.Add(argument);
        how.Environment.Remove("WSLENV");
        using var process = Process.Start(how) ?? throw new Problem(Problem.NoWsl);
        group.Add(process);
        using var ends = stop.Register(() => End(process));
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        stop.ThrowIfCancellationRequested();
        Log?.Invoke($"a window for {command[0]}, exit {process.ExitCode}");
        return process.ExitCode == 0;
    }

    // ---- One command

    /// <summary>
    /// Everything that a command gives. When this is stopped or cannot be written, the command ends, and so does this side of its pipe.
    /// WSL itself writes into the pipe, not the command. As long as somebody could still read there it waits, and the Linux stays locked.
    /// </summary>
    internal static async Task Take(Process process, Stream into, CancellationToken stop)
    {
        try { await process.StandardOutput.BaseStream.CopyToAsync(into, 1 << 18, stop).ConfigureAwait(false); }
        catch { End(process); process.StandardOutput.Close(); throw; }
    }

    private static void End(Process process) { try { process.Kill(true); } catch (InvalidOperationException) { } }

    private const int Cancelled = 1223, CancelledAsResult = unchecked((int)0x800704C7);

    private sealed record Said(int Code, string Out, string Wrong, string Problem);

    /// <summary>The code of WSL, for example "Wsl/Service/E_UNEXPECTED". It is the same in every language.</summary>
    private static void Good(Said said)
    {
        if (said.Code == 0) return;
        // When its service is shut down, wsl.exe ends in the middle of its work and says nothing. Every refusal of WSL has words.
        if (said.Code == -1 && (said.Wrong + said.Out).Trim().Length == 0) throw new Problem(Problem.StoppedOutside, "", ("exit", "-1"));
        // The small program that Windows has before WSL is there knows none of its codes. Its answer to a No is the number of Windows for "cancelled by the person", or only the sentence that belongs to it, in the language of Windows.
        string words = (said.Wrong + "\n" + said.Out).Trim();
        if (said.Code is Cancelled or CancelledAsResult || said.Problem.Length == 0 && words.Contains(new System.ComponentModel.Win32Exception(Cancelled).Message.TrimEnd('.', ' '), StringComparison.OrdinalIgnoreCase))
            throw new Problem(Problem.PermissionDeclined, words, ("exit", said.Code.ToString()));
        string last = said.Problem.Split('/')[^1].ToUpperInvariant();
        string code = last switch
        {
            "WSL_E_DISTRO_NOT_FOUND" => Problem.TargetChanged,
            "WSL_E_NOT_A_LINUX_DISTRO" => Problem.NotLinux,
            "WSL_E_DISK_CORRUPTED" or "ERROR_FILE_CORRUPT" or "0X80070570" or "ERROR_DISK_CORRUPT" or "0X80070571" => Problem.DiskDamaged,
            "ERROR_ALREADY_EXISTS" or "0X800700B7" or "WSL_E_DISTRIBUTION_NAME_ALREADY_EXISTS" => Problem.NameTaken,
            "ERROR_FILE_EXISTS" or "0X80070050" or "WSL_E_INSTALL_PATH_ALREADY_EXISTS" => Problem.FolderUsed,
            "ERROR_DISK_FULL" or "0X80070070" => Problem.NoSpace,
            "ERROR_FILE_NOT_FOUND" or "ERROR_PATH_NOT_FOUND" or "0X80070002" or "0X80070003" => Problem.DiskMissing,
            "ERROR_CANCELLED" or "0X800704C7" => Problem.PermissionDeclined,
            "ERROR_SUCCESS_REBOOT_REQUIRED" or "0X80070BC2" => Problem.RestartNeeded,
            "HCS_E_HYPERV_NOT_INSTALLED" or "0X80370102" or "WSL_E_WSL_OPTIONAL_COMPONENT_REQUIRED" => Problem.NoWsl,
            "E_UNEXPECTED" or "0X8000FFFF" or "E_ABORT" or "0X80004004" or "0X800706BE" or "0X800706BA" or "0X80010108" => Problem.StoppedOutside,
            _ => Problem.WindowsFailed
        };
        throw new Problem(code, words, ("exit", said.Code.ToString()), ("code", said.Problem));
    }

    /// <summary>
    /// Why WSL could not be downloaded. Null when that was not the reason. Before WSL is there, Windows gives only the sentence that belongs to its number, in its own language.
    /// The answer of a server stands in it as a number in every language, for example "Gateway timeout (504)."
    /// </summary>
    /// <param name="says">The sentences of Windows for the number of a connection that failed.</param>
    internal static Problem? NoDownload(string words, string code, Func<int, IEnumerable<string>> says)
    {
        string last = code.Split('/')[^1].ToUpperInvariant(); words = words.Trim();
        if (HttpAnswer().Match(words) is { Success: true } answer)
        {
            (string, string)[] facts = [("status", answer.Groups[1].Value), ("by", "wsl")];
            return new Problem(Problem.ServerRefused, words, answer.Groups[1].Value is ['5', ..] or "408" or "429" ? [.. facts, ("busy", "1")] : facts);
        }
        if (Is(12037, 12038, 12045, 12175)) return new Problem(Problem.NotSecure, words, ("code", last));
        // No answer in time, no such name, no connection, or one that broke.
        return Is(12002, 12007, 12029, 12030, 12031) || last.StartsWith("WININET_E_", StringComparison.Ordinal) ? new Problem(Problem.NoInternet, words, ("code", last)) : null;

        bool Is(params int[] numbers) => numbers.Any(number => last == $"0X{unchecked((int)0x80070000) | number:X8}"
            || says(number).Any(sentence => sentence.Trim().TrimEnd('.') is { Length: > 0 } plain && words.Contains(plain, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>They don't stand with the other sentences of Windows. The two parts of it that make connections have them, each in its own words.</summary>
    private static IEnumerable<string> OfConnections(int number)
    {
        foreach (string part in (string[])["winhttp.dll", "wininet.dll"])
        {
            // Only to read in it. Nothing of it runs.
            nint read = LoadLibraryExW(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), part), 0, 0x22);
            if (read == 0) continue;
            char[] sentence = new char[1024];
            uint length = FormatMessageW(0xA00, read, (uint)number, 0, ref sentence[0], (uint)sentence.Length, 0); // From this file, and nothing is put into it.
            FreeLibrary(read);
            if (length > 0) yield return new string(sentence, 0, (int)length);
        }
    }
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial nint LoadLibraryExW(string file, nint none, uint how);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool FreeLibrary(nint file);
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial uint FormatMessageW(uint how, nint file, uint number, uint language, ref char into, uint room, nint values);

    /// <summary>A command that has little to do. When it says nothing for two minutes, the service of WSL hangs, and waiting longer changes nothing.</summary>
    private async Task<Said> Quick(string[] arguments, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromMinutes(2));
        try { return await Run(arguments, limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new Problem(Problem.NoAnswer, "", ("command", arguments[0]), ("seconds", "120")); }
    }

    /// <summary>
    /// WSL writes UTF-8 when it is asked for it. The small program that Windows has before WSL is there, and some messages of Windows, come in UTF-16 all the same, also behind each other in one answer.
    /// So every line is read by itself. In UTF-16 the two signs of a line end never stand next to each other.
    /// </summary>
    internal static string Words(byte[] said)
    {
        if (!said.AsSpan().Contains((byte)0)) return Utf8.GetString(said);
        var words = new StringBuilder();
        for (int at = 0; at < said.Length;)
        {
            var line = said.AsSpan(at);
            int narrow = line.IndexOf("\r\n"u8), wide = line.IndexOf("\r\0\n\0"u8);
            if (narrow >= 0 && (wide < 0 || narrow < wide)) line = line[..(narrow + 2)]; else if (wide >= 0) line = line[..(wide + 4)];
            at += line.Length;
            int plain = Narrow(line);
            words.Append(Utf8.GetString(line[..plain]));
            line = line[plain..];
            // The same the other way round: UTF-16 without a line end, and then a line in UTF-8.
            int rest = line.EndsWith("\r\n"u8) ? line.LastIndexOf((byte)0) + 1 : line.Length;
            if (rest % 2 != 0) rest = line.Length;
            words.Append(rest % 2 == 0 ? Encoding.Unicode.GetString(line[..rest]).TrimStart('\uFEFF') : Utf8.GetString(line[..rest])).Append(Utf8.GetString(line[rest..]));
        }
        return words.ToString();
    }

    /// <summary>
    /// How much of a line is UTF-8 before UTF-16 begins. The codes of a console have no line end, so a sentence of Windows can follow them directly.
    /// The first zero belongs to the first sign of UTF-16 that UTF-8 has too. What stands before it is UTF-8 when it can't be half a sign of UTF-16, or begins with such a code, or is long and has only readable signs.
    /// </summary>
    private static int Narrow(ReadOnlySpan<byte> line)
    {
        int zero = line.IndexOf((byte)0), before = zero - 1;
        if (zero < 0) return line.Length;
        if (before <= 0) return 0;
        var head = line[..before];
        if (!System.Text.Unicode.Utf8.IsValid(head) || head.IndexOfAny((byte)'\r', (byte)'\n') >= 0) return 0;
        return before % 2 == 1 || head.StartsWith("\x1b["u8) || before >= 16 && !head.ContainsAnyInRange((byte)0, (byte)31) ? before : 0;
    }

    /// <summary>
    /// Why a script in Linux failed, in its own last words, for the log. Somebody may send that file to a stranger, so names, folders of a person, addresses and keys are taken out.
    /// Scripts of "wsl" end well in any case and say "ended" with a number. Their reason stands behind "said".
    /// </summary>
    /// <param name="values">What was handed to the script. A name of the person can be among it.</param>
    internal static string LastWords(int code, string wrong, string text, IReadOnlyList<string> values)
    {
        string[] Of(string words) => words.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        string[] lines = Of(text);
        string[] said = lines.LastOrDefault(line => line.StartsWith("ended ", StringComparison.Ordinal)) is { } end && end != "ended 0" ? [.. lines.Where(line => line.StartsWith("said ", StringComparison.Ordinal)).Select(line => line[5..]), end] : [];
        if (code == 0 && said.Length == 0) return "";
        string last = string.Join(" / ", Of(wrong).TakeLast(4).Concat(said.TakeLast(5)).Select(line => line.Length > 300 ? line[..300] + "…" : line));
        foreach (string value in values.Select(value => value.StartsWith("--", StringComparison.Ordinal) ? value.Split('=', 2).ElementAtOrDefault(1) ?? "" : value).Where(value => value.Length > 2).OrderByDescending(value => value.Length))
            last = Regex.Replace(last, $@"(?<!\w){Regex.Escape(value)}(?!\w)", "…");
        return Private().Replace(new string([.. last.Where(sign => !char.IsControl(sign))]), static found => found.Groups[1].Value + "…");
    }

    /// <summary>What a console was told, without its colours, titles and places. Where the place changes, a new line begins.</summary>
    internal static string Plain(string words) => ConsoleCode().Replace(words, static code => code.Value.EndsWith('H') && code.Value is not "\x1b[H" ? "\n" : "");

    /// <param name="hasConsole">Its input is a console that nobody sees. A command that asks something there waits for good, so all others get an input that ends at once.</param>
    private async Task<Said> Run(string[] arguments, CancellationToken stop, Stream? input = null, Stream? output = null, bool hasConsole = false)
    {
        stop.ThrowIfCancellationRequested();
        var how = new ProcessStartInfo(program)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = !hasConsole, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System)
        };
        foreach (string argument in arguments) how.ArgumentList.Add(argument);
        how.Environment["WSL_UTF8"] = "1";
        how.Environment.Remove("WSLENV");
        var clock = Stopwatch.StartNew();
        using var process = Process.Start(how) ?? throw new Problem(Problem.NoWsl);
        group.Add(process);
        using var ends = stop.Register(() => End(process));

        Exception? broken = null;
        var gives = Task.Run(async () =>
        {
            try
            {
                if (input is not null) await input.CopyToAsync(process.StandardInput.BaseStream, 1 << 18, stop).ConfigureAwait(false);
            }
            // When the command ends early its own words are the reason. A damaged backup has to end the command before it is complete.
            catch (IOException) { }
            catch (Exception error) { broken = error; End(process); }
            finally { try { if (!hasConsole) process.StandardInput.Close(); } catch (IOException) { } }
        }, CancellationToken.None);
        var wrong = Task.Run(async () =>
        {
            using var all = new MemoryStream();
            await process.StandardError.BaseStream.CopyToAsync(all, CancellationToken.None).ConfigureAwait(false);
            return hasConsole ? Plain(Words(all.ToArray())) : Words(all.ToArray());
        }, CancellationToken.None);
        string text = "";
        try
        {
            using var all = new MemoryStream();
            await Take(process, output ?? all, stop).ConfigureAwait(false);
            text = hasConsole ? Plain(Words(all.ToArray())) : Words(all.ToArray());
        }
        catch
        {
            // The command is over, so nobody waits for its last words. A program that it left behind can hold them open.
            foreach (Task rest in (Task[])[gives, wrong]) _ = rest.ContinueWith(static over => _ = over.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
            throw;
        }
        await gives.ConfigureAwait(false);
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        stop.ThrowIfCancellationRequested();
        if (broken is not null) throw broken is Problem ? broken : new Problem(Problem.WindowsFailed, broken.Message);
        string bad = await wrong.ConfigureAwait(false);
        string code = ErrorCode().Match(bad + "\n" + text) is { Success: true } match ? match.Value : "";
        // Why a command of WSL itself failed. What a program in Linux said stays out of the file.
        string why = process.ExitCode != 0 && input is null && output is null ? ", " + string.Join(" / ", (bad + "\n" + text).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Take(3)) : "";
        if (why.Length > 300) why = why[..300];
        Log?.Invoke($"{clock.Elapsed.TotalSeconds:0.0} s, exit {process.ExitCode}{(code.Length > 0 ? " " + code : "")}: wsl.exe {string.Join(' ', arguments)}{why}");
        return new Said(process.ExitCode, text, bad, code);
    }

    [GeneratedRegex(@"\d+\.\d+\.\d+")] private static partial Regex Number();
    [GeneratedRegex(@"\bWsl/[A-Za-z0-9_/]+")] private static partial Regex ErrorCode();
    [GeneratedRegex(@"((?:/home/|[\\/]Users[\\/]))[^\\/\s:'""]+|[^\s@<>'""]+@[^\s@<>'""]+|\b[A-Za-z0-9_+=-]{32,}", RegexOptions.IgnoreCase)] private static partial Regex Private();
    [GeneratedRegex(@"\(([45][0-9]{2})\)")] private static partial Regex HttpAnswer();
    [GeneratedRegex(@"\x1b(?:\[[0-?]*[ -/]*[@-~]|\][^\x07\x1b]*(?:\x07|\x1b\\))")] private static partial Regex ConsoleCode();
}

/// <summary>The commands of this program end with it, also when it crashes.</summary>
[SupportedOSPlatform("windows")]
internal sealed partial class ProcessGroup : IDisposable
{
    private readonly nint handle = CreateJobObjectW(0, null);

    public ProcessGroup()
    {
        var limits = new Limits { Flags = 0x2000 }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        SetInformationJobObject(handle, 9, ref limits, (uint)Marshal.SizeOf<Limits>());
    }
    public void Add(Process process) => AssignProcessToJobObject(handle, process.Handle);
    public void Dispose() => CloseHandle(handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct Limits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint LeastSet, MostSet;
        public uint Processes;
        public nuint Affinity;
        public uint Priority, Scheduling;
        public ulong Reads, Writes, Others, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, MostProcessMemory, MostJobMemory;
    }
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)] private static partial nint CreateJobObjectW(nint security, string? name);
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetInformationJobObject(nint job, int kind, ref Limits limits, uint size);
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool AssignProcessToJobObject(nint job, nint process);
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint handle);
}

/// <summary>A link of Windows, changed through the part of Windows that owns its format.</summary>
[SupportedOSPlatform("windows")]
internal static class Shortcut
{
    /// <summary>Another picture. Everything else in the link stays.</summary>
    public static void Picture(string link, string picture)
    {
        object shell = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"), true)!)!;
        try
        {
            ((IPersistFile)shell).Load(link, 2); // STGM_READWRITE
            ((IShellLinkW)shell).SetIconLocation(picture, 0);
            ((IPersistFile)shell).Save(link, true);
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    // The order of the functions is the contract of Windows. Only the one that is used has its real form.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath(); void GetIDList(); void SetIDList(); void GetDescription(); void SetDescription(); void GetWorkingDirectory(); void SetWorkingDirectory();
        void GetArguments(); void SetArguments(); void GetHotkey(); void SetHotkey(); void GetShowCmd(); void SetShowCmd(); void GetIconLocation();
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int number);
    }
}

/// <summary>What a command says, line by line while it works, and all of it at the end.</summary>
internal sealed class Lines(Action<string> tells) : Stream
{
    private readonly MemoryStream all = new();
    private int told;
    public string All => Encoding.UTF8.GetString(all.GetBuffer(), 0, (int)all.Length);
    public override void Write(ReadOnlySpan<byte> bytes)
    {
        all.Write(bytes);
        var fresh = all.GetBuffer().AsSpan(told, (int)all.Length - told);
        for (int end; (end = fresh.IndexOf((byte)'\n')) >= 0; fresh = fresh[(end + 1)..], told += end + 1) tells(Encoding.UTF8.GetString(fresh[..end]).TrimEnd('\r'));
    }
    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> bytes, CancellationToken stop = default) { Write(bytes.Span); return default; }
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => all.Length;
    public override long Position { get => all.Length; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
