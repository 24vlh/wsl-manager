# WSL Manager 1.0.0: how a job survives

The contract of the engine in `engine/`. [DESIGN.md](DESIGN.md) says what the app is for. Lines marked **(try)** were not yet seen on a real Windows with all three systems. Everything here is written.

## Rules

1. **Build beside, try, then switch.** Nothing that works is removed before its replacement was started once.
2. **Write first, then act.** A step is noted as *started* before it begins and as *done* after its result was looked up. The note is a small file, written beside the old one, flushed to the disk and then swapped in.
3. **Look, don't assume.** After an interruption the app compares the note with what Windows and Linux really have. A step counts as done only by its proof. The folder of the app can have moved meanwhile, so an entry of Windows that leads into its old place is led to the new one before the job goes on or is undone.
4. **Every step can run again.** If its result is there, it does nothing. If half of it is there, it removes that half and starts over.
5. **Only what is mine.** A distribution is known by the ID that Windows gave it, its name and its folder together. Before a step that stops or deletes something, all three are compared with what you said yes to. If one differs, the app asks again.
6. **One job for each distribution.** Others stay usable. A second lock inside Linux keeps two setups apart, also after a crash.
7. **No secret, no shell text.** Every argument is passed on its own. A passphrase is typed in Linux, never in the app.
8. **What comes from outside is checked.** Images by the SHA-256 of their publisher over HTTPS, the Linux parts by a SHA-256 that is built into the app. An image stays a week in `Images`, so another try is fast, and then goes when the app looks after its plans. What an unfinished job needs stays.
9. **Waiting is only for what passes by itself.** One place asks every server and decides it. No connection and a busy server pass. A server that refuses, or a connection that is not secure, does not, so the job ends there and says why.
10. **A proof belongs to this job.** What Windows or WSL may change at any time afterwards proves nothing. WSL ends a Linux that nobody uses after about 15 seconds, so "started again" is a line in the note and no look at what runs now.
11. **Nothing that runs is closed without a yes to it.** Each program is known by its number and the moment of its start. The person says yes to what they saw. What was started later is new, so the job leaves everything running and asks again. Without anybody to ask, as in a backup by itself, an open window is enough to wait.
12. **Work done meanwhile is part of the job.** Before a job copies a disk, or removes one that it has saved, it opens the file for itself. Nobody can start that Linux then. When the program was gone in between, a stamp of the disk shows whether somebody worked in it, and then it is saved or copied once more before the old one goes.
13. **Giving up never deletes work.** From the moment when the person can open the new state under its usual name, a job goes only forward. What fails before that puts itself back.
14. **No access in silence.** What a job opens is said before it starts, and the person can choose otherwise.
15. **A path is no proof.** A job can go on after days, and then another stick can have the same letter with the same folders. So the drive of each folder is written down by the ID that Windows gives it, at the moment when the person says yes. On another drive nothing is started, written or deleted: the job waits for the right one, or it is given up and says what stays behind on the drive that is gone (`left`).
    The right drive does not mean the right file. Windows gives every file a number, and a new file under an old name has another one. The number of each file is written down at the yes, or as soon as the job has made it. To delete or rename a file, the engine opens it so that nobody can exchange it, compares the number and acts through that same opening. A file with another number stays where it is, and nothing is written over. A disk that is read or copied is compared in the same way while it is open. On a stick with exFAT or FAT a file has no lasting number, so there the moment when it was made counts. The picture for the Start menu is the one exception, because WSL draws it anew itself.
16. **Windows never gets a disk of the person to delete by accident.** The command that takes a Linux off the list deletes the disk to which its entry leads. So the entry leads to an empty folder of the app first, and the engine deletes the disk itself through the opening of rule 15. Only when WSL still holds the disk of a Linux that is being removed, its own command deletes it, because nobody can exchange a disk that WSL holds and only WSL can let go of it. A drive that comes back in that very moment changes nothing.
    After the change-over of a job the person may have worked in the new Linux. When its disk is not there on going on, the job waits and never makes another one. And an old disk goes only while its backup is there.
17. **Everything that changes a Linux runs as root from the start, never through sudo.** The sudo of Ubuntu 26.04 stops for good when a program reads its output and what it runs touches the terminal.
18. **Backups by themselves remove only their own kind.** What the person made, or what was saved before an update or before going back, goes only when the person removes it. An automatic one becomes theirs as soon as they write a note for it.

## Two stages

**Stage 1, only Linux.** Ready to use after 1 to 3 minutes and the download.

| Step | Proof that it is done | If it is half done |
| --- | --- | --- |
| WSL is there | `wsl --version` answers with 3.0.5 or newer, and Windows has the services vmcompute, HNS and, from 11 22H2 on, vfpext. They come only with the restart, and WSL says so only in words with exit code 0 | Windows installs it again, for each way to a new Linux: installing, from a backup, from a disk. After the restart Windows opens the program once by itself (RunOnce of the person), and the job goes on without a new question |
| Image | SHA-256 of the publisher | The download goes on where it stopped |
| Create | ID, name and folder in the list of Windows, the disk file is there | The folder holds the number of this job. Then, and only then, both are removed and the step starts over |
| Make it ready: login, sudo, settings, no questions at the first start | The short script reports its last line | It runs again. It needs no internet |
| Try it | It starts, and the login is yours | The same step again |

