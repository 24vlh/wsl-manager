using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Jsy.Desktop;
using Jsy.Desktop.Testing;
using static Jsy.Desktop.Testing.Checks;

namespace WslManager.App.Tests;

/// <summary>A window with its stand-in, and what a person does in it.</summary>
internal sealed class Way : IDisposable
{
    public Way(SampleManager manager, Func<SampleManager, MainWindow> open)
    {
        Manager = manager;
        Window = new TestWindow(open(manager));
        Shell = (AppShell)Window.Window;
        Until(() => Window.Find("More for Shop") is not null, "The list did not come.");
    }
    public SampleManager Manager { get; }
    public TestWindow Window { get; }
    public AppShell Shell { get; }
    public Target Shop => Manager.Named("Shop");
    public string Done => string.Join(", ", Manager.Done);

    public void Until(Func<bool> met, string otherwise) => Window.Until(met, otherwise);
    public Way Press(string words, string? why = null)
    {
        Until(() => Window.Find(words) is { Enabled: true }, why ?? $"There is no button \"{words}\".");
        Window.Invoke(words);
        return this;
    }
    public Way Menu(string linux, string item) => Press("More for " + linux).Press(item);
    public Way All(string item) => Press("Actions for all Linux systems").Press(item);
    public Way Title(string title) { Until(() => Shell.Panel?.Title == title, $"\"{title}\" did not open, but \"{Shell.Panel?.Title}\"."); return this; }
    /// <summary>A line that leads somewhere or unfolds.</summary>
    public Way Line(string title)
    {
        LineButton? Seen() => Parts<LineButton>(Window.Window).FirstOrDefault(line => line.IsVisible && line.IsEnabled && line.Title == title);
        Until(() => Seen() is not null, $"There is no line \"{title}\".");
        Seen()!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        return this;
    }
    /// <summary>Text that is folded away under these words.</summary>
    public Way Unfold(string words)
    {
        Disclosure? Seen() => Parts<Disclosure>(Window.Window).FirstOrDefault(part => part.IsVisible && part.ShowText == words);
        Until(() => Seen() is not null, $"Nothing is folded under \"{words}\".");
        Seen()!.IsExpanded = true;
        Window.Wait(TimeSpan.FromMilliseconds(100));
        return this;
    }
    public bool Says(string words) => Parts<TextBlock>(Window.Window).Any(text => text.IsVisible && Plain(text).Contains(words));
    public Way See(string words) { Until(() => Says(words), $"Nobody says \"{words}\"."); return this; }
    public CheckBox Tick(string words) => Parts<CheckBox>(Shell.Panel!).First(box => box.IsVisible && Plain(box).StartsWith(words));
    public TextBox Box(int place = 0) => Parts<TextBox>(Shell.Panel!).Where(box => box.IsVisible && box.IsEnabled && !box.IsReadOnly).ElementAt(place);
    public void Dispose() => Window.Dispose();

    /// <summary>The words as a person reads them. A path has places where it may break, and a number stays with its unit. Nobody sees either.</summary>
    internal static string Plain(TextBlock text) => text.Text.Replace("\u200b", "").Replace("\ufeff", "").Replace('\u00a0', ' ');
    internal static string Plain(CheckBox box) => System.Windows.Automation.AutomationProperties.GetName(box) is { Length: > 0 } name ? name : box.Content as string ?? string.Join(" ", Parts<TextBlock>(box).Select(Plain));
}

/// <summary>What came to the window for the preview of 1.0.0: everything that the engine can do has its place, and each place is used here as a person uses it.</summary>
internal static class Newer
{
    private static void BeforeTheFirst(Func<SampleManager, MainWindow> open)
    {
        static void Leads(TestWindow window, string button, Func<SidePanel, bool> wanted)
        {
            var shell = (AppShell)window.Window;
            window.Steps.Press(button);
            window.Until(() => shell.Panel is { IsVisible: true, ActualWidth: > 200 } panel && wanted(panel), $"\"{button}\" opened nothing that a person sees. The panel is {shell.Panel?.Title ?? "none"}, visible: {shell.Panel?.IsVisible}.");
        }
        bool Tabs(TestWindow window) => Parts<System.Windows.Controls.TabItem>(window.Window).Any(tab => tab.IsVisible);
        using (var window = new TestWindow(open(SampleManager.Empty())))
        {
            window.Until(() => window.Find("Install Ubuntu") is not null, "The form did not come.");
            Check(!Tabs(window), "There are pages, and nothing is on them.");
            Leads(window, "Settings", panel => panel.Title == "Settings");
            Leads(window, "Help", panel => panel is HelpPanel);
            ((AppShell)window.Window).Layout.CloseAll();
            Leads(window, "You had Linux before?", panel => panel.Title == "Add an existing Linux");
        }
        // A drive that can't be read must not keep the only form away.
        using (var window = new TestWindow(open(Screens.With(SampleManager.Empty(), manager => manager.OthersFail = new IOException("The device is not ready.")))))
            window.Until(() => window.Find("Install Ubuntu") is not null, "The form did not come after a search that failed.");
        using (var window = new TestWindow(open(Screens.With(SampleManager.Empty(), manager => manager.Blocked = "virtualization"))))
        {
            window.Until(() => window.Find("Check again") is not null, "The page did not come.");
            Leads(window, "Help", panel => panel is HelpPanel);
        }
        using (var window = new TestWindow(open(SampleManager.Empty().CutOff())))
        {
            window.Until(() => window.Find("Continue") is not null, "The installation did not come.");
            Leads(window, "Remove the unfinished Ubuntu…", panel => panel is ConfirmPanel);
            window.Steps.Press("Cancel");
            window.Until(() => window.Find("Continue") is not null && ((AppShell)window.Window).Panel is null, "After Cancel something is different.");
            Leads(window, "Remove the unfinished Ubuntu…", panel => panel is ConfirmPanel);
            window.Steps.Press("Remove it");
            window.Until(() => window.Find("Install Ubuntu") is not null, "The form did not come back.");
        }
        using (var window = new TestWindow(open(SampleManager.Empty().CutOff())))
        {
            window.Until(() => window.Find("Continue") is not null, "The installation did not come.");
            window.Invoke("Continue");
            window.Until(() => window.Find("Show the list") is not null, "It did not get ready.");
            Leads(window, "First steps", panel => panel is HelpPanel);
            ((AppShell)window.Window).Layout.CloseAll();
            Leads(window, "Add developer tools…", panel => panel.Title == "Developer tools for Ubuntu");
            ((AppShell)window.Window).Layout.CloseAll();
            window.Invoke("Show the list");
            window.Until(() => Tabs(window) && window.Find("Install Linux…") is not null, "The list did not come.");
        }
    }

