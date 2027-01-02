"""Breaks one rule of the engine at a time and expects a test to fail. It does that in copies of the project, so the source stays as it is. break-rules.py [PART OF A NAME]
break-rules.py 2/4 takes the second of four equal parts, for four computers.
PARTS copies work side by side, four without it. A rule whose text is no longer in the source is named before anything runs, because it would prove nothing."""
import os, queue, subprocess, sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import shutil
sys.dont_write_bytecode = True; sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from work import project, work
place = work / 'breaking'
root = Path('engine')
plans, jobs, engine = root / 'src/Engine/Plans.cs', root / 'src/Engine/Jobs.cs', root / 'src/Engine/Engine.cs'
shelf, files = root / 'src/Engine/Backups.cs', root / 'src/Engine/TakeOut.cs'
asks = root / 'src/Engine/Questions.cs'
sums, works = root / 'src/Engine/Checksum.cs', root / 'src/Engine/BackupJobs.cs'
health, disks = root / 'src/Engine/Checkup.cs', root / 'src/Engine/Disks.cs'
window = Path('app/WslManager/Manager.cs')
pack = root / 'src/Engine/Pack.cs'
share = [int(number) for number in sys.argv[1].split('/')] if sys.argv[1:] and sys.argv[1].replace('/', '').isdigit() else [1, 1]
only = [] if share[1] > 1 else sys.argv[1:]
rules = [
 ('removes by name and not by number', plans, 'one.Number.Length > 0 && Files.Number(one.File) == one.Number', 'File.Exists(one.File)', ['moved or exchanged']),
 ('the drive that is away counts as moved', plans, 'Files.DriveOf(Path.GetDirectoryName(one.File)!) == one.Drive', 'true', ['while the stick']),
 ('order by the clock', plans, '&& Files.Number(one.File) == one.Number).ToList()', '&& Files.Number(one.File) == one.Number).OrderBy(one => one.Made).ToList()', ['clock that was']),
 ('makes room before the new one is there', plans, 'mine.SkipLast(plan.Keep)', 'mine.SkipLast(plan.Keep - 1)', ['full drive makes']),
 ('asks nobody whether it is in use', plans, 'if (!use.IsFree) { Wait(id, now); return; }', '', ['in use waits']),
 ('takes any drive with the letter', plans, '(LinuxJob.On(plan.Folder), plan.Drive), ', '(LinuxJob.On(plan.Folder), Files.DriveOf(plan.Folder)), ', ['stick with the same letter gets']),
 ('the plan stays with the old ID', jobs, 'Engine.PassPlan(Old.Id, Guid.Parse(this["made"]));', 'Engine.EndPlan(Old.Id);', ['plan goes along']),
 ('forgets what was finished before the cut', plans, '!note.Facts.ContainsKey("counted")', 'false', ['the power goes at every moment of a backup by itself']),
 ('two at once', plans, 'if (alone is not null)', 'if (true)', ['while one program looks']),
 ('the window keeps what another one finished', engine, 'known.Note.Changed != note.Changed', 'false', ['a window sees']),
 ('one that fails stops all', plans, 'Failed(plan.Linux, now, problem.Code, problem.Facts); }\n            }', 'Failed(plan.Linux, now, problem.Code, problem.Facts); break; }\n            }', ['one plan that fails', 'cannot be read says so']),
 ('the wrong stick counts as the right one', shelf, 'private bool IsHere(Place place) => Files.DriveOf(place.Folder) == place.Drive;', 'private bool IsHere(Place place) => Files.DriveOf(place.Folder).Length > 0;', ['the list of backups']),
 ('the damage is forgotten', shelf, 'one with { Damaged = was.Damaged, Checked = was.Checked }', 'one with { Checked = was.Checked }', ['the list of backups']),
 ('a good reading does not clear it', shelf, 'Damaged = isRight ? null : one.Damaged ?? DateTime.UtcNow', 'Damaged = one.Damaged ?? DateTime.UtcNow', ['the list of backups']),
 ('every backup gets the mark', shelf, 'one.File != path || one.Number != number ? one\n', 'false ? one\n', ['the list of backups']),
 ('files go into the folder of the person', files, 'if (Value(await Say("free", stop, this["into.name"]).ConfigureAwait(false), "free") is { Length: > 0 } free)', 'if (this["into.name"] is { Length: > 0 } free)', ['files back into a Linux']),
 ('a file keeps the right to run as somebody else', files, 'Mode = from.Mode & Rights', 'Mode = from.Mode', ['files back into a Linux']),
 ('the job holds a Linux that does not start', files, 'catch (Problem problem) when (problem.Code is Problem.LinuxFailed or Problem.NoAnswer or Problem.DiskMissing) { Learn("left.half", Early); }', 'finally { }', ['files back into a Linux']),
 ('programs close before the backup is read', jobs, '.. Bring(Beside, this["newFolder"], ReadFirst(), Pause(RoomToSave)),', '.. Bring(Beside, this["newFolder"], Pause(RoomToSave), ReadFirst()),', ['before a program is closed']),
 ('the row of a copy has the ID of its source', window, 'new LinuxRow(new Linux(work.Making,', 'new LinuxRow(new Linux(work.Linux,', ['every moment of every job each row of the list has an ID of its own, copy']),
 ('the reason of a late backup outlives its work', plans, '&& !Unfinished().Any(one => one.Note.Id == job)', '&& false', ['the reason of a late backup']),
 ('a failed backup keeps the automatic ones away', plans, 'old.Note.State is JobState.Failed or JobState.GivingUp', 'old.Note.State is JobState.GivingUp', ['keeps no automatic one away']),
 ('a finished file of the person goes for an automatic one', plans, 'old.Note.Facts.GetValueOrDefault("file.bytes", "").Length == 0 && ', '', ['keeps no automatic one away']),
 ('nobody hears that unfinished work is in the way', plans, 'if (problem.Facts.GetValueOrDefault("waits", "").Length > 0) ', 'if (problem.Code.Length == 0) ', ['keeps no automatic one away']),
 ('a job that was replaced runs beside the newer one', engine, '        NotReplaced(job);\n', '', ['keeps no automatic one away']),
 ('question: asks on the first day', asks, 'now - since >= AsksAfter', 'true', ['missing automatic']),
 ('question: said every hour', asks, 'now - told < Again', 'false', ['missing automatic']),
 ('question: an old answer silences a new reason', asks, '(one.Kind, one.Since) == (other.Kind, other.Since)', 'one.Kind == other.Kind', ['missing automatic']),
 ('question: the message forgets Leave it', asks, 'reason with { IsLeft = true, Told = last?.Told }', 'reason with { Told = now }', ['missing automatic']),
 ('question: a broken plan is silent', asks, 'if (isBroken) yield return (linux, new(BackupQuestion.Failed, null));', 'if (isBroken) continue;', ['missing automatic']),
 ('question: a failure begins to wait anew', plans, 'WaitsSince = plan.WaitsSince <= now ? plan.WaitsSince : now', 'WaitsSince = now', ['missing automatic']),
 ('question: interrupts for a Linux without any backup', asks, 'one.Value != BackupQuestion.NoBackup && ', '', ['missing automatic']),
 ('sum: a wrong checksum beside it counts as right', jobs, 'sum.Outside.Length == 0 || file.Hash() == sum.Outside', 'true', ['another program is compared']),
 ('sum: the check does not compare the file', works, 'if (Sum.Outside.Length > 0 && sha != Sum.Outside)', 'if (sha.Length == 0)', ['saving a backup elsewhere']),
 ('sum: one that cannot be read counts as none', sums, 'if (sum.From == Proof.Unreadable) throw', 'if (false) throw', ['a missing checksum']),
 ('sum: nobody is asked before a foreign one is used', sums, 'if (!isTrusted && File.Exists(file)', 'if (false && File.Exists(file)', ['another program is compared']),
 ('shelf: removes what a job needs', shelf, 'if (Unfinished().FirstOrDefault(job => ((string[])["backup"', 'if (false && Unfinished().FirstOrDefault(job => ((string[])["backup"', ['a backup is not removed']),
 ('shelf: an automatic one with a note goes', shelf, 'if (remark.Length > 0) Keep(backup, Files.Number(backup));', '', ['an automatic backup with a note']),
 ('window: found damage waits as unfinished work', window, 'job.Note is { Kind: "check-backup", State: JobState.Failed }', 'false', ['every backup is in one list']),
 ('health: one cause hides the others', health, 'Any(needed => found.Single(one => one.Id == needed).IsGood != true)', 'Any(needed => found.Any(one => one.IsGood != true))', ['each part says']),
 ('health: starts a Linux with unfinished work', health, 'if (part is "starts" && Closed(asked!) is { } why)', 'if (part is "starts" && Closed(asked!) is { } why && found.Count > 99)', ['unfinished work is not started']),
 ('health: asks a Linux of another program', health, 'list.Where(one => Engine.Owner(one).Length == 0)', 'list.Where(_ => true)', ['unfinished work is not started']),
 ('health: nothing is remembered', health, '        engine.Remember(all);\n', '', ['a good check names']),
 ('health: a broken login counts as no internet', health, 'asked!.Id, "root", Internet', 'asked!.Id, "", Internet', ['each part says']),
 ('health: a way without names counts as good', health, 'can.Contains("both") ||', 'can.Contains("both") || can.Contains("addresses") ||', ['the internet is out']),
 ('bin: the note of an old Windows is read as a new one', disks, 'about.Length > 28 && about[0] == 2 ? 28 : 24', 'about.Length > 28 ? 28 : 24', ['disks in the recycle bin']),
 ('bin: a disk that nobody can read is left out', disks, ' ?? Unread(file)', '', ['disks in the recycle bin']),
 ('bin: any file with such a name is a disk', disks, 'Vhdx.IsDisk(file) != false && ', '', ['disks in the recycle bin']),
 ('bin: a deleted disk counts as moved', window, 'found is null or { IsDeleted: true } ?', 'found is null ?', ['a disk that the person deleted']),
 ('window: the check does not reach the list', window, 'else if (all.Of("starts") is { IsGood: false, Problem: { } why }) KeepBroken(all.Linux, why);', '', ['the list says the same as the check']),
 ('folder: a stopped backup still writes into its closed file', pack, 'await writer.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);', 'await Task.CompletedTask;', ['stopped lets go']),
 ('folder: the copy goes where another Linux lies', window, 'engine.Copy(linux, name, engine.FreeFolder(folder), seen)', 'engine.Copy(linux, name, folder, seen)', ['gets a free folder']),
 ('folder: files of the person are not seen', engine, 'Near(all, folder) is null && !IsFilled(folder)', 'Near(all, folder) is null', ['gets a free folder']),
 ('folder: one that Windows protects counts as a missing file', root / 'src/Engine/Files.cs', '2 when Closed(', '2222 when Closed(', ['Windows protects is told apart']),
 ('wsl: Windows Installer may restart the PC', root / 'src/Engine/WslExe.cs', '"/i {package:B} REINSTALL=ALL REINSTALLMODE=a /passive /norestart"', '"/fa {package:B} /passive /norestart"', ['needs a restart of Windows']),
 ('wsl: an error before the restart counts', root / 'src/Engine/Windows.cs', 'catch (Problem problem) when (Engine.IsBeforeRestart(this["restart"])', 'catch (Problem problem) when (false', ['needs a restart of Windows']),
 ('wsl: it asks for a restart again and again', root / 'src/Engine/Windows.cs', 'when (Engine.IsBeforeRestart(this["restart"])', 'when (this["restart"].Length > 0', ['needs a restart of Windows']),
 ('wsl: a stopped command keeps its pipe open', root / 'src/Engine/WslExe.cs', 'End(process); process.StandardOutput.Close(); throw;', 'End(process); throw;', ['lets go of its pipe']),
 ('wsl: a failed repair is in the way of the next one', root / 'src/Engine/Windows.cs', 'old.Replace();', '_ = old;', ['takes the place of one']),
 ('wsl: a second repair begins beside one that runs', root / 'src/Engine/Windows.cs', '.Where(old => !IsHeld(old))', '', ['takes the place of one']),
 ('busy: nobody hears what is busy', engine, '("name", job.Note["name"]), ("waits"', '("waits"', ['takes the place of one']),
 ('download: stays for good', plans, '        Images.Clean();\n', '', ['a download stays a week']),
 ('download: goes while a work needs it', root / 'src/Engine/Images.cs', '.Where(path => !needed.Contains(Path.GetFileName(path)))', '', ['a download stays a week']),
 ('own folder: nobody hears that nothing can be saved there', plans, '? new Problem(Problem.AccessRefused, problem.Detail, ("folder", Data), ("own", "1")) : null', '? null : null', ['nothing can be saved']),
 ('own folder: the list waits for its note', disks, 'catch (Exception error) when (NoRoomHere(error) is not null) { }', 'catch (Exception error) when (error is null) { }', ['nothing can be saved']),
 ('window: a damaged disk shows no way back', window, ' or Problem.NoSpace or Problem.DiskDamaged)', ' or Problem.NoSpace)', ['repairs one that does not start']),
 ('health: a Linux that only reads counts as good', health, 'if ((await engine.Ask(asked!.Id, "root", Writes, [], stop).ConfigureAwait(false)).Trim() == "read-only") throw', 'if ((await engine.Ask(asked!.Id, "root", Writes, [], stop).ConfigureAwait(false)).Trim() == "x") throw', ['each part says']),
 ('window: the list shows the name of the work', jobs, 'HasSwitched && Guid.TryParse(this["made"], out var made)', 'false && Guid.TryParse(this["made"], out var made)', ['plan goes along']),
 ('window: a message that Windows did not take is lost', window, '&& show(row)) engine.Told(row.Linux.Id, DateTime.Now);', ') { show(row); engine.Told(row.Linux.Id, DateTime.Now); }', ['Windows hears of']),
 ('locked: a Linux that WSL saves counts as broken', engine, 'EndsWith("E_ILLEGAL_STATE_CHANGE", StringComparison.OrdinalIgnoreCase)', 'EndsWith("NO_SUCH_CODE", StringComparison.OrdinalIgnoreCase)', ['another program saves a Linux']),
 ('locked: nobody hears that it is the automatic backup', engine, '("saves", IsSaving(job) ? "1" : "")', '("saves", "")', ['is closed and never called broken']),
 ('locked: it stays closed while the written file is checked', engine, ' || job.Note.Facts.GetValueOrDefault("file.bytes", "").Length > 0) return false;', ') return false;', ['is closed and never called broken']),
 ('locked: one that was cut off keeps it closed', engine, 'return File.Exists(Path.Combine(NotesFolder, job.Note.Id + ".lock"));', 'return true;', ['keeps no Linux closed']),
 ('locked: a check of the health calls it broken', health, 'when (part is "starts" && problem.Code == Problem.TargetBusy)', 'when (part is "none" && problem.Code == Problem.TargetBusy)', ['another program saves a Linux']),
 ('locked: the list says nothing', window, 'saves.Contains(linux.Id) ? RowNow.Saving : ', '', ['is closed and never called broken']),
 ('locked: the window waits for the end of the backup', window, 'plans = Quietly(() => RunPlans(closing.Token));', 'await Quietly(() => RunPlans(closing.Token));', ['window looks on while']),
 ('a passphrase with a quote ends its words', root / 'src/Engine/Ssh.cs', r'''value.Replace("'", "'\\''")''', 'value', ['a passphrase reaches Linux']),
 ('the no of a server is a problem', root / 'src/Engine/Ssh.cs', '''if (lines.Any(line => line.StartsWith("said\\t", StringComparison.Ordinal))) return;''', '', ['the no of a server']),
]
wanted = [rule for rule in rules if not only or any(word in rule[0] for word in only)][share[0] - 1::share[1]]
stale = [name for name, path, old, _, _ in wanted if (project / path).read_text(encoding='utf-8').count(old) != 1]
for name in stale: print('STALE ', name)
if stale or not wanted: sys.exit(len(stale) or 'No rule has that in its name.')

