using System.IO;
using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>
/// Work for which a Linux has to be closed. The person sees before what runs in it, by name. Anything that starts after the answer
/// was not in the question, so the engine closes nothing and the question comes again.
/// </summary>
internal static class CloseFirst
{
    private const int Shown = 5;

    /// <param name="ask">Ask for a yes to what runs now. It answers yes by itself when nothing has to be asked.</param>
    /// <param name="work">The work, with what the person saw.</param>
    /// <param name="next">What the person does next when it is done.</param>
    /// <returns>Why the work failed. Null when it is done, or when the person did not want it.</returns>
    public static async Task<Problem?> Run(MainWindow window, IManager manager, LinuxRow linux, Func<LinuxUse, Task<bool>> ask, Func<LinuxUse, IWork> work, Command? next = null)
    {
        while (true)
        {
            var use = await manager.Uses(linux.Target, default);
            if (!await ask(use)) return null;
            // What a refusal or an earlier stop left behind goes first. The engine works on one thing at a time for each Linux.
            await manager.TakeBack(linux.Target);
            var started = work(use);
            var job = window.Follow(started, linux.System, next, window.Others(linux), started.Now.Kind == "backup" ? Without(use) : null);
            await job.Ended;
            if (job.Error is not WorkFailed { Cause: var cause } || cause.Code != Problem.InUse) return (job.Error as WorkFailed)?.Cause;
            window.Jobs.Remove(job);
        }
    }

    /// <summary>For work that takes nothing away. It asks only when something runs, and names it.</summary>
    /// <param name="what">The words of the question: its title, message and button.</param>
    public static Task Quiet(MainWindow window, IManager manager, LinuxRow linux, string what, Func<LinuxUse, IWork> work, Command? next = null) => Run(window, manager, linux,
        async use => use.IsFree || await window.Ask(new ConfirmPanel(Lang.Say(what + ".ask", linux.Name), Lang.Say(what + ".close"), Lang.Say(what + ".closes", linux.Name)).With(Lines(linux.Name, use))), work, next);

    /// <summary>A backup from a button that is free again at once, because the work has a page of its own. What is refused is said like after every other button.</summary>
    public static void BeginBackup(MainWindow window, IManager manager, LinuxRow linux, bool asksNote = false, Command? next = null) =>
        _ = new Command(Lang.Say("do.backup"), () => Backup(window, manager, linux, asksNote, next)).Run();

    /// <param name="asksNote">The person wants to write why this one is made. Otherwise a closed Linux is backed up with one press.</param>
    /// <param name="next">What the person goes on with after it.</param>
    private static Task Backup(MainWindow window, IManager manager, LinuxRow linux, bool asksNote = false, Command? next = null)
    {
        var note = new TextBox { MaxLength = Engine.LongestRemark };
        bool isWhole = false;
        UIElement Kinds()
        {
            var small = Choice.Card("kind", "archive", Lang.Say("kind.small"), Lang.Say("kind.small.why", Lang.Size(linux.Last?.Bytes ?? linux.Bytes / 4)));
            var whole = Choice.Card("kind", "physicalDrive", Lang.Say("kind.whole"), Lang.Say("kind.whole.why", Lang.Size(linux.Bytes)));
            (small.IsChecked, whole.IsChecked) = (!isWhole, isWhole);
            whole.Checked += (_, _) => isWhole = true;
            small.Checked += (_, _) => isWhole = false;
            return Choice.Cards(Lang.Say("kind.which"), small, whole);
        }
        return Run(window, manager, linux, async use =>
        {
            if (use.IsFree && !asksNote) return true;
            string to = window.BackupFolder(linux);
            var question = new ConfirmPanel(Lang.Say("save.ask", linux.Name), Lang.Say(use.IsFree ? "save.go" : "save.close"), Lang.Say(use.IsFree ? "save.goes" : "save.closes", linux.Name, to), danger: !use.IsFree);
            // A program that starts after the answer brings a second question. What was typed and chosen is still there.
            (note.Parent as Field)?.Children.Remove(note);
            question.With(new Field(Lang.Say("note.field"), note, Lang.Say("note.help")));
            if (asksNote || !use.IsFree) question.With(Kinds());
            if (Without(use) is { } without) question.With(without);
            return await window.Ask(use.IsFree ? question : question.With(Lines(linux.Name, use)));
        }, use => manager.Backup(linux.Target, use, note.Text.Trim(), isWhole), next);
    }

