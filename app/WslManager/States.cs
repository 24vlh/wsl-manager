using System.IO;
using Jsy.Desktop;

namespace WslManager.App;

/// <summary>The words and signs of a row. They stand in the list and in the panel alike.</summary>
internal static class States
{
    public static string Drive(string path) => Path.GetPathRoot(path)?.TrimEnd('\\') ?? "";

    /// <summary>A moment that stands alone or begins a line: "Today at 21:04".</summary>
    public static string When(DateTime time)
    {
        string words = Lang.When(time);
        return char.ToUpper(words[0], Lang.Culture) + words[1..];
    }

    /// <summary>A line that leads somewhere. What goes wrong on the way is said where the line stands, as after a press on a button.</summary>
    public static LineButton Leads(string glyph, string title, string detail, Func<Task> go)
    {
        var line = new LineButton(glyph, title, detail);
        line.Click += async (_, _) =>
        {
            try { await go(); }
            catch (Exception error) when (Problems.Explain(error) is { } words) { Problems.Tell(words); }
        };
        return line;
    }

    /// <summary>What a person knows a found one by. The name of a foreign one is only a guess, so its folder stands there.</summary>
    public static string About(FoundLinux one) => (one.Account.Length > 0 ? Lang.Say("found.account", one.Account) + " " : "") + Lang.Say(one.IsForeign ? "found.foreign" : one.IsDisk ? "found.disk" : "found.backup",
        one.System.Length > 0 ? one.System : "Linux", Lang.When(one.Made), Lang.Size(one.Bytes), one.IsForeign ? Path.GetDirectoryName(one.File)! : Drive(one.File));
    /// <summary>A disk or a backup that was found and can't be used, with the reason. It has nothing to press.</summary>
    public static PanelLine Unusable(FoundLinux one) => new(one.IsDisk ? "physicalDrive" : "backup", one.Name, Lang.Say("problem." + one.Problem, Path.GetFileName(one.File))) { DetailState = State.Caution };

    /// <summary>What a person has to know before a file is used that another program made, or that has no checksum. Going on after it is the yes. Null when nothing has to be said.</summary>
    public static PanelLine? Trust(bool isForeign, Proof proof, bool isDisk)
    {
        if (!isForeign && (proof != Proof.None || isDisk)) return null;
        return new PanelLine("warning", Lang.Say(isForeign ? "trust.foreign" : "trust.none"), Lang.Say(!isForeign ? "trust.none.why" : isDisk ? "trust.disk.why" : proof == Proof.None ? "trust.foreign.none" : "trust.foreign.why")) { State = State.Caution };
    }
    public static PanelLine? Trust(Saved one) => Trust(one.IsForeign, one.Proof, one.IsDisk);
    public static PanelLine? Trust(FoundLinux one) => Trust(one.IsForeign, one.Proof, one.IsDisk);

    /// <summary>What is known about a backup: whether it was read to its end again, and what was wrong with it then.</summary>
    public static (State, string?, string, string) Proven(Saved one)
    {
        string more = one.IsForeign ? Lang.Say("proven.foreign") : "";
        if (one.IsAway) return (State.Caution, "offline", Lang.Say("proven.away", Drive(one.File)), more);
        if (one.Problem == Problem.ChecksumUnreadable) return (State.Error, null, Lang.Say("proven.unreadable"), more);
        if (one.Problem.Length > 0)
        {
            // Why it is no good any more: when it was seen, and a file that was cut off says it by its size.
            string[] why = [one.Damaged is { } seen ? Lang.Say("proven.damaged.when", Lang.When(seen)) : "", one.Expected > one.Bytes ? Lang.Say("proven.damaged.short", Lang.Size(one.Bytes), Lang.Size(one.Expected)) : "", more];
            return (State.Error, null, Lang.Say("proven.damaged"), string.Join(". ", why.Where(part => part.Length > 0)));
        }
        if (one.Checked is { } time) return (State.Active, "check", Lang.Say(one.Proof == Proof.None ? "proven.readable" : "proven.good", Lang.When(time)), more);
        return (State.Inactive, "neverDone", Lang.Say(one.Proof == Proof.None ? "proven.none" : one.IsForeign ? "proven.never" : "proven.new"), more);
    }

