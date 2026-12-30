using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Jsy.Desktop;
using static Jsy.Desktop.Testing.Checks;

namespace WslManager.App.Tests;

/// <summary>
/// Pages whose content a Linux, Windows or a backup has to tell first. A closed Linux takes up to a minute for its first answer. Without a page that waits, nothing would be seen in that time,
/// and the page would then open over whatever the person was doing.
/// </summary>
internal static class Waiting
{
    /// <param name="What">The question that fills the page.</param>
    /// <param name="Open">What the person presses, from the list on.</param>
    /// <param name="Holds">Words that only the filled page has.</param>
    private sealed record Page(string What, string Title, string Waits, Action<Way> Open, string Holds);

    private const string Shop = "Waiting for Shop", Windows = "Waiting for Windows";

    private static Way Tools(Way way) => way.Menu("Shop", "Developer tools…").Title("Developer tools for Shop");
    private static Way Details(Way way) => way.Menu("Shop", "Backups and details").Title("Shop");
    private static Page Tool(string what, string line, string title, string holds) => new(what, title, Shop, way => Tools(way).Line(line), holds);

    private static readonly Page[] pages =
    [
        new("Tools", "Developer tools for Shop", Shop, way => way.Menu("Shop", "Developer tools…"), "Linux works without them"),
        Tool("MoreTools", "More tools…", "More tools for Shop", "TypeScript"),
        Tool("Programs", "Installed programs", "Installed programs in Shop", "Only what was chosen"),
        Tool("Git", "Your name in Git…", "Git in Shop", "Git"),
        Tool("GitHubAccount", "Sign in to GitHub…", "GitHub in Shop", "GitHub"),
        Tool("CheckCodex", "Try Codex…", "Codex in Shop", "Codex"),
        Tool("Projects", "Browser tests…", "Browser tests in Shop", "It begins with /"),
        Tool("Android", "Android apps…", "Android apps in Shop", "Android"),
        new("Names", "Leftover folders in Shop", Shop, way => way.Menu("Shop", "Leftover folders…"), "In Linux a disk shows up as a folder"),
        new("DataOf", "A fresh Linux with the files of Shop", Shop, way => way.Menu("Shop", "Start afresh with your files…"), "What doesn't come along"),
        new("Room", "Make Shop smaller", Shop, way => Details(way).Line("Make it smaller…"), "GB"),
        new("Updates", "Updates for Shop", Shop, way => Details(way).Line("Update its programs…"), "update"),
        new("Access", "Who can open Shop", Shop, way => Details(way).Line("Who can open it"), "SSH"),
        new("Others", "Add an existing Linux", "Looking at the drives of this PC", way => way.Press("Add existing…"), "Choose a file"),
        new("Windows", "The part of Windows that runs Linux", Windows, way => way.All("WSL version and repair…"), "3.0.4"),
        new("FilesIn", "Get single files", "Reading the backup", way =>
        {
            Details(way).Until(() => Parts<LineDisclosure>(way.Window.Window).Any(line => line.IsVisible), "The backups did not come.");
            if (way.Window.Find("Get single files…") is null) Parts<LineButton>(Parts<LineDisclosure>(way.Window.Window).First(line => line.IsVisible)).First().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            way.Press("Get single files…");
        }, "notes.txt"),
        new("Ends", "Repair WSL", Windows, way => way.All("WSL version and repair…").Title("The part of Windows that runs Linux").Line("Repair it…"), "stay as they are"),
    ];

    private static EmptyPage? Shown(Way way) => way.Shell.Panel is { } panel ? Parts<EmptyPage>(panel).FirstOrDefault(page => page.IsVisible) : null;
    private static bool Waits(Way way, string title, string words) => way.Shell.Panel?.Title == title && Shown(way) is { IsRunning: true } page && page.Title.Replace(' ', ' ') == words;
    private static bool Holds(Way way, Page page) => way.Shell.Panel?.Title == page.Title && Shown(way) is null && (page.Holds.Length == 0 || way.Says(page.Holds));

    /// <summary>The questions of this page come late from now on, and the one that it asks now is there.</summary>
    private static Question Ask(Way way, Page page)
    {
        int before = way.Manager.Asked.Count;
        page.Open(way);
        way.Until(() => way.Manager.Asked.Count > before, $"\"{page.Title}\" asked nothing.");
        way.Window.Wait(TimeSpan.FromMilliseconds(500));
        Check(Waits(way, page.Title, page.Waits), $"Half a second after the press nothing says that \"{page.Title}\" is on its way. The panel is \"{way.Shell.Panel?.Title ?? "none"}\" with \"{Shown(way)?.Title}\".");
        return way.Manager.Asked[^1];
    }