    /// <summary>Folders on other disks are not in a backup. Whoever makes one has to know it, not only whoever looks for it later.</summary>
    private static PanelLine? Without(LinuxUse use) => use.Disks.Where(disk => disk.Kind == "disk").Select(disk => disk.Folder).ToArray() is { Length: > 0 } folders
        ? new PanelLine("physicalDrive", Lang.Say("save.without", string.Join(", ", folders)), Lang.Say("save.without.why")) { State = State.Caution } : null;

    public static Task GoBack(MainWindow window, IManager manager, LinuxRow linux, Saved backup) => Run(window, manager, linux, use =>
    {
        var question = new ConfirmPanel(Lang.Say("back.title", linux.Name, Lang.When(backup.Made)), Lang.Say(use.IsFree ? "back.go" : "back.close"), Lang.Say("back.message", linux.Name), danger: !use.IsFree)
            .Goes(Lang.Say("back.goes", linux.Name, Lang.When(backup.Made))).Stays([Lang.Say("back.stays", linux.Name, Path.GetDirectoryName(backup.File)!), .. Others(use)]);
        if (States.Trust(backup) is { } word) question.With(word);
        return window.Ask(use.IsFree ? question : question.With(Lines(linux.Name, use)));
    }, use => manager.GoBack(linux.Target, backup, use), new Command(Lang.Say("ready.open", linux.Name), () => manager.Open(linux.Target), "terminal"));

    /// <summary>Said before the press, while the Linux runs: that something closes, and that it is named first.</summary>
    public static UIElement[] Before(LinuxRow linux) => linux.Now == RowNow.Running ? [Words.Small(Lang.Say("close.before", linux.Name))] : [];

    /// <summary>Folders on other disks. No work on this Linux touches them.</summary>
    public static IEnumerable<string> Others(LinuxUse use) => use.Disks.Where(disk => disk.Kind == "disk").Select(disk => Lang.Say("back.disk", disk.Folder));

    /// <summary>What closes together with a Linux: its programs, where they work and since when, and open windows.</summary>
    public static UIElement Lines(string linux, LinuxUse use)
    {
        List<UIElement> lines = [.. use.Programs.Select(Line)];
        if (!use.IsKnown) lines.Add(new PanelLine("runScript", linux, Lang.Say("windows.unknown", linux)));
        if (use.Terminals > 0) lines.Add(new PanelLine("terminal", Lang.Count("close.windows", use.Terminals, linux)));
        UIElement[] title = [Words.Section(Lang.Say("close.title")), Words.Small(Lang.Say("close.lost"))];
        return lines.Count <= Shown + 1 ? new Stack([.. title, .. lines])
            : new Stack([.. title, .. lines.Take(Shown), new Disclosure(Lang.Say("close.more", lines.Count), Lang.Say("close.less"), new Stack([.. lines.Skip(Shown)]))]);
    }

    private static PanelLine Line(RunningProgram program)
    {
        string name = program.Count > 1 ? $"{program.Name} ×{program.Count}" : program.Name;
        // Somebody else's program is one that the person perhaps doesn't know about.
        string[] facts = [program.Login.Length > 0 ? Lang.Say("close.as", program.Login) : "", program.Folder, .. program.Ports.Take(3).Select(port => Lang.Say("close.port", port)), Lang.Say("close.since", Lang.When(program.Since.ToLocalTime()))];
        return new PanelLine(program.Ports.Count > 0 ? "server" : "runScript", name, string.Join(", ", facts.Where(fact => fact.Length > 0)));
    }
}