shutil.rmtree(place, ignore_errors=True)
desks = queue.Queue()
for number in range(min(int(os.environ.get('PARTS', 4)), len(wanted))):
    shutil.copytree(project, place / str(number) / 'project', ignore=shutil.ignore_patterns('.git', '.work', 'artifacts')); desks.put(place / str(number))

def is_seen(rule):
    name, path, old, new, words = rule
    desk = desks.get()
    try:
        own = {**os.environ, 'WORK': str(desk / 'work')}; engine = desk / 'project/engine'; file = desk / 'project' / path
        source = file.read_text(encoding='utf-8'); file.write_text(source.replace(old, new), encoding='utf-8')
        built = subprocess.run(['bash', 'check.sh', 'no test has this name'], cwd=engine, env=own, capture_output=True, text=True)
        if built.returncode: print('DOES NOT BUILD', name, built.stdout[-300:], flush=True); return False
        run = subprocess.run(['bash', 'few.sh', *words], cwd=engine, env=own, capture_output=True, text=True)
        print('seen  ' if run.returncode else 'MISSED', name, flush=True)
        return run.returncode != 0
    finally: file.write_text(source, encoding='utf-8'); desks.put(desk)

with ThreadPoolExecutor(desks.qsize()) as desk: missed = sum(not seen for seen in desk.map(is_seen, wanted))
shutil.rmtree(place); print(f'{len(wanted)} of {len(rules)} rules, {missed} missed'); sys.exit(missed)
