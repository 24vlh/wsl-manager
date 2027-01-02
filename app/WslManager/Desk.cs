using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;

namespace WslManager.App;

/// <summary>What only Windows can say or do for this app. Tests have one of their own.</summary>
public interface IDesk
{
    /// <summary>The drives in and at this PC, without those of the network.</summary>
    IReadOnlyList<PcDrive> Drives { get; }
    string SystemDrive { get; }
    string Person { get; }
    string Downloads { get; }
    /// <summary>The processor may run a second system. It can be off in the settings of the PC itself.</summary>
    bool HasVirtualization { get; }
    /// <summary>A window in which the person types commands of this Linux.</summary>
    void Open(Guid linux);
    /// <summary>The same in a folder of Linux, in Windows Terminal ("terminal") or in PowerShell ("powershell").</summary>
    void Open(Guid linux, string folder, string shell);
    /// <summary>The PowerShell that Microsoft offers beside the one of Windows.</summary>
    bool HasPowerShell { get; }
    Task GetPowerShell(CancellationToken stop);
    /// <summary>A file of text in the editor of Windows.</summary>
    void Edit(string file);
    /// <summary>Where a program of the Start menu lies, or null.</summary>
    string? FolderOf(string name);
    void Show(string folder);
    /// <summary>The folder of this file, with the file chosen in it.</summary>
    void ShowFile(string file);
    void OpenBin();
    /// <summary>Opens a program by its name in the Start menu. False when it isn't there.</summary>
    bool OpenProgram(string name);
    void Restart();
}