    public static (string, Action)[] Checks(Func<Action<SampleManager>?, Way> begin)
    {
        Way Late(Page page) => begin(manager => manager.AnswersLater.Add(page.What));
        return
        [
            .. pages.Select(page => ((string, Action))($"the page \"{page.Title}\" is there with the press and waits for its answer", () =>
            {
                using var way = Late(page);
                Ask(way, page).Answer();
                way.Until(() => Holds(way, page), $"The answer did not fill \"{page.Title}\".");
            })),
            .. pages.Select(page => ((string, Action))($"an answer that comes after \"{page.Title}\" was closed opens and fills nothing", () =>
            {
                using var way = Late(page);
                var question = Ask(way, page);
                way.Shell.ClosePanel();
                string? now = way.Shell.Panel?.Title;
                Check(now != page.Title, $"\"{page.Title}\" did not close.");
                way.Until(() => question.Stop.IsCancellationRequested, "The question goes on although nobody waits for its answer.");
                question.Answer();
                way.Window.Wait(TimeSpan.FromMilliseconds(400));
                Check(way.Shell.Panel?.Title == now, $"The late answer opened \"{way.Shell.Panel?.Title}\" over \"{now ?? "the list"}\".");
                // What was closed can be opened again, and works.
                foreach (var _ in Enumerable.Range(0, 3)) way.Shell.ClosePanel();
                Ask(way, page).Answer();
                way.Until(() => Holds(way, page), $"\"{page.Title}\" does not come a second time.");
            })),
            .. pages.Select(page => ((string, Action))($"without an answer \"{page.Title}\" says why and asks again when the person wants it", () =>
            {
                using var way = Late(page);
                Ask(way, page).Fail(new Problem(Problem.NoAnswer, "wsl.exe: no answer", ("seconds", "180")));
                way.Until(() => Shown(way) is { IsRunning: false, Title: "This can't be shown right now" } shown && shown.Text.Contains("didn't answer") && shown.Details.Contains("no answer"), $"Nobody says why \"{page.Title}\" stays empty.");
                Check(way.Shell.Panel?.Title == page.Title, "The reason stands on another page.");
                way.Press("Try again").Until(() => Waits(way, page.Title, page.Waits), "It does not ask again.");
                way.Manager.Asked[^1].Answer();
                way.Until(() => Holds(way, page), $"The second answer did not fill \"{page.Title}\".");
            })),
            ("an answer for one Linux never fills or replaces the page of another one", () =>
            {
                using var way = begin(manager => manager.AnswersLater.Add("Tools"));
                way.Menu("Shop", "Developer tools…").Until(() => Waits(way, "Developer tools for Shop", Shop), "Shop is not asked.");
                way.Menu("Ubuntu", "Developer tools…").Until(() => Waits(way, "Developer tools for Ubuntu", "Waiting for Ubuntu"), "Ubuntu is not asked.");
                Check(way.Manager.Asked[0].Stop.IsCancellationRequested, "Shop is still asked.");
                way.Manager.Asked[0].Answer();
                way.Window.Wait(TimeSpan.FromMilliseconds(400));
                Check(Waits(way, "Developer tools for Ubuntu", "Waiting for Ubuntu"), $"The answer of Shop changed the page to \"{way.Shell.Panel?.Title}\".");
                way.Manager.Asked[1].Answer();
                way.See("Linux works without them");
                Check(way.Shell.Panel?.Title == "Developer tools for Ubuntu", "It is the page of another Linux.");
            }),
            ("a page that waits is filled also while another page of the window shows", () =>
            {
                using var way = begin(manager => manager.AnswersLater.Add("Tools"));
                way.Menu("Shop", "Developer tools…").Until(() => Waits(way, "Developer tools for Shop", Shop), "Shop is not asked.");
                var (list, other) = (way.Shell.Page, way.Shell.Pages.First(page => page != way.Shell.Page));
                way.Shell.Page = other;
                way.Window.Wait(TimeSpan.FromMilliseconds(200));
                Check(!way.Manager.Asked[0].Stop.IsCancellationRequested, "A look at another page ended the question.");
                way.Manager.Asked[0].Answer();
                way.Window.Wait(TimeSpan.FromMilliseconds(200));
                Check(way.Shell.Panel?.Title != "Developer tools for Shop", "It came over the other page.");
                way.Shell.Page = list;
                way.See("Linux works without them");
            }),
            ("the button of the menu shows that its question waits, and is free when the question is there", () =>
            {
                using var way = begin(manager => manager.AnswersLater.Add("Uses"));
                string Status(string linux) => way.Window.Find("More for " + linux)?.Status ?? "none";
                way.Menu("Shop", "Stop Shop").Until(() => Status("Shop") == "Busy", "Nothing says that Shop is asked.");
                Check(Status("Ubuntu") == "", $"The menu of Ubuntu is \"{Status("Ubuntu")}\".");
                way.Manager.Asked[0].Answer();
                way.Until(() => way.Shell.Panel is ConfirmPanel, "The question did not come.");
                way.Until(() => Status("Shop") == "", "The menu is still busy while the person thinks.");
            }),
        ];
    }
}
