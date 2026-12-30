# WSL Manager 1.0.0: what it is for, and how it is built

## Who, when, what

| Moment | What the person wants | Answer of the app |
| --- | --- | --- |
| New PC | Linux, ready to work | One page, one press. WSL included. Developer tools are a choice of their own afterwards |
| New PC, old Linux | Everything back | The app finds disks and backups on the drives and offers them together |
| Every day | Open it, and know if all is well | One list with one sentence on top |
| Now and then | No worries | A backup with one press, or by itself every day or week |
| Something broke | Back to an earlier day, or one file | Go back, open the backup as a second Linux, or take single files out |
| The drive is full | Space | Make the disk smaller, or move Linux to another drive |
| Its disk is gone | To find it | The app looks on every drive. If the drive only got another letter, the row says so. If the disk is in the recycle bin, it says that and opens the bin |
| Before something important | To know that a backup is good | Every backup on one page, also of a Linux that is gone. Check it, save it elsewhere, write a note, remove it |
| Something is odd | To know whether it is WSL | One check of six parts, with what to do for each and the day of the last one |
| Folders that disks left behind | A tidy Linux | Facts and ticks. Nothing is ticked beforehand, the person chooses |
| Linux doesn't start | The cause and the repair | One cause, one button |

## The window

Three pages: **Linux**, **Backups**, **Health**. Each has one list, and one panel beside it. The first list holds every Linux. The panel beside it shows the chosen one, or the work. The line at the foot shows the drives. **About** is the last part of Settings.

**Every job has four parts.**

1. **Ask.** Only if something closes, is deleted, or needs a choice. Otherwise the press starts it. It names what closes, what goes, what stays and how long it takes.
2. **Work.** Steps, amounts, one stop button that names the work. The row and the taskbar show the same.
3. **Result.** In the same place, with Undo where it is possible.
4. **Trouble.** The steps show where it stopped. Below them the cause, what is safe and one button that helps. The real message can be opened.

**Rules for the words.** One main button, named by what it does. Enter never presses something that can cost work. A notice that is no fault can be answered with **Leave it**. A sign stands only where it says something. Every work has its own words in `app/WslManager/Words/App.json`: `work.KIND.title` while it runs, `work.KIND.not` when it ended without success. `app/words.py` checks them before each build.

## The parts

| Part | Job |
| --- | --- |
| **Window** (`app/WslManager`) | JSY Desktop. Knows no `wsl.exe`. It sets no colour, size or distance of its own. `IManager` says what it needs, `Manager` connects it with the engine, `Desk` does what only Windows can |
| **Engine** (`engine/src/Engine`) | Everything that changes something. Knows no window. [ENGINE.md](ENGINE.md) has each job, each interruption and each problem |
| **Command line** (`engine/src/Cli`) | The same engine without a window, for the tests in a VM |
| **Linux** (`engine/src/Engine/Linux`) | Short scripts that run as root. Nothing of them stays in Linux |
| **State** | Names, folders and logins come from the registry key `Lxss`, so the list is there at once and no Linux starts. `wsl.exe` adds what runs |
| **One folder** | `wsl-manager` with `WSL Manager.exe`, `App` for every other file of the app with .NET in it, and `Data`. A newer version takes the place of the program and of `App`, and `Data` stays. The folder can move, and the next start corrects what Windows knows about it. JSY Desktop builds this layout |
| **Data** | Everything that the app writes: the settings, the log and passing files. The engine has `Data/Linux` for the notes of its jobs, the plans for backups, the images that it loaded and the disks that it knows. Outside lies only what belongs to Windows: the hourly task, one start after a restart, the entry for messages, and `.wslconfig`, which is the file of WSL itself. A Linux and its backups lie where the person chooses |
| **Rights** | The app never runs as administrator. Windows asks for WSL itself |

**Why an engine of its own on Windows.** The scripts of `wsl` speak to people. They give one exit code for every error, no progress and no way to stop, and need PowerShell 7. Their Linux part is good and is used as a fixed copy.

## Rules that came out of the study of WSL

[WSL.md](WSL.md) has the sources.

- Prove the copy, then touch the original. Other managers lost their users' Linux by doing it the other way.
- Looking never starts a Linux.
- `--export`, `--compact`, `--set-version` and `--unregister` stop a running Linux without asking, so the app asks first.
- `--compact` shows no amount and can't be stopped. Offer a backup first if none is recent. Sparse disks: never.
- `--move` shows no amount and compares nothing. So: own copy, compare, switch, delete the old one.
- `--unregister` deletes the disk and up to 3.0.5 also folders beside it. Every Linux gets a folder of its own, and the app checks what else lies there.
- After a restore, set the login again.
