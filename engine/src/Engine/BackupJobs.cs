namespace WslManager;

/// <summary>Read a backup to its end and compare it with its checksum. It changes nothing, and what comes out is remembered for just this file.</summary>
internal sealed class CheckBackup(Engine engine, Note note) : LinuxJob(engine, note)
{
    protected override IReadOnlyList<string> Tells => ["compared"];

    protected override IReadOnlyList<Step> Make() =>
    [
        new("read", async stop =>
        {
            string backup = this["backup"];
            NeedSize(backup);
            long whole = new FileInfo(backup).Length;
            using var file = Read(backup, bytes => Report("read", bytes, whole));
            using var files = OpenBackup(backup, file);
            await files.Check(stop).ConfigureAwait(false);
            Learn("compared", this["sum"] == nameof(Proof.None) ? "0" : "1");
        }, _ => Task.FromResult(this["compared"].Length > 0))
    ];

    protected override Task Undo(CancellationToken stop) => Task.CompletedTask;
}

/// <summary>
/// A second file of one backup in another folder. What is read is compared with the checksum on the way, and the new file is read again from its own drive. Only then it has its name.
/// Its description comes with it. So it is a backup of its own, also on another PC and when the first one is gone.
/// </summary>
internal sealed class CopyBackup(Engine engine, Note note) : LinuxJob(engine, note)
{
    private string File => this["file"];

    protected override IReadOnlyList<Step> Make()
    {
        string from = this["backup"], half = Half(File);
        bool IsCopied() => long.TryParse(this["file.bytes"], out long bytes) && (System.IO.File.Exists(File) ? File : half) is var one && IsOurs(one) && new FileInfo(one).Length == bytes;
        return
        [
            new("copy", async stop =>
            {
                NeedDrive(this["folder"]);
                NeedSize(from);
                // The person chose a folder that can be new. Then it goes again when nothing comes into it.
                if (this["made"].Length == 0) Learn("made", Directory.Exists(this["folder"]) ? "0" : "1");
                Learn("file.bytes", "");
                Clear();
                await using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan | FileOptions.Asynchronous);
                SameSum(from);
                Files.Need(this["folder"], source.Length);
                // The words go with the file that they were written for, and the first one may be gone when the second one has its name.
                Learn("words", Description.Read(Description.BesideBackup(from)) is { } about ? System.Text.Encoding.UTF8.GetString(about.Bytes8()) : "");
                var (sha, bytes) = await Files.Copy(source, half, (done, whole) => Report("copy", done, whole), stop).ConfigureAwait(false);
                Learn("file.sha", sha);
                if (Sum.Outside.Length > 0 && sha != Sum.Outside)
                {
                    Engine.Mark(from, false, true);
                    throw new Problem(Problem.BackupDamaged, "", ("file", from));
                }
                Learn("file.bytes", bytes.ToString());
            }, _ => Task.FromResult(IsCopied()), IsCopied),
            new("read", async stop =>
            {
                string path = System.IO.File.Exists(File) ? File : half;
                long whole = new FileInfo(path).Length;
                using var file = Read(path, bytes => Report("read", bytes, whole));
                await file.Rest(stop).ConfigureAwait(false);
                if (file.Hash() != this["file.sha"]) throw new Problem(Problem.CopyDamaged, "", ("file", File));
                Learn("read", this["file.sha"]);
            }, _ => Task.FromResult(this["read"].Length > 0 && this["read"] == this["file.sha"]), IsCopied),
            new("name", _ =>
            {
                Engine.KeepPlace(this["folder"]);
                if (this["words"].Length > 0) Put(Description.BesideBackup(File), System.Text.Encoding.UTF8.GetBytes(this["words"]));
                else if (Sum.Outside.Length > 0) Put(Checksum.Beside(File), System.Text.Encoding.UTF8.GetBytes($"{Sum.Outside}  {Path.GetFileName(File)}\n"));
                if (System.IO.File.Exists(half)) Name(half, File);
                return Task.CompletedTask;
            }, _ => Task.FromResult(IsOurs(File)), () => IsOurs(File), CanStop: false)
        ];
    }

    private void Clear()
    {
        string folder = this["folder"];
        if (this[On(folder)].Length > 0 && Files.DriveOf(folder) != this[On(folder)]) { Learn("left", folder); return; }
        foreach (string path in (string[])[File, Description.BesideBackup(File), Checksum.Beside(File)]) { Drop(Half(path)); Drop(path); }
        if (this["made"] == "1") Files.DeleteEmpty(folder);
    }

    // A half file is worth nothing.
    protected override Task Settle() { if (this["file.bytes"].Length == 0) Clear(); return Task.CompletedTask; }
    protected override Task Undo(CancellationToken stop) { Clear(); return Task.CompletedTask; }
}