    public static (string, Action)[] Checks(Func<SampleManager, MainWindow> open)
    {
        Way Begin(Action<SampleManager>? with = null, bool isMissing = false)
        {
            var manager = SampleManager.Four(isMissing);
            with?.Invoke(manager);
            return new Way(manager, open);
        }

        return
        [
            .. Earlier(Begin, open),
            .. SshChecks.Checks(with => Begin(with)),
            .. Waiting.Checks(with => Begin(with)),
            .. OwnLinux.Checks(with => Begin(with)),
            .. SettingsChecks.Checks(with => Begin(with)),
            ("before the first Linux every button opens where the person sees it, and the other pages wait", () => BeforeTheFirst(open)),
            ("while the drives are searched for an earlier Linux the first page says so, and then the form or what was found comes", () =>
            {
                foreach (bool isFound in (bool[])[false, true])
                {
                    var manager = Screens.With(isFound ? SampleManager.Empty().WithFound() : SampleManager.Empty(), one => one.AnswersLater.Add("Others"));
                    using var window = new TestWindow(open(manager));
                    EmptyPage? Shown() => Parts<EmptyPage>(window.Window).FirstOrDefault(page => page.IsVisible);
                    window.Until(() => manager.Asked.Count > 0, "Nobody searches.");
                    window.Wait(TimeSpan.FromMilliseconds(600));
                    Check(Shown() is { IsRunning: true } page && page.Title.Replace('\u00A0', ' ') == "Looking at the drives of this PC", $"Nothing says that it searches. The page is \"{Shown()?.Title ?? "a list"}\".");
                    Check(window.Find("Install Linux…") is null, "The empty list stands beside it.");
                    manager.Asked[0].Answer();
                    window.Until(() => Shown() is null && (isFound ? Parts<TextBlock>(window.Window).Any(text => text.IsVisible && text.Text.Replace('\u00A0', ' ').Contains("Your Linux from before is here")) : window.Find("Install Ubuntu") is not null), "The answer brought nothing.");
                    Check(manager.Asked.Count == 1, "It searched twice.");
                }
            }),
            ("with the largest text of Windows on a low screen the files and the programs keep their list, and every choice can be reached", () =>
            {
                foreach (var (name, find) in ((string, Func<TestWindow, AppShell, bool>)[])
                    [
                        ("the files of a backup", (window, shell) =>
                        {
                            window.Invoke("More for Shop");
                            window.Until(() => window.Find("Backups and details") is not null, "The menu did not open.");
                            window.Invoke("Backups and details");
                            window.Until(() => Parts<LineDisclosure>(window.Window).Any(line => line.IsVisible), "The backups did not come.");
                            Parts<LineButton>(Parts<LineDisclosure>(window.Window).First(line => line.IsVisible)).First().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                            window.Until(() => window.Find("Get single files…") is not null, "The backup did not unfold.");
                            window.Invoke("Get single files…");
                            window.Until(() => shell.Panel is { Title: "Get single files" } && Parts<ListBoxItem>(shell.Panel).Any(), "The files did not come.");
                            return true;
                        }),
                        ("the installed programs", (window, shell) =>
                        {
                            window.Invoke("More for Test");
                            window.Until(() => window.Find("Developer tools…") is not null, "The menu did not open.");
                            window.Invoke("Developer tools…");
                            window.Until(() => Parts<LineButton>(window.Window).Any(line => line.IsVisible && line.Title.Replace('\u00A0', ' ') == "Installed programs"), "The tools did not come.");
                            Parts<LineButton>(window.Window).First(line => line.IsVisible && line.Title.Replace('\u00A0', ' ') == "Installed programs").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                            window.Until(() => shell.Panel is { FillsHeight: true } && Parts<ListBoxItem>(shell.Panel).Any(), "The programs did not come.");
                            return false;
                        })
                    ])
                    try
                    {
                        using var window = new TestWindow(open(SampleManager.Four(isMissing: false)));
                        var shell = (AppShell)window.Window;
                        window.Until(() => window.Find("More for Shop") is not null, "The list did not come.");
                        bool hasPlaces = find(window, shell);
                        (shell.Width, shell.Height, Theme.TextSize) = (1008, 720, 2.25);
                        window.Wait(TimeSpan.FromMilliseconds(500));
                        var panel = shell.Panel!;
                        // It is in sight when neither the panel nor anything that scrolls cuts it off.
                        string Lost(FrameworkElement part)
                        {
                            part.BringIntoView();
                            window.Wait(TimeSpan.FromMilliseconds(200));
                            for (DependencyObject? parent = System.Windows.Media.VisualTreeHelper.GetParent(part); parent is not null and not AppShell; parent = System.Windows.Media.VisualTreeHelper.GetParent(parent))
                                if (parent is ScrollViewer or SidePanel && part.TranslatePoint(default, (UIElement)parent).Y is var top && (top < -2 || top + Math.Min(part.ActualHeight, 44) > ((FrameworkElement)parent).ActualHeight + 2))
                                    return $"stands at {top:0} of {((FrameworkElement)parent).ActualHeight:0} in {parent.GetType().Name}";
                            return "";
                        }
                        double high = Parts<ListBox>(panel).First(list => list.IsVisible).ActualHeight;
                        Check(high >= 130, $"Of {name} the list is {high:0} high.");
                        if (!hasPlaces) continue;
                        foreach (var choice in Parts<RadioButton>(panel).Where(choice => choice.IsVisible).Reverse())
                        {
                            string lost = Lost(choice);
                            Check(lost.Length == 0, $"A choice below {name} {lost}.");
                        }
                    }
                    finally { Theme.TextSize = 0; }
            }),
            ("a PC with virtualization switched off gets the steps, and the form once it is on", () =>
            {
                var manager = Screens.With(SampleManager.Empty(), manager => manager.Blocked = "virtualization");
                using var window = new TestWindow(open(manager));
                bool Says(string words) => Parts<TextBlock>(window.Window).Any(text => text.IsVisible && text.Text.Contains(words, StringComparison.Ordinal));
                window.Until(() => Says("Virtualization is off"), "Nobody says what is wrong with this PC.");
                window.Invoke("Check again");
                window.Until(() => Says("The setting is still off"), "Nobody says that it looked again.");
                Check(Says("Virtualization is off") && window.Find("Install Ubuntu") is null, "It offers what can't work.");
                manager.Blocked = "";
                window.Invoke("Check again");
                window.Until(() => window.Find("Install Ubuntu") is { Enabled: true }, "The form does not come after it was switched on.");
            }),
            ("closing the window while a backup runs asks first, and each answer does what it says", () =>
            {
                int before = 0;
                static int Backups(Way way) => way.Manager.AllBackups(default).Result.Count;
                Way Working()
                {
                    var way = Begin(manager => manager.Hold = ("save", 0.5));
                    before = Backups(way);
                    way.Press("Back up Ubuntu now").See("Copy Ubuntu");
                    way.Shell.Close();
                    way.Title("Work is still running");
                    return way;
                }
                using (var way = Working())
                {
                    bool gone = false;
                    way.Shell.Closed += (_, _) => gone = true;
                    way.Press("Keep the window open");
                    way.Until(() => way.Shell.Panel?.Title != "Work is still running", "The question stays.");
                    Check(!gone && way.Shell.Jobs.Active.Count == 1, "The backup did not go on.");
                    way.Shell.Close();
                    way.Title("Work is still running").Press("Close when the work is done");
                    way.Window.Wait(TimeSpan.FromMilliseconds(400));
                    Check(!gone, "It closed before the work was done.");
                    way.Manager.Hold = null;
                    way.Until(() => gone, "It did not close when the work was done.");
                    Check(Backups(way) == 1 + before, "The backup is not there.");
                }
                using (var way = Working())
                {
                    bool gone = false;
                    way.Shell.Closed += (_, _) => gone = true;
                    way.Press("Stop backing up and close");
                    way.Until(() => gone, "It did not stop and close.");
                    Check(Backups(way) == before, "The backup was made all the same.");
                }
            }),
            ("the files of a Linux open in Windows Explorer", () =>
            {
                using var way = Begin();
                way.Menu("Shop", "Its files in Windows Explorer");
                way.Until(() => way.Manager.Done.Contains("files Shop"), "Nothing opened: " + way.Done);
            }),
            ("the file for whoever helps shows what is in it, and holds each Linux and no name of a person", () =>
            {
                // The invented person is not the one of this PC, so one Linux lies in the folder of whoever runs this.
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                using var way = Begin(manager => manager.LiesIn("Ubuntu", home + @"\AppData\Local\wsl\ubuntu"));
                way.Press("Settings").Press("Make the file…").See("This is everything that the file will contain.");
                // Only the panel: the list behind it names the folders of this PC, which its own person may see.
                string Text() => way.Shell.Panel is not { } panel ? "" : string.Join("\n", Parts<TextBox>(panel).Where(box => box.IsVisible).Select(box => box.Text).Concat(Parts<TextBlock>(panel).Where(text => text.IsVisible).Select(text => text.Text))).Replace("\u2060", "").Replace("\ufeff", "").Replace("\u200b", "");
                way.Until(() => Text().Contains("Shop: Ubuntu 24.04", StringComparison.Ordinal), "The Linux systems are not in it.");
                Check(Text().Contains(@"%USERPROFILE%\AppData\Local\wsl\ubuntu", StringComparison.Ordinal) && !Text().Contains(home, StringComparison.OrdinalIgnoreCase), "It holds the folder of a person.");
            }),
            ("a small file that somebody reads at this moment is written all the same", () =>
            {
                var place = Directory.CreateTempSubdirectory("wsl-manager-files");
                try
                {
                    string file = Path.Combine(place.FullName, "note.json"), other = Path.Combine(place.FullName, "other");
                    File.WriteAllText(file, "old"); File.WriteAllText(other, "new");
                    var reader = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                    string said = "";
                    try { File.Move(other, file, true); } catch (Exception error) when (error is UnauthorizedAccessException or IOException) { said = error.Message; }
                    Check(said.Length > 0, "Windows lets a file go that somebody reads, so this check shows nothing.");
                    using var ends = new Timer(_ => reader.Dispose(), null, 400, Timeout.Infinite);
                    new Files().Write(file, "new"u8.ToArray());
                    Check(File.ReadAllText(file) == "new" && Directory.GetFiles(place.FullName).Length == 2, "It was not written. " + said);
                }
                finally { place.Delete(true); }
            }),
            ("everything can be shut down from the menu of the page, with the same question", () =>
            {
                using var way = Begin();
                way.All("Shut down everything…").See("What isn't saved").See("npm run dev").Press("Cancel");
                way.Until(() => way.Shell.Panel is null, "The question is there still.");
                Check(!way.Manager.Done.Contains("shut down"), "It shut down after a no.");
                way.All("Shut down everything…").Press("Close all and shut down").See("Every Linux is shut down.");
                Check(way.Manager.Done.Contains("shut down"), "Nothing was shut down: " + way.Done);
            }),
            ("with nothing open nobody is asked, and nothing is said to be shut down", () =>
            {
                using var way = Begin(manager => manager.Running.Clear());
                way.All("Shut down everything…").See("No Linux is running.");
            }),
            ("WSL is repaired from its panel, which names what closes", () =>
            {
                using var way = Begin();
                way.All("WSL version and repair…").Title("The part of Windows that runs Linux").Line("Repair it…").Title("Repair WSL").See("python3 train.py").See("Your Linux systems stay as they are").Press("Close all and repair").See("WSL is installed again and Linux starts.");
                Check(way.Manager.Done.Contains("repair WSL"), "Nothing was repaired: " + way.Done);
            }),
            ("a repair that Windows refused can be tried again", () =>
            {
                using var way = Begin(manager => { manager.Running.Clear(); manager.Fails = ("install", new Problem(Problem.PermissionDeclined)); });
                way.All("WSL version and repair…").Line("Repair it…").Press("Repair WSL").See("Your Linux systems and their files are as before.");
                way.Manager.Fails = null;
                way.Press("Try again").See("WSL is installed again and Linux starts.");
            }),
            ("a repair that needs a restart says so and never begins one, whether Linux starts before it or not", () =>
            {
                using var way = Begin(manager => { manager.Running.Clear(); manager.RepairWaits = true; });
                way.All("WSL version and repair…").Line("Repair it…").Press("Repair WSL");
                Check(!way.Says("Restart now"), "It offers the restart before the work has ended.");
                way.See("Windows puts them in their places at its next restart").See("Save your work first. All open programs close.");
                Check(!way.Manager.Done.Contains("restart"), "It restarted Windows without a question.");
                way.Line("Restart now").Until(() => way.Manager.Done.Contains("restart"), "Nothing restarts.");
                way.Shell.ClosePanel();
                way.Manager.Done.Clear();
                way.Manager.Fails = ("try", new Problem(Problem.RestartNeeded));
                way.All("WSL version and repair…").Line("Repair it…").Press("Repair WSL").See("Windows needs a restart before it can go on.").Line("Restart now").Until(() => way.Manager.Done.Contains("restart"), "Nothing restarts after the error.");
                // Without a reason nobody offers it.
                way.Shell.ClosePanel();
                (way.Manager.Fails, way.Manager.RepairWaits) = (null, false);
                way.All("WSL version and repair…").Line("Repair it…").Press("Repair WSL").See("WSL is installed again and Linux starts.");
                Check(!way.Says("Restart now"), "It offers a restart that nobody needs.");
            }),
            ("Health leads to the repair when WSL is missing, and names its substitute network only then", () =>
            {
                using var way = Begin(manager => manager.Ill["wsl"] = new Problem(Problem.NoWsl));
                way.Window.Steps.Page("Health");
                way.Press("Check now").Press("Repair WSL…").Title("Repair WSL");
                way.Shell.ClosePanel();
                way.Manager.Ill.Clear();
                way.Press("Check now").See("WSL works, from its disks to the internet");
                Check(!way.Says("Network of WSL"), "The usual network has a line.");
                way.Manager.Ill["network"] = new Problem(Problem.SubstituteNetwork, "", ("name", "Shop"), ("mode", "consomme"));
                way.Press("Check now").See("so Shop runs on a substitute").Press("Repair the network…").Title("Repair the network of WSL");
            }),
            ("a damaged disk leads to the last backup, and Health says when nothing can be saved in a Linux", () =>
            {
                using var way = Begin(manager => manager.Ill["starts"] = new Problem(Problem.DiskDamaged, "The distribution failed to start because its virtual disk is corrupted."));
                way.Window.Steps.Page("Health");
                way.Press("Check now").See("Windows can't read this disk").Press("Show why").Title("Shop").See("can't read the disk of Shop").See("Try once more").See("Go back to the last backup");
                Check(!way.Says("Its files are on its disk"), "It promises files on a damaged disk.");
                way.Shell.ClosePanel();
                way.Manager.Ill["starts"] = new Problem(Problem.ReadOnly, "", ("name", "Shop"));
                way.Press("Check now").See("nothing can be saved in it").Press("Shut WSL down…").Title("The part of Windows that runs Linux");
            }),
            ("where the app can save nothing, it says that its own folder has to move", () =>
            {
                using var way = Begin(manager => manager.Refused = new Problem(Problem.AccessRefused, "", ("folder", @"C:\Program Files\WSL Manager\Data"), ("own", "1")));
                way.Press("Back up Test now").See("can't save anything in its own folder").See("move its folder");
                Check(!way.Says("Open Windows Security"), "It sends the person to Windows Security, and that doesn't help.");
            }),
            ("the details say where the disk lies, who opens it and what comes from elsewhere", () =>
            {
                using var way = Begin();
                way.Manager.SetBackFolder(way.Shop, @"D:\Restored");
                way.Menu("Shop", "Backups and details").Title("Shop").Unfold("Show disk, version and folders").See(@"C:\Linux\Shop\ext4.vhdx").See("WSL 2").See("maria").See("//nas/photos").See(@"D:\Invoices").See(@"A new folder in D:\Restored");
                way.Press("Beside the present one").See("A new folder beside the present one");
                Check(way.Manager.BackFolder(way.Shop) is null, "The folder stayed: " + way.Done);
            }),
            ("whoever wants to know sees the rules for administrators word for word", () =>
            {
                using var way = Begin();
                way.Menu("Shop", "Backups and details").Line("Who can open it").Title("Who can open Shop").Line("deploy").See("(root) NOPASSWD: /usr/bin/systemctl restart shop").See("/bin/sh");
                way.Unfold(Lang.Count("access.rules.show", 3)).See("/etc/sudoers.d/deploy").See("%sudo ALL=(ALL:ALL) ALL");
                way.Line("maria@laptop").See("from=\"192.168.1.*\"").See(SampleManager.Home + "/.ssh/authorized_keys");
            }),
            ("a switch that somebody turns without a click counts too", () =>
            {
                using var way = Begin();
                way.Menu("Shop", "Backups and details").Line("Who can open it").Title("Who can open Shop").Line("maria, the usual one");
                // This is how a screen reader and Windows Voice Access turn it.
                ((System.Windows.Automation.Provider.IToggleProvider)System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(way.Tick("Ask for the password"))).Toggle();
                way.Until(() => way.Manager.Done.Contains("asks False"), "Nothing was ordered: " + way.Done);
            }),
            ("in the smallest window a refusal stands where the person pressed", () =>
            {
                using var way = Begin();
                (way.Shell.Width, way.Shell.Height) = (way.Shell.MinWidth, way.Shell.MinHeight);
                way.Menu("Shop", "Backups and details");
                way.Manager.Refuses = new Problem(Problem.NoAnswer, "", ("seconds", "60"));
                // The panel hides the page here, and what stands at the end of a long form can lie below the edge.
                void InSight(string after)
                {
                    Rect Place(Notice notice) => notice.TransformToAncestor(way.Shell).TransformBounds(new Rect(notice.RenderSize));
                    way.Until(() => Parts<Notice>(way.Shell).Any(notice => notice is { IsVisible: true, Outcome: Outcome.Failure } && Place(notice) is var place && place.Top >= 0 && place.Bottom <= way.Shell.ActualHeight && place.Height > 0), $"Nobody sees the refusal after {after}.");
                }
                way.Line("Its files in Windows Explorer");
                InSight("a line that leads somewhere");
                way.Line("Who can open it").Title("Who can open Shop").Line("maria, the usual one");
                var ask = way.Tick("Ask for the password");
                ask.IsChecked = ask.IsChecked != true;
                InSight("a switch");
            }),
            ("a damaged backup offers only what can still help", () =>
            {
                using var way = Begin();
                way.Window.Steps.Page("Backups");
                way.Press("More for Old").Press("Show this backup").Title("Old").See("can't be used");
                bool Works(string title) => Parts<LineButton>(way.Shell.Panel!).Single(line => line.Title == title).IsEnabled;
                string[] titles = [.. Parts<LineButton>(way.Shell.Panel!).Select(line => line.Title)];
                Check(titles.Contains("Get single files…") && !Works("Get single files…"), "Files can be taken from it: " + string.Join(", ", titles));
                Check(Works("Check it now"), "It can't be checked again.");
            }),
            ("a backup that has to wait says why, and nothing goes wrong", () =>
            {
                using var way = Begin(manager => manager.Refused = new Problem(Problem.TargetBusy, "", ("name", "Test"), ("waits", "yes")));
                foreach (string place in new[] { "Back up now", "Back up with a note…" })
                {
                    if (place == "Back up now") way.Press("Back up Test now"); else way.Menu("Test", place);
                    if (place != "Back up now") way.Press("Back up");
                    way.See("Earlier work on Test isn't finished. Press Continue").Press("Dismiss");
                    way.Until(() => !way.Says("Earlier work on Test"), "The message stays.");
                }
                Check(!way.Done.Contains("backup"), "It began all the same: " + way.Done);
            }),
            ("each update is named with its version before and after", () =>
            {
                using var way = Begin();
                way.Menu("Shop", "Backups and details").Line("Update its programs…").Title("Updates for Shop").Unfold(Lang.Count("updates.show", 31)).See("8.5.0-2.10").See("8.5.0-2.12");
            }),
            ("when Windows keeps a folder closed, the message opens Windows Security and the work can be tried again", () =>
            {
                using var heard = new OpenedOutside();
                using var way = Begin(manager => manager.Fails = ("save", new Problem(Problem.AccessRefused, "Access to the path 'D:\\Linux' is denied.", ("folder", @"D:\Linux"))));
                way.Press("Back up Test now").See(@"Windows doesn't let this app into D:\Linux").Line("Open Windows Security");
                way.Until(() => heard.All.Any(one => one.Contains("windowsdefender")), "Nothing opened: " + string.Join(", ", heard.All));
                way.Manager.Fails = null;
                way.Press("Try again");
                way.Until(() => way.Shell.Panel is { Title: "Backing up Test" } && !way.Says("Open Windows Security"), "The message is there still.");
                way.See("Test is backed up");
                // The help comes in front of it and goes again.
                var panel = way.Shell.Panel;
                way.Press("Help");
                way.Until(() => way.Shell.Panel != panel, "The help did not open.");
                way.Window.Press(System.Windows.Input.Key.Escape);
                way.Until(() => way.Shell.Panel == panel, "The result did not come back.");
                way.Window.Wait(TimeSpan.FromMilliseconds(300));
                Check(!way.Says("Open Windows Security"), "Windows Security is offered beside a good backup.");
            }),
            ("a new version is looked for only on a press, and the pages of the publisher open in the browser", () =>
            {
                using var heard = new OpenedOutside();
                using var way = Begin();
                way.Press("Settings").Title("Settings");
                Check(!way.Says("1.0.1"), "It looked by itself.");
                string[] twice = [.. Parts<Button>(way.Shell.Panel!).Where(button => button.IsVisible).GroupBy(button => System.Windows.Automation.AutomationProperties.GetName(button) is { Length: > 0 } name ? name : button.Content as string ?? "").Where(same => same.Key.Length > 0 && same.Count() > 1).Select(same => same.Key)];
                Check(twice.Length == 0, "A screen reader can't tell these buttons apart: " + string.Join(", ", twice));
                way.Press("Look now").See("1.0.1 is available");
                way.Manager.Newest = null;
                way.Press("Look now").See("No version has been published yet");
                foreach (var web in Parts<Button>(way.Shell.Panel!).Where(button => button.Content as string == "Open in the browser").ToArray()) web.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                way.Until(() => heard.All.Length == 3, "Not every page opened: " + string.Join(", ", heard.All));
                Check(heard.All.All(one => one.Contains("https://github.com/24vlh/wsl-manager")), "Something else opened: " + string.Join(", ", heard.All));
            }),
            ("a chosen folder for new systems is said, and the app chooses again when the person wants it", () =>
            {
                using var way = Begin();
                way.Manager.SetNewFolder(@"D:\Systems");
                way.Window.Wait(TimeSpan.FromMilliseconds(400));
                way.Press("Settings").See(@"D:\Systems, in a folder of its own").Press("Let the app choose").See("The drive with the most room");
                Check(way.Manager.Done.Contains("new ones in any"), "It is chosen still: " + way.Done);
            }),
            ("a fresh Linux takes what the person has, leaves what programs make again, and keeps the old one", () =>
            {
                using var way = Begin(manager => manager.Running.Clear());
                way.Menu("Shop", "Start afresh with your files…").Title("A fresh Linux with the files of Shop").See("6 of 8 folders and files").See("backup-nas").See("2 files with a line break in their names");
                Parts<Summary>(way.Shell.Panel!).Last().IsOpen = true;
                way.Until(() => way.Tick(".cache").IsChecked == false && way.Tick("photos").IsChecked == true, "Not the right ones are ticked.");
                way.Tick("photos").IsChecked = false;
                way.Press("Make the new Linux").Title("Making a fresh Linux from Shop");
                for (int part = 0; part < 3 && way.Manager.Taken is null; part++) try { way.Until(() => way.Manager.Taken is not null, "It did not end."); } catch (Exception) when (part < 2) { }
                Equal("shop .config .ssh .bashrc notes.txt", string.Join(" ", way.Manager.Taken!.Items.Select(item => item.Name).Except([]).OrderBy(name => name switch { "shop" => 0, ".config" => 1, ".ssh" => 2, ".bashrc" => 3, _ => 4 })), "What came along");
                Equal(1, way.Manager.Taken.Volumes.Count, "Volumes that came along");
                way.See("Shop-2 is ready and has your files.").See("2 items were left out.");
                Check(way.Window.Find("More for Shop") is not null, "The old one is gone.");
                way.Press("Open Shop-2");
                way.Until(() => way.Manager.Done.Contains("open Shop-2"), "It did not open: " + way.Done);
            }),
            ("whoever wants to be asked for a password in the fresh Linux chooses it right after it is made", () =>
            {
                using var way = Begin(manager => manager.Running.Clear());
                way.Menu("Shop", "Start afresh with your files…").Title("A fresh Linux with the files of Shop");
                way.Tick("Ask for a password before changes to the system").IsChecked = true;
                way.Press("Make the new Linux").Title("Making a fresh Linux from Shop");
                for (int part = 0; part < 3 && way.Manager.Taken is null; part++) try { way.Until(() => way.Manager.Taken is not null, "It did not end."); } catch (Exception) when (part < 2) { }
                way.See("The login maria has no password yet.").Press("Open the window of Shop-2");
                way.Until(() => way.Manager.Done.Contains("password Shop-2"), "Nobody was asked: " + way.Done);
                way.Title("Who can open Shop-2");
            }),
            ("a fresh Linux asks before it closes the old one, and a stop leaves everything", () =>
            {
                using var way = Begin(manager => manager.Hold = ("save", 0.3));
                way.Menu("Shop", "Start afresh with your files…").Press("Make the new Linux").See("Back up Shop now?").See("npm run dev").Press("Close them and go on").Title("Making a fresh Linux from Shop").Press("Stop").See("Shop is as before.");
                Check(!way.Says("Stop Shop?"), "The press stopped the Linux too.");
                way.Until(() => (way.Window.Find("Running, Stop Shop") ?? way.Window.Find("Ready, Start Shop")) is not null, "Its state is no button again.");
                Check(way.Manager.Taken is null, "Something came along.");
            }),
            ("tools of both lists are added, and what a tool needs is named", () =>
            {
                using var way = Begin();
                way.Menu("Test", "Developer tools…").Title("Developer tools for Test").Line("More tools…").Title("More tools for Test").See("Also adds Node.js, pnpm, Bubblewrap.");
                way.Tick("GitHub CLI").IsChecked = true;
                way.Press("Add 1 tool, 16 MB").See("The tools are there and work.").Press("Developer tools").Title("Developer tools for Test");
                way.Tick("Node.js").IsChecked = true;
                way.Press("Add 1 tool, 48 MB").See("The tools are there and work.");
            }),
            ("the tools that are there are updated together, those of the first list too", () =>
            {
                using var way = Begin();
                way.Menu("Test", "Developer tools…").Line("More tools…").Press("Update the tools").See("The tools are there and work.");
                Check(way.Manager.Done.Contains("newer git pnpm typescript"), "Not all were updated: " + way.Done);
            }),
            ("the two settings are turned off and on again", () =>
            {
                using var way = Begin();
                way.Menu("Test", "Developer tools…").Line("More tools…").Title("More tools for Test").Press("Turn off").See("The command line looks as before in every new window.");
                Check(way.Manager.Done.Contains("turn off prompt"), "It is on: " + way.Done);
                way.Press("Turn on").See("The tools are there and work.");
            }),
            ("a complete setup is checked without changing anything, and then made", () =>
            {
                using var way = Begin();
                way.Menu("Test", "Developer tools…").Line("Complete setup…").Title("Complete setup of Test").See("can be changed without a password").Press("Only check").See("2 things are missing or wrong").See("Missing: google-chrome");
                Check(!way.Manager.Done.Any(one => one.StartsWith("set up")), "The check changed something.");
                Parts<RadioButton>(way.Shell.Panel!).Last(card => card.IsVisible).IsChecked = true;
                Check(!way.Says("Missing: google-chrome"), "What was found for another choice stands there still.");
                way.Tick("Update what is already there").IsChecked = true;
                way.Press("Set it up").See("Everything is there and works.").See("Some of it counts after Test has started again.");
                Check(way.Manager.Done.Contains("set up Full and update"), "Not what was chosen: " + way.Done);
            }),
            ("what is wrong in a setup is said as wrong", () =>
            {
                using var way = Begin(manager => { manager.Misses.Clear(); foreach (var (part, said) in new[] { ("systemd-on", "[boot] systemd is not set in /etc/wsl.conf, expected true"), ("systemd", ""), ("service", "auditd.service"), ("guard", "npm is not blocked"), ("terminal", "missing g++ make") }) manager.Misses[part] = said; });
                way.Menu("Test", "Developer tools…").Line("Complete setup…").Press("Only check").See("5 things are missing or wrong");
                way.See("Services are not switched on").See("Services don't run").See("A service that WSL can't run is still on").See("npm, npx and yarn are not blocked").See("Missing: g++, make");
                foreach (string right in new[] { "Services are switched on", "Services run", "A service that WSL can't run is off", "Only pnpm is used" }) Check(!way.Says(right), "It says that this is right: " + right);
            }),
            ("a setup that fails says so and goes on from there", () =>
            {
                using var way = Begin(manager => manager.Fails = ("install", new Problem(Problem.NoInternet)));
                way.Menu("Test", "Developer tools…").Line("Complete setup…").Press("Set it up").Title("The setup isn't complete");
                way.Manager.Fails = null;
                way.Press("Try again").See("Everything is there and works.");
            }),
            ("what is installed is found by its name, and what came along only on request", () =>
            {
                using var way = Begin();
                way.Menu("Test", "Developer tools…").Line("Installed programs").Title("Installed programs in Test").See("7 of 427 programs").See("2.43.0-1.7");
                way.Tick("Only what was chosen").IsChecked = false;
                way.See("427 of 427 programs");
                Parts<SearchField>(way.Shell.Panel!).First(field => field.IsVisible).Text = "libexample42";
                way.See("libexample420");
            }),
            ("Git gets a name, an address and a signature, and refuses a wrong address", () =>
            {
                using var way = Begin(manager => manager.Login = manager.Login with { Name = "", Address = "" });
                way.Menu("Test", "Developer tools…").Line("Your name in Git…").Title("Git in Test").Press("Save").See("Type a name");
                way.Box(0).Text = "Maria Pop";
                way.Box(1).Text = "maria";
                way.Press("Save").See("Type an address such as name@example.com");
                way.Box(1).Text = "maria@example.com";
                Parts<Picker<string>>(way.Shell.Panel!).First().Choose(SampleManager.Home + "/.ssh/id_ed25519");
                way.Press("Save").See("and signs your changes");
                Check(way.Manager.Done.Contains("git Maria Pop maria@example.com " + SampleManager.Home + "/.ssh/id_ed25519 usual"), "Not what was typed: " + way.Done);
                // A key of GnuPG does as well, and the usual settings are not asked for a second time.
                Parts<Picker<string>>(way.Shell.Panel!).First().Choose("gpg:4F1C9A7730B2E685");
                way.Tick("Clearer comparisons").IsChecked = true;
                way.Press("Save").See("and signs your changes");
                Check(way.Manager.Done.Contains("git Maria Pop maria@example.com gpg:4F1C9A7730B2E685 clear"), "Not the other key: " + way.Done);
                Check(!Parts<CheckBox>(way.Shell.Panel!).Any(), "It asks again for settings that are there.");
            }),
            ("without Git its panel offers to add it", () =>
            {
                using var way = Begin(manager => manager.Login = new("", "", "", false, "", "", false, false, false, []));
                way.Menu("Test", "Developer tools…").Line("Your name in Git…").See("Git isn't in Test yet").Press("Add Git").See("The tools are there and work.");
            }),
            ("a Linux without Python gets it first, and then its leftover folders are looked for", () =>
            {
                using var way = Begin(manager => manager.HasPython = false);
                way.Menu("Test", "Leftover folders…").See("Python isn't in Test yet").Press("Add Python").See("The tools are there and work.");
                way.Manager.HasPython = true;
                way.Press("Leftover folders…").See("/projects2");
            }),
            ("signing in to GitHub says how it goes, and whether it worked", () =>
            {
                using var way = Begin(manager => manager.SignsIn = false);
                way.Menu("Test", "Developer tools…").Line("Sign in to GitHub…").Title("GitHub in Test").See("Nobody is signed in").Press("Sign in to GitHub").See("The window was closed before the end.");
                way.Manager.SignsIn = true;
                way.Press("Sign in to GitHub").See("Signed in as maria-pop").See("To use another account");
            }),
            ("without GitHub CLI its panel offers to add it", () =>
            {
                using var way = Begin(manager => manager.Account = null);
                way.Menu("Test", "Developer tools…").Line("Sign in to GitHub…").See("GitHub CLI isn't in Test yet").Press("Add GitHub CLI").See("The tools are there and work.");
            }),
            ("Codex is tried, and what is wrong stands there in its own words", () =>
            {
                using var way = Begin(manager => manager.Codex = new("codex doctor: not signed in", "codex-cli 0.151.0\ncodex doctor: not signed in"));
                way.Menu("Test", "Developer tools…").Line("Try Codex…").Title("Codex in Test").See("Codex isn't ready").See("codex doctor: not signed in");
                way.Manager.Codex = new("", "codex-cli 0.151.0");
                way.Press("Try again").See("Codex starts, and its sandbox works");
            }),
            ("a project gets its browsers, and one without Playwright says what it needs", () =>
            {
                using var way = Begin();
                way.Menu("Test", "Developer tools…").Line("Browser tests…").Title("Browser tests in Test");
                Check(!way.Says("This project doesn't use Playwright yet"), "It says so of a project that uses it.");
                way.Box().Text = SampleManager.Home + "/blog";
                way.See("This project doesn't use Playwright yet").See("pnpm add -D @playwright/test playwright");
                way.Box().Text = "blog";
                way.Press("Add the browsers");
                way.Window.Wait(TimeSpan.FromMilliseconds(300));
                Check(!way.Manager.Done.Any(one => one.StartsWith("browsers")), "It took a folder that is none.");
                way.Box().Text = SampleManager.Home + "/blog/";
                way.Tick("Also Firefox and WebKit").IsChecked = true;
                way.Press("Add the browsers").See("The browsers are there and start.");
                Check(way.Manager.Done.Contains("browsers for " + SampleManager.Home + "/blog, all"), "Not what was chosen: " + way.Done);
            }),
            ("the Android SDK is added with its licences, and then says what it is", () =>
            {
                using var way = Begin();
                way.Menu("Test", "Developer tools…").Line("Android apps…").Title("Android apps in Test").See("You accept the licences of Google with it").Press("Accept and add").See("The Android SDK is there and works.").Press("Developer tools").Line("Android apps…").See("36.1.0").Press("Update").See("The Android SDK is there and works.");
                Check(way.Manager.Done.Contains("newer Android"), "It was not updated: " + way.Done);
            }),
            ("each panel for developers leads back to the first one", () =>
            {
                using var way = Begin();
                way.Menu("Test", "Developer tools…").Title("Developer tools for Test");
                foreach (var (line, title) in new[] { ("More tools…", "More tools for Test"), ("Complete setup…", "Complete setup of Test"), ("Installed programs", "Installed programs in Test"), ("Your name in Git…", "Git in Test"), ("Sign in to GitHub…", "GitHub in Test"), ("Try Codex…", "Codex in Test"), ("Browser tests…", "Browser tests in Test"), ("Android apps…", "Android apps in Test") })
                    way.Line(line).Title(title).Press("Back").Title("Developer tools for Test");
            })
        ];
    }

