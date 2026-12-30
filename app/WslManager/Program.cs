using System.IO;
using Jsy.Desktop;

namespace WslManager.App;

public static class Program
{
    [STAThread]
    private static int Main(string[] arguments)
    {
        // The person has one folder: this program at the top, its files in App, and in Data everything that it writes. The notes of the engine lie one folder deeper there.
        string data = Path.Combine(AppData.ProgramFolder, "Data"), notes = Path.Combine(data, "Linux"), program = Environment.ProcessPath!;
        var options = new AppOptions("WSL Manager");
        var messages = new WindowsMessages(options.Name) { Folder = data };
        Manager Open(Action<string>? log) => new(new Engine(notes, new WslExe { Log = log }), new WindowsDesk(), new WindowsTasks(notes), new WindowsNextStart(), program) { Log = log, Messages = (() => messages.State is WindowsMessagesState.On or WindowsMessagesState.Refused, messages.TurnOn) };
        if (arguments is ["--backups"])
        {
            using var silent = Open(null);
            silent.RunPlans(default).GetAwaiter().GetResult();
            AppStart.Speak(options);
            silent.TellLate(row => messages.Show(Answers.Told(row)), row => messages.TakeBack(Answers.About(row)), default).GetAwaiter().GetResult();
            return 0;
        }
        // Another language makes the window anew, and the work goes on meanwhile.
        Manager? manager = null;
        int end = AppStart.Run(options, arguments, app =>
        {
            FollowFolder(app.Data);
            return new MainWindow(app, manager ??= Open(line => app.Data.Log(line)));
        });
        manager?.Dispose();
        return end;

        // The person can have moved the folder. The entry of Windows for the messages leads to where it was at the last start then, and it leads here from now on.
        // One that leads to another copy stays, and the settings say where it leads. The task and the start after a restart are kept by the engine.
        void FollowFolder(AppData kept)
        {
            string before = kept.Get("program", "");
            if (before == program) return;
            try
            {
                if (before.Length > 0 && before.Equals(messages.Leads, StringComparison.OrdinalIgnoreCase)) messages.TurnOn();
                kept.Set("program", program);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { kept.Log("The messages of Windows still lead to the folder from before: " + error.Message); }
        }
    }
}