    public static (State, string?, string, string) Now(LinuxRow row) => row.Now switch
    {
        RowNow.Running => (State.Active, "play", Lang.Say("now.running"), ""),
        RowNow.Saving => (State.Inactive, "clock", Lang.Say("now.saving"), Lang.Say("now.saving.why")),
        RowNow.DiskMissing => (State.Error, null, Lang.Say("now.missing"), Lang.Say(row.Found is { IsDeleted: true } ? "now.missing.bin" : row.IsDriveAway ? "now.missing.drive" : "now.missing.gone", Drive(row.Linux.Folder))),
        RowNow.DiskMoved => (State.Caution, null, Lang.Say("now.moved", Drive(row.Found!.File)), Lang.Say("now.moved.why")),
        RowNow.Broken => (State.Error, null, Lang.Say("now.broken"), Lang.Say("now.cause." + row.Cause!.Code)),
        RowNow.OldKind => (State.Caution, null, Lang.Say("now.old"), ""),
        RowNow.Making => row.Work!.IsRunning ? (State.Inactive, "clock", Lang.Say("now.making"), "") : (State.Caution, null, Lang.Say("now.unfinished"), ""),
        RowNow.BelongsToOther => (State.Inactive, "lock", Lang.Say("now.owner", row.Owner), ""),
        _ => (State.Inactive, "check", Lang.Say("now.ready"), "")
    };

    public static (State, string?, string, string) Backup(LinuxRow row)
    {
        if (!row.IsMine) return (State.Inactive, null, "", "");
        string next = row.Plan is { Cause: { } cause } ? Late(cause, "backup.late", row.Name) : row.Plan?.WaitsSince is null ? "" : Lang.Say("backup.waits", row.Name);
        // A tick says that all is well. Beside a backup that is late it would be wrong.
        bool isLate = row.Plan?.Cause is not null || row.Asks is BackupQuestion.Failed or BackupQuestion.AlwaysInUse;
        return row.Last is { } last ? (isLate ? State.Caution : State.Active, isLate ? null : "check", When(last.Made), next) : (State.Inactive, "neverDone", Lang.Say("backup.none"), next);
    }

    /// <summary>Why no backup was made by itself: in few words for a row, or as a sentence with what helps.</summary>
    public static string Late(Problem cause, string where, string name) => cause.Code is Problem.DriveGone or Problem.NoSpace or Problem.PlanBroken or Problem.NoTask or Problem.AccessRefused or Problem.TargetBusy
        ? Lang.Say($"{where}.{cause.Code}", Drive(cause.Facts.GetValueOrDefault("folder", "")), name) : Lang.Say(where + ".other");

    public static string Act(LinuxRow row) => Lang.Say(row.Now switch { RowNow.DiskMissing => "do.find", RowNow.DiskMoved => "do.use", RowNow.Broken => "do.why", RowNow.OldKind => "do.convert", _ => "do.terminal" }, row.Name);

    /// <summary>Everything that the button with words in a row can say, so that its column has room for each.</summary>
    public static readonly string[] Acts = ["do.find", "do.use", "do.why", "do.convert"];
}