    /// <summary>What the window could do before, and what no other check pressed to its end.</summary>
    private static (string, Action)[] Earlier(Func<Action<SampleManager>?, bool, Way> begin, Func<SampleManager, MainWindow> open)
    {
        Way Begin(Action<SampleManager>? with = null, bool isMissing = false) => begin(with, isMissing);
        void Chosen(string file, Action what) { Pick.Answer = () => file; try { what(); } finally { Pick.Answer = null; } }
        return
        [
            ("a login gets a password, is asked for it, and a key loses its way in", () =>
            {
                using var way = Begin(manager => manager.HasPassword = true);
                way.Menu("Shop", "Backups and details").Line("Who can open it").Line("maria, the usual one").Press("Choose another password…");
                way.Window.Wait(TimeSpan.FromMilliseconds(300));
                way.Line("maria, the usual one");
                way.Until(() => Parts<CheckBox>(way.Shell.Panel!).Any(box => box.IsVisible && box.IsEnabled), "Nobody can choose to be asked.");
                var ask = way.Tick("Ask for the password");
                bool other = ask.IsChecked != true;
                ask.IsChecked = other;
                way.Until(() => way.Manager.Done.Contains($"asks {other}"), "The switch did nothing: " + way.Done);
                way.Line("maria@laptop").Press("Remove this key").See("Whoever has this key can't open Shop any more.").Press("Remove this key");
                way.Until(() => way.Manager.Done.Contains("forget maria@laptop"), "The key is there still: " + way.Done);
            }),
            ("a Linux is stopped after a question that names what closes", () =>
            {
                using var way = Begin();
                way.Menu("Shop", "Stop Shop").See("npm run dev").Press("Close them and stop");
                way.Until(() => way.Manager.Done.Contains("stop Shop"), "It runs still: " + way.Done);
            }),
            ("a press on the state starts a Linux without a window, and another one stops it", () =>
            {
                using var way = Begin(manager => manager.Running.Clear());
                way.Press("Ready, Start Test");
                way.Until(() => way.Manager.Done.Contains("start Test"), "Nothing started: " + way.Done);
                Check(!way.Done.Contains("open"), "A window opened too: " + way.Done);
                way.Press("Running, Stop Test");
                way.Until(() => way.Manager.Done.Contains("stop Test"), "It runs still: " + way.Done);
                way.Press("Ready, Start Test");
            }),
            ("a press on the state of a Linux in use asks before it stops", () =>
            {
                using var way = Begin();
                way.Press("Running, Stop Shop").See("npm run dev");
                Check(!way.Done.Contains("stop"), "It did not wait for the answer: " + way.Done);
                way.Press("Close them and stop");
                way.Until(() => way.Manager.Done.Contains("stop Shop"), "It runs still: " + way.Done);
            }),
            ("one that does not start from its state leads to the reason", () =>
            {
                using var way = Begin(manager => { manager.Breaks = "Shop"; manager.Running.Clear(); manager.Stop(manager.Named("Shop"), LinuxUse.None); });
                way.Press("Ready, Start Shop").See("Shop stopped while it started").See("End it and start again");
            }),
            ("the whole folder stands in the row, also a long one", () =>
            {
                using var way = Begin();
                way.See(@"AppData\Local\wsl\{5f1c2b7e-90d4-4a36-8c1f-27ab6e03d915}");
            }),
            ("a leftover folder goes after a yes", () =>
            {
                using var way = Begin();
                way.Menu("Shop", "Leftover folders…");
                way.Until(() => way.Shell.Panel is not null && Parts<CheckBox>(way.Shell.Panel).Any(box => box.IsVisible), "No folder can be chosen.");
                way.Tick("/projects2").IsChecked = true;
                way.Press("Remove /projects2");
                way.Until(() => way.Manager.Done.Contains("free /projects2"), "It is there still: " + way.Done);
            }),
            ("a copy is made under another name", () =>
            {
                using var way = Begin(manager => manager.Running.Clear());
                way.Menu("Shop", "Make a copy…").Title("Make a copy of Shop").Press("Make the copy");
                way.Until(() => way.Manager.Done.Contains("copy Shop"), "No copy: " + way.Done);
            }),
            ("a disk gets smaller after a yes", () =>
            {
                using var way = Begin(manager => manager.Running.Clear());
                way.Menu("Shop", "Backups and details").Line("Make it smaller…").Title("Make Shop smaller").Press(Lang.Say("room.go", Lang.Size(7L << 30))).See("Drive C: has the room back.");
            }),
            ("a Linux is removed after its name was typed", () =>
            {
                using var way = Begin(manager => manager.Running.Clear());
                way.Menu("Test", "Remove…").Press("Go on");
                way.Until(() => way.Shell.Panel is not null && Parts<TextBox>(way.Shell.Panel).Any(box => box.IsVisible), "Its name is not asked for.");
                way.Box().Text = "Test";
                way.Press("Remove Test");
                way.Until(() => way.Window.Find("More for Test") is null, "It is there still.");
            }),
            ("a Linux that does not start is repaired", () =>
            {
                using var way = Begin(manager => manager.Broken());
                way.Press("Show why").Press("End it and start again");
                way.Until(() => way.Manager.Done.Contains("repair Shop"), "Nothing was repaired: " + way.Done);
            }),
            ("while its automatic backup is written a Linux is not called broken, it says why it can't be opened, and right after that it can", () =>
            {
                using var way = Begin(manager => manager.Saving());
                Button? Opens() => Parts<System.Windows.Controls.ListBoxItem>(way.Window.Window).Where(row => Parts<TextBlock>(row).Any(text => text.Text == "Shop"))
                    .SelectMany(Parts<Button>).FirstOrDefault(button => button.IsVisible && AutomationProperties.GetName(button).StartsWith("Open a terminal"));
                way.See("Being backed up").See("Opens again afterwards");
                Check(Opens() is { IsEnabled: false }, "It can be opened.");
                Check(!way.Says("doesn't start"), "It says that it doesn't start.");
                // Nothing in its menu that would start it can be pressed, so no message of a failure comes and stays.
                way.Press("More for Shop").Until(() => way.Window.Find("Backups and details") is not null, "The menu did not open.");
                foreach (string item in (string[])["Its files in Windows Explorer", "Start Shop", "Developer tools…"]) Check(way.Window.Find(item) is { Enabled: false }, item + " can be pressed.");
                way.Press("Backups and details").Title("Shop");
                Check(way.Shell.Panel is { } panel && Parts<Button>(panel).Any(button => button.IsVisible && button.Content as string == "Open" && !button.IsEnabled), "The details open it.");
                Check(Parts<LineButton>(way.Shell.Panel!).Single(line => line.Title == "Its files in Windows Explorer") is { IsEnabled: false } files && files.Detail.Contains("is being written"), "The details show its files.");
                way.Manager.Saved();
                way.Until(() => Opens() is { IsEnabled: true }, "It stays closed.");
                Check(!way.Says("Being backed up"), "It is still called closed.");
            }),
            ("before the first look at the PC nobody says that a search found nothing", () =>
            {
                var manager = Screens.With(SampleManager.Four(isMissing: false), one => one.AnswersLater.Add("Look"));
                using var window = new TestWindow(open(manager));
                bool Says() => Parts<TextBlock>(window.Window).Any(text => text.IsVisible && Way.Plain(text) == "No Linux has this name");
                for (int look = 0; look < 12; look++) { window.Wait(TimeSpan.FromMilliseconds(100)); Check(!Says(), "It says so while the list is still read."); }
                using var way = Begin(_ => { });
                Parts<TextBox>(way.Shell).First(box => box.IsVisible).Text = "Nobody";
                way.See("No Linux has this name");
            }),
            ("WSL can't be shut down, updated or repaired while work needs Linux, the page says why, and afterwards it can", () =>
            {
                using var way = Begin(manager => manager.Hold = ("save", 0.3));
                way.Press("Back up Ubuntu now").Title("Backing up Ubuntu");
                way.Until(() => way.Manager.Held == "save", "The backup does not run.");
                way.All("WSL version and repair…").Title("The part of Windows that runs Linux").See("is still running and needs Linux");
                Check(Parts<Button>(way.Shell.Panel!).Where(button => button.IsVisible && button.Content is string words && (words.StartsWith("Shut") || words.StartsWith("Close") || words.StartsWith("Update"))).ToArray() is { Length: > 0 } some && some.All(button => !button.IsEnabled), "WSL can be shut down.");
                way.Line("Repair it…").Title("Repair WSL").See("is still running and needs Linux");
                Check(way.Window.Find("Close all and repair") is not { Enabled: true }, "It can be repaired.");
                way.Manager.Hold = null;
                way.Until(() => !way.Says("is still running and needs Linux") && way.Window.Find("Close all and repair") is { Enabled: true }, "It stays closed after the work has ended.");
            }),
            ("the large file of stopped work has a size and can be removed", () =>
            {
                using var way = Begin(manager => manager.Hold = ("save", 0.3));
                way.Press("Back up Ubuntu now").Title("Backing up Ubuntu");
                way.Until(() => way.Manager.Held == "save", "The backup does not run.");
                Check(!way.Says("Remove the unfinished file"), "It offers that while the work runs.");
                var work = way.Manager.HeldWork!;
                work.Kept = 5L << 30;
                way.Press("Stop backing up").Title("Ubuntu has no new backup").See("5 GB stay on the drive");
                way.Line("Remove the unfinished file");
                way.Until(() => way.Shell.Panel is null, "The page of the work stays.");
            }),
            ("a download that is there already is called that, and not 0 bytes", () =>
            {
                foreach (bool isThere in (bool[])[true, false])
                {
                    var manager = SampleManager.Empty();
                    (manager.HasDownload, manager.Hold) = (isThere, ("create", 0));
                    using var window = new TestWindow(open(manager));
                    window.Until(() => window.Find("Install Ubuntu") is { Enabled: true }, "The first page did not come.");
                    window.Invoke("Install Ubuntu");
                    window.Until(() => manager.Held == "create", "The installation does not get to its second step.");
                    bool Says(string words) => Parts<TextBlock>(window.Window).Any(text => text.IsVisible && Way.Plain(text).Contains(words));
                    window.Until(() => Says(isThere ? "Already on this PC, complete and unchanged" : "399 MB, complete and unchanged"), "It says something else: " + string.Join(" | ", Parts<TextBlock>(window.Window).Where(text => text.IsVisible).Select(Way.Plain)));
                    Check(!Says("0 B"), "It says 0 B.");
                }
            }),
            ("work that waits says for what, and says nothing more when it goes on", () =>
            {
                using var way = Begin(manager => manager.Hold = ("save", 0.3));
                way.Press("Back up Ubuntu now").Title("Backing up Ubuntu");
                way.Until(() => way.Manager.Held == "save", "The backup does not run.");
                var work = way.Manager.HeldWork!;
                foreach (var (what, words) in new[] { ("internet", "There is no internet now"), ("server", "The server is busy"), ("wsl", "still tidying up after the last try"), ("download", "Another installation is downloading the same file") })
                {
                    work.Waits(what);
                    way.See(words);
                    work.Waits("");
                    way.Until(() => !way.Says(words), "It still says that it waits for " + what);
                }
            }),
            ("after a new start work that failed still says why, and work that somebody stopped is not called cut off", () =>
            {
                foreach (var (state, cause, words) in new[] { (JobState.Failed, new Problem(Problem.NoSpace, "", ("folder", @"C:\Linux"), ("needed", "5000000000"), ("free", "1000000000")), "Make room there"), (JobState.Stopped, null, "Everything with a green sign is done and stays.") })
                {
                    using var window = new TestWindow(open(SampleManager.Empty().Before(state, cause)));
                    window.Until(() => window.Find("Continue") is not null, "The installation did not come.");
                    string said = string.Join(" | ", Parts<TextBlock>(window.Window).Where(text => text.IsVisible).Select(Way.Plain));
                    Check(said.Contains(words) && !said.Contains("The app or the PC"), $"{state}: {said}");
                }
            }),
            ("a disk of another account of this PC is named, and only a copy of it comes in", () =>
            {
                var manager = SampleManager.Empty();
                manager.Found.Add(new(@"D:\Old PC\Office\ext4.vhdx", "Office", "Debian 13", new DateTime(2026, 11, 15), 6L << 30, true, Account: "Ana"));
                using var window = new TestWindow(open(manager));
                bool Says(string words) => Parts<TextBlock>(window.Window).Any(text => text.IsVisible && Way.Plain(text).Contains(words));
                window.Until(() => Says("It belongs to the account Ana of this PC"), "Nobody says whose it is: " + string.Join(" | ", Parts<TextBlock>(window.Window).Where(text => text.IsVisible).Select(Way.Plain)));
                // It may still be in use there, so nobody gets it without a tick, and the disk of that account stays as it is.
                var tick = Parts<CheckBox>(window.Window).Single(box => box.IsVisible);
                Check(tick.IsChecked == false, "It is chosen from the start.");
                tick.IsChecked = true;
                window.Invoke("Bring back 1 Linux");
                window.Until(() => manager.CameAsCopy is not null, "Nothing comes in.");
                Check(manager.CameAsCopy == true, "The disk of the other account is used where it lies.");
            }),
            ("browser tests without Node.js say so before anything is installed, and lead back after it", () =>
            {
                using var way = Begin(manager => { manager.Running.Clear(); manager.HasNode = false; });
                way.Menu("Test", "Developer tools…").Line("Browser tests…").See("pnpm isn't in Test yet");
                way.Manager.HasNode = true;
                way.Press("Add pnpm").Press("Browser tests…").See("Your project gets the browsers");
            }),
            ("a press on Open that comes in the moment the backup begins says what is going on", () =>
            {
                using var way = Begin(manager => { manager.Running.Clear(); manager.Closed = new Problem(Problem.TargetBusy, "", ("name", "Shop"), ("waits", ""), ("saves", "1")); });
                way.Menu("Shop", "Its files in Windows Explorer").See("The automatic backup of Shop is being written. Shop opens again when that is done.");
                Check(!way.Says("doesn't start") && way.Manager.Done.Count == 0, "It says something else too, or opened: " + way.Done);
            }),
            ("a Linux of the old kind is not called broken, and it does not silence the question about a backup", () =>
            {
                using var way = Begin(manager => manager.Broken(new Problem(Problem.FirstGeneration)));
                way.See("Shop is of the old kind, WSL 1.").See("Test has no backup yet.");
                Check(!way.Says("doesn't start"), "It says that it doesn't start.");
                way.Press("Convert…").Title("Shop").See("Windows can convert it").Press("Convert it");
                way.See("Shop is of the new kind now and works.");
            }),
            ("while it changes places with its backup it can't be opened, and right after that it can", () =>
            {
                using var way = Begin(manager => manager.Hold = ("switch", 0));
                way.Manager.Running.Clear();
                bool CanOpen() => Parts<System.Windows.Controls.ListBoxItem>(way.Window.Window).Where(row => Parts<TextBlock>(row).Any(text => text.Text == "Shop"))
                    .SelectMany(Parts<Button>).Any(button => button.IsVisible && AutomationProperties.GetName(button).StartsWith("Open a terminal") && button.IsEnabled);
                way.Menu("Shop", "Backups and details").Title("Shop");
                Parts<LineButton>(way.Shell.Panel!).First(line => line.IsVisible && line.Title.StartsWith("Today at")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                way.Press("Go back to this…").Press("Go back").See("Start it in its place");
                way.Until(() => way.Manager.Held == "switch", "It did not come to the change.");
                // The window hears of the step a moment after it began.
                way.Window.Wait(TimeSpan.FromMilliseconds(600));
                Check(!CanOpen(), "It can be opened while its name changes.");
                way.Manager.Hold = ("save", 0.5);
                way.Until(() => way.Manager.Held == "save", "It did not go on.");
                way.Until(CanOpen, "It can't be opened though it has its place.");
                way.Manager.Hold = null;
            }),
            ("one that does not start leads to the reason, and after the repair no error stays", () =>
            {
                foreach (string item in (string[])["Open", "Its files in Windows Explorer"])
                {
                    using var way = Begin(manager => manager.Breaks = "Shop");
                    way.Menu("Shop", "Backups and details").Title("Shop");
                    if (item == "Open") Parts<Button>(way.Shell.Panel!).First(button => button.IsVisible && button.Content as string == item).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); else way.Line(item);
                    way.See("Shop stopped while it started").See("End it and start again");
                    Check(!way.Says("did not work"), $"After \"{item}\" the same is said twice.");
                    way.Press("End it and start again").See("Shop starts again.");
                    Check(!way.Says("did not work") && !way.Says("doesn't start"), $"After \"{item}\" an error stands beside a Linux that works.");
                }
            }),
            ("a disk that was found elsewhere is used there", () =>
            {
                using var way = Begin(manager => manager.Moved(), isMissing: true);
                way.Press("Use it there").See("Work works again.");
            }),
            ("a disk that the person names is used", () => Chosen(@"D:\Old PC\Work\ext4.vhdx", () =>
            {
                using var way = Begin(isMissing: true);
                way.Press("Find disk").Line("Choose the disk yourself…").See("Work works again.");
            })),
            ("a disk of another PC is added, and a file that the person names is looked at", () => Chosen(@"D:\Old PC\Office\ext4.vhdx", () =>
            {
                using var way = Begin(manager => manager.WithOthers());
                way.Press("Add existing…").Title("Add an existing Linux").Line("Choose a file…").See("Office");
                way.Press("Use it where it is");
                way.Until(() => way.Window.Find("More for Office") is not null, "Office is not in the list.");
            })),
            ("a folder and all drives are searched for backups, and a backup shows in Windows Explorer", () => Chosen(@"D:\Old PC", () =>
            {
                using var way = Begin();
                way.Window.Steps.Page("Backups");
                way.Press("Another folder…");
                way.Until(() => way.Window.Find("More for Photos") is not null, "What was in the folder is not in the list.");
                way.Press("Search all drives").See("There is no other backup on the drives of this PC.");
                way.Press("More for Photos").Press("Show its file");
                way.Until(() => way.Manager.Done.Any(one => one.StartsWith("show ")), "Nothing was shown.");
            })),
            ("a backup is saved a second time in another folder", () =>
            {
                using var way = Begin(manager => manager.Drives = [.. manager.Drives, new("F:", 120L << 30, 466L << 30)]);
                way.Window.Steps.Page("Backups");
                way.Press("More for Blog").Press("Save to another folder…");
                way.Until(() => way.Shell.Panel is not null && Parts<TextBox>(way.Shell.Panel).Any(box => box.IsVisible), "The folder is not asked for.");
                way.Box().Text = @"F:\Copies";
                way.Press("Save it there").See("The second file is in the folder and has the same content.");
            }),
            ("a backup opens as a second Linux beside the first", () =>
            {
                using var way = Begin();
                way.Menu("Shop", "Backups and details").Line(Screens.BeforeUpdate).Press("Open as a second Linux…").Press("Make the second Linux");
                way.Until(() => Parts<MenuButton>(way.Window.Window).Count(menu => System.Windows.Automation.AutomationProperties.GetName(menu).StartsWith("More for Shop")) == 2, "There is no second one.");
            }),
            ("backups go to a folder that the person chose, from now on", () => Chosen(@"F:\Backups", () =>
            {
                using var way = Begin();
                way.Press("Settings").Title("Settings");
                Parts<Button>(way.Shell.Panel!).Last(button => button.IsVisible && button.Content as string == "Change…").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                way.Until(() => way.Manager.Done.Contains(@"backups to F:\Backups"), "They go to the old one: " + way.Done);
            })),
            ("WSL gets its newest version", () =>
            {
                using var way = Begin(manager => manager.Running.Clear());
                way.All("WSL version and repair…").Press("Close all and update").See("It is up to date.");
            }),
            ("the updates of a Linux are installed", () =>
            {
                using var way = Begin();
                way.Menu("Shop", "Backups and details").Line("Update its programs…").Title("Updates for Shop").Press("Install 31 updates, 84 MB").See("The programs in Shop are up to date.");
            }),
            ("Windows restarts from the page that asks for it", () =>
            {
                var manager = SampleManager.Empty();
                manager.Fails = ("wsl", new Problem(Problem.RestartNeeded));
                using var window = new TestWindow(open(manager));
                window.Until(() => window.Find("Install Ubuntu") is not null, "The form did not come.");
                window.Invoke("Install Ubuntu");
                window.Until(() => window.Find("Restart now") is not null, "Nobody says that Windows needs a restart.");
                // Windows can refuse. Then the person hears it, and what to do.
                manager.RestartFails = true;
                window.Invoke("Restart now");
                window.Until(() => Parts<TextBlock>(window.Window).Any(text => text.IsVisible && text.Text.Contains("Choose Restart in the Start menu", StringComparison.Ordinal)), "Nobody says that Windows did not restart.");
                manager.RestartFails = false;
                window.Invoke("Restart now");
                window.Until(() => manager.Done.Contains("restart"), "Nothing restarted.");
            })
        ];
    }
}