public sealed partial class WindowsDesk : IDesk
{
    private static string Program(string name) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), name);

    public IReadOnlyList<PcDrive> Drives
    {
        get
        {
            var all = new List<PcDrive>();
            foreach (var drive in DriveInfo.GetDrives().Where(drive => drive.DriveType is DriveType.Fixed or DriveType.Removable))
            {
                // A stick can go away between the list and the question.
                try { if (drive.IsReady) all.Add(new(drive.Name.TrimEnd('\\'), drive.AvailableFreeSpace, drive.TotalSize)); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
            return all;
        }
    }

    public string SystemDrive => Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.System))!.TrimEnd('\\');
    public string Person => Environment.UserName;

    public string Downloads
    {
        get
        {
            // The person can have moved this folder, so Windows is asked where it is.
            if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, 0, out nint path) != 0) return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            try { return Marshal.PtrToStringUni(path)!; }
            finally { Marshal.FreeCoTaskMem(path); }
        }
    }

    /// <summary>Once the part of Windows for Linux runs, the processor names it and no longer says that it could.</summary>
    public bool HasVirtualization => IsProcessorFeaturePresent(21) || X86Base.IsSupported && (X86Base.CpuId(1, 0).Ecx >> 31 & 1) == 1;

    public void Open(Guid linux) => Open(linux, "~", "terminal");
    public void Open(Guid linux, string folder, string shell)
    {
        string wsl = Program("wsl.exe"), id = linux.ToString("B");
        // PowerShell reads its command as a script, so the folder stands in quotes of that language.
        if (shell == "powershell") Start(PowerShell ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"), "-NoLogo", "-NoExit", "-Command", $"& '{wsl}' --distribution-id '{id}' --cd '{folder.Replace("'", "''", StringComparison.Ordinal)}'");
        // Windows Terminal takes a semicolon for the next command. Without it Windows opens its own window for commands.
        else if (Terminal is { } terminal) Start(terminal, "new-tab", wsl, "--distribution-id", id, "--cd", folder.Replace(";", "\\;", StringComparison.Ordinal));
        else Start(wsl, "--distribution-id", id, "--cd", folder);
    }

    private static string Apps => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps");
    private static string? Terminal => Path.Combine(Apps, "wt.exe") is var file && File.Exists(file) ? file : null;
    private static string? PowerShell => ((string[])[Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe"), Path.Combine(Apps, "pwsh.exe")]).FirstOrDefault(File.Exists);
    public bool HasPowerShell => PowerShell is not null;

    /// <summary>The program of Windows that installs programs. It shows its own progress, and the question of Windows comes from there.</summary>
    public async Task GetPowerShell(CancellationToken stop)
    {
        Process? running;
        try { running = Process.Start(new ProcessStartInfo(Path.Combine(Apps, "winget.exe"), "install --id Microsoft.PowerShell --exact --source winget") { UseShellExecute = true }); }
        catch (Win32Exception) { Start("https://learn.microsoft.com/powershell/scripting/install/installing-powershell-on-windows"); return; }
        if (running is null) return;
        using (running) await running.WaitForExitAsync(stop).ConfigureAwait(false);
        if (!HasPowerShell) throw new Problem(Problem.WindowsFailed, "", ("code", "winget " + running.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    public void Edit(string file) => Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe"), file);

    public string? FolderOf(string name)
    {
        if (!OperatingSystem.IsWindows() || LinkOf(name) is not { } link) return null;
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            return Path.GetDirectoryName((string)shell.CreateShortcut(link).TargetPath);
        }
        // Without the part of Windows that reads links nobody can say it.
        catch (Exception error) when (error is COMException or ArgumentNullException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return null; }
    }
    public void Show(string folder) => Start(folder);
    /// <summary>Explorer reads its line in a way of its own, so the quotes stand only around the path.</summary>
    public void ShowFile(string file) => Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{file}\""))?.Dispose();

    public void OpenBin() => Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "shell:RecycleBinFolder");

    public bool OpenProgram(string name)
    {
        if (LinkOf(name) is not { } link) return false;
        Start(link);
        return true;
    }

    private static string? LinkOf(string name)
    {
        foreach (var menu in (Environment.SpecialFolder[])[Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.CommonStartMenu])
        {
            string folder = Environment.GetFolderPath(menu);
            if (folder.Length == 0 || !Directory.Exists(folder)) continue;
            if (Directory.EnumerateFiles(folder, name + ".lnk", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).FirstOrDefault() is { } link) return link;
        }
        return null;
    }

    /// <summary>
    /// Windows asks the other programs to close and waits for whoever has something unsaved. It is told directly, without a program between: shutdown.exe once failed to start in a VM,
    /// Windows showed an error about it, and this app could not know that no restart came.
    /// </summary>
    public void Restart()
    {
        const uint change = 0x20 | 0x8, restart = 2, plannedInstallation = 0x80040002;
        if (!OpenProcessToken(Process.GetCurrentProcess().Handle, change, out nint token)) throw new Win32Exception();
        try
        {
            // Every person has this right. It is off until a program asks for it, and Windows says "yes" here also when it gave nothing.
            if (!LookupPrivilegeValue(null, "SeShutdownPrivilege", out long right)) throw new Win32Exception();
            bool isAsked = AdjustTokenPrivileges(token, false, new Right { Count = 1, Id = right, State = 2 }, 0, 0, 0);
            int answer = Marshal.GetLastPInvokeError();
            if (!isAsked || answer != 0) throw new Win32Exception(answer);
        }
        finally { CloseHandle(token); }
        if (!ExitWindowsEx(restart, plannedInstallation)) throw new Win32Exception();
    }

    private static void Start(string file, params string[] arguments)
    {
        var how = new ProcessStartInfo(file) { UseShellExecute = true, WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
        foreach (string argument in arguments) how.ArgumentList.Add(argument);
        Process.Start(how)?.Dispose();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct Right { public int Count; public long Id; public int State; }
    [LibraryImport("advapi32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool OpenProcessToken(nint process, uint access, out nint token);
    [LibraryImport("advapi32.dll", EntryPoint = "LookupPrivilegeValueW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool LookupPrivilegeValue(string? pc, string name, out long id);
    [LibraryImport("advapi32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool AdjustTokenPrivileges(nint token, [MarshalAs(UnmanagedType.Bool)] bool allOff, in Right right, int size, nint before, nint needed);
    [LibraryImport("user32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool ExitWindowsEx(uint how, uint reason);
    [LibraryImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint handle);
    [LibraryImport("shell32.dll")] private static partial int SHGetKnownFolderPath(in Guid id, uint flags, nint person, out nint path);
    [LibraryImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsProcessorFeaturePresent(uint feature);
}