**Stage 2, developer tools.** A job of its own. You can add it at once or later. Linux works before, during and after it. If it fails, only the tools are missing, and the job goes on with the part that is missing.

## The other jobs

| Job | Steps | What is safe at every moment |
| --- | --- | --- |
| Back up | Look for space, stop it, save into an unfinished file, read it again, give it its name, start it | The original isn't changed. A file has its final name only when it was read again |
| Back up the whole disk | Look for space, stop it, copy its disk into an unfinished file, start it, read the copy again, write its description, give it its name | The original only stops while its disk is copied. The file has its name only when it was read again. Such a file is a backup like any other: it is only copied back, never used where it lies, and the search for a missing disk passes it by |
| Give another name | Stop it, give it the name, start it once, write down the new name for its backups | When it does not start it gets the old name again. A backup says the name of its day, so the list of backups keeps which name came after which. A backup of another Linux that gets the old name later is not among them |
| Go back | Look for space, stop it, create the earlier state beside, try it, switch, try it again, back up the one from before, read that backup again, remove the one from before | Until the switch, the present one is unchanged. After it, the person works in the earlier state, and the one from before stays whole under another name until its backup was read again |
| Move | On the same drive: stop, switch. To another drive: look for space, stop it, give the new folder the rights of the old one when that was chosen, copy, read the copy again, switch, delete the old file | On another drive two complete files until the new one has started. On the same drive one whole file that only changes its place |
| Copy | Look for space, stop it, give the new folder the rights of the old one when that was chosen, copy its disk, start it again, read the copy again, add it under its name, login, try | The original only stops while its disk is copied |
| Open a backup beside | Look what kind of file it is, create under a new name, give it its login, try it | The original isn't touched. An archive of another program works too: `.tar`, or packed with gzip, xz, zstd or bzip2. Its content decides, not its name. Only a backup of this app can be checked before |
| Check a backup | Read it to its end and compare it with its checksum | It is only read. Without a checksum it is said that it can be read, and no more. Damage is the answer and no unfinished work, and the backup is marked |
| Save a backup to another folder | Look for space, copy into an unfinished file, read the copy again, write its description, give it its name | The backup is only read. The copy has its name only when it was read again. A file with the same name is never replaced |
| Take files out | Look through the backup and choose, copy into an unfinished folder, give it its name | The backup and every Linux stay as they are. Nothing is written over: a name that Windows forbids, or that differs only in capitals, gets another one, and the job says how many. Links and devices are left out and counted. A damaged backup gives no files |
| Free up space | Look, clear loaded packages if wanted, stop it, `--compact`, start it | Windows checks the files itself first. The interface offers a backup when there is no fresh one. It cannot be stopped in the middle, because the service of WSL goes on even without its command |
| Remove | Compare ID, name and folder, look what else lies in the folder, remove, look again | Other files in the folder stop it, because WSL 3.0.5 can delete folders beside it |
| Use a missing disk | Look whether the old place is still empty and the disk is the one that the person saw, then switch | Nothing is copied or deleted. If it does not start from there, the entry is as before |
| Add a disk | Look whether it is the disk that the person chose and no other Linux lies there, put it on the list in its place, give it its login, try it | Nothing is copied. The disk is of the person, so an entry that is half made leads to an empty folder before it is removed. A disk without a Linux is refused |
| Bring a disk in as a copy | Look whether it is the disk that the person chose and whether there is room, copy it, read the copy again, put the copy on the list, give it its login, try it | The disk of the person is only read, so it can stay on a stick or go with it. A disk that another program has open is not read: the job waits and goes on later |
| Take off the list | Lead the entry to an empty folder of the app, remove it | The disk is never deleted. `wsl --unregister` deletes the disk that its entry leads to, and a drive can come back in just that moment |
| Install another version of WSL | Load the installer that Microsoft publishes at GitHub, compare its size and SHA-256, look at its signature and that it is WSL, install it with the yes of an administrator, ask WSL for its version | Nothing is installed from a file that differs. Every Linux stays as it is and only stops. A file of the person is looked at in the same way, without the SHA-256 |
| Save an installer of WSL | Load it into an unfinished file, compare it, give it its name | It is only saved. It has its name only when it is whole |
| Repair the network of WSL | Shut WSL down, start the service `hns` of Windows again with the yes of an administrator, start a Linux and read which network it has | WSL asks this service for its network when the first Linux starts, and takes a substitute when it gets none. The service keeps that network only while it runs. When the substitute stays, the job waits for a restart of Windows and looks once more after it |
| Names in Linux (written) | `wsl-disk.py names`, the choice of the person, then `free` for each | Looked for only in a Linux that runs, together with the updates. Nothing is ticked beforehand, and the sure ones stand on top. The engine looks again before each one. A folder with files, a connected disk or a line of someone else in `/etc/fstab` stays |
| Start afresh with your files | Back it up, count what the person has, create a new Linux beside it, bring the chosen files and the volumes of Podman, try it | The old one is only read and stays until the person removes it. Everything comes out of the backup, so a stop or a full drive never leaves half of it in the old one. Programs and settings of the system do not come along, and the app says so before |
| Developer tools, the complete setup, browsers for tests, Android | Look what is there, install, look again. The scripts of `wsl` do the work, see [TOOLS.md](TOOLS.md) | Each can run again and does only what is missing |
| Another version of a tool | Look what is there, move this one package to the line that the person chose, start it, and keep the line for later updates | Only this tool changes. For Node.js, pnpm and what stands on it are looked at afterwards and repaired if they need it. When it fails before the version came, the line from before counts again |
| Update the programs in Linux | Download, install, check. With `apt` or `dnf`, and the same commands as the scripts of `wsl` | The download ends at any moment and goes on where it was. Installing ends by itself, because half a package leaves Linux in disorder. After a crash Linux finishes what was begun |

