using System.IO;
using System.Windows;
using System.Windows.Input;
using Jsy.Desktop;
using Jsy.Desktop.Testing;
using static Jsy.Desktop.Testing.Checks;

namespace WslManager.App.Tests;

/// <summary>
/// Checks the window as a person uses it. With words it goes through the screens instead, "2/3" takes the second third of them:
/// review FOLDER [2/3] photographs them for the review, with the places of all buttons. pictures FOLDER [2/3] takes the looks that the review does not need of every screen, dark and large text. widths [2/3] gives each every width. tour FOLDER [2/3] goes through each with Tab.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] arguments)
    {
        Steady.Day();
        // The settings show where they are kept, so a picture needs a place that a person could have chosen.
        bool isPicture = arguments is ["review" or "drawn" or "pictures", ..];
        if (isPicture || arguments is ["widths" or "tour", ..]) SampleManager.Pace = 2;
        var place = isPicture ? new DirectoryInfo(Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "Apps", "WSL Manager", "Data")) : Directory.CreateTempSubdirectory();
        if (isPicture && place.Exists) place.Delete(true);
        try
        {
            var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var started = AppStart.Begin(application, new AppOptions("WSL Manager") { DataFolder = place.FullName, LanguageCode = "en", From = typeof(MainWindow).Assembly, ShowError = Unexpected }, [])!;
            MainWindow Window(SampleManager manager)
            {
                manager.Ground();
                return new(started, Reached.By(manager));
            }

            if (arguments is ["review", var to, ..])
            {
                string share = arguments.ElementAtOrDefault(2) ?? "1/1";
                int[] own = [.. share.Split('/').Select(int.Parse)];
                return Steady.Pictures(() => Review.Take(to, share, started, Screens.Wanted.Where((_, place) => place % own[1] == own[0] - 1)
                    .Select(screen => (screen.Name, (Func<Pictures>)(() => new Pictures(() => Window(screen.Manager()), (look, text) => (started.Look, started.TextSize) = (look, text))), screen.Open))));
            }

#if IN_WINE
            if (arguments is ["drawn", var into, var piece])
            {
                int[] own = [.. piece.Split('/').Select(int.Parse)];
                return Drawn.Run(into, Screens.Wanted.Where((_, place) => place % own[1] == own[0] - 1).Select(screen => (screen.Name, (Func<Window>)(() => Window(screen.Manager())), screen.Open)), (look, text) => (started.Look, started.TextSize) = (look, text));
            }
#endif

            if (arguments is ["pictures" or "widths" or "tour", ..])
            {
                string folder = arguments[0] == "widths" ? "" : arguments[1];
                int[] part = [.. (arguments.Skip(1).FirstOrDefault(one => one.Contains('/') && one.All(sign => sign == '/' || char.IsAsciiDigit(sign))) ?? "1/1").Split('/').Select(int.Parse)];
                // Each screen has a stand-in of its own, so it goes through the test alone.
                int wrong = 0;
                foreach (var (name, manager, open) in Screens.Wanted.Where((_, place) => place % part[1] == part[0] - 1))
                {
                    void Opened(Screen screen)
                    {
                        open(screen);
                        // One button says what comes next. Two of that kind leave the person with a question.
                        string[] main = [.. screen.All<System.Windows.Controls.Button>().Where(IsMain).Select(button => System.Windows.Automation.AutomationProperties.GetName(button) is { Length: > 0 } said ? said : button.Content?.ToString() ?? "?")];
                        // Only the label of a field takes the letter for the keyboard out of its words. Elsewhere the person reads the line before it.
                        foreach (string text in Parts<System.Windows.Controls.TextBlock>(screen.Window).Where(text => text.IsVisible && text.Text.StartsWith('_')).Select(text => text.Text).Distinct()) { Console.WriteLine($"KEY     {name}: {text}"); wrong++; }
                        if (main.Length > 1 && arguments[0] == "pictures") Console.WriteLine($"{name}: {main.Length} main buttons: {string.Join(", ", main)}");
                    }
                    var one = new Pictures(() => Window(manager()), (look, text) => (started.Look, started.TextSize) = (look, text)).Add(name, Opened, arguments[0] == "pictures" ? Sizes.LargeText | Sizes.LargestText : Sizes.Wide);
                    wrong += arguments[0] switch
                    {
                        // The list is behind the panel up to 888. JSY Desktop 1.0.0-rc.5 gives its rows no width there, and its check then also reads the last one, which is out of view
                        // and gets its width before anybody can see it. So both sides of that step begin with a window of their own, and every width is looked at.
                        "widths" when name == "BackupNoSum" => one.Widths(to: 888) + one.Widths(from: 896),
                        "widths" => one.Widths(),
                        "tour" => one.Tour(Path.Combine(folder, name + ".txt")),
                        _ => one.Run(folder, "1/1", Looks.Light, Sizes.All, Lang.Current)
                    };
                }
                string unknown = string.Join(", ", Lang.Unknown);
                if (unknown.Length > 0) Console.WriteLine("NO WORDS " + unknown);
                return wrong + Lang.Unknown.Count;
            }

            int failed = Run(arguments, before: null, [.. Newer.Checks(Window),
#if IN_WINE
                ("Wine shows a font to other threads only when it is whole", WineFonts.AreWholeWhenSeen),
#endif
                ("Enter opens the chosen Linux", () =>
                {
                    var manager = SampleManager.Four(isMissing: false);
                    using var window = new TestWindow(Window(manager));
                    window.Until(() => window.Find("Open a terminal in Shop") is not null, "The list did not come.");
                    // F6 goes to the page, which begins with the search. Tab goes on to the chosen row.
                    var way = new List<string>();
                    void Go(Key key)
                    {
                        window.Press(key);
                        way.Add($"{key} {(Keyboard.FocusedElement is FrameworkElement at ? $"{at.GetType().Name} \"{System.Windows.Automation.AutomationProperties.GetName(at)}\"" : "nothing")}");
                    }
                    for (int area = 0; area < 3 && Keyboard.FocusedElement is not System.Windows.Controls.TextBox; area++) Go(Key.F6);
                    for (int step = 0; step < 16 && Keyboard.FocusedElement is not System.Windows.Controls.ListBoxItem; step++) Go(Key.Tab);
                    Check(Keyboard.FocusedElement is System.Windows.Controls.ListBoxItem, "The keyboard is not in the list. It went to " + string.Join(", ", way));
                    window.Press(Key.Enter);
                    Check(manager.Done.Contains("open Shop"), "It was not opened: " + string.Join(", ", manager.Done));
                }),
                ("a program that starts after the answer brings the question again, and nothing was closed", () =>
                {
                    var manager = SampleManager.Four();
                    manager.StartsLater = true;
                    using var window = new TestWindow(Window(manager));
                    var shell = (AppShell)window.Window;
                    window.Until(() => window.Find("Find disk") is not null, "The list did not come.");
                    window.Invoke("Back up Shop now");
                    window.Until(() => window.Find("Close them and back up") is not null, "Nobody asked.");
                    window.Invoke("Close them and back up");
                    window.Until(() => shell.Panel is ConfirmPanel && window.Find("vim notes.txt") is not null, "The new program was not named.");
                }),
                ("an open menu stays and works while the list behind it changes", () =>
                {
                    var manager = SampleManager.Four(isMissing: false);
                    using var window = new TestWindow(Window(manager));
                    var shell = (AppShell)window.Window;
                    window.Until(() => window.Find("Back up Test") is not null, "The list did not come.");
                    LinuxRow Row(string name) => Task.Run(() => manager.Look(default)).Result.Linux.First(row => row.Name == name);
                    Check(Row("Shop").Now == RowNow.Running, "Shop does not run, so it can't stop behind its menu.");
                    window.Invoke("More for Shop");
                    window.Until(() => window.Find("Back up with a note…") is not null, "The menu did not open.");
                    // The Linux of this menu ends by itself, and the question above the list goes.
                    manager.Stop(Row("Shop").Target, Task.Run(() => manager.Uses(Row("Shop").Target, default)).Result);
                    manager.LeaveBackup(Row("Test").Target);
                    window.Until(() => window.Find("Back up Test") is null, "The list did not change.");
                    window.Wait(TimeSpan.FromMilliseconds(500));
                    Check(window.Find("Back up with a note…") is not null, "The menu went away.");
                    window.Invoke("Back up with a note…");
                    window.Until(() => shell.Panel is not null, "Nothing came of it.");
                }),
                ("a healthy list has only quiet signs, what needs the person is the one main button, and a panel has its own", () =>
                {
                    using var window = new TestWindow(Window(SampleManager.Four(isMissing: false)));
                    var shell = (AppShell)window.Window;
                    string[] Main() => [.. Parts<System.Windows.Controls.Button>(window.Window).Where(button => button.IsVisible && IsMain(button)).Select(button => $"\"{button.Content}\" at {button.TranslatePoint(new Point(), shell)}")];
                    int Mains() => Main().Length;
                    window.Until(() => window.Find("Back up Test") is not null, "The list did not come.");
                    Equal(0, Mains(), "Main buttons beside a healthy list");
                    window.Invoke("More for Shop");
                    window.Until(() => window.Find("Backups and details") is not null, "The menu did not open.");
                    window.Invoke("Backups and details");
                    window.Until(() => shell.Panel is { Title: "Shop" }, "The details did not open.");
                    window.Wait(TimeSpan.FromMilliseconds(500));
                    Check(Mains() == 1, "The details have other main buttons: " + string.Join(", ", Main()));
                    shell.ClosePanel();
                    window.Until(() => shell.Panel is null && Mains() == 0, "A main button stays beside the list.");
                    using var other = new TestWindow(Window(SampleManager.Four()));
                    other.Until(() => other.Find("Find disk") is not null, "The list did not come.");
                    Equal(1, Parts<System.Windows.Controls.Button>(other.Window).Count(button => button.IsVisible && IsMain(button)), "Main buttons beside a list with a lost disk");
                }),
                ("a question that is no fault goes with Leave it, and stays away", () =>
                {
                    var manager = SampleManager.Four(isMissing: false);
                    using var window = new TestWindow(Window(manager));
                    window.Until(() => window.Find("Leave it") is not null, "Nobody asked about the backup.");
                    window.Invoke("Leave it");
                    window.Until(() => window.Find("Leave it") is null && window.Find("Back up Test") is null, "The question is there still.");
                    manager.Tell();
                    window.Wait(TimeSpan.FromMilliseconds(400));
                    Check(window.Find("Leave it") is null, "It came again.");
                }),
                ("a box that a screen reader ticks counts", () =>
                {
                    using var window = new TestWindow(Window(SampleManager.Four()));
                    window.Until(() => window.Find("Find disk") is not null, "The list did not come.");
                    window.Invoke("More for Shop");
                    window.Until(() => window.Find("Leftover folders…") is not null, "The menu did not open.");
                    window.Invoke("Leftover folders…");
                    window.Until(() => window.Find("Remove folders") is not null, "The names did not come.");
                    Parts<System.Windows.Controls.CheckBox>(window.Window).First(box => box.IsVisible).IsChecked = true;
                    window.Until(() => window.Find("Remove /projects2") is not null, "The button does not say what goes.");
                }),
                ("a folder that the person names is looked at, and Enter removes nothing", () =>
                {
                    var manager = SampleManager.Four();
                    using var window = new TestWindow(Window(manager));
                    window.Until(() => window.Find("Find disk") is not null, "The list did not come.");
                    window.Invoke("More for Shop");
                    window.Until(() => window.Find("Leftover folders…") is not null, "The menu did not open.");
                    window.Invoke("Leftover folders…");
                    for (int tries = 0; tries < 100 && window.Find("Another folder…") is null; tries++) window.Wait(TimeSpan.FromMilliseconds(50));
                    var there = ((AppShell)window.Window).Panel;
                    Check(window.Find("Another folder…") is not null, $"Open is \"{there?.Title}\" with the buttons {string.Join(", ", there is null ? [] : Parts<System.Windows.Controls.Button>(there).Where(button => button.IsVisible).Select(button => $"\"{button.Content}\""))}, and a screen reader finds {window.Ask("Leftover folders in Shop", panel => string.Join(", ", panel.FindAll(System.Windows.Automation.TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition).Cast<System.Windows.Automation.AutomationElement>().Select(part => $"\"{part.Current.Name}\"")))}.");
                    window.Invoke("Another folder…");
                    window.Until(() => window.Find("Look at it") is not null, "Nobody asked which folder.");
                    var field = Parts<System.Windows.Controls.TextBox>(((AppShell)window.Window).Panel!).First(box => box.IsVisible);
                    field.Focus();
                    field.Text = "/projects";
                    window.Press(Key.Enter);
                    window.Until(() => window.Find("Another folder…") is not null && Parts<PanelLine>(window.Window).Any(line => line.IsVisible && line.Title == "/projects"), "The folder is not in the list.");
                    Check(!manager.Done.Any(done => done.StartsWith("free ")), "Something was removed.");
                }),
                ("whoever types the name and presses Enter has not taken it off the list", () =>
                {
                    var manager = SampleManager.Four();
                    using var window = new TestWindow(Window(manager));
                    var shell = (AppShell)window.Window;
                    window.Until(() => window.Find("Find disk") is not null, "The list did not come.");
                    window.Invoke("More for Work");
                    window.Until(() => window.Find("Take Work off the list…") is not null, "The menu did not open.");
                    window.Invoke("Take Work off the list…");
                    window.Until(() => shell.Panel is ConfirmPanel, "Nobody asked.");
                    var field = Parts<System.Windows.Controls.TextBox>(shell.Panel!).First(box => box.IsVisible);
                    field.Focus();
                    field.Text = "Work";
                    window.Press(Key.Enter);
                    window.Wait(TimeSpan.FromMilliseconds(400));
                    Check(shell.Panel is ConfirmPanel, "Enter in the field was enough.");
                    window.Invoke("Take it off the list");
                    window.Until(() => shell.Panel is not ConfirmPanel, "The button did nothing.");
                }),
                ("work that was cut off says so once, and what becomes of the step that broke off", () =>
                {
                    using var window = new TestWindow(Window(SampleManager.Empty().CutOff()));
                    bool Shows(string words) => Parts<System.Windows.Controls.TextBlock>(window.Window).Any(text => text.IsVisible && Plain(text) == words);
                    window.Until(() => window.Find("Continue") is not null, "The installation did not come.");
                    Check(Shows("Ubuntu isn't installed yet") && Shows("Begins again when you continue."), "It shows: " + string.Join(" | ", Parts<System.Windows.Controls.TextBlock>(window.Window).Where(text => text.IsVisible).Select(text => text.Text)));
                    Check(!Shows("Not finished"), "The title says it already.");
                }),
                ("the weekly backup of a new Linux becomes its plan, and goes again", () =>
                {
                    var manager = SampleManager.Empty().CutOff();
                    using var window = new TestWindow(Window(manager));
                    window.Until(() => window.Find("Continue") is not null, "The installation did not come.");
                    window.Invoke("Continue");
                    window.Until(() => Parts<System.Windows.Controls.CheckBox>(window.Window).Any(box => box.IsVisible), "It did not get ready.");
                    var weekly = Parts<System.Windows.Controls.CheckBox>(window.Window).First(box => box.IsVisible);
                    BackupPlan? Plan() => manager.PlanOf("Ubuntu");
                    Check(weekly.IsChecked == false && Plan() is null, "It is on without a yes.");
                    weekly.IsChecked = true;
                    window.Until(() => Plan() is { Day: DayOfWeek.Sunday, Keep: 3 }, "There is no plan.");
                    // The folder can be chosen after it, too.
                    var folder = Parts<System.Windows.Controls.TextBox>(window.Window).First(box => box.Text == Plan()!.Folder);
                    folder.Text = @"E:\Copies";
                    window.Until(() => Plan() is { Folder: @"E:\Copies", Keep: 3 }, "The plan has the folder from before.");
                    weekly.IsChecked = false;
                    window.Until(() => Plan() is null, "The plan is there still.");
                    folder.Text = @"E:\Others";
                    window.Wait(TimeSpan.FromMilliseconds(300));
                    Check(Plan() is null, "Another folder turned it on.");
                    weekly.IsChecked = true;
                    window.Until(() => Plan() is { Folder: @"E:\Others" }, "It does not take the folder that is there.");
                }),
                ("another version of Ubuntu says what it downloads, how long it gets updates and that the tools need the newest, and is what gets installed", () =>
                {
                    var manager = SampleManager.Empty();
                    using var window = new TestWindow(Window(manager));
                    bool Shows(string words) => Parts<System.Windows.Controls.TextBlock>(window.Window).Any(text => text.IsVisible && Plain(text).Contains(words));
                    window.Until(() => Shows("Free updates until 2031"), "The page did not come.");
                    Check(!Shows("The developer tools need"), "The newest has the tools.");
                    var version = Parts<System.Windows.Controls.ComboBox>(window.Window).First(box => box.IsVisible);
                    version.SelectedIndex = 1;
                    window.Until(() => Shows("348 MB") && Shows("Free updates until 2029") && Shows("The developer tools need 26.04 LTS"), "It shows: " + string.Join(" | ", Parts<System.Windows.Controls.TextBlock>(window.Window).Where(text => text.IsVisible).Select(Plain)));
                    window.Invoke("Install Ubuntu");
                    window.Until(() => manager.Done.Contains("install Ubuntu 24.04"), "Installed: " + string.Join(", ", manager.Done));
                }),
                ("the version of a tool is chosen in its line, and nothing is added beside other tools that are being installed", () =>
                {
                    foreach (bool isBusy in new[] { false, true })
                    {
                        var manager = SampleManager.Four(isMissing: false);
                        manager.Comes14 = isBusy;
                        using var window = new TestWindow(Window(manager));
                        window.Until(() => window.Find("More for Test") is not null, "The list did not come.");
                        window.Invoke("More for Test");
                        window.Until(() => window.Find("Developer tools…") is not null, "The menu did not open.");
                        window.Invoke("Developer tools…");
                        window.Until(() => Parts<System.Windows.Controls.ComboBox>(window.Window).Any(box => box.IsVisible), "No version can be chosen.");
                        var version = Parts<System.Windows.Controls.ComboBox>(window.Window).Single(box => box.IsVisible);
                        foreach (var tick in Parts<System.Windows.Controls.CheckBox>(window.Window).Where(box => box.IsVisible).Take(2)) tick.IsChecked = true;
                        version.SelectedIndex = 1;
                        window.Until(() => window.Find("Add 2 tools, 144 MB") is not null, "The button does not count the ticks.");
                        if (isBusy)
                        {
                            Check(window.Find("Add 2 tools, 144 MB") is { Enabled: false }, "It can be added beside the others.");
                            continue;
                        }
                        window.Invoke("Add 2 tools, 144 MB");
                        window.Until(() => manager.Done.Contains("add node=24 python"), "Added: " + string.Join(", ", manager.Done));
                    }
                }),
                ("a list that can't be read says only that, and comes back with Look again", () =>
                {
                    var manager = SampleManager.Four();
                    manager.LookFails = new Problem(Problem.NoAnswer, "no end after 120 s", ("seconds", "120"));
                    using var window = new TestWindow(Window(manager));
                    // The page of the list has a button with the same words, so the title says when this one is there.
                    window.Until(() => Parts<System.Windows.Controls.TextBlock>(window.Window).Any(text => text.IsVisible && Plain(text) == "The list can't be read right now"), "The page did not come.");
                    // What a screen reader finds is renewed a moment after what is drawn.
                    window.Until(() => window.Find("Install Linux…") is null && !Parts<RecordTitle>(window.Window).Any(title => title.IsVisible), "The list is there still.");
                    manager.LookFails = null;
                    window.Invoke("Look again");
                    window.Until(() => window.Find("Find disk") is not null && window.Find("Look again") is null, "The list did not come back.");
                }),
                ("a damaged backup leads to the others and is not tried again", () =>
                {
                    var manager = SampleManager.Four();
                    manager.Running.Clear();
                    manager.Fails = ("check", new Problem(Problem.BackupDamaged, "", ("file", @"D:\Linux\Shop.tar.gz")));
                    using var window = new TestWindow(Window(manager));
                    var shell = (AppShell)window.Window;
                    window.Until(() => window.Find("Find disk") is not null, "The list did not come.");
                    window.Invoke("More for Shop");
                    window.Until(() => window.Find("Backups and details") is not null, "The menu did not open.");
                    window.Invoke("Backups and details");
                    window.Until(() => Parts<LineDisclosure>(window.Window).Any(line => line.IsVisible), "The backups did not come.");
                    var first = Parts<LineButton>(Parts<LineDisclosure>(window.Window).First(line => line.IsVisible)).First();
                    first.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    window.Until(() => window.Find("Go back to this…") is not null, "The backup did not unfold.");
                    window.Invoke("Go back to this…");
                    window.Until(() => shell.Panel is ConfirmPanel, "Nobody asked.");
                    window.Invoke("Go back");
                    window.Until(() => window.Find("Choose another backup") is not null, "It does not lead to the others.");
                    Check(window.Find("Try again") is null, "It offers the same backup again.");
                    window.Invoke("Choose another backup");
                    window.Until(() => shell.Panel is { Title: "Shop" } && Parts<LineDisclosure>(shell.Panel).Count(line => line.IsVisible && line.Detail.StartsWith("Damaged when")) == 1, "The backup that is damaged has no mark in the list.");
                    Equal(3, Parts<LineDisclosure>(shell.Panel!).Count(line => line.IsVisible), "Backups in the list");
                }),
                ("a download server that is only busy is called so, and the installation can be tried again", () =>
                {
                    var manager = SampleManager.Empty();
                    manager.Fails = ("wsl", new Problem(Problem.ServerRefused, "Gateway timeout (504).", ("status", "504"), ("by", "wsl"), ("busy", "1")));
                    using var window = new TestWindow(Window(manager));
                    window.Until(() => window.Find("Install Ubuntu") is not null, "The form did not come.");
                    window.Invoke("Install Ubuntu");
                    window.Until(() => window.Find("Try again") is not null, "It can't be tried again.");
                    window.Until(() => Parts<System.Windows.Controls.TextBlock>(window.Window).Any(text => text.IsVisible && Plain(text).Contains("isn't answering right now")), "It does not say what it waits for.");
                }),
                ("a move that ends after the new one has the place says where the Linux is", () =>
                {
                    foreach (var (step, title, words) in new[] { ("copy", "Test isn't moved", "at its old place"), ("remove", "Test is moved, its old files are still there", "at its new place") })
                    {
                        var manager = SampleManager.Four(isMissing: false);
                        manager.Fails = (step, new Problem(Problem.NoAnswer));
                        using var window = new TestWindow(Window(manager));
                        var shell = (AppShell)window.Window;
                        window.Until(() => window.Find("More for Test") is not null, "The list did not come.");
                        window.Invoke("More for Test");
                        window.Until(() => window.Find("Move to another drive…") is not null, "The menu did not open.");
                        window.Invoke("Move to another drive…");
                        window.Until(() => window.Find("Move to D:") is not null, "The drives did not come.");
                        window.Invoke("Move to D:");
                        window.Until(() => shell.Panel is { Title: "Moving Test to drive D:" }, "It does not say what is being done.");
                        for (int tries = 0; tries < 300 && shell.Panel?.Title != title; tries++) window.Wait(TimeSpan.FromMilliseconds(50));
                        Equal(title, shell.Panel?.Title, "After an end in the step " + step);
                        window.Until(() => Parts<System.Windows.Controls.TextBlock>(shell.Panel!).Any(text => text.IsVisible && Plain(text).Contains(words)), "It does not say that it is " + words);
                    }
                }),
                ("a Linux can't be opened while it is copied, and the page says what stopping means", () =>
                {
                    var manager = SampleManager.Four(isMissing: false);
                    manager.Hold = ("save", 0.3);
                    using var window = new TestWindow(Window(manager));
                    var shell = (AppShell)window.Window;
                    System.Windows.Controls.Button Open() => Parts<System.Windows.Controls.Button>(Parts<System.Windows.Controls.ListBoxItem>(window.Window).First(row => row.IsVisible && Parts<RecordTitle>(row).Any(title => title.Title == "Ubuntu"))).First(button => System.Windows.Automation.AutomationProperties.GetName(button).StartsWith("Open a terminal"));
                    window.Until(() => window.Find("More for Ubuntu") is not null, "The list did not come.");
                    Check(Open().IsEnabled, "It can't be opened before anything began.");
                    window.Invoke("Back up Ubuntu now");
                    window.Until(() => shell.Panel is { Title: "Backing up Ubuntu" } && !Open().IsEnabled, "It can be opened while it is copied.");
                    window.Until(() => Parts<System.Windows.Controls.TextBlock>(shell.Panel!).Any(text => text.IsVisible && text.Text.EndsWith("If you stop: Nothing was removed.")), "Nobody says what stopping means.");
                    window.Invoke("Stop backing up");
                    window.Until(() => Open().IsEnabled && shell.Panel is { Title: "Ubuntu has no new backup" }, "It can't be opened after the stop.");
                }),
                ("a backup on a drive that is away is named, and can't be used before that drive is there", () =>
                {
                    var manager = SampleManager.Four(isMissing: false);
                    manager.Away = @"D:\";
                    using var window = new TestWindow(Window(manager));
                    window.Until(() => window.Find("More for Shop") is not null, "The list did not come.");
                    window.Invoke("More for Shop");
                    window.Until(() => window.Find("Backups and details") is not null, "The menu did not open.");
                    window.Invoke("Backups and details");
                    window.Until(() => Parts<LineDisclosure>(window.Window).Count(line => line.IsVisible && line.Detail == "On drive D:, which isn't connected") == 3, "Nobody says that their drive is away.");
                    Parts<LineButton>(Parts<LineDisclosure>(window.Window).First(line => line.IsVisible)).First().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    window.Until(() => window.Find("Go back to this…") is { Enabled: false }, "It can be used without its drive.");
                }),
                ("every backup stands on one page, where one is found, checked, described and removed", () =>
                {
                    var manager = SampleManager.Four(isMissing: false);
                    using var window = new TestWindow(Window(manager));
                    var shell = (AppShell)window.Window;
                    window.Until(() => window.Find("More for Shop") is not null, "The list did not come.");
                    window.Steps.Page("Backups");
                    void Do(string name, string what)
                    {
                        window.Until(() => window.Find("More for " + name) is not null, "There is no backup of " + name);
                        window.Invoke("More for " + name);
                        window.Until(() => window.Find(what) is not null, "The menu does not offer: " + what);
                        window.Invoke(what);
                    }
                    bool Says(string words) => Parts<System.Windows.Controls.TextBlock>(shell.Panel!).Any(text => text.IsVisible && Plain(text) == words);
                    var search = Parts<SearchField>(shell).First(field => field.IsVisible);
                    search.Text = "removed it";
                    window.Until(() => window.Find("More for Shop") is null && window.Find("More for Blog") is not null, "It is not found by its note.");
                    search.Text = "";
                    // Its record changes before the work has ended, so the row must not keep how far it was.
                    string Row() => string.Join(" | ", Parts<RowState>(shell).Where(state => state.IsVisible).Select(state => state.Label));
                    manager.Fails = ("read", new Problem(Problem.BackupDamaged));
                    search.Text = "removed it";
                    window.Until(() => window.Find("More for Shop") is null, "The list does not follow the search.");
                    Do("Blog", "Check it now");
                    window.Until(() => window.Find("Stop checking") is null && Row() == "Damaged", "After the check, the row of a damaged backup still says how far the work was.");
                    manager.Fails = null;
                    search.Text = "";
                    Do("Blog", "Check it now");
                    window.Until(() => shell.Panel is { Title: "Checking the backup" }, "Nobody sees that it is read.");
                    window.Until(() => Says("It was read to its end, and no damage was found."), "The end does not say how it is.");
                    Do("Blog", "Change the note…");
                    window.Until(() => shell.Panel is { Title: "Note for a backup of Blog" }, "The note can't be changed.");
                    Parts<System.Windows.Controls.TextBox>(shell.Panel!).First(box => box.IsVisible).Text = "with the photos";
                    window.Invoke("Save the note");
                    window.Until(() => manager.Done.Contains("note with the photos") && window.Find("with the photos") is not null, "The note is not in the list.");
                    // The only backup of a Linux that is gone: nothing brings it back, so its name has to be typed.
                    Do("Blog", "Remove this backup…");
                    window.Until(() => window.Find("Remove the backup") is { Enabled: false }, "It goes with one press.");
                    Parts<System.Windows.Controls.TextBox>(shell.Panel!).First(box => box.IsVisible).Text = "Blog";
                    window.Until(() => window.Find("Remove the backup") is { Enabled: true }, "The name does not count.");
                    window.Invoke("Remove the backup");
                    window.Until(() => manager.Done.Any(what => what.StartsWith("remove ") && what.Contains("Blog")) && window.Find("More for Blog") is null, "It is still in the list.");
                }),
                ("WSL is checked part by part, a wrong part leads to its step, and the answer stays", () =>
                {
                    var manager = SampleManager.Four();
                    using var window = new TestWindow(Window(manager));
                    var shell = (AppShell)window.Window;
                    bool Says(string words) => Parts<System.Windows.Controls.TextBlock>(shell).Any(text => text.IsVisible && Plain(text) == words);
                    window.Until(() => window.Find("More for Shop") is not null, "The list did not come.");
                    window.Steps.Page("Health");
                    window.Until(() => Says("WSL hasn't been checked yet"), "It says that it looked.");
                    window.Invoke("Check now");
                    window.Until(() => Says("Looking at WSL in Windows") && window.Find("Stop checking") is not null, "Nobody sees that it looks.");
                    window.Until(() => Says("1 part needs you") && Says("The disk of Work isn't there. Without it, it can't start.") && Says("Shop starts and answers"), "The missing disk is not said, or it hides the rest.");
                    window.Invoke("Find disk");
                    window.Until(() => shell.Panel is { Title: "Work" }, "The step leads nowhere.");
                    // The person stops the next one, and the answer from before is there again.
                    manager.Hold = ("starts", 0);
                    window.Invoke("Check now");
                    window.Until(() => Says("Starting Linux. One that has a problem can take 3 minutes"), "It does not say what takes so long.");
                    window.Invoke("Stop checking");
                    window.Until(() => Says("1 part needs you") && window.Find("Check now") is not null, "The answer from before is lost.");
                    Equal(1, manager.Done.Count(what => what.StartsWith("check ")), "Checks that came to their end");
                }),
                ("one Linux is checked from its menu, and each kind of trouble leads to what helps", () =>
                {
                    var manager = SampleManager.Four(isMissing: false);
                    manager.Ill["space"] = new Problem(Problem.NoSpace, "", ("folder", @"C:\Linux"), ("free", "900000000"), ("needed", "2000000000"));
                    manager.Ill["login"] = new Problem(Problem.LinuxFailed, "su: user maria does not exist");
                    manager.Ill["internet"] = new Problem(Problem.NoInternet, "", ("name", "Shop"), ("why", "names"));
                    using var window = new TestWindow(Window(manager));
                    var shell = (AppShell)window.Window;
                    window.Until(() => window.Find("More for Shop") is not null, "The list did not come.");
                    window.Invoke("More for Shop");
                    window.Until(() => window.Find("Check whether it works") is not null, "The menu did not open.");
                    window.Invoke("Check whether it works");
                    window.Until(() => manager.Done.Contains("check Shop") && Parts<System.Windows.Controls.TextBlock>(shell).Any(text => text.IsVisible && Plain(text) == "3 parts need you"), "Shop was not checked.");
                    foreach (string step in (string[])["Make a disk smaller…", "Show its logins…", "Shut WSL down…"])
                    {
                        window.Invoke(step);
                        window.Until(() => shell.Panel is not null, step + " leads nowhere.");
                        shell.ClosePanel();
                        window.Until(() => shell.Panel is null, step + " does not close.");
                    }
                }),
                ("a login that is gone is called so, and leads to the logins that are there", () =>
                {
                    var manager = SampleManager.Four(isMissing: false);
                    manager.Ill["login"] = new Problem(Problem.LinuxFailed, "", ("name", "Shop"), ("user", "root"), ("gone", "1000"));
                    // The parts behind it still run, and the line has the name already.
                    manager.Hold = ("internet", 0);
                    using var window = new TestWindow(Window(manager));
                    var shell = (AppShell)window.Window;
                    window.Until(() => window.Find("More for Shop") is not null, "The list did not come.");
                    window.Steps.Page("Health");
                    window.Invoke("Check now");
                    window.Until(() => Parts<System.Windows.Controls.TextBlock>(shell).Any(text => text.IsVisible && Plain(text) == "Shop opens as root now, because its usual login isn't there any more. Its files are still on its disk."), "It does not say what is wrong.");
                    window.Invoke("Stop checking");
                    manager.Hold = null;
                    window.Until(() => window.Find("Check now") is not null, "It did not stop.");
                    window.Invoke("Check now");
                    window.Until(() => window.Find("Show its logins…") is not null, "It leads nowhere.");
                    window.Invoke("Show its logins…");
                    window.Until(() => shell.Panel is not null, "It leads nowhere.");
                }),
                ("a disk in the recycle bin says where it was, and it leaves the list once it is restored", () =>
                {
                    var manager = SampleManager.Four(isMissing: false).Deleted();
                    using var window = new TestWindow(Window(manager));
                    var shell = (AppShell)window.Window;
                    bool Says(string words) => Parts<System.Windows.Controls.TextBlock>(shell).Any(text => text.IsVisible && Plain(text).Contains(words));
                    window.Until(() => Says("It is in the recycle bin"), "The list does not say where the disk is.");
                    window.Steps.Page("Health");
                    window.Invoke("Look on all drives");
                    window.Until(() => Says(@"D:\Linux\Photos\ext4.vhdx") && Says(@"D:\Machines\Server\server.vhdx"), "The two disks are not named.");
                    window.Invoke("Open the recycle bin");
                    window.Until(() => !Says(@"D:\Linux\Photos\ext4.vhdx") && Says(@"D:\Machines\Server\server.vhdx") && manager.Done.Contains("open the recycle bin"), "It is still called lost.");
                    window.Steps.Page("Linux");
                    window.Until(() => !Says("It is in the recycle bin"), "Work is still missing.");
                }),
                ("the page of a missing disk goes by itself when the disk is back", () =>
                {
                    var manager = SampleManager.Four(isMissing: false).Deleted();
                    using var window = new TestWindow(Window(manager));
                    var shell = (AppShell)window.Window;
                    window.Until(() => window.Find("Find disk") is not null, "The list does not say that a disk is missing.");
                    window.Invoke("Find disk");
                    window.Until(() => shell.Panel is { Title: "Work" } && window.Find("Open the recycle bin") is not null, "Its page did not open.");
                    window.Invoke("Open the recycle bin");
                    window.Until(() => shell.Panel is null && Parts<System.Windows.Controls.TextBlock>(shell).Any(text => text.IsVisible && Plain(text) == "The disk of Work is back, and Work can start again."), "Its page is there still, or nobody says that the disk is back.");
                }),
                ("the page of a missing disk goes too when somebody looked at another page meanwhile", () =>
                {
                    var manager = SampleManager.Four(isMissing: false).Deleted();
                    using var window = new TestWindow(Window(manager));
                    var shell = (AppShell)window.Window;
                    window.Until(() => window.Find("Find disk") is not null, "The list does not say that a disk is missing.");
                    window.Invoke("Find disk");
                    window.Until(() => shell.Panel is { Title: "Work" }, "Its page did not open.");
                    window.Steps.Page("Health");
                    manager.OpenBin();
                    window.Steps.Wait(600).Page("Linux");
                    window.Until(() => window.Find("Find disk") is null, "The list does not know that the disk is back.");
                    window.Until(() => shell.Panel is null, "Its page is there still.");
                }),
                ("the page of a missing disk says that no drive has it only after all of them were searched", () =>
                {
                    var manager = SampleManager.Four();
                    manager.Seeks = row => row;
                    var usual = manager.SeekTakes;
                    var seen = new TaskCompletionSource();
                    manager.SeekTakes = () => seen.Task;
                    using var window = new TestWindow(Window(manager));
                    var shell = (AppShell)window.Window;
                    bool Says(string words) => Parts<System.Windows.Controls.TextBlock>(shell).Any(text => text.IsVisible && Plain(text).Contains(words));
                    window.Until(() => window.Find("Find disk") is not null, "The list does not say that a disk is missing.");
                    window.Invoke("Find disk");
                    window.Until(() => Says("Looking for it on all drives") && !Says("no other drive has it"), "It does not say that it looks.");
                    seen.SetResult();
                    manager.SeekTakes = usual;
                    window.Until(() => Says("no other drive has it") && !Says("Looking for it on all drives"), "It does not say how the search ended.");
                    manager.Seeks = row => row with { Now = RowNow.DiskMoved, Found = new FoundDisk(@"E:\Linux\Work\ext4.vhdx", 42L << 30, Lang.Now, "id", DiskMatch.Same, "Work") };
                    window.Invoke("Find disk");
                    window.Until(() => window.Find("Use it there") is not null && shell.Panel is null, "A disk that came later is not found.");
                }),
                ("a narrow window still says which backup has a problem", () =>
                {
                    using var window = new TestWindow(Window(SampleManager.Four()));
                    window.Until(() => window.Find("More for Shop") is not null, "The list did not come.");
                    window.Window.Width = window.Window.MinWidth;
                    window.Steps.Page("Backups");
                    // A list makes only the rows that are in sight, so the search brings this one there.
                    Parts<SearchField>(window.Window).First(field => field.IsVisible).Text = "Work";
                    window.Until(() => window.Find("More for Work") is not null && window.Find("More for Shop") is null, "The search does not find it.");
                    window.Until(() => Parts<System.Windows.Controls.TextBlock>(window.Window).Any(text => text.IsVisible && Plain(text) == "On drive E:, not connected"), "The backup on the drive that is away looks like every other one.");
                }),
                ("a word stands before a backup of another program is used", () =>
                {
                    using var window = new TestWindow(Window(SampleManager.Four(isMissing: false)));
                    var shell = (AppShell)window.Window;
                    bool Warned() => Parts<System.Windows.Controls.TextBlock>(shell.Panel!).Any(text => text.IsVisible && Plain(text) == "Another program made this");
                    window.Until(() => window.Find("More for Shop") is not null, "The list did not come.");
                    window.Steps.Page("Backups");
                    window.Until(() => window.Find("More for Notes") is not null, "The backups did not come.");
                    window.Invoke("More for Notes");
                    window.Until(() => window.Find("Show this backup") is not null, "The menu did not open.");
                    window.Invoke("Show this backup");
                    window.Until(() => shell.Panel is { Title: "Notes" } && Warned(), "The backup does not say it.");
                    window.Invoke("Bring it back as Linux…");
                    window.Until(() => shell.Panel is { } panel && panel.Title.StartsWith("Bring back Notes") && Warned(), "It is used without a word.");
                }),
                ("whoever removes a Linux makes a backup first, and goes on from its result", () =>
                {
                    var manager = SampleManager.Four(isMissing: false);
                    using var window = new TestWindow(Window(manager));
                    var shell = (AppShell)window.Window;
                    window.Until(() => window.Find("More for Test") is not null, "The list did not come.");
                    window.Invoke("More for Test");
                    window.Until(() => window.Find("Remove…") is not null, "The menu did not open.");
                    window.Invoke("Remove…");
                    window.Until(() => shell.Panel is { Title: "Remove Test?" } && window.Find("Back up now") is not null, "The question offers no backup.");
                    window.Invoke("Back up now");
                    window.Until(() => shell.Panel is { Title: "Backing up Test" }, "No backup is made.");
                    window.Until(() => window.Find("Go on removing Test…") is not null, "The result does not lead back.");
                    window.Invoke("Go on removing Test…");
                    window.Until(() => shell.Panel is { Title: "Remove Test?" }, "The question did not come again.");
                }),
                ("a note on an older backup is seen in the details at once, and the open line stays open", () =>
                {
                    var manager = SampleManager.Four(isMissing: false);
                    using var window = new TestWindow(Window(manager));
                    var shell = (AppShell)window.Window;
                    window.Until(() => window.Find("More for Shop") is not null, "The list did not come.");
                    window.Invoke("More for Shop");
                    window.Until(() => window.Find("Backups and details") is not null, "The menu did not open.");
                    window.Invoke("Backups and details");
                    LineDisclosure[] Lines() => [.. Parts<LineDisclosure>(window.Window).Where(line => line.IsVisible)];
                    window.Until(() => Lines().Length == 3, "The backups did not come.");
                    var open = Lines()[0];
                    Parts<LineButton>(open).First().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    window.Until(() => window.Find("Go back to this…") is not null, "The backup did not unfold.");
                    manager.Tell();
                    window.Wait(TimeSpan.FromMilliseconds(400));
                    Check(Lines()[0] == open && window.Find("Go back to this…") is not null, "A look at the list closed the line that the person had opened.");
                    var older = manager.AllBackups(default).Result.Where(one => one.Linux == "Shop").OrderBy(one => one.Made).First();
                    manager.Describe(older, "Before the holidays");
                    window.Until(() => Lines() is [.., { Detail: "Before the holidays" }], "The details show the old note still: " + string.Join(", ", Lines().Select(line => line.Detail)));
                }),
                ("a single file goes back into the Linux, or to Windows when the person wants it", () =>
                {
                    foreach (bool isWindows in new[] { false, true })
                    {
                        var manager = SampleManager.Four(isMissing: false);
                        using var window = new TestWindow(Window(manager));
                        var shell = (AppShell)window.Window;
                        window.Until(() => window.Find("More for Shop") is not null, "The list did not come.");
                        window.Invoke("More for Shop");
                        window.Until(() => window.Find("Backups and details") is not null, "The menu did not open.");
                        window.Invoke("Backups and details");
                        window.Until(() => Parts<LineDisclosure>(window.Window).Any(line => line.IsVisible), "The backups did not come.");
                        Parts<LineButton>(Parts<LineDisclosure>(window.Window).First(line => line.IsVisible)).First().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                        window.Until(() => window.Find("Get single files…") is not null, "The backup did not unfold.");
                        window.Invoke("Get single files…");
                        window.Until(() => shell.Panel is { Title: "Get single files" } && Parts<System.Windows.Controls.CheckBox>(shell.Panel).Count(box => box.IsVisible) > 2, "The files did not come.");
                        if (isWindows) Parts<System.Windows.Controls.RadioButton>(shell.Panel!).Last(choice => choice.IsVisible).IsChecked = true;
                        window.Toggle("notes.txt");
                        window.Until(() => window.Find("Copy 1 item") is { Enabled: true }, "It can't be copied.");
                        window.Invoke("Copy 1 item");
                        window.Until(() => manager.TakenTo.Length > 0, "Nothing was copied.");
                        Check(isWindows ? manager.TakenTo.StartsWith(@"D:\Downloads\Shop ") : manager.TakenTo.StartsWith("From backup "), "It went to " + manager.TakenTo);
                        string told = "The files are there, in a new folder." + (isWindows ? " 3 have another name now, because Windows doesn't allow theirs or they were there twice. 1 link was left out. It leads to a place that only Linux has." : "");
                        window.Until(() => Parts<System.Windows.Controls.TextBlock>(shell.Panel!).Any(text => text.IsVisible && Plain(text) == told), "The end doesn't say what became of the files.");
                        if (isWindows) continue;
                        window.Until(() => window.Find("Open the folder") is not null, "The end does not lead to the files.");
                        window.Invoke("Open the folder");
                        window.Until(() => manager.Done.Contains("files Shop " + SampleManager.Home + "/" + manager.TakenTo), "Another folder was opened: " + string.Join(", ", manager.Done));
                    }
                }),
                ("no word of the app takes the place of one of JSY Desktop", () =>
                {
                    static IEnumerable<string> Names(System.Reflection.Assembly from, Func<string, bool> is_) => from.GetManifestResourceNames().Where(is_).SelectMany(name =>
                    {
                        using var file = from.GetManifestResourceStream(name)!;
                        using var words = System.Text.Json.JsonDocument.Parse(file);
                        return words.RootElement.EnumerateObject().Select(word => word.Name).ToArray();
                    });
                    string[] theirs = [.. Names(typeof(Lang).Assembly, name => name.StartsWith("Words.") && name.EndsWith(".json"))], ours = [.. Names(typeof(MainWindow).Assembly, name => name.EndsWith("App.json"))];
                    Check(theirs.Length > 100 && ours.Length > 100, $"The words were not found: {theirs.Length} and {ours.Length}.");
                    Equal("", string.Join(", ", ours.Intersect(theirs)), "Names that both have");
                }),
                ("the automatic backup says what is true and is turned on and off", () =>
                {
                    var manager = SampleManager.Four(isMissing: false);
                    using var window = new TestWindow(Window(manager));
                    void Plan()
                    {
                        window.Until(() => Parts<LineButton>(window.Window).Any(line => line.IsVisible && line.Title == "Automatic backup"), "The details did not come.");
                        Parts<LineButton>(window.Window).First(line => line.IsVisible && line.Title == "Automatic backup").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    }
                    window.Until(() => window.Find("More for Test") is not null, "The list did not come.");
                    window.Invoke("More for Test");
                    window.Until(() => window.Find("Backups and details") is not null, "The menu did not open.");
                    window.Invoke("Backups and details");
                    Plan();
                    window.Until(() => window.Find("Turn it on") is not null && window.Find("Turn it off") is null, "It does not say that it is off.");
                    window.Invoke("Turn it on");
                    window.Until(() => manager.PlanOf("Test") is { Keep: 3 } && manager.TellsWhenClosed, "It was not turned on, or nobody hears when it fails.");
                    Plan();
                    window.Until(() => window.Find("Turn it off") is not null, "It does not say that it is on.");
                    window.Invoke("Turn it off");
                    window.Until(() => manager.PlanOf("Test") is null, "It was not turned off.");
                }),
                ("an automatic backup that fails says why, and leads to its settings", () =>
                {
                    var manager = SampleManager.Four(isMissing: false).Late(new Problem(Problem.DriveGone, "", ("folder", @"F:\Linux"))).OnUsb();
                    using var window = new TestWindow(Window(manager));
                    var shell = (AppShell)window.Window;
                    window.Until(() => Parts<Notice>(window.Window).Any(notice => notice.IsVisible && notice.Outcome == Outcome.Warning && notice.Message.Contains("Drive F: isn't connected")), "Nobody is told.");
                    window.Invoke("Change automatic backup…");
                    window.Until(() => shell.Panel is { Title: "Automatic backup of Ubuntu" }, "The settings did not open.");
                    var keep = Parts<NumberField>(shell.Panel!).Single();
                    Check(keep.Help?.StartsWith("Only automatic") == true, "It speaks of removing before anything was changed.");
                    keep.Value = 1;
                    window.Until(() => keep.Help?.StartsWith("The 2 oldest") == true, "It does not say that two are removed.");
                    keep.Value = 5;
                    window.Until(() => keep.Help?.StartsWith("Only automatic") == true, "It says still that some are removed.");
                    window.Invoke("Save");
                    window.Until(() => manager.PlanOf("Ubuntu") is { Keep: 5, Cause: null }, "It was not saved.");
                }),
                ("a failure that another folder does not help leads to a backup now", () =>
                {
                    using var window = new TestWindow(Window(SampleManager.Four(isMissing: false).Late(new Problem(Problem.NoAnswer))));
                    window.Until(() => window.Find("Back up Ubuntu") is not null && window.Find("Change automatic backup…") is null, "It leads somewhere else.");
                }),
                ("an automatic backup that waits for unfinished work says what to do", () =>
                {
                    using var window = new TestWindow(Window(SampleManager.Four(isMissing: false).Late(new Problem(Problem.TargetBusy, "", ("name", "Ubuntu"), ("waits", "yes")))));
                    window.Until(() => Parts<System.Windows.Controls.TextBlock>(window.Window).Any(text => text.IsVisible && Plain(text) == "Next: after the unfinished work"), "The list doesn't say it.");
                    window.Until(() => Parts<Notice>(window.Window).Any(notice => notice.IsVisible && notice.Message.Contains("Press Continue above the list of the page Linux")), "Nobody hears what to do.");
                }),
                ("settings and help open", () =>
                {
                    using var window = new TestWindow(Window(SampleManager.Four()));
                    var shell = (AppShell)window.Window;
                    window.Until(() => window.Find("Find disk") is not null, "The list did not come.");
                    window.Invoke("Settings");
                    window.Until(() => shell.Panel is { Title: "Settings" }, "The settings did not open.");
                    window.Invoke("Help");
                    window.Until(() => shell.Panel is { Title: not "Settings" }, "The help did not open.");
                }),
                ("the screen follows its settings, and Reset puts them back", () =>
                {
                    using var window = new TestWindow(Window(SampleManager.Four(isMissing: false)));
                    var shell = (AppShell)window.Window;
                    window.Until(() => window.Find("Settings") is not null, "The list did not come.");
                    window.Invoke("Settings");
                    window.Until(() => shell.Panel is { Title: "Settings" }, "The settings did not open.");
                    T Of<T>(string title) => (T)(object)Parts<SettingLine>(shell.Panel!).Single(line => line.Title == title).Control;
                    void Choose(string title, string value)
                    {
                        var choice = Of<System.Windows.Controls.ComboBox>(title);
                        choice.IsDropDownOpen = true;
                        window.Wait(TimeSpan.FromMilliseconds(100));
                        int at = Enumerable.Range(0, choice.Items.Count).First(place => choice.ItemContainerGenerator.ContainerFromIndex(place) is System.Windows.Controls.ComboBoxItem item && (item.Content?.ToString() == value || Parts<System.Windows.Controls.TextBlock>(item).Any(text => Plain(text) == value)));
                        choice.SelectedIndex = at;
                        choice.IsDropDownOpen = false;
                    }
                    bool rows = started.Compact;
                    try
                    {
                        Choose("Look", "Dark");
                        window.Until(() => started.Look == Appearance.Dark, "The look did not change.");
                        Choose("Text size", "125 %");
                        window.Until(() => started.TextSize == 1.25, "The text did not become larger.");
                        Of<System.Windows.Controls.CheckBox>("Compact").IsChecked = !rows;
                        window.Until(() => started.Compact == !rows, "The rows did not change.");
                        window.Invoke("Reset");
                        window.Until(() => started.Look == started.Options.Look && started.TextSize == 0 && started.Compact == started.Options.Compact, $"Not everything went back: {started.Look}, {started.TextSize}, {started.Compact}.");
                        window.Until(() => window.Find("About") is not null, "Nothing says which version this is.");
                        window.Invoke("About");
                        window.Until(() => shell.Panel is { Title: "About" } && Parts<System.Windows.Controls.TextBlock>(shell.Panel).Any(text => text.IsVisible && text.Text.Contains(started.Options.Version)), "The version does not stand there.");
                    }
                    finally { (started.Look, started.TextSize, started.Compact) = (started.Options.Look, 0, started.Options.Compact); }
                }),
                ("the switch that keeps Linux running shows what counts, and says when a file is not of this app", () =>
                {
                    var manager = SampleManager.Four(isMissing: false);
                    manager.Keeps = null;
                    using var window = new TestWindow(Window(manager));
                    var shell = (AppShell)window.Window;
                    window.Until(() => window.Find("Settings") is not null, "The list did not come.");
                    window.Invoke("Settings");
                    SettingLine Line() => Parts<SettingLine>(shell.Panel!).Single(line => line.Title == "Keep Linux running when nobody uses it");
                    System.Windows.Controls.CheckBox Switch() => (System.Windows.Controls.CheckBox)Line().Control;
                    window.Until(() => shell.Panel is { Title: "Settings" } && Line().IsByHand, "It does not say that somebody set it by hand.");
                    Switch().IsChecked = true;
                    window.Until(() => manager.Keeps == true && !Line().IsByHand, "It was not turned on.");
                    manager.Refuses = new Problem(Problem.SettingsForeign, "", ("file", SampleManager.Profile + @"\.wslconfig"));
                    Switch().IsChecked = false;
                    window.Until(() => Parts<System.Windows.Controls.TextBlock>(Line()).Any(text => text.Text.Contains("The file .wslconfig is a link")), "It does not say why it can't.");
                    Check(manager.Keeps == true && Switch().IsChecked == true, "The switch did not go back.");
                }),
                ("the list says which Linux is the default, and a new one takes its place only with a tick", () =>
                {
                    var manager = SampleManager.Four(isMissing: false);
                    using var window = new TestWindow(Window(manager));
                    var shell = (AppShell)window.Window;
                    string First() => string.Join(", ", Parts<RecordTitle>(window.Window).Where(title => title.Mark == "Default").Select(title => title.Title));
                    void New(bool isFirst)
                    {
                        window.Invoke("Install Linux…");
                        window.Until(() => window.Find("Install Ubuntu") is not null, "The form did not come.");
                        var tick = Parts<System.Windows.Controls.CheckBox>(shell.Panel!).Last(box => box.IsVisible);
                        Check(tick.IsChecked == false, "It is chosen without a yes.");
                        tick.IsChecked = isFirst;
                        window.Invoke("Install Ubuntu");
                    }
                    window.Until(() => First() == "Shop", "The list does not say it: " + First());
                    window.Invoke("More for Test");
                    window.Until(() => window.Find("Make it the default") is not null, "The menu does not offer it.");
                    window.Invoke("Make it the default");
                    window.Until(() => First() == "Test", "Another one is the default: " + First());
                    window.Until(() => window.Find("Undo") is not null, "Nobody offers to take it back.");
                    window.Invoke("Undo");
                    window.Until(() => First() == "Shop", "Undo did not take it back: " + First());
                    New(isFirst: true);
                    window.Until(() => window.Find("Stop installing") is not null, "It does not say that it installs.");
                    Check(shell.Panel is null, "The form is there still, beside its own work.");
                    window.Steps.Page("Backups");
                    window.Until(() => window.Find("Search all drives") is not null, "The backups wait for the new Linux.");
                    window.Steps.Page("Linux");
                    window.Until(() => window.Find("Show the list") is not null, "It does not say that it is ready.");
                    window.Invoke("Show the list");
                    window.Until(() => First().StartsWith("Ubuntu") && First() != "Ubuntu", "The new one is not the default: " + First());
                }),
                ("a form keeps what was typed while the PC changes", () =>
                {
                    var manager = SampleManager.Empty();
                    using var window = new TestWindow(Window(manager));
                    window.Until(() => window.Find("Install Ubuntu") is not null, "The form did not come.");
                    var name = Parts<System.Windows.Controls.TextBox>(window.Window).First(box => box.IsVisible);
                    name.Text = "alex";
                    manager.Tell();
                    window.Wait(TimeSpan.FromMilliseconds(400));
                    Equal("alex", Parts<System.Windows.Controls.TextBox>(window.Window).First(box => box.IsVisible).Text, "The name was lost");
                })]);
            return failed + Reached.Report(arguments);
        }
        finally { try { place.Delete(true); } catch (IOException) { } }
    }

    /// <summary>The filled button that says what comes next, or the red one in its place. Behind an open panel the library draws it as a usual one.</summary>
    private static bool IsMain(System.Windows.Controls.Button button) => Theme.GetIsFilled(button);

    /// <summary>The words as a person reads them. A path has places where it may break, and a number stays with its unit. Nobody sees either.</summary>
    private static string Plain(System.Windows.Controls.TextBlock text) => text.Text.Replace("\u200b", "").Replace("\ufeff", "").Replace('\u00a0', ' ');
}

