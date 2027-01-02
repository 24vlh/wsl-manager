# WSL Manager

WSL Manager puts Linux on a Windows PC and looks after it. One press installs Ubuntu, Debian or CentOS Stream, ready to use. After that the app opens it, backs it up, takes it back to an earlier day, moves it to another drive and helps when it doesn't start. It uses WSL, the part of Windows that runs Linux.

**This version is 1.0.0-rc.2, a release candidate.** Everything that 1.0.0 is meant to do is in it. The [changelog](CHANGELOG.md) says how it was tested and what nobody has tried so far. It works on your real Linux, so keep a backup of files that you cannot replace.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset=".github/pictures/list-dark.png">
  <img src=".github/pictures/list-light.png" alt="The list of Linux systems. Each row says whether the Linux works and when it was backed up last.">
</picture>

## Open the app

You need Windows 11 on a PC with an Intel or AMD processor. WSL doesn't have to be there. The app installs it, or updates one that is older than 3.0.5, and Windows asks for permission.

1. Download `WSL-Manager-1.0.0-rc.2.build.1-win-x64.zip` and `SHA256SUMS.txt` from [GitHub Releases](https://github.com/24vlh/wsl-manager/releases).
2. In PowerShell, run `Get-FileHash .\WSL-Manager-1.0.0-rc.2.build.1-win-x64.zip` and compare the result with the line in `SHA256SUMS.txt`.
3. Extract the ZIP and open **WSL Manager.exe** in the folder `wsl-manager`.

Nothing is installed, and .NET is included. The program is not signed, so Windows may ask once whether to open it. It never runs as administrator.

## What you can do

| To do this | Choose |
| --- | --- |
| Put a first Linux on this PC, with WSL if it is missing | **Install Ubuntu** on the first page, or another one there |
| Open a Linux | The sign **Open a terminal** in its row |
| Start or stop it without a window | A press on its state |
| Reach its files from Windows | **Its files in Windows Explorer** in its menu |
| Back it up now | The sign **Back up now** in its row |
| Have it backed up every day or week while nobody uses it | **Backups and details**, then **Automatic backup** |
| Go back to an earlier day | A backup in **Backups and details**, then **Go back to this…** |
| Get single files out of a backup | **Get single files…** |
| See whether a backup really works, without touching anything | The backup, then **Try it without risk…** |
| Back up the whole disk as one file | **Back up with a note…**, then **Whole disk** |
| Look at every backup, also of a Linux that is gone, check it, save it elsewhere | **Backups** at the top |
| Move a Linux to another drive, or make a second one from it | **Move to another drive…**, **Make a copy…** |
| Make its disk smaller | **Backups and details**, then **Make it smaller…** |
| Find out why it doesn't start, and repair it | The button in its row. **Health** at the top checks everything at once |
| Find a Linux on another drive or in the recycle bin | **Add existing…** |
| Move your files into a fresh Linux | **Start afresh with your files…** |
| Add Git, Node.js, Python, Podman and other tools, or a complete setup | **Developer tools…** |
| Make or bring in an SSH key, have it ready after every start, reach servers by a short name, keep a tunnel open, push to GitHub and sign commits | **SSH** at the top, or the key in the row of a Linux |
| Give a tool another version, newer or older | **Developer tools…**, then **Other version…** |
| Rename a Linux, or open it in a chosen folder | **Rename…** and **Open in a folder…** in its menu |
| Add or remove a login, choose the one that opens | **Backups and details**, then **Who can open it** |
| Change its services, its name in the network, its Windows drives | **Backups and details**, then **Settings of this Linux…** |
| Set how much memory and how many processors WSL may use | **Settings**, then **Change…** |
| Update WSL or install another version of it | **Settings**, then **Updates…** |
| Repair WSL, shut everything down | The menu above the list |

SSH works in Linux itself, also without this app. A passphrase is kept only when you say so. Then it is encrypted, but what opens it lies in the same Linux, so whoever can use your Windows account can use that key too. The app also shows which keys open a Linux from another computer and can take that access away.

Before anything closes or is deleted, the app names it and asks. The app speaks English and Romanian. **F1** opens its help.

## What you can rely on

- **A backup counts only when it was read again** and is complete.
- **Your old state stays until the new one works.** Going back, moving and converting build the new Linux beside the old one and start it once before they switch.
- **Stopping is safe.** When you stop a job, or the PC turns off, the row says what is unfinished and offers to go on or to undo it.
- **No program in Linux is ended without your yes** to exactly that program.
- **An automatic backup never closes anything.** It waits until nobody uses that Linux.

## Where it keeps things

```text
wsl-manager/
  WSL Manager.exe
  App/      every other file of the app
  Data/     your settings, the plans for your backups, a log
```

The app writes only into `Data`. To move the app, close it, move the whole folder and open it once at its new place. For a newer version, close it, delete `App` and `WSL Manager.exe` and put the new ones in their place. `Data` stays.

Windows itself keeps three small entries of the app while you use what needs them: a task for automatic backups, one start after a restart that a job needs, and the messages when a backup has failed for days. Turning these off in the app removes them. `.wslconfig` in your profile belongs to WSL. The app changes it only when you press the button for it, and keeps the version from before.

Your Linux systems and their backups lie where you choose. The app sends nothing. It looks for a newer version of itself only when you ask, or once at each start when you turn that on in **Settings**. It loads Linux and WSL from their publishers when you ask for them.

## Build

On Linux, also in WSL, with the .NET SDK that `global.json` names, Python 3 and `rsync`.

```sh
bash app/build.sh
bash app/pack.sh artifacts/release
```

The first command fetches the packages of [JSY Desktop](https://github.com/24vlh/jsy-desktop), checks them and builds the app. The second one puts the ZIP and its digest in `artifacts/release`. Both work in a copy, `.work`, so the source stays clean. `WORK` names another folder for it.

| Folder | What is in it |
| --- | --- |
| `app/WslManager` | The window, its words and its help |
| `app/WslManager.Tests` | The checks of the window, and the program that photographs every screen |
| `engine/src/Engine` | Everything that changes something in Windows or Linux |
| `engine/src/Cli` | The same engine as a command, for the tests |
| `engine/tests` | The tests of the engine |
| `app/wine`, `app/vm`, `engine/vm` | Where the tests run: in a container, and in a virtual machine |
| `docs` | [What the app is for and how it is built](docs/DESIGN.md), [each job with its interruptions and problems](docs/ENGINE.md), [what we know about WSL](docs/WSL.md), [the developer tools](docs/TOOLS.md) |

[TESTING.md](TESTING.md) says how to test it.

## Questions, problems and the licence

Something doesn't work, or you miss something? [Open an issue](https://github.com/24vlh/wsl-manager/issues) with the version and the steps. **Settings**, **A file for whoever helps you** collects what helps and shows you everything in it first. Report a weakness in the security privately, as [SECURITY.md](SECURITY.md) says.

WSL Manager has the [MIT License](LICENSE). The licences of its parts are in `App/Licences` and in the app under **Settings**.