**The switch is one step with its own way back.** Going back and moving change what the person opens under the usual name. The step changes the names or the folder and starts the new one at once. If it does not start, the step puts everything back by itself, the old one runs again, and the job can be tried once more or given up. If the program or the PC ends in the middle, nobody can know whether the person has worked in the new one since. So the job then only goes on, and the step decides again. Before, giving up stayed possible until the old one was removed, and it would have deleted that work.

**What runs in a Linux** (`Uses`). One short script reads `/proc` in less than a tenth of a second and needs no program that a small system leaves out. The engine makes from it what the person calls their programs: `npm run dev` in `/projects/shop`, `python3 train.py` twice, `postgresql` on port 5432, Visual Studio Code. What only carries another program, such as a shell or `sudo`, is not named, and neither are the parts of the system. Of the words behind a command only the name of a script leaves Linux, because the others can hold passwords. A Linux that is stopped is never started to find out. `EndsWithWsl` gives the same for everything that ends when WSL is updated or shut down.

**One that can't say what runs in it** (`LinuxUse.Unknown`). It hangs, or no program can start in it, and Windows calls it running all the same. A healthy one answers at once, so after 30 seconds the person is told that nobody can name what runs. The yes to that counts for whatever it is. So a broken Linux can be saved, taken back to a backup and removed like any other. A backup by itself leaves it alone. When a Linux doesn't start again after a job, that is written down, and the job still ends.

**Other disks in a Linux.** A backup holds only the disk of this Linux. `Uses` names the folders that lie on another disk, on the network or in Windows. The app remembers them, and the description beside each backup names them too.

**A Linux of another program** (`Owner`). Docker Desktop, Rancher Desktop, Podman and NVIDIA AI Workbench keep one in the same list. It is known by its name or its folder. No job changes it, and nobody asks inside. It can only be removed, because a program that is gone may have left it behind.

**WSL keeps the disk of a Linux that was stopped.** Read in the public source of WSL 3.0.5 and seen in the VM: `--terminate` and `--export` leave the disk attached until the whole machine of WSL ends. Until then nobody can read, move or delete the file. `--unmount` refuses the disk of a Linux, and `--shutdown` would close every other one. Only `--manage NAME --compact` gives back a single disk, before it makes the file smaller. So move and copy run it when the file is not free. That takes longer on a large disk and leaves less to copy. The jobs hold the file from then on until the new one has its place.

**A disk is known by the ID in its own file.** Every VHDX carries one, in the item *Page 83 Data* of Microsoft's published format. It stays when the drive gets another letter or the folder another place. `Look` gives the list with the state of each disk and remembers the ID, the size and the day in `Data/Disks.json`. `FindDisk` then goes through all drives in and at the PC, folder by folder from the top, and tells three things apart: **the same** disk, an **older** copy of it, and, when the app has never seen the missing one, disks that **perhaps** are it. Another disk is not offered. One in the recycle bin is named as such and has to be restored first. While WSL holds a disk, its file cannot be read, so Windows is asked for the ID (`OpenVirtualDisk`, only to get information). *(try)* The ID of real disks of WSL, while they are in use and after `--compact`.

**How the places change (try).** Windows has no command for a new name. It reads the name and the folder from its list at each use, so the engine changes them there while this Linux is stopped, together with the entry in the Start menu and the profile of Windows Terminal, which keep the old name and picture otherwise. On 25 December the name worked with Ubuntu on WSL 3.0.5. CentOS, Debian and the folder are open. WSL itself does the same for `--manage NAME --move`, but copies to another drive without progress and without comparing. If a system refuses: add the file with `--import-in-place`.

**The switch "Keep Linux running"** (`Idle`). WSL ends a Linux about 15 seconds after its last program. Two lines in `.wslconfig` of the person turn that off for all of them: `instanceIdleTimeout=-1` in `[general]` and `vmIdleTimeout=-1` in `[wsl2]`. The first one alone is enough, because the second counts only while no Linux is open. So the switch shows on as soon as the first one is there, and it writes both. The scripts of `wsl` write the same two lines, so there is no second state. Everything else in the file stays, and the file before is kept beside it. A file that is a link or not UTF-8 is left alone. Other times that somebody wrote show as **Set by hand**. It counts from the next start of WSL.

