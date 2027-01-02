using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;
using static Jsy.Desktop.Testing.Checks;

namespace WslManager.App.Tests;

/// <summary>
/// The settings of WSL and of one Linux, its logins and its name, the releases of WSL, the needs of Windows, the whole disk as a backup, a backup that is tried,
/// another version of a tool and the network: each way is gone as a person goes it, and at its end stands the order with what the person chose.
/// </summary>
internal static class SettingsChecks
{
    private static string Spoken(RadioButton button) =>
        $"{string.Join(" ", Parts<TextBlock>(button).Select(Way.Plain))} {System.Windows.Automation.AutomationProperties.GetName(button)} {button.Content}";

    private static RadioButton? Choice(Way way, string words) => Parts<RadioButton>(way.Window.Window).FirstOrDefault(one => one.IsVisible && Spoken(one).Contains(words));

    private static void Choose(Way way, string words)
    {
        way.Until(() => Choice(way, words) is not null, $"There is no choice \"{words}\".");
        Choice(way, words)!.IsChecked = true;
        way.Window.Wait(TimeSpan.FromMilliseconds(100));
    }

    /// <summary>The order came, and nothing on the screen speaks of an error.</summary>
    private static void Ordered(Way way, string order)
    {
        way.Until(() => way.Manager.Done.Contains(order), $"\"{order}\" was not ordered. Ordered: {way.Done}. The page is \"{way.Shell.Panel?.Title}\".");
        way.Window.Wait(TimeSpan.FromMilliseconds(300));
        Check(!way.Says("The exact words are below") && !way.Says("Something stood in the way"), $"After \"{order}\" an error shows.");
    }

    private static void Picked(string path, Action what)
    {
        Pick.Answer = () => path;
        try { what(); }
        finally { Pick.Answer = null; }
    }

    private static Way Memory(Way way)
    {
        way.Press("Settings").Press("Change…").Title("Memory, processors and network");
        way.Box().Text = "10";
        return way;
    }

    private static Way Linux(Way way, string name)
    {
        way.Menu(name, "Backups and details").Line("Settings of this Linux…").Title("Settings of " + name);
        way.Box().Text = "other";
        return way;
    }

    private static Way Logins(Way way) => way.Menu("Shop", "Backups and details").Line("Who can open it").Title("Who can open Shop");
    private static Way Updates(Way way) => way.Press("Settings").Press("Updates…");
    private static Way TypeScript(Way way) => way.Menu("Test", "Developer tools…").Line("More tools…").Press("Other version of TypeScript…").Title("Version of TypeScript");
    private static void HasNewer(SampleManager manager) => manager.Parts = ("3.0.5", "3.0.6");