/// <summary>The way to each screen, by pressing what a person would press.</summary>
internal static partial class Screens
{
    /// <summary>All of them, or only those that were corrected: their names stand in ONLY_SCREENS, with commas.</summary>
    public static IEnumerable<(string Name, Func<SampleManager> Manager, Action<Screen> Open)> Wanted
    {
        get
        {
            string[] only = (Environment.GetEnvironmentVariable("ONLY_SCREENS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (only.Except(All.Select(screen => screen.Name)).ToArray() is { Length: > 0 } unknown) throw new ArgumentException("No such screen: " + string.Join(", ", unknown));
            return only.Length == 0 ? All : All.Where(screen => only.Contains(screen.Name));
        }
    }

    public static readonly (string Name, Func<SampleManager> Manager, Action<Screen> Open)[] All =
    [
        .. SshOnes,
        ("New", SampleManager.Empty, screen => screen.Wait(300)),
        ("NewLooks", () => With(SampleManager.Empty(), manager => manager.AnswersLater.Add("Others")), screen => screen.Wait(700)),
        ("Installing", () => With(SampleManager.Empty(), manager => manager.Hold = ("download", 0.54)), screen => screen.Wait(300).Press(Say("Install Ubuntu")).Came()),
        ("InstallStopped", () => SampleManager.Empty().CutOff(), screen => screen.Wait(400)),
        ("GiveUp", () => SampleManager.Empty().CutOff(), screen => screen.Wait(400).Press(Say("Remove the unfinished Ubuntu…")).Wait(300)),
        ("InstallDone", () => SampleManager.Empty().CutOff(), screen => screen.Wait(400).Press(Say("Continue")).Came()),
        ("List", () => SampleManager.Four(), screen => screen.Wait(300)),
        ("ListCalm", () => SampleManager.Four(isMissing: false), screen => screen.Wait(300)),
        ("Missing", () => SampleManager.Four(), screen => screen.Wait(300).Press(Say("Find disk")).Wait(200)),
        ("Details", () => SampleManager.Four(), screen => Details(screen, "Shop")),
        ("OneBackup", () => SampleManager.Four(), Unfolded),
        ("GoBack", () => SampleManager.Four(), screen => Backup(screen).Press(Say("Go back to this…")).Wait(300)),
        ("Names", () => SampleManager.Four(), screen => More(screen, "Shop").Item(Say("Leftover folders…")).Wait(300)),
        ("NamesTicked", () => SampleManager.Four(), screen => More(screen, "Shop").Item(Say("Leftover folders…")).Wait(300).Press("/projects2").Wait(100)),

        ("NewFound", () => SampleManager.Empty().WithFound(), screen => screen.Wait(500)),
        ("NewBlocked", () => With(SampleManager.Empty(), manager => manager.Blocked = "virtualization"), screen => screen.Wait(400)),
        ("Install", () => SampleManager.Four(isMissing: false), screen => screen.Wait(300).Press(Say("Install Linux…")).Wait(300)),
        ("InstallDefault", () => SampleManager.Four(isMissing: false), screen => { screen.Wait(300).Press(Say("Install Linux…")).Wait(300); screen.All<System.Windows.Controls.CheckBox>().Last().IsChecked = true; screen.Wait(100); }),
        ("InstallRestart", () => With(SampleManager.Empty(), manager => manager.Fails = ("wsl", new Problem(Problem.RestartNeeded))), screen => screen.Wait(300).Press(Say("Install Ubuntu")).Wait(700)),
        ("Password", SampleManager.Empty, screen => screen.Wait(300).Press(Say("Ask for a password before changes to the system")).Press(Say("Install Ubuntu")).Came()),
        ("Tools", () => With(SampleManager.Four(isMissing: false), manager => manager.Comes14 = true), screen => More(screen, "Test").Item(Say("Developer tools…")).Wait(300)),
        ("ToolsWait", () => With(SampleManager.Four(isMissing: false), manager => manager.AnswersLater.Add("Tools")), screen => More(screen, "Test").Item(Say("Developer tools…")).Wait(700)),
        ("ToolsSilent", () => With(SampleManager.Four(isMissing: false), manager => manager.AnswersLater.Add("Tools")), screen =>
        {
            More(screen, "Test").Item(Say("Developer tools…")).Wait(700);
            SampleManager.Shown!.Asked[^1].Fail(new Problem(Problem.NoAnswer, "wsl.exe: no answer after 180 s", ("seconds", "180")));
            screen.Wait(300);
        }),
        ("ListFailed", () => With(SampleManager.Four(), manager => manager.LookFails = new Problem(Problem.NoAnswer, "wsl.exe --list --verbose: no end after 120 s", ("seconds", "120"))), screen => screen.Wait(400)),
        // With the notice above the list this long menu would end below the picture.
        ("More", () => SampleManager.Four(isMissing: false), screen => More(screen.Wait(300).Press(Say("Leave it")).Wait(300), "Shop")),
        ("InUse", () => SampleManager.Four(isMissing: false), screen => Save(screen, "Shop").Wait(300)),
        ("BackingUp", () => With(SampleManager.Four(isMissing: false), manager => manager.Hold = ("save", 0.6)), screen => Save(screen, "Ubuntu").Came()),
        ("BackupPlan", () => SampleManager.Four(isMissing: false), screen => Leads(Details(screen, "Test"), "Automatic backup")),
        ("BackupLate", () => SampleManager.Four(isMissing: false).Late(new Problem(Problem.DriveGone, "", ("folder", @"F:\Linux"))).OnUsb(), screen => screen.Wait(300).Press(Say("Change automatic backup…")).Wait(300)),
        ("BackupFailed", () => With(SampleManager.Four(isMissing: false).OnUsb(), manager => manager.Fails = ("save", new Problem(Problem.DriveGone, "", ("folder", @"F:\Linux")))), screen => Save(screen, "Ubuntu").Came()),
        ("GoingBack", () => With(SampleManager.Four(), manager => { manager.Hold = ("save", 0.5); manager.Running.Clear(); }), screen => Backup(screen).Press(Say("Go back to this…")).Wait(300).Press(Say("Go back")).Came()),
        ("WentBack", () => With(SampleManager.Four(), manager => manager.Running.Clear()), screen => Backup(screen).Press(Say("Go back to this…")).Wait(300).Press(Say("Go back")).Came()),
        ("GoBackFailed", () => With(SampleManager.Four(), manager => { manager.Fails = ("create", new Problem(Problem.NoSpace, "", ("folder", @"C:\Linux"), ("free", (9L << 30).ToString()), ("needed", (14L << 30).ToString()))); manager.Running.Clear(); }), screen => Backup(screen).Press(Say("Go back to this…")).Wait(300).Press(Say("Go back")).Came()),
        ("BackupDamaged", () => With(SampleManager.Four(), manager => { manager.Fails = ("check", new Problem(Problem.BackupDamaged, "", ("file", @"D:\Linux\Shop-20261221-180500.tar.gz"))); manager.Running.Clear(); }), screen => Backup(screen).Press(Say("Go back to this…")).Wait(300).Press(Say("Go back")).Came()),
        ("Files", () => SampleManager.Four(), screen => Backup(screen).Press(Say("Get single files…")).Wait(600)),
        ("Beside", () => SampleManager.Four(), screen => Backup(screen).Press(Say("Open as a second Linux…")).Wait(300)),
        ("MissingFound", () => SampleManager.Four().Moved(), screen => screen.Wait(400)),
        ("SavingItself", () => SampleManager.Four(isMissing: false).Saving(), screen => Details(screen, "Shop").Wait(300)),
        ("Cause", () => SampleManager.Four(isMissing: false).Broken(), screen => screen.Wait(300).Press(Say("Show why")).Wait(200).Press(Say("Show what Linux says")).Wait(200)),
        ("RoomAsk", () => SampleManager.Four(), screen => Leads(Details(screen, "Shop"), "Make it smaller…").Press(Lang.Say("room.go", Lang.Size(7L << 30))).Wait(400)),
        ("Room", () => SampleManager.Four(), screen => Leads(Details(screen, "Shop"), "Make it smaller…")),
        ("Move", () => SampleManager.Four(isMissing: false), screen => More(screen, "Test").Item(Say("Move to another drive…")).Wait(300)),
        ("Moving", () => With(SampleManager.Four(isMissing: false), manager => manager.Hold = ("copy", 0.6)), screen => More(screen, "Test").Item(Say("Move to another drive…")).Wait(300).Press(Say("Move to D:")).Came()),
        ("Copy", () => SampleManager.Four(isMissing: false), screen => More(screen, "Shop").Item(Say("Make a copy…")).Wait(300)),
        ("Updates", () => SampleManager.Four(), screen => Leads(Details(screen, "Shop"), "Update its programs…")),
        ("Access", () => SampleManager.Four(), screen => Leads(Leads(Details(screen, "Shop"), "Who can open it"), "maria@laptop")),
        ("Remove", () => SampleManager.Four(isMissing: false), screen => More(screen, "Shop").Item(Say("Remove…")).Wait(300)),
        ("RemoveName", () => SampleManager.Four(isMissing: false), screen => More(screen, "Test").Item(Say("Remove…")).Wait(300).Press(Say("Go on")).Wait(300)),
        ("RemoveFiles", () => With(SampleManager.Four(isMissing: false), manager => manager.Fails = ("look", new Problem(Problem.OtherFiles, "", ("folder", @"C:\Linux\Test"), ("files", "holiday.jpg\nold-notes.docx"), ("count", "2")))), screen =>
            Typed(More(screen, "Test").Item(Say("Remove…")).Wait(300).Press(Say("Go on")).Wait(300), "Test").Press(Say("Remove Test")).Wait(900)),
        ("TakeOff", () => SampleManager.Four(), screen => Leads(screen.Wait(300).Press(Say("Find disk")).Wait(200), "Take Work off the list…")),
        ("Add", () => SampleManager.Four(isMissing: false).WithOthers(), screen => Leads(screen.Wait(300).Press(Say("Add existing…")).Wait(400), "Office")),
        ("Backups", () => SampleManager.Four(), screen => Every(screen)),
        ("BackupsNone", SampleManager.Empty().Someone, screen => Every(screen)),
        ("BackupsFound", () => SampleManager.Four(), screen => Every(screen).Press(Say("Search all drives")).Wait(300)),
        ("BackupPage", () => SampleManager.Four(), screen => One(screen, "Shop", 1)),
        ("BackupForeign", () => SampleManager.Four(), screen => One(screen, "Ubuntu", 1)),
        ("BackupNoSum", () => SampleManager.Four().WithoutSum(), screen => One(screen, "Test")),
        ("BackupGone", () => SampleManager.Four(), screen => One(screen, "Notes")),
        ("BackupAgain", () => SampleManager.Four(), screen => Leads(One(screen, "Notes"), "Bring it back as Linux…")),
        ("BackupBad", () => SampleManager.Four(), screen => One(screen, "Old")),
        ("BackupAway", () => SampleManager.Four(), screen => One(screen, "Work", 1)),
        ("BackupMenu", () => SampleManager.Four(), screen => MenuOf(screen, "Shop")),
        ("BackupChecking", () => With(SampleManager.Four(), manager => manager.Hold = ("read", 0.6)), screen => MenuOf(screen, "Blog").Item(Say("Check it now")).Came()),
        ("BackupChecked", () => SampleManager.Four(), screen => MenuOf(screen, "Blog").Item(Say("Check it now")).Came()),
        ("BackupCheckBad", () => With(SampleManager.Four(), manager => manager.Fails = ("read", new Problem(Problem.BackupDamaged))), screen => MenuOf(screen, "Blog").Item(Say("Check it now")).Came()),
        ("BackupCheckCut", () => SampleManager.Four(isMissing: false).CheckCut(), screen => screen.Wait(400)),
        ("BackupNote", () => SampleManager.Four(), screen => MenuOf(screen, "Shop").Item(Say("Change the note…")).Wait(300)),
        ("BackupSave", () => SampleManager.Four(), screen => MenuOf(screen, "Shop").Item(Say("Save to another folder…")).Wait(300)),
        ("BackupRemove", () => SampleManager.Four(), screen => MenuOf(screen, "Shop").Item(Say("Remove this backup…")).Wait(300)),
        ("BackupRemoveLast", () => SampleManager.Four(), screen => MenuOf(screen, "Blog").Item(Say("Remove this backup…")).Wait(300)),
        ("BackupWithNote", () => SampleManager.Four(isMissing: false), screen => More(screen, "Test").Item(Say("Back up with a note…")).Wait(300)),
        ("AddForeign", () => SampleManager.Four(isMissing: false).WithForeign(), screen => Leads(screen.Wait(300).Press(Say("Add existing…")).Wait(400), "Office")),
        ("HealthNever", () => SampleManager.Four(isMissing: false), screen => Health(screen)),
        ("HealthNow", () => With(SampleManager.Four(isMissing: false), manager => manager.Hold = ("starts", 0)), screen => Health(screen).Press(Say("Check now")).Came()),
        ("HealthGood", () => SampleManager.Four(isMissing: false).CheckedOn(Lang.Now.AddHours(-1)), screen => Health(screen)),
        ("HealthOld", () => SampleManager.Four(isMissing: false).CheckedOn(Lang.Now.AddDays(-9)), screen => Health(screen)),
        ("HealthDisk", () => SampleManager.Four(), screen => Health(screen).Press(Say("Check now")).Came()),
        ("HealthMany", () => With(SampleManager.Four(isMissing: false), manager =>
        {
            manager.Ill["space"] = new Problem(Problem.NoSpace, "", ("folder", @"C:\Linux"), ("free", "900000000"), ("needed", "2000000000"));
            manager.Ill["login"] = new Problem(Problem.LinuxFailed, "", ("name", "Shop"), ("user", "root"), ("gone", "1000"));
            manager.Ill["internet"] = new Problem(Problem.NoInternet, "", ("name", "Shop"), ("why", "names"));
        }), screen => Health(screen).Press(Say("Check now")).Wait(3500)),
        ("HealthNoStart", () => With(SampleManager.Four(isMissing: false), manager => manager.Ill["starts"] = new Problem(Problem.LinuxFailed, "<3>WSL (12 - ) ERROR: CreateProcessCommon:735: execvpe(/bin/sh) failed: No such file or directory")),
            screen => Health(screen).Press(Say("Check now")).Wait(3500)),
        ("HealthOldWsl", () => With(SampleManager.Four(isMissing: false), manager => manager.Ill["wsl"] = new Problem(Problem.OldWsl, "", ("version", "3.0.4"), ("needed", "3.0.5"))), screen => Health(screen).Press(Say("Check now")).Came()),
        ("HealthLost", () => SampleManager.Four(isMissing: false), screen => Health(screen).Press(Say("Look on all drives")).Came().To(Say("Disks that can't be used as they are"))),
        ("HealthLostNone", () => With(SampleManager.Four(isMissing: false), manager => manager.Lost.Clear()), screen => Health(screen).Press(Say("Look on all drives")).Came().To(Say("Disks that can't be used as they are"))),
        ("DiskInBin", () => SampleManager.Four(isMissing: false).Deleted(), screen => screen.Wait(300).Press(Say("Find disk")).Wait(300)),
        ("Settings", () => SampleManager.Four(isMissing: false), screen => screen.Wait(300).Press(Say("Settings")).Wait(300)),
        ("Help", () => SampleManager.Four(isMissing: false), screen => screen.Wait(300).Press(Say("Help")).Wait(400)),
        ("Windows", () => SampleManager.Four(isMissing: false), screen => screen.Wait(300).Press(Say("Settings")).Wait(300).Press(Say("Updates…")).Wait(400)),
        ("Report", () => SampleManager.Four(isMissing: false), screen => screen.Wait(300).Press(Say("Settings")).Wait(300).Press(Say("Make the file…")).Wait(400)),
        ("SettingsApp", () => SampleManager.Four(isMissing: false), screen => screen.Wait(300).Press(Say("Settings")).Wait(300).Press(Say("Look now")).Wait(300).End()),

        // Screens that came after the first ones: settings, WSL itself, and trying a backup.
        ("SettingsMore", () => With(SampleManager.Four(isMissing: false), manager => manager.HasPowerShell = false), screen => screen.Wait(300).Press(Say("Settings")).Wait(300).Lower(Say("SSH"))),
        ("WslSettings", () => SampleManager.Four(isMissing: false), screen => screen.Wait(300).Press(Say("Settings")).Wait(300).Press(Say("Change…")).Wait(400)),
        ("WslSettingsNew", () => With(SampleManager.Four(isMissing: false), manager => manager.Config = new(SampleManager.Profile + @"\.wslconfig", false, null, null, null, "nat", 32, 16, "")), screen => screen.Wait(300).Press(Say("Settings")).Wait(300).Press(Say("Change…")).Wait(400)),
        ("LinuxSettings", () => SampleManager.Four(isMissing: false), screen => Leads(Details(screen, "Shop"), "Settings of this Linux…")),
        ("AccessLogins", () => SampleManager.Four(), screen => Leads(Leads(Details(screen, "Shop"), "Who can open it"), "deploy")),
        ("LoginAdd", () => SampleManager.Four(), screen => Leads(Leads(Details(screen, "Shop"), "Who can open it"), "Add a login…")),
        ("LoginRemove", () => SampleManager.Four(), screen => Leads(Leads(Details(screen, "Shop"), "Who can open it"), "deploy").Press(Say("Remove this login…")).Wait(300)),
        ("Rename", () => SampleManager.Four(isMissing: false), screen => More(screen, "Shop").Item(Say("Rename…")).Wait(300)),
        ("OpenIn", () => SampleManager.Four(isMissing: false), screen => More(screen, "Shop").Item(Say("Open in a folder…")).Wait(300)),
        ("WslVersions", () => With(SampleManager.Four(isMissing: false), manager => manager.Parts = ("3.0.5", "3.0.6")), screen => Leads(screen.Wait(300).Press(Say("Settings")).Wait(300).Press(Say("Updates…")).Wait(400), "Choose another version…")),
        ("WindowsNeeds", () => With(SampleManager.Four(isMissing: false), manager => manager.Parts = ("3.0.5", "3.0.6")), screen => Leads(screen.Wait(300).Press(Say("Settings")).Wait(300).Press(Say("Updates…")).Wait(400), "What Windows needs for Linux…")),
        ("BackupKinds", () => SampleManager.Four(isMissing: false), screen => More(screen, "Test").Item(Say("Back up with a note…")).Wait(300)),
        ("BackupTry", () => SampleManager.Four(), screen => Leads(One(screen, "Shop", 1), "Try it without risk…")),
        ("BackupTried", () => SampleManager.Four(), screen => Leads(One(screen, "Shop", 1), "Try it without risk…").Press(Say("Try it")).Came()),
        ("CopyBusy", () => With(SampleManager.Four(isMissing: false).WithOthers(), manager => manager.Busy = @"D:\Old PC\Office\ext4.vhdx"), screen => Leads(screen.Wait(300).Press(Say("Add existing…")).Wait(400), "Office").Press(Say("Bring in a copy")).Wait(400)),
        ("RemoveWithDisk", () => With(SampleManager.Four(isMissing: false), manager => manager.OfDiskManager.Add(new("Projects", @"D:\Disks\projects.vhdx"))), screen => More(screen, "Shop").Item(Say("Remove…")).Wait(300)),
        ("ListRunning", () => SampleManager.Four(isMissing: false), screen => screen.Wait(300).Press(Lang.Say("which.runs") + ", 2").Wait(300)),
        ("NewerApp", () => With(SampleManager.Four(isMissing: false), manager => manager.LooksForNewer = true), screen => screen.Wait(500)),
        ("SshFromManager", () => With(Calm(), manager => manager.SshOf("Shop").Now = manager.SshOf("Shop").Now with { Servers = [.. manager.SshOf("Shop").Now.Servers, new("nas", "192.0.2.60", "maria", 22, "camera", "", false, IsManagers: true)] }), screen => Keys(screen).To(Say("Servers"))),
        ("HelpMore", () => SampleManager.Four(isMissing: false), screen => screen.Wait(300).Press(Say("Help")).Wait(400).Press(Lang.Say("help.all")).Wait(300)),
        ("AllMenu", () => SampleManager.Four(isMissing: false), screen => Everything(screen)),
        ("OldKind", () => SampleManager.Four(isMissing: false).Broken(new Problem(Problem.FirstGeneration)), screen => screen.Wait(300).Press(Say("Convert…")).Wait(200)),
        ("DefaultChanged", () => SampleManager.Four(isMissing: false), screen => More(screen, "Test").Item(Say("Make it the default")).Wait(500)),
        ("Leaving", () => With(SampleManager.Four(isMissing: false), manager => manager.Hold = ("save", 0.6)), screen => { Save(screen, "Ubuntu").Came(); screen.Window.Close(); screen.Wait(300); }),
        ("ShutDown", () => SampleManager.Four(isMissing: false), screen => Everything(screen).Item(Say("Shut down everything…")).Wait(300)),
        ("Repair", () => SampleManager.Four(isMissing: false), screen => Leads(Everything(screen).Item(Say("WSL version and repair…")).Wait(400), "Repair it…")),
        ("Repaired", () => With(SampleManager.Four(isMissing: false), manager => manager.RepairWaits = true), screen => Leads(Everything(screen).Item(Say("WSL version and repair…")).Wait(400), "Repair it…").Press(Say("Close all and repair")).Came()),
        ("HealthGone", () => With(SampleManager.Four(isMissing: false), manager => manager.Ill["wsl"] = new Problem(Problem.NoWsl)), screen => Health(screen).Press(Say("Check now")).Came()),
        ("HealthNetwork", () => With(SampleManager.Four(isMissing: false), manager => manager.Ill["network"] = new Problem(Problem.SubstituteNetwork, "", ("name", "Shop"), ("mode", "consomme"))), screen => Health(screen).Press(Say("Check now")).Came().End()),
        ("HealthNetworkRepair", () => With(SampleManager.Four(isMissing: false), manager => manager.Ill["network"] = new Problem(Problem.SubstituteNetwork, "", ("name", "Shop"), ("mode", "consomme"))), screen => Health(screen).Press(Say("Check now")).Came().Press(Say("Repair the network…")).Wait(300)),
        ("Facts", () => SampleManager.Four(), screen => Details(screen, "Shop").Press(Say("Show disk, version and folders")).End()),
        ("AccessRules", () => SampleManager.Four(), screen => Leads(Leads(Details(screen, "Shop"), "Who can open it"), "maria, the usual one").Press(Lang.Count("access.rules.show", 3)).Wait(200)),
        ("UpdatesEach", () => SampleManager.Four(), screen => Leads(Details(screen, "Shop"), "Update its programs…").Press(Lang.Count("updates.show", 31)).Wait(300)),
        ("Refused", () => With(SampleManager.Four(isMissing: false), manager => manager.Fails = ("save", new Problem(Problem.AccessRefused, "", ("folder", @"D:\Linux")))), screen => Save(screen, "Test").Came()),
        ("Rebuild", () => SampleManager.Four(isMissing: false), screen => More(screen, "Shop").Item(Say("Start afresh with your files…")).Wait(500)),
        ("RebuildFiles", () => SampleManager.Four(isMissing: false), screen => { More(screen, "Shop").Item(Say("Start afresh with your files…")).Wait(500); screen.All<Summary>().Last().IsOpen = true; screen.Wait(300); }),
        ("Rebuilding", () => With(SampleManager.Four(isMissing: false), manager => { manager.Hold = ("bring", 0.5); manager.Running.Clear(); }), screen => More(screen, "Shop").Item(Say("Start afresh with your files…")).Wait(500).Press(Say("Make the new Linux")).Came()),
        ("Rebuilt", () => With(SampleManager.Four(isMissing: false), manager => manager.Running.Clear()), screen => More(screen, "Shop").Item(Say("Start afresh with your files…")).Wait(500).Press(Say("Make the new Linux")).Came()),
        ("ToolsMore", () => SampleManager.Four(isMissing: false), screen => Leads(Developer(screen), "More tools…")),
        ("ToolsVersion", () => SampleManager.Four(isMissing: false), screen => Leads(Developer(screen), "More tools…").Press(Lang.Say("tool.change.of", "TypeScript")).Wait(300)),
        ("ToolsSetup", () => SampleManager.Four(isMissing: false), screen => Leads(Developer(screen), "Complete setup…")),
        ("ToolsSetupChecked", () => SampleManager.Four(isMissing: false), screen => Leads(Developer(screen), "Complete setup…").Press(Say("Only check")).Wait(400)),
        ("ToolsSetupDone", () => SampleManager.Four(isMissing: false), screen => Leads(Developer(screen), "Complete setup…").Press(Say("Set it up")).Came()),
        ("ToolsPrograms", () => SampleManager.Four(isMissing: false), screen => Leads(Developer(screen), "Installed programs")),
        ("ToolsGit", () => SampleManager.Four(isMissing: false), screen => Leads(Developer(screen), "Your name in Git…")),
        ("ToolsGitHub", () => SampleManager.Four(isMissing: false), screen => Leads(Developer(screen), "Sign in to GitHub…")),
        ("ToolsGitHubIn", () => With(SampleManager.Four(isMissing: false), manager => manager.Account = "maria-pop"), screen => Leads(Developer(screen), "Sign in to GitHub…")),
        ("ToolsGitHubMissing", () => With(SampleManager.Four(isMissing: false), manager => manager.Account = null), screen => Leads(Developer(screen), "Sign in to GitHub…")),
        ("ToolsCodex", () => SampleManager.Four(isMissing: false), screen => Leads(Developer(screen), "Try Codex…")),
        ("ToolsCodexWrong", () => With(SampleManager.Four(isMissing: false), manager => manager.Codex = new("codex doctor: not signed in", "codex-cli 0.151.0\ncodex doctor: not signed in")), screen => Leads(Developer(screen), "Try Codex…")),
        ("ToolsBrowsers", () => With(SampleManager.Four(isMissing: false), manager => manager.Web.RemoveAt(0)), screen => Leads(Developer(screen), "Browser tests…")),
        ("ToolsAndroid", () => SampleManager.Four(isMissing: false), screen => Leads(Developer(screen), "Android apps…")),
        ("ToolsAndroidThere", () => With(SampleManager.Four(isMissing: false), manager => manager.Sdk = new(true, SampleManager.Home + "/Android/Sdk", "36", "36.1.0")), screen => Leads(Developer(screen), "Android apps…"))
    ];

    private static Screen Developer(Screen screen) => More(screen, "Test").Item(Say("Developer tools…")).Wait(400);

    /// <summary>The menu beside the button that installs, which is for all of them.</summary>
    private static Screen Everything(Screen screen)
    {
        screen.Wait(300).All<MenuButton>().First(menu => System.Windows.Automation.AutomationProperties.GetName(menu) == Lang.Say("app.more")).Open();
        return screen.Wait(250);
    }

    private static string Say(string english) => Spoken.Say(english);

    /// <summary>The menu of a Linux, by its name. Its place in the list depends on what is wrong today.</summary>
    /// <summary>Wait for the event and not for a length of time: the invented work has ended, or stands at the step that is to be shown. On a busy PC a fixed time shows the wrong moment.</summary>
    /// <summary>To this heading when the page is longer than the window.</summary>
    private static Screen Lower(this Screen screen, string heading) { try { return screen.To(heading); } catch (InvalidOperationException) { return screen; } }

    private static Screen Came(this Screen screen)
    {
        for (long begun = Environment.TickCount64; !SampleManager.Shown!.Stands;)
        {
            Check(Environment.TickCount64 - begun < 25_000, "The work that the picture shows does not come to its end.");
            screen.Wait(50);
        }
        return screen.Wait(500);
    }

    private static Screen More(Screen screen, string name)
    {
        string[] rows = [.. screen.Wait(300).All<MenuButton>().Select(System.Windows.Automation.AutomationProperties.GetName).Where(said => said.StartsWith(Lang.Say("row.more", "")))];
        return screen.Menu(Array.IndexOf(rows, Lang.Say("row.more", name)));
    }

    /// <summary>The sign in the row that backs it up.</summary>
    private static Screen Save(Screen screen, string name)
    {
        screen.Wait(300).All<System.Windows.Controls.Button>().First(button => button.IsVisible && System.Windows.Automation.AutomationProperties.GetName(button).StartsWith(Lang.Say("do.backup.row", name)))
            .RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        return screen;
    }

    private static Screen Health(Screen screen) => screen.Wait(300).Page(Say("Health")).Wait(200);
    private static Screen Every(Screen screen) => screen.Wait(300).Page(Say("Backups")).Wait(200);

    /// <summary>The menu of a backup, by its Linux. The newest stands first.</summary>
    private static Screen MenuOf(Screen screen, string name, int place = 0)
    {
        Every(screen);
        // A row that lies below the edge does not exist yet, so an old one is looked for by its name.
        string[] Rows() => [.. screen.All<MenuButton>().Select(System.Windows.Automation.AutomationProperties.GetName).Where(said => said.StartsWith(Lang.Say("row.more", "")))];
        string[] rows = Rows();
        if (rows.Count(said => said == Lang.Say("row.more", name)) <= place)
        {
            screen.All<SearchField>().First().Text = name;
            screen.Wait(200);
            rows = Rows();
        }
        return screen.Menu(Enumerable.Range(0, rows.Length).Where(row => rows[row] == Lang.Say("row.more", name)).ElementAt(place));
    }
    private static Screen One(Screen screen, string name, int place = 0) => MenuOf(screen, name, place).Item(Say("Show this backup")).Wait(300);

    /// <summary>From the menu, because the arrow keys in the list open no panel, and the tour with the Tab key uses the keyboard.</summary>
    private static Screen Details(Screen screen, string name) => More(screen, name).Item(Say("Backups and details")).Wait(300);

    /// <summary>Press a line that leads somewhere or unfolds.</summary>
    private static Screen Line(Screen screen, string title)
    {
        screen.All<LineButton>().First(line => line.Title == Say(title)).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        return screen.Wait(200);
    }

    /// <summary>The backup from before the update, unfolded in the details of Shop.</summary>
    private static Screen Backup(Screen screen) => Line(Details(screen, "Shop"), BeforeUpdate);
    public static string BeforeUpdate => Lang.When(Lang.Now.Date.AddDays(-4).AddHours(18).AddMinutes(5));

    private static void Unfolded(Screen screen) => Backup(screen);

    private static Screen Leads(Screen screen, string title) { Line(screen, title); return screen.Wait(300); }

    /// <summary>The person types the name into the only field of the question.</summary>
    private static Screen Typed(Screen screen, string name)
    {
        screen.All<SidePanel>().SelectMany(Parts<System.Windows.Controls.TextBox>).First(box => box.IsVisible).Text = name;
        return screen.Wait(150);
    }

    internal static SampleManager With(SampleManager manager, Action<SampleManager> change) { change(manager); return manager; }
}