**A copy has the same logins, passwords and keys as the original.** The interface says so.

## Backups by themselves

A plan belongs to one Linux: where to, one day of the week or every day, and how many stay. It lies in `Plans/ID.json` beside the notes of the jobs. The person turns it on, and nothing turns it on for them.

- **When one is due.** From midnight of its day until one is made. A PC that was off on Sunday makes it on Monday. The day on which the plan was turned on doesn't count as missed.
- **It is an ordinary backup job.** It has no yes to close anything. So a Linux with a running program or an open window is left alone, and the plan remembers since when it waits. The next look tries again.
- **The drive is the one from the yes.** The plan keeps its ID. Another stick with the same letter gets nothing.
- **What it may remove.** The plan lists the files that it made, each with its number. When more are there than should stay, the oldest of these goes, through the same opening in which its number was read. A file that was moved, renamed or exchanged falls off the list and is the person's from then on. While its drive is away, nobody can tell, so it stays on the list.
- **A new one counts first.** An old backup goes only after the new one was read again and stands on the list. When the new one fails, nothing goes. The order is that of the list, because the clock of the PC can have been wrong. When the person chooses a smaller number, the oldest go at the next look, so the panel names how many before they save it.
- **Cut off.** The plan writes down the job before it begins. The next look finds it: finished ones are put on the list, others go on or are given up.
- **One fails, the others go on.** Each plan is looked at by itself and keeps the reason of its last failure. A plan that cannot be read is a problem of its own and never counts as turned off, because the person relies on their backups.
- **Unfinished work of the person comes first, and they hear of it.** A job that runs is left alone without a word, because the next look comes to it. One that was stopped or failed can wait for weeks, so the plan then keeps `target-busy` as its reason. Only a backup of the person that failed before its file was written is given up for the automatic one, because it holds nothing. Its page can try it again afterwards.
- **Windows starts the look** once an hour with a task of the person, with their ordinary rights. The panel says so before they turn it on. There is one task as long as there is a plan, and none afterwards. Its name lies beside the plans, so a moved folder keeps it and only the path is corrected. It ends by itself after a year in which nobody looked, so a deleted app leaves nothing for ever. An open window looks once an hour too. When Windows refuses the task, that is the only way, and the panel says it. The one start after a restart of Windows keeps its name in `NextStart.txt`, for the same reason.
- **Going back** gives the Linux a new ID in Windows. The plan and its list go along. Removing a Linux ends its plan, and its backups stay.

## What can happen, and what the app does

| What happens | During a job | When the app is there again |
| --- | --- | --- |
| **App closed** | It asks: keep going, minimise, or stop at a safe point | The job waits in its row: Continue |
| **App crashed** | The commands that it started end with it. The lock in Linux shows whether something still runs there | Compare note and truth, then: Continue. Nothing is started without you |
| **PC restarted, power cut** | | The same. A download and a copy are read again before they count |
| **WSL shut down,** by you, Windows Update or another app | The command ends without its last line. The app says "WSL was stopped from outside" and repeats the step once by itself | Continue |
| **No internet** | Download and tools wait: "Waiting for the internet". They go on by themselves when it is back. After 10 minutes the row offers Stop | Continue |
| **The publisher's server is busy** | It waits for `server`, asks less and less often, up to once a minute, and goes on by itself | Continue |
| **The server refuses, or the connection is not secure** | The step ends with its reason. Nothing was made | Continue tries it again |
| **Drive almost full** | Before: space is counted with a reserve. During: under 2 GB the job pauses before Windows refuses. Reports of damaged disks begin exactly there | The row says how much is missing, and on which drive there is room |
| **Backup drive gone** | The unfinished file is given up, the distribution starts again | Try again, or another folder |
| **A distribution doesn't answer** | Every short script has 3 minutes, every short command of Windows 2. Then the step ends with `no-answer` and the row says so | Three ways, never by itself: wait, stop this one, shut down WSL with the names of the others |
| **The target was changed meanwhile** | ID, name or folder differ: the job stops and changes nothing | It shows what differs |

## Flows: what is asked, what the engine gives, what can go wrong

The engine asks nothing by itself. An interface collects the answers, starts the job and shows its progress. Everything that cannot work is refused before the first note is written, so a refusal leaves nothing behind.

