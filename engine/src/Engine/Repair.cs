namespace WslManager;

public sealed partial class Engine
{
    /// <summary>Start a Linux that did not start or did not answer. When it still doesn't answer, what is left of it is ended first, with everything that runs in it.</summary>
    public Job Repair(Target target) => Add("repair", Of(Known(target)));

    /// <summary>Make a Linux of the first generation, which is a folder of files, into one with a disk. Windows has a command for it.</summary>
    public Job ConvertOld(Target target)
    {
        var now = Known(target, generation: 1);
        // It has no disk yet. A file that has this name already is of the person, and never of this job.
        return Add("convert", [.. Of(now).Where(one => one.Item1 != LinuxJob.Is(now.Disk)), ("disk", now.DiskFile)]);
    }

    /// <summary>One that is well answers within a second, also when it has to start first.</summary>
    internal async Task<bool> IsWell(Guid id, CancellationToken stop)
    {
        try { await Ask(id, "", "true", [], stop, ShortPatience).ConfigureAwait(false); return true; }
        catch (Problem) { return false; }
    }
    internal static readonly TimeSpan ShortPatience = TimeSpan.FromSeconds(30);
}

/// <summary>
/// WSL calls a Linux running also when no program can start in it, and then every further start meets the same one. Only when it is ended it really starts anew.
/// The person can have repaired it meanwhile, or made room on the drive, so it is asked once more before anything in it is closed.
/// </summary>
internal sealed class RepairLinux(Engine engine, Note note) : LinuxJob(engine, note)
{
    protected override IReadOnlyList<Step> Make() =>
    [
        new("end", async stop =>
        {
            var now = SameDisk(Old);
            if (!File.Exists(now.Disk)) throw new Problem(Problem.DiskMissing, "", ("file", now.Disk));
            Files.Need(now.Folder, 0);
            if (!await Engine.IsWell(now.Id, stop).ConfigureAwait(false)) await Wsl.Stop(now.Name, stop).ConfigureAwait(false);
            Learn("ended", "1");
        }, _ => Task.FromResult(this["ended"] == "1"), () => this["ended"] == "1"),
        new("try", async stop =>
        {
            // When it fails again, the next try begins with ending it again.
            Learn("ended", "");
            await Starts(Same(Old), "", stop).ConfigureAwait(false);
            Learn("ended", "1");
            Learn("tried", "1");
        }, _ => Task.FromResult(this["tried"] == "1"))
    ];

    /// <summary>Nothing of it was changed.</summary>
    protected override Task Undo(CancellationToken stop) => Task.CompletedTask;
}

/// <summary>
/// Windows copies the folder of files into a new disk beside it, then the entry leads to the disk, and only then the folder goes. So until the end the old one is whole.
/// Read in the public source of WSL: when its command is ended, it takes the half disk away itself. After a cut the half one stays, and WSL refuses to begin while it lies there.
/// </summary>
internal sealed class ConvertLinux(Engine engine, Note note) : LinuxJob(engine, note)
{
    private string Disk => Path.Combine(this["folder"], this["disk"]);
    private string Before => Path.Combine(this["folder"], "rootfs");
    private bool IsConverted => ById("id") is { Generation: 2, State: LinuxState.Ready };

    protected override IReadOnlyList<Step> Make() =>
    [
        new("convert", async stop =>
        {
            var now = Same(Old);
            DropHalf();
            if (Path.Exists(Disk)) throw new Problem(Problem.FolderUsed, "", ("folder", now.Folder), ("file", Disk));
            long bytes = Size(Before);
            Files.Need(now.Folder, bytes);
            await Close(now, stop).ConfigureAwait(false);
            Learn(Is(Disk), "");
            Recognise(Disk);
            Learn("switched", "1");
            try { await Wsl.ConvertOld(now.Name, () => { Recognise(Disk); Report("convert", File.Exists(Disk) ? new FileInfo(Disk).Length : 0, bytes, about: true); }, stop).ConfigureAwait(false); }
            catch (Exception error) when (error is Problem or OperationCanceledException)
            {
                if (IsConverted) return;
                Learn("switched", "");
                throw;
            }
        }, _ => Task.FromResult(IsConverted)),
        new("try", async stop =>
        {
            await Starts(Same(Old), "", stop).ConfigureAwait(false);
            // The power went while Windows deleted the old folder. What is left of it is not needed any more, but it holds files of the person.
            if (Directory.Exists(Before)) Learn("left", Before);
            Learn("tried", "1");
        }, _ => Task.FromResult(this["tried"] == "1"))
    ];

    protected override Task Undo(CancellationToken stop) { DropHalf(); return Task.CompletedTask; }

    private void DropHalf()
    {
        NeedDrive(this["folder"]);
        RecogniseLate(Disk);
        Drop(Disk);
    }

    private static long Size(string folder) => !Directory.Exists(folder) ? 0
        : new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).Sum(file => file.Length);
}