/// <summary>The sentence on top of the list: whether all is well, and otherwise the one thing that needs the person most.</summary>
internal static class Answers
{
    public static void Fill(ResultHeader answer, Pc pc)
    {
        var mine = pc.Linux.Where(row => row.IsMine).ToArray();
        // While the only one is being made, its row says everything.
        answer.Visibility = mine.Length > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        if ((mine.FirstOrDefault(row => row.NeedsYou && row.Now != RowNow.OldKind) ?? mine.FirstOrDefault(row => row.NeedsYou)) is { } wrong)
        {
            string drive = States.Drive(wrong.Linux.Folder);
            string what = wrong.Now == RowNow.Broken ? Lang.Say("answer.broken", wrong.Name) : wrong.Now == RowNow.OldKind ? Lang.Say("answer.old", wrong.Name) : wrong.Now == RowNow.DiskMoved ? Lang.Say("answer.moved", wrong.Name, States.Drive(wrong.Found!.File))
                : pc.Drives.Any(one => one.Name.Equals(drive, StringComparison.OrdinalIgnoreCase)) ? Lang.Say("answer.gone", wrong.Name) : Lang.Say("answer.missing", wrong.Name, drive);
            int others = mine.Count(row => !row.NeedsYou);
            answer.Show(wrong.Now is RowNow.DiskMoved or RowNow.OldKind ? Answer.Partly : Answer.No, others == 0 ? what : what + " " + Lang.Count("answer.others", others));
            return;
        }
        answer.Show(Answer.Yes, Lang.Count("answer.all", mine.Length));
    }

    /// <summary>The one question about a backup that is worth asking now. Nothing while a Linux needs the person for something else. One of the old kind can stay as it is for years, so it doesn't silence the others.</summary>
    public static LinuxRow? Question(Pc pc) => pc.Linux.Any(row => row.NeedsYou && row.Now != RowNow.OldKind) ? null : pc.Linux.Where(row => !row.NeedsYou && row.Asks != BackupQuestion.None).OrderByDescending(row => row.Asks).FirstOrDefault();

    /// <summary>Work that ended before it was done, and nobody looks at it now.</summary>
    /// <param name="isShown">The person sees this work already, with the same buttons.</param>
    public static IWork? Cut(Pc pc, Func<IWork, bool> isShown) => pc.Linux.Select(row => row.Work).Concat(pc.Loose ?? []).FirstOrDefault(work => work is { IsRunning: false } && !isShown(work));

    public static Notice Ask(IWork work, Command goOn, Command? leave) => new() { Outcome = Outcome.Warning, Message = Work.Cut(work), Action = goOn.Button(), OtherAction = leave?.Button(Look.Quiet) };

    /// <summary>A backup now would fail for the same reason, but another folder or setting helps.</summary>
    public static bool IsAboutPlan(LinuxRow row) => row is { Asks: BackupQuestion.Failed, Plan.Cause.Code: Problem.DriveGone or Problem.NoSpace or Problem.PlanBroken or Problem.NoTask };

    /// <summary>The same for Windows, while no window is open. Everybody can read a message of a locked PC, so then it names nothing.</summary>
    public static WindowsMessage Told(LinuxRow row) => new(About(row), Lang.Say("told.title", row.Name),
        row.Asks == BackupQuestion.AlwaysInUse ? Lang.Say("told.waits", row.Name) : States.Late(row.Plan!.Cause!, "answer.late", row.Name), Lang.Say("told.locked"), Place + row.Linux.Id);
    public static string About(LinuxRow row) => "backup " + row.Linux.Id;
    /// <summary>A press on it leads to the details of this Linux.</summary>
    public const string Place = "backup/";

    public static Notice Ask(LinuxRow row, Command act, Command leave) => new()
    {
        Outcome = row.Asks == BackupQuestion.Failed ? Outcome.Warning : Outcome.Information,
        Message = row.Asks switch
        {
            BackupQuestion.AlwaysInUse => Lang.Say("answer.waits", row.Name, Lang.When(row.Last?.Made ?? row.Plan!.WaitsSince!.Value)),
            BackupQuestion.Failed => (row.Last is { } last ? Lang.Say("answer.late", row.Name, Lang.When(last.Made)) : Lang.Say("answer.nobackup", row.Name)) + " " + States.Late(row.Plan!.Cause!, "answer.late", row.Name),
            _ => Lang.Say("answer.nobackup", row.Name)
        },
        Action = act.Button(), OtherAction = leave.Button(Look.Quiet)
    };
}
