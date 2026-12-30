using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace WslManager;

/// <summary>What Windows starts once, the next time this person logs in. Tests have one of their own.</summary>
public interface INextStart
{
    string? Read(string name);
    void Write(string name, string command);
    void Remove(string name);
}

public sealed partial class Engine
{
    /// <summary>Jobs that wait for the restart of Windows. The person said yes to them already, so a program that starts goes on with them by itself. When Windows did not restart, they wait again.</summary>
    public IReadOnlyList<Job> AfterRestart() => [.. Unfinished().Where(job => job.Note.State == JobState.Failed && job.Note.ProblemCode == Problem.RestartNeeded)];

    /// <summary>
    /// Install or update WSL. Windows puts its own part in only while it restarts, and until then WSL says that it is missing. Asking again would only bring
    /// one more request for permission. So the moment is written down, and before a restart nobody is asked twice.
    /// </summary>
    internal async Task GetWsl(CancellationToken stop)
    {
        if (!Wsl.HasPlatform && WaitsForWindows()) throw new Problem(Problem.RestartNeeded);
        try { await Wsl.Update(stop).ConfigureAwait(false); }
        catch (Problem problem) when (problem.Code == Problem.RestartNeeded)
        {
            Files.Write(AskedFile, Encoding.UTF8.GetBytes(Moment()));
            throw;
        }
    }

    private string AskedFile => Path.Combine(Data, "Restart.txt");

    private bool WaitsForWindows()
    {
        try { return IsBeforeRestart(File.ReadAllText(AskedFile)); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }

    /// <summary>Now, in a form with which <see cref="IsBeforeRestart"/> can tell later whether Windows has restarted.</summary>
    internal string Moment() => $"{DateTime.UtcNow.Ticks} {Uptime()}";

    /// <summary>Windows has not restarted since that moment: its uptime has grown by as much as the clock. When the clock was changed meanwhile, one more request for permission does no harm.</summary>
    internal bool IsBeforeRestart(string since)
    {
        string[] then = since.Split(' ');
        if (then is not [var moment, var ran] || !long.TryParse(moment, out long ticks) || !long.TryParse(ran, out long uptime)) return false;
        var both = TimeSpan.FromMilliseconds(Uptime() - uptime);
        return both >= TimeSpan.Zero && (DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc) - both).Duration() < TimeSpan.FromMinutes(1);
    }

    /// <summary>
    /// While a job waits for the restart, Windows opens this program once at the next login. It is taken out again when nothing waits any more.
    /// Call it after a job ended and when the window opens.
    /// </summary>
    /// <returns>False when a job waits and Windows would not open the program, because its path is too long. The person has to open it then.</returns>
    public bool KeepNextStart(INextStart next, string program, string arguments = "")
    {
        // The name lies with the data. So the folder can move and still finds its entry, and two copies of this program have one each.
        string nameFile = Path.Combine(Data, "NextStart.txt");
        string? name = File.Exists(nameFile) ? File.ReadAllText(nameFile).Trim() : null;
        string command = $"\"{program}\" {arguments}".TrimEnd();
        bool waits = AfterRestart().Count > 0, fits = command.Length <= LongestCommand;
        if (waits && fits)
        {
            if (name is null) Files.Write(nameFile, Encoding.UTF8.GetBytes(name = "WSL Manager " + RandomNumberGenerator.GetHexString(8, true)));
            if (next.Read(name) != command) next.Write(name, command);
        }
        else if (name is not null)
        {
            next.Remove(name);
            Files.Delete(nameFile);
        }
        return !waits || fits;
    }

    /// <summary>Windows leaves out a longer one without a word.</summary>
    private const int LongestCommand = 260;
}

/// <summary>The list "RunOnce" of the person. Windows removes an entry before it starts the program, so it never comes twice.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsNextStart : INextStart
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
    public string? Read(string name) { using var key = Registry.CurrentUser.OpenSubKey(Key); return key?.GetValue(name) as string; }
    public void Write(string name, string command) { using var key = Registry.CurrentUser.CreateSubKey(Key); key.SetValue(name, command, RegistryValueKind.String); }
    public void Remove(string name) { using var key = Registry.CurrentUser.OpenSubKey(Key, true); key?.DeleteValue(name, false); }
}