| Flow | The person decides | The engine gives for it | Refused at once | Can happen on the way |
| --- | --- | --- | --- | --- |
| **Install** | System and its version, name, drive or folder, login, whether it is asked for a password as administrator, default or not | The version of WSL, the names and folders in use, free space for each drive, the size of the download | `name-taken`, `name-wrong`, `folder-used` | `permission-declined`, `restart-needed`, `no-space`, `server-refused`, `not-secure`, `image-damaged`, `linux-failed`. Without internet, or while the server is busy, it waits |
| **Back up** | Folder, a remark, a small file or the whole disk as VHDX | Whether it runs and will be stopped, the size of the disk as the most it can take, free space | `target-changed`, `target-busy`, `first-generation` | `disk-missing`, `no-space`, `drive-gone`, `backup-damaged` when the file differs on reading again |
| **Open a backup beside** | The backup, a name, a folder | What the description says: name, system, login, day, remark, sizes | `name-taken`, `folder-used` | `backup-unknown`, `backup-damaged`, `no-space` |
| **Look at the backups** | One folder for all of them, if the proposed one does not fit. Another remark, or that one goes | Every backup with name, day, size, remark and what is not in it, who made it, what it can be compared with and when it was checked. One on a drive that is not connected is named from the last look. One that was read and found wrong is marked until it was read well again | `drive-gone` for a folder on a drive that is away. For a new remark and for removing: `target-changed` when another file has its name now, `target-busy` when a job needs it | |
| **Check a backup** | Nothing | Whether it is whole, or only that it can be read when nobody noted a checksum | `checksum-unreadable`, `drive-gone` | `backup-damaged` |
| **Rename** | The new name | Whether it runs and will be stopped. The disk, the plan and the backups come along | `name-taken`, `name-wrong`, `target-changed` | `linux-failed` when it does not start. It has the old name again |
| **Try a backup** | The backup, a folder | The room that it needs. No other Linux is touched | `folder-used`, `checksum-unreadable`, `backup-unknown` | `backup-damaged`, `backup-differs`, `no-space`. The trial goes away with giving up |
| **Save a backup to another folder** | The folder | The size, free space | `backup-there`, `checksum-unreadable`, `drive-gone` | `no-space`, `backup-damaged`, `copy-damaged` |
| **Ask about missing backups** | "Leave it", or do something about it | A Linux without any backup, and automatic ones that are missing for three days, because it is always in use or because they fail. Windows says the second kind once a week while no window is open. "Leave it" counts for this one reason | | |
| **Single files, to Windows** | The backup, what was ticked, a new folder | The files of the person first, all others one press away | `folder-used`, `backup-unknown` | `backup-damaged`, `no-space`. The folder has its name only when everything is in it and the backup was read to its end |
| **Single files, into the Linux** | The backup, what was ticked | The new folder in the home of its login. A number comes behind the name when it is taken | `target-changed`, `target-busy`, `backup-unknown` | `backup-damaged`, `no-space`, `linux-failed`. The files keep names, links and rights, and belong to that login. Nothing is written where it may not write |
| **Go back** | The backup, the folder for the restored one, the folder for today's backup | Both states side by side with their days, the space for two at the same time | `target-changed`, `target-busy`, `folder-used` | Everything from backing up and opening beside. The backup is read to its end before anything closes, so a damaged one costs nobody an open program. Until the switch the present one is untouched |
| **Move** | The new folder, also on another drive, whether the rights of the folder stay | Free space for each drive, whether it stays on the drive and is done at once | `target-changed`, `target-busy`, `folder-used` | `no-space`, `drive-gone`, `copy-damaged`. When the new place does not start, the old one is back |
| **Copy** | A name, a folder, whether the rights of the folder stay | The size, free space, that logins and keys are the same | `name-taken`, `folder-used` | `no-space`, `copy-damaged` |
| **Free up space** | Whether loaded packages go | Size of the disk and of the files in it, the day of the last backup | `target-busy` | `disk-missing`, `windows-failed` |
| **A disk is missing** | Which disk, or that the entry goes: yes, then the name | How the disk was when it was seen last, every find at once with size, day and whether it is the same, the last backup | `target-changed` when the disk is there again, `disk-missing`, `folder-used` | `target-changed` when the old one came back or another file took its place. `linux-failed`, and then the entry is as before |
| **Remove** | Yes, then the name | Folder, size, the day of the last backup, other files in the folder | `name-wrong`, `target-changed` | `other-files`. Nothing is deleted then |
| **Names in Linux** | Which ones go. None is ticked at first | For each folder: state, sure or probable, who made it, since when, owner, what lies in it. The same facts as in WSL Disk Manager | `target-changed`, `target-busy`, `tool-missing` | `target-changed` when a folder is not as the person saw it. `no-answer`, `linux-failed` |
| **Access** | The right of a login, a password in the window of Linux, which key goes | Logins, rights, rules, keys and the SSH server, as above | `password-missing`, `target-busy`, `tool-missing` | `target-changed` when a key is not as the person saw it. `not-proved`, `no-answer` |
| **SSH** | One key, server, tunnel or Git account of a login. Programs only when they are missing | `~/.ssh` of the login, without a passphrase or a private half | `target-busy`, `ssh-refused` | `no-internet` when OpenSSH has to come first. The no of a server is an answer with its reason and no problem |
| **Start it again** (`Repair`) | Nothing. The panel says what is wrong and that programs in it end | The cause and the exact words of Linux, the last backup as the other way | `target-changed`, `target-busy` | `disk-missing`, `no-space`, `linux-failed`, `no-answer`. One that answers meanwhile is not ended. Each further try ends it anew |
| **Convert** (`ConvertOld`) | Nothing | That its files stay as they are | `target-changed`, `target-busy`, `belongs-to` | `in-use`, `no-space`, `folder-used` when a disk lies there that is not of this job, `windows-failed` when Windows has no WSL 1 any more. It can be stopped, and then everything is as before |
| **Check how WSL is** | Which Linux to start, or none for the default | Seven findings in a fixed order, each good, wrong or left out, with the time and the Linux. `LastCheck` has them again later | Nothing. A Linux with unfinished work is left out with `target-busy` | `no-wsl`, `old-wsl`, `disk-missing`, `no-space`, `linux-failed`, `disk-damaged`, `read-only`, `no-internet`, `substitute-network` |

