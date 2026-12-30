using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;
using static Jsy.Desktop.Testing.Checks;

namespace WslManager.App.Tests;

/// <summary>
/// The page with the details of a Linux stays with its own one, and the list marks the same. Otherwise every look at the PC fills the open page with whatever row is chosen,
/// a message of Windows leads to another Linux, and a Linux that was removed outside the app turns into another one without a word.
/// </summary>
internal static class OwnLinux
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>What a press on a message of Windows does while the window is open.</summary>
    private static void Pressed(Way way, string linux)
    {
        var app = typeof(MainWindow).GetField("app", Hidden)!.GetValue(way.Shell)!;
        ((Action<string>)app.GetType().GetField("DestinationAsked", Hidden)!.GetValue(app)!)("backup/" + way.Manager.Named(linux).Id);
    }

    private static string Marked(Way way)
    {
        object list = typeof(MainWindow).GetField("list", Hidden)!.GetValue(way.Shell)!;
        string id = (string?)list.GetType().GetProperty("ChosenId")!.GetValue(list) ?? "";
        return way.Manager.NameOf(id);
    }

    /// <summary>Whatever is read again, page and list name this one.</summary>
    private static void Stays(Way way, string linux)
    {
        foreach (int look in Enumerable.Range(1, 2))
        {
            way.Manager.Tell();
            way.Window.Wait(TimeSpan.FromMilliseconds(500));
            Check(way.Shell.Panel?.Title == linux && Marked(way) == linux, $"After look {look} the page is \"{way.Shell.Panel?.Title ?? "none"}\" and the list marks \"{Marked(way)}\". Both should be {linux}.");
        }
    }

    public static (string, Action)[] Checks(Func<Action<SampleManager>?, Way> begin) =>
    [
        ("a message of Windows that opens the app leads to its Linux, and page and list stay with it", () =>
        {
            // The message is there before the list is, as when the press starts the app.
            using var way = begin(null);
            typeof(MainWindow).GetField("pc", Hidden)!.SetValue(way.Shell, null);
            Pressed(way, "Ubuntu");
            way.Manager.Tell();
            way.Title("Ubuntu");
            Stays(way, "Ubuntu");
        }),
        ("a message of Windows leads to its Linux while the details of another one are open", () =>
        {
            using var way = begin(null);
            way.Menu("Shop", "Backups and details").Title("Shop");
            Pressed(way, "Test");
            way.Title("Test");
            Stays(way, "Test");
        }),
        ("the details of a Linux that somebody removes outside the app close and say so", () =>
        {
            using var way = begin(null);
            way.Menu("Ubuntu", "Backups and details").Title("Ubuntu");
            Stays(way, "Ubuntu");
            way.Manager.Lose("Ubuntu");
            way.See("Ubuntu is no longer on this PC.");
            way.Window.Wait(TimeSpan.FromMilliseconds(500));
            Check(way.Shell.Panel is null, $"The details of Ubuntu became those of \"{way.Shell.Panel?.Title}\".");
        }),
        ("the details of a Linux that is removed behind another page or a question close when they come back", () =>
        {
            using var way = begin(null);
            way.Menu("Ubuntu", "Backups and details").Title("Ubuntu");
            var (list, other) = (way.Shell.Page, way.Shell.Pages.First(page => page != way.Shell.Page));
            way.Shell.Page = other;
            way.Manager.Lose("Ubuntu");
            way.Window.Wait(TimeSpan.FromMilliseconds(500));
            way.Shell.Page = list;
            way.See("Ubuntu is no longer on this PC.");
            Check(way.Shell.Panel is null, $"Behind another page the details of Ubuntu became those of \"{way.Shell.Panel?.Title}\".");

            way.Menu("Test", "Backups and details").Title("Test");
            var question = new ConfirmPanel("Is it still there?", "Yes", "A question over the details.");
            _ = way.Shell.Ask(question);
            way.Until(() => way.Shell.Panel == question, "The question did not come.");
            way.Manager.Lose("Test");
            way.Window.Wait(TimeSpan.FromMilliseconds(500));
            way.Shell.ClosePanel();
            way.See("Test is no longer on this PC.");
            Check(way.Shell.Panel is null, $"Behind a question the details of Test became those of \"{way.Shell.Panel?.Title}\".");
        }),
        ("the details stay with a Linux that goes back to a backup and gets another ID", () =>
        {
            using var way = begin(null);
            way.Menu("Ubuntu", "Backups and details").Title("Ubuntu");
            var back = way.Manager.GoesBack("Ubuntu");
            way.Window.Wait(TimeSpan.FromMilliseconds(600));
            Check(way.Shell.Panel?.Title == "Ubuntu" && !way.Says("is no longer on this PC"), $"In the middle the details of Ubuntu are \"{way.Shell.Panel?.Title ?? "none"}\".");
            back();
            way.Window.Wait(TimeSpan.FromMilliseconds(600));
            Stays(way, "Ubuntu");
        }),
        ("a row without details takes away those of the row before", () =>
        {
            using var way = begin(null);
            way.Menu("Shop", "Backups and details").Title("Shop");
            object list = typeof(MainWindow).GetField("list", Hidden)!.GetValue(way.Shell)!;
            var docker = ((System.Collections.IEnumerable)list.GetType().GetProperty("Items", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(list)!).Cast<object>().First(row => row.ToString()!.Contains("docker-desktop"));
            ((Delegate)list.GetType().GetField("Chosen", Hidden)!.GetValue(list)!).DynamicInvoke(docker);
            way.Until(() => way.Shell.Panel is null, "The details of Shop stay beside the row of Docker Desktop.");
            way.Manager.Tell();
            way.Window.Wait(TimeSpan.FromMilliseconds(500));
            Check(way.Shell.Panel is null, $"\"{way.Shell.Panel?.Title}\" opened by itself.");
        }),
        ("the question before going back names the Linux in its title", () =>
        {
            using var way = begin(manager => manager.Running.Clear());
            way.Menu("Shop", "Backups and details").Title("Shop");
            way.Until(() => Parts<LineDisclosure>(way.Window.Window).Any(line => line.IsVisible), "The backups did not come.");
            Parts<LineButton>(Parts<LineDisclosure>(way.Window.Window).First(line => line.IsVisible)).First().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            way.Press("Go back to this…");
            way.Until(() => way.Shell.Panel is ConfirmPanel { Title: var title } && title.StartsWith("Take Shop back to "), $"The title is \"{way.Shell.Panel?.Title}\".");
        }),
    ];
}
