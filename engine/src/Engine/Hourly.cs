using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;

namespace WslManager;

/// <summary>The task scheduler of Windows. Tests have one of their own.</summary>
public interface ITasks
{
    bool Has(string name);
    /// <summary>Make a task, or put this one in its place.</summary>
    void Write(string name, string xml);
    void Remove(string name);
    /// <summary>The number by which Windows knows the person.</summary>
    string Person { get; }
}

public sealed partial class Engine
{
    /// <summary>
    /// Windows starts this program once an hour, so that backups by themselves are made while no window is open. There is one task as long as there is a plan, and none afterwards.
    /// Call it after a plan was turned on or off, when the window opens, and after every look. It changes something only when the task is not as it should be.
    /// </summary>
    /// <param name="program">The program file as it lies now. The person can have moved its folder.</param>
    public void KeepTask(ITasks tasks, string program, string arguments, DateTime now)
    {
        // Without a plan there is nothing to keep, and the app opens also where it can save nothing.
        if (!Directory.Exists(PlansFolder)) return;
        using var alone = Alone("task.lock");
        // The name lies beside the plans. So the folder can move, and two copies of this program don't take the task from each other.
        string nameFile = Path.Combine(PlansFolder, "task.txt"), asWritten = Path.Combine(PlansFolder, "task.xml");
        string? name = File.Exists(nameFile) ? File.ReadAllText(nameFile).Trim() : null;
        if (!Directory.EnumerateFiles(PlansFolder, "*.json").Any())
        {
            if (name is null) return;
            if (tasks.Has(name)) tasks.Remove(name);
            Files.Delete(asWritten);
            Files.Delete(nameFile);
            return;
        }
        if (name is null) Files.Write(nameFile, Encoding.UTF8.GetBytes(name = "WSL Manager backups " + RandomNumberGenerator.GetHexString(8, true)));
        string xml = Hourly(tasks.Person, program, arguments, now);
        if (File.Exists(asWritten) && File.ReadAllText(asWritten) == xml && tasks.Has(name)) return;
        tasks.Write(name, xml);
        Files.Write(asWritten, Encoding.UTF8.GetBytes(xml));
    }

    private static string Hourly(string person, string program, string arguments, DateTime now)
    {
        XNamespace of = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var month = new DateTime(now.Year, now.Month, 1);
        string Time(DateTime time) => time.ToString("s", CultureInfo.InvariantCulture);
        return new XElement(of + "Task", new XAttribute("version", "1.2"),
            new XElement(of + "RegistrationInfo", new XElement(of + "Description", "WSL Manager makes the automatic backups of Linux. It goes when the last one is turned off in WSL Manager.")),
            // Each look moves the end on by a month at most. When the person deletes the folder of the program, Windows removes the task by itself after a year.
            new XElement(of + "Triggers", new XElement(of + "TimeTrigger",
                new XElement(of + "Repetition", new XElement(of + "Interval", "PT1H")),
                new XElement(of + "StartBoundary", Time(month)), new XElement(of + "EndBoundary", Time(month.AddMonths(13))))),
            // Only while the person is logged in, with their ordinary rights.
            new XElement(of + "Principals", new XElement(of + "Principal", new XAttribute("id", "Person"),
                new XElement(of + "UserId", person), new XElement(of + "LogonType", "InteractiveToken"), new XElement(of + "RunLevel", "LeastPrivilege"))),
            new XElement(of + "Settings",
                new XElement(of + "MultipleInstancesPolicy", "IgnoreNew"),
                new XElement(of + "DisallowStartIfOnBatteries", "false"), new XElement(of + "StopIfGoingOnBatteries", "false"),
                new XElement(of + "StartWhenAvailable", "true"),
                // A look that hangs would keep all others away. Ended in the middle, a backup goes on at the next one.
                new XElement(of + "ExecutionTimeLimit", "PT12H"),
                new XElement(of + "DeleteExpiredTaskAfter", "PT0S")),
            new XElement(of + "Actions", new XAttribute("Context", "Person"), new XElement(of + "Exec",
                new XElement(of + "Command", program), new XElement(of + "Arguments", arguments), new XElement(of + "WorkingDirectory", Path.GetDirectoryName(program))))).ToString();
    }
}

/// <summary>Speaks with the scheduler through the program that Windows has for it. No administrator is needed for a task of one's own.</summary>
/// <param name="folder">The folder of the data. The description lies there while the scheduler reads it, because this app writes nowhere else.</param>
public sealed class WindowsTasks(string folder) : ITasks
{
    public string Person => OperatingSystem.IsWindows() ? WindowsIdentity.GetCurrent().User!.Value : "";
    public bool Has(string name) => Ask("/query", "/tn", name).Code == 0;
    public void Write(string name, string xml)
    {
        // Only one program writes a task at a time, and one that was cut off left a file that the next one writes over.
        string file = Path.Combine(folder, "task-new.xml");
        try
        {
            File.WriteAllText(file, "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" + xml, Encoding.Unicode);
            Do("/create", "/tn", name, "/xml", file, "/f");
        }
        finally { File.Delete(file); }
    }
    public void Remove(string name) => Do("/delete", "/tn", name, "/f");

    private static void Do(params string[] words)
    {
        var (code, said) = Ask(words);
        if (code != 0) throw new Problem(Problem.NoTask, said.Trim(), ("code", code.ToString()));
    }
    private static (int Code, string Said) Ask(params string[] words)
    {
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), words) { CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        var wrong = process.StandardError.ReadToEndAsync();
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, wrong.GetAwaiter().GetResult());
    }
}