**What an installation opens is said before it starts.** It creates one login with the name that the person typed, and that login administers this Linux with `sudo`. How is a choice that the engine has no default for, so an interface cannot forget to show it:

| Choice | What it means |
| --- | --- |
| **Asks for nothing** | The login has no password. This gives nobody more than before: whoever uses this Windows account can open every Linux as root anyway |
| **Asks for a password** | The person chooses it right after the installation. Until then `sudo` refuses, everything else works |

**A password is typed in Linux, never in the app.** The engine opens a window in which `passwd` of Linux asks twice. It never sees what is typed, and Linux keeps only the hash in `/etc/shadow`. A window that was closed, or two different entries, change nothing. The interface says so and offers the window again.

**One list says who can open and administer a Linux** (`Access`): its logins with their right as administrator and whether a password opens them, the rules of `sudo` with their files, the SSH keys that open it, the private keys that lie in it with or without a passphrase, and whether an SSH server starts with it. No hash and no private key leaves Linux. The right is what `sudo` itself answers, so rules of others count too. From the list the person can change the right, choose a password, and take back a key. The app writes its rule into one file that `sudo` reads last, `/etc/sudoers.d/99-LOGIN`, and never touches the rules of others. If a rule of somebody else still wins, the engine says `not-proved` and claims nothing. Deleting a login is not offered, because its files would go with it.

**SSH lies in the Linux of the person and works without this app** (`Ssh`). `ssh.sh` writes only into `~/.ssh/jsy-linux`, one `Include` line in `~/.ssh/config` and, only when a key asks in the first window or a tunnel starts without systemd, a marked block in `.bashrc`. A passphrase reaches it through its input, never as a value, because every program can read those. A kept one is encrypted, and what opens it lies in the same login. Keys and tunnels of SSH Manager and of `wsl` are read and never changed. `bash engine/ssh.sh` tries all of it against a real server in Debian, Ubuntu and CentOS, with and without systemd.

**After a backup is saved, Linux starts again at once,** if it ran before. WSL ends it again after some seconds when nobody uses it, as always. Reading the file again takes about as long as saving it, and nobody has to wait for that. The backup counts only afterwards.

**What says that a backup is whole** (`Checksum`, `Proof`). Four cases, and each has its own words. *Own*: the description of this app holds the SHA-256 of the files in it. *Beside*: a file `NAME.sha256` or a list `SHA256SUMS` lies beside it, as many programs write it. *None*: nobody noted anything. *Unreadable*: something was noted and can't be read, and then no job uses the backup. A job writes down the checksum at the yes, so nothing else can take its place later.

**A file that somebody else made** (`IsForeign`). In Linux its programs reach the files of the person in Windows. So every call that uses it is refused with `not-trusted` until the person said yes to just that. The same goes for a backup of this app without a checksum. A disk of this app changes with every start, so it has no checksum and needs no yes.

**Checking how WSL is** (`Checkup`). Six parts: WSL, disks, space, start, login, internet. A part is left out only when one that it needs is wrong: the start needs WSL, and login and internet need the start. So two separate causes are both named, and one cause is named once. The start and the internet are asked as root, because a broken login says nothing about them. It starts one Linux, never one with unfinished work, because the job may have stopped it on purpose, and never one of another program. The last check that came to its end lies in `Data/Linux/Check.json`. It runs only when the person asks.

**Disks that can't be used as they are.** `FindLinux` also gives the ones in the recycle bin and the ones that nobody can read, because another program keeps them open or they are damaged. A file that can be read and is no disk is not named. For a deleted one, Windows keeps a file `$I…` beside `$R…` with the path from before. The engine reads it and changes nothing there: only Windows restores a file.

**The backup knows its own login and system.** They are read from the files inside while it is read again. No Linux has to be started for it, and it is right also for one that was not made by this app.

**The restored Linux moves to another folder.** Two disks have to exist at the same time until the new one was started, and Windows ties a Linux to its folder. The interface proposes the folder.

**The disk tool is a fixed copy.** `Linux/wsl-disk.py` is the file of WSL Disk Manager, unchanged, SHA-256 `5894a92e…a4362c4ec`. The digest stands in the engine and is compared twice: when the engine reads its copy, and in Linux before the file runs. It goes in as text, always as root, and nothing of it stays there. Its tests stay with its owner. The rest of the Linux parts comes from the final candidate of `wsl`.

