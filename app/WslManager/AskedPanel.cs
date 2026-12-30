using System.Threading;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>Whom a page waits for, in its words while it waits. A Linux has a name.</summary>
internal readonly record struct Asked(string Whom, string Name = "")
{
    /// <summary>A Linux that is closed starts for the question, which takes the longest of all.</summary>
    public static Asked Linux(LinuxRow row) => new("linux", row.Name);
    public static readonly Asked Windows = new("windows"), Backup = new("backup"), Drives = new("drives");
}

/// <summary>
/// A page whose content somebody else knows: a Linux, Windows or a large backup. It is there with the press and says whom it waits for, because a closed Linux takes up to a minute to answer.
/// The answer fills it. When the person closes it or opens something else in its place, the question ends there and nothing opens or changes later.
/// Without an answer it says why and offers to ask again.
/// </summary>
internal class AskedPanel : SidePanel
{
    /// <summary>An answer that comes sooner shows no ring, which would only flash.</summary>
    internal static readonly TimeSpan Blink = TimeSpan.FromMilliseconds(300);
    private CancellationTokenSource? question;
    private bool isFilled, isOpen;

    public AskedPanel() => Closed += (_, _) =>
    {
        isOpen = false;
        question?.Cancel();
    };

    /// <summary>Open a page that has its content already. What is asked from it later leaves that content until the answer is there, and ends when the page closes.</summary>
    public bool Show(MainWindow window) => isFilled = isOpen = window.Open(this);

    /// <summary>
    /// Open this page and fill it with the answer. A page that is filled already keeps what it shows until the new answer is there, and what was pressed on it shows the work.
    /// A failure is then told like that of every other button, because the page still has its content.
    /// </summary>
    /// <returns>True when the page shows the answer.</returns>
    public async Task<bool> Ask<T>(MainWindow window, Asked whom, Func<CancellationToken, Task<T>> ask, Action<T> fill)
    {
        if (isFilled && !isOpen) return false;
        // The last question counts. An answer to the one before would show an earlier state.
        question?.Cancel();
        using var mine = question = CancellationTokenSource.CreateLinkedTokenSource(window.Life);
        if (!isFilled && !(isOpen = isOpen || window.Open(this))) return false;
        try
        {
            var answer = ask(mine.Token);
            // When the person is gone nobody waits until the question has really ended, and nobody has to hear how.
            _ = answer.ContinueWith(late => late.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            if (!isFilled && await Task.WhenAny(answer, Task.Delay(Blink, mine.Token)) != answer && !mine.IsCancellationRequested)
            {
                // A screen reader says a heading that changes, not one that is new.
                var waits = new EmptyPage("search", Title, Lang.Say($"asked.{whom.Whom}.why")) { IsRunning = true };
                Body = waits;
                waits.Title = Lang.Say("asked." + whom.Whom, whom.Name);
            }
            var said = await answer.WaitAsync(mine.Token);
            if (mine.IsCancellationRequested) return false;
            // What was said about the state before is over.
            Notices.Clear();
            fill(said);
            return isFilled = true;
        }
        catch (Exception) when (mine.IsCancellationRequested) { return false; }
        catch (Exception error) when (!isFilled)
        {
            window.Note($"\"{Title}\" got no answer: {error}");
            var words = Problems.Explain(error);
            var why = new EmptyPage("warning", Title, words ?? Lang.Say("asked.failed.why"), new Command(Lang.Say("asked.again"), () => Ask(window, whom, ask, fill), "refresh").Button(Look.Main))
                { Details = words is null ? error.Message : (error as Problem)?.Detail ?? "" };
            Body = why;
            why.Title = Lang.Say("asked.failed");
            return false;
        }
        finally { if (question == mine) question = null; }
    }

    /// <summary>Say how something ended on this page, or above the list when the person has closed it meanwhile.</summary>
    public void Say(MainWindow window, Outcome outcome, string words) => (isOpen ? Notices : window.Notices)?.Tell(outcome, words);
}