    public static (string, Action)[] Checks(Func<Action<SampleManager>?, Way> begin) =>
    [
        ("the memory for WSL is saved as it was typed, also where the file is not there yet", () =>
        {
            foreach (bool isThere in new[] { true, false })
            {
                using var way = begin(manager => manager.Config = isThere ? manager.Config : new(SampleManager.Profile + @"\.wslconfig", false, null, null, null, "nat", 32, 16, ""));
                Memory(way).Press(isThere ? "Save" : "Create the file");
                Ordered(way, "WSL settings");
                Check(way.Manager.Config.Memory == 10, $"The memory is {way.Manager.Config.Memory}.");
            }
        }),
        ("the settings of WSL can be saved with the question whether everything closes, and the file opens by hand", () =>
        {
            using (var way = begin(null))
            {
                Memory(way).Press("Save and shut WSL down");
                Ordered(way, "WSL settings");
                way.Title("Shut down every Linux on this PC?");
            }
            using (var way = begin(null))
            {
                Memory(way).Line("Open the file by hand");
                Ordered(way, "open " + SampleManager.Profile + @"\.wslconfig");
            }
        }),
        ("the settings of one Linux are saved, start it again only after the question, and open by hand", () =>
        {
            using (var way = begin(null)) { Linux(way, "Test").Press("Save"); Ordered(way, "settings of Test"); }
            using (var way = begin(null)) { Linux(way, "Shop").Press("Save and start it again").Press("Close them and start again"); Ordered(way, "settings of Shop"); }
            using (var way = begin(null)) { Linux(way, "Test").Line("Open the file by hand"); Ordered(way, "edit Test"); }
        }),
        ("a login is added, becomes the usual one, and goes only after the question", () =>
        {
            using (var way = begin(null)) { Logins(way).Line("Add a login…"); way.Box().Text = "anna"; way.Press("Add the login"); Ordered(way, "login anna"); }
            using (var way = begin(null)) { Logins(way).Line("deploy").Press("Make it the usual one"); Ordered(way, "usual deploy"); }
            using (var way = begin(null))
            {
                Logins(way).Line("deploy").Press("Remove this login…");
                way.Window.Wait(TimeSpan.FromMilliseconds(300));
                Check(!way.Done.Contains("no login"), "It went before the question was answered.");
                way.Press("Remove the login");
                Ordered(way, "no login deploy");
            }
        }),
        ("a Linux gets another name, and one that runs asks before it closes", () =>
        {
            using (var way = begin(null)) { way.Menu("Test", "Rename…").Title("Rename Test"); way.Box().Text = "Other"; way.Press("Rename it"); Ordered(way, "rename Test"); }
            using (var way = begin(null)) { way.Menu("Shop", "Rename…").Title("Rename Shop"); way.Box().Text = "Other"; way.Press("Rename it").Press("Close it and rename"); Ordered(way, "rename Shop"); }
        }),
        ("a terminal opens in the folder that was typed, in the program of the settings", () =>
        {
            using var way = begin(null);
            way.Press("Settings");
            ComboBox? Programs() => Parts<ComboBox>(way.Window.Window).FirstOrDefault(box => box.IsVisible && box.ItemsSource is string[] words && words.Contains("PowerShell"));
            way.Until(() => Programs() is not null, "Nobody asks for the program of the terminal.");
            Programs()!.SelectedItem = "PowerShell";
            way.Until(() => way.Manager.Shell == "powershell", "The program was not kept.");
            way.Shell.ClosePanel();
            way.Menu("Test", "Open in a folder…").Title("Open Test in a folder");
            way.Box().Text = "/home";
            way.Press("Open");
            Ordered(way, "open Test in /home with powershell");
        }),
        ("PowerShell comes from the settings where it is missing, and the app looks for a newer version only when somebody wants it", () =>
        {
            using var way = begin(manager => manager.HasPowerShell = false);
            way.Press("Settings").Press("Install it");
            Ordered(way, "get PowerShell");
            Check(!way.Manager.LooksForNewer, "It looks for a newer version, and nobody asked for that.");
            string asks = Lang.Say("settings.tellnew");
            CheckBox? Switch() => Parts<CheckBox>(way.Window.Window).FirstOrDefault(box => box.IsVisible && System.Windows.Automation.AutomationProperties.GetName(box).StartsWith(asks, StringComparison.Ordinal));
            way.Until(() => Switch() is not null, $"There is no switch \"{asks}\".");
            Switch()!.IsChecked = true;
            way.Until(() => way.Manager.LooksForNewer, "The switch changed nothing.");
        }),
        ("the chosen release of WSL is installed, saved, or taken from a file", () =>
        {
            using (var way = begin(HasNewer)) { Updates(way).Line("Choose another version…").Title("Versions of WSL"); Choose(way, "3.0.5"); way.Press("Install 3.0.5 again"); Ordered(way, "install WSL 3.0.5"); }
            using (var way = begin(HasNewer))
            {
                Updates(way).Line("Choose another version…").Title("Versions of WSL");
                Choose(way, "3.0.5");
                Picked(@"D:\Installers", () => way.Line(Lang.Say("releases.save", "3.0.5")));
                Ordered(way, @"save WSL 3.0.5 in D:\Installers");
            }
            using (var way = begin(HasNewer))
            {
                Updates(way).Line("Choose another version…").Title("Versions of WSL");
                Picked(@"D:\Installers\wsl.msi", () => way.Line(Lang.Say("releases.file")));
                Ordered(way, @"install WSL from D:\Installers\wsl.msi");
            }
        }),
        ("what Windows lacks for Linux is turned on, one part or all of them", () =>
        {
            foreach (string button in new[] { "Turn on", "Turn it on" })
            {
                using var way = begin(HasNewer);
                Updates(way).Line("What Windows needs for Linux…").Title("What Windows needs for Linux").Press(button);
                Ordered(way, "turn on platform");
            }
        }),
        ("a backup of the whole disk is ordered as one, also when another program starts during the question", () =>
        {
            using (var way = begin(null)) { way.Menu("Test", "Back up with a note…"); Choose(way, "Whole disk"); way.Press("Back up"); Ordered(way, "whole disk of Test"); }
            using (var way = begin(manager => manager.StartsLater = true))
            {
                way.Menu("Shop", "Back up with a note…");
                Choose(way, "Whole disk");
                way.Press("Close them and back up").See("vim notes.txt");
                way.Until(() => Choice(way, "Whole disk") is { IsChecked: true }, "The second question forgot the choice.");
                way.Manager.Done.Clear();
                way.Press("Close them and back up");
                Ordered(way, "whole disk of Shop");
            }
        }),
        ("a backup is tried from its own page", () =>
        {
            using var way = begin(null);
            way.Window.Steps.Page("Backups");
            way.Press("More for Shop").Press("Show this backup").Line("Try it without risk…").Press("Try it");
            Ordered(way, "tried Shop");
        }),
        ("a tool keeps its version or changes to the chosen one", () =>
        {
            using (var way = begin(null)) { TypeScript(way).Press("Keep 6.1"); Ordered(way, "typescript becomes 6.1 and stays"); }
            using (var way = begin(null)) { TypeScript(way); Choose(way, "5.9"); way.Press("Change to 5.9"); Ordered(way, "typescript becomes 5.9 and stays"); }
        }),
        ("the substitute network leads from Health to its repair, which says what closes", () =>
        {
            using var way = begin(manager => manager.Ill["network"] = new Problem(Problem.SubstituteNetwork, "", ("name", "Shop"), ("mode", "consomme")));
            way.Window.Steps.Page("Health");
            way.Press("Check now").Press("Repair the network…").Title("Repair the network of WSL").Press("Close all and repair");
            Ordered(way, "renew the network");
        }),
        ("a disk that a running WSL holds is not copied before the question", () =>
        {
            using var way = begin(manager => { manager.WithOthers(); manager.Busy = @"D:\Old PC\Office\ext4.vhdx"; });
            way.Press("Add existing…").Line("Office").Press("Bring in a copy").Title("Shut WSL down and copy Office?");
        }),
    ];
}