**A backup that is opened beside knows the same data disks.** Its files have the same lines for them. *(try)* The run with a data disk has to show what the tool does when both start.

### What an interface shows of a job

One record at each change, at most ten a second: the steps with their state, seconds and amounts, what it waits for, whether it can be stopped now, whether it can still be given up, and the problem. An amount is marked as an estimate where nobody can know the whole, for example while saving, where the disk is only the upper limit. A percentage may stand there only for the others.

A job from before the last start of the program is only listed. It goes on when the person says so.

### Every problem and the way out

| Code | What it means | Way out |
| --- | --- | --- |
| `no-wsl`, `old-wsl` | WSL is missing or older than 3.0.5 | Install or update it. Windows asks for permission |
| `permission-declined` | The question of Windows was answered with no | Ask again when the person wants it. Nothing changed |
| `restart-needed` | Windows finishes the installation at its next start | Restart. The job is listed afterwards |
| `name-taken`, `name-wrong` | The name is in use, or Windows does not take it | Another name. The engine says who has it |
| `folder-used` | Other files or another Linux are in the folder, or it lies inside of one | Another folder |
| `no-space` | Less than needed, with 2 GB that always stay free | Facts: free and needed. Another drive, free up space, then go on |
| `drive-gone` | The drive is not connected, or another one has its letter | Connect the right one and go on, or give up. What stays on it is named |
| `no-internet` | Names are not found in Linux. Fact: whether addresses can be reached | With addresses: the name service of this Linux. Without: the internet of the PC |
| `server-refused` | The server of the publisher, or the proxy of a company, answers with no. Facts: address, status, which of the two, and `busy` when it only does not manage now. The installer of WSL has no code for it, so the number is read from its sentence, for example "Gateway timeout (504)" | When it is busy, a few minutes later. Otherwise later, or ask the person who runs the proxy |
| `not-secure` | The certificate of the server is not right. Mostly the clock of the PC is wrong, or a program reads the connection | Look at the date and time of Windows, then go on |
| `access-refused` | Windows does not let the app into a folder. Mostly its protection against ransomware, or a folder of another account. Fact: the folder | Open the page of Windows Security where the person allows the app, then try again |
| `access-refused` with the fact `own` | The app can save nothing in its own folder, for example below "Program Files". It opens and shows everything, and begins no work, because without a note nobody could go on after an interruption | Move the folder of the app to one that the person made |
| `read-only` | Linux starts and answers, and nothing in it can be saved. Its disk is full or has errors | A backup first, then shut WSL down and check again. When it stays, an earlier backup |
| `substitute-network` | The usual network of WSL did not start, so WSL took another one. Pages and servers in Linux can stay unreachable from Windows. Fact: which mode. Who chose this network in `.wslconfig` gets no such finding | Repair the network of WSL. When that does nothing, a restart of Windows with Restart. Both help often, not every time, and the cause is not known. Then the setting "The same as Windows" is another way |
| `needs-login` | This Linux has only root, and the work needs a login of a person | Make one in Linux first |
| `other-account` | The disk belongs to another account of this PC, which may use it | Bring in a copy |
| `disk-in-use` | Windows, a virtual machine or another program has this disk connected | Disconnect it there, then go on |
| `disk-damaged` | Windows cannot read this disk. It is damaged, or it holds no Linux | Another disk, or a backup. Nothing is deleted. For a Linux of the list the window leads to its last backup |
| `needs-linux` | The archive is packed with xz, zstd or bzip2, which only Linux unpacks | Open it beside and copy the files there |
| `not-linux` | The disk holds no Linux. Fact: the file | Choose another file. Nothing was changed |
| `not-installer` | The file is no installer of WSL from Microsoft, or its signature is not right. Fact: the file | Another file. Nothing was installed |
| `no-folder` | There is no such folder in this Linux. Fact: the folder | Another folder |
| `image-damaged` | The file differs from the SHA-256 of its publisher, twice | Try later. Nothing was made |
| `backup-damaged` | The content differs from when it was saved | Another backup. A damaged one never becomes a Linux |
| `copy-damaged` | A copied disk differs from its original when it is read again. Mostly the drive or its cable | Another drive. The original is unchanged |
| `backup-unknown` | The file is gone | Find it, or another one |
| `checksum-unreadable` | A checksum was noted for this backup, and it can't be read. Facts: the file, the file with the checksum | Get that file again from where the backup came from. Without it nobody knows whether the backup is whole |
| `not-trusted` | Another program made the file, or it has no checksum, and nobody said yes to that. Facts: which of the two | Say it to the person, and go on only with their yes |
| `backup-differs` | A Linux that was made from the backup has other files than the backup | Another backup. The fact `path` names the first file and `count` says how many |
| `backup-there` | A file with this name is in the folder already | Another folder. Nothing is replaced |
| `target-changed` | ID, name or folder differ from what the person said yes to | Show both, ask again with a new job |
| `in-use` | Programs run that the person did not say yes to. Facts: their names, the number of open windows | Show them and ask, or wait until nothing runs. Nothing was stopped |
| `changed-meanwhile` | Somebody opened the Linux after it was saved or copied | Go on: it is saved or copied once more |
| `belongs-to` | The Linux belongs to another program. Fact: which one | Use that program. Only removing is possible here |
| `ssh-refused` | Linux did nothing about SSH, because something in the way of it stands in the fact `reason`: `passphrase-wrong`, `name-taken`, `name-wrong`, `not-a-key`, `there-already` (fact `same` names the key), `in-use`, `of-autoadd`, `manager-signs`, `port-taken`, `goes-in-circles` and others | Correct what the reason names. Nothing has changed |
| `target-busy` | Another job for this Linux is open. Fact: which one. `saves` says that its automatic backup is being written, also by another program of this folder. Windows opens no Linux while it is copied and answers `E_ILLEGAL_STATE_CHANGE`, which gives this problem too and never a broken Linux | Go to that job, or wait until the backup is written |
| `disk-missing` | The list of Windows has it, the disk file is not there | Its own flow: the app looks for it, connect the drive, choose the file, use a backup, or take it off the list |
| `first-generation` | WSL 1 keeps files in a folder and has no disk | `ConvertOld`: Windows converts it. The old one is whole until the new disk has its place |
| `other-files` | Files of the person lie beside the disk. Fact: which ones | The person moves them. The engine never deletes them |
| `stopped-outside` | WSL was shut down twice during the same step | Go on when nothing else uses WSL |
| `no-task` | Windows does not let the app start once an hour | Try again, or leave the window open. Then it looks itself |
| `plan-broken` | The file of a plan for backups by themselves cannot be read | Turn it on again. The backups stay |
| `no-answer` | Linux says nothing for 3 minutes, or the service of WSL for 2 | Wait, stop this one, or shut down WSL. Never by itself. The job goes on afterwards at the same step |
| `tool-missing` | A program is not installed in this Linux. Fact: which one | Install it there, with the command beside it. Without Python no disk tool has worked in it |
| `password-missing` | A login shall be asked for a password that it does not have | Choose one first, in the window of Linux |
| `linux-failed`, `windows-failed` | A command ended with an error. Detail has its exact words | Go on tries the step again. The words can be copied |
| `not-proved` | A command said yes, but its result is not there | The same. It is a mistake to look into |

## Tests

**On every change, in a few minutes and without WSL** (`engine/check.sh`). A WSL in memory takes the place of Windows. Each job runs once, and every write, command and download is counted. Then the job starts anew for each of these moments, and the power is cut there: before, in the middle of and after it. A new program goes on or gives up, also when it is cut again itself. Afterwards the job is complete, or everything is as before with no file left. At every cut the person still has a complete Linux of today or its complete backup, and the neighbour is unchanged. On 31 December 2026 that were 36,041 cuts in 491 tests, all passed. After every cut of a job that uses a stick, another stick with the same letter is plugged in, or the right one with files of somebody else under every name that the job knows. The same exchange happens at each moment while a job runs. None of those files is ever changed. In two of them somebody works in the Linux at each moment while it is moved or taken back, also while the program was gone, and that work is always there afterwards. The WSL in memory behaves like the real one where that has misled the engine: it ends a Linux that nobody uses, it keeps the disk of one that was stopped, and its servers refuse a program without a name.

**On every build of the window** (`app/build.sh`). The compiled window is searched for every operation of the engine, every fact that it returns, every part of the check and every mode of the scripts. One without a way stops the build, unless `engine/tests/ways.txt` names it with the reason. So nothing that the engine can do stays hidden from a person.

**In the three real systems, without Windows and without a VM** (`engine/systems.sh`). The files of the publishers become containers without rights and without a network. The jobs of the engine install, save, restore and remove them, and every script for Linux meets the real shell, tools and files. This finds what differs between Debian, Ubuntu and CentOS in minutes. WSL itself, the registry and the disk files stay for the VM.

**On a real Windows, for each candidate** (`engine/vm/`). All three systems are installed, saved, changed, opened beside, taken back and removed. The program is killed while it saves, restores and installs. WSL is shut down under it. A damaged backup, a wrong name and other files in the folder have to be refused.

**Times of the first run,** 25 December, in a VM with 4 processors and 8 GB, beside three other busy VMs:

| Job | Debian | Ubuntu 26.04 |
| --- | --- | --- |
| Install, with the download | 38 s | 48 s |
| Back up 1.3 GB of files into 530 MB | | 79 s. Linux could be used again after 44 s |
| Open the backup beside | | 54 s |
| Go back, with a backup of today | | 183 s |

## Who does what

- **App, .NET:** everything on Windows, the notes, the locks, stage 1 with its short script.
- **The Linux part of `wsl`, one fixed version with checked files:** the developer tools. [TOOLS.md](TOOLS.md) says what the app expects from it.
- **`wsl-disk.py` of WSL Disk Manager, a fixed copy with a checked digest:** old folder names. WSL Disk Manager owns that file. Never change the copy.
