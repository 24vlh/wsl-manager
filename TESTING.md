# Test WSL Manager

Nothing here touches the WSL of your own PC. Everything that changes a real Linux runs in a virtual machine that you can throw away, and those scripts refuse to start anywhere else. Results and passing files go to `.work`, or to the folder that `WORK` names.

## On any Linux computer

| What | Command | What it shows |
| --- | --- | --- |
| **The engine** | `bash engine/check.sh`, or with a part of a test's name | A model of Windows and WSL takes the place of the real one. Every job is cut off at every write, command and download, and has to be complete or undone afterwards, also when the folder of the app moved meanwhile. Four parts run side by side. About four minutes |
| **The rules** | `python3 engine/break-rules.py`, or with a part of a rule's name | Breaks each rule of the engine in a copy. A test has to fail for each. A rule that no longer meets its line in the source is named before anything runs. About eight minutes |
| **The real systems** | `bash engine/systems.sh`, or with `Debian`, `Ubuntu` or `CentOS` | The files of the publishers become containers without rights and without a network. Every script for Linux meets the real shell and tools. Needs Podman and 1.2 GB. About five minutes |
| **What comes from the internet** | `bash engine/systems.sh --online`, or with a system | Adds the developer tools and updates all programs in the real systems. About 15 minutes |
| **Nothing stays hidden** | Runs with every build | Every operation, answer and problem of the engine has its way in the window. What has none stands in `engine/tests/ways.txt` with the reason. An operation without a button stops the build |
| **The words** | Runs with every build | Every word that the window names is there once, in English and Romanian, with the same gaps and every form for a number |

## On GitHub

`.github/workflows/complete.yml` runs everything of this page that needs no Windows, each part on a computer of its own: the engine in four parts and the count that no test fell between them, the three real systems, every check of the window and every width in Wine, the broken rules, and two builds that have to be the same. It starts after a push to a branch such as `test/1.0.0`, or by hand. By hand it adds what comes from the internet. A source reaches `master` after this run has passed.

On your own computer a share of the long ones is `bash engine/check.sh 2/4`, `python3 engine/break-rules.py 2/4` and `SHARE=2/4 bash app/wine.sh widths`.

## The window, without Windows

```sh
bash app/wine.sh
```

The window with an invented PC runs with Wine in a container of Podman, without a network and without rights. Nothing appears on your desktop. Every flow is pressed and typed through to its result, and an order of the window that no check uses is a fault. The first time it builds an image of 4 GB.

| Behind the command | What it does |
| --- | --- |
| nothing, or words | Uses the window as a person does, in about two minutes. Words run only the checks that have them in their name |
| `widths` | Measures every screen at every width, in about ten minutes |
| `pictures FOLDER` | Draws each screen light and dark, wide and narrow, in both languages |
| `review FOLDER` | Draws each screen by itself in every look and language, with the place of every button |

Wine draws the window, moves the focus and hears the keyboard, so a flow that fails there fails in Windows too. It has no client for screen readers. `app/WslManager.Tests/InWine.cs` asks each control for its name and its action directly. So Wine says nothing about how Windows reads a panel out, about which window is in front, about the fonts of Windows or about its messages. The same checks run on a real Windows before a release.

Wine ended a run at address 0 once in some hundred starts, because it showed a new font to other threads before it was whole. `app/wine/dwrite.py` corrects that while the container is made, and the check "Wine shows a font to other threads only when it is whole" proves it.

Once WPF found no font for a text box although the container has them. No check had failed then, and the cause is open. `app/wine.sh` knows this text, runs such a part once more from its beginning and says so, with everything that the first try wrote. It does this only when no check had found a fault before the fall. That, a second fall and everything else counts as a fault at once. WPF also ends a program when Windows has none of the fonts that it wants. The container therefore isn't built unless Wine knows the two that stand in for Segoe UI and Consolas.

## On a real Windows

`engine/vm/turn.py` does one turn in a virtual machine with a clean Windows 11. `CVM` names the program that controls it, and `CVM_VM` the machine. That program takes one action for each call and answers in JSON:

| Action | What it has to do |
| --- | --- |
| `acquire`, `release`, `status` | Take the machine, give it back, and say its state and what is still open |
| `restore -Discard`, `start`, `restart`, `shutdown` | Go back to the clean Windows, switch it on and off |
| `push -FileName NAME`, `pull -FileName NAME` | Bring a file from the present folder into the machine, and back |
| `exec -FileName NAME -Sha256 DIGEST` | Run a PowerShell script that was brought there, as administrator, for at most five minutes |
| `cancel` | Give up a call that has no answer |

Before the first turn, `python3 engine/vm/fetch.py` loads two large Linux files, and `wsl.msi` of WSL 3.0.5 from [its releases](https://github.com/microsoft/WSL/releases) belongs beside them in `WORK/files`. An archive of an earlier version lies there as `earlier.zip` when its data has to go on working.

```sh
bash app/build.sh
bash engine/vm/pack.sh NUMBER
python3 engine/vm/turn.py NUMBER complete
```

Each number is one turn with its own folder. `complete` does all of this, also after a failure:

1. **The first Linux.** The window installs Debian on a Windows that never had WSL, from exactly the archive that a person gets, with No and then Yes to the question of Windows, and with the restart.
2. **A trial of the newest points,** on a small Linux and in a few minutes. When one of them goes wrong, the turn stops and keeps the VM, so that a slip in the script shows at once. Correct it and go on with `again`.
3. **Every job of the window** on the real WSL: backup, going back, moving, copying, single files, making smaller, access, removing, developer tools, stops in the middle, a killed program, refusals, Ubuntu and CentOS. Then what only a real Windows can show: the recycle bin, Windows Explorer, a drive that is nearly full, a stick that goes away, ten ways in which a Linux breaks, the messages of Windows, Narrator and a locked PC.
4. **One folder.** Windows writes down each file that the app writes, and none lies outside `Data`. The folder moves while a job is open, a newer version takes the place of `App`, the data of an earlier version goes on working, and an account without the rights of an administrator starts the app for the first time.
5. **Every screen** with sample data, and every check that Wine runs too.
6. **The engine on three systems** by its command, with two sticks that go away and come back.

What nobody has seen before comes first. Before each block of jobs the test brings back the state right after the first Linux, so that no block needs anything from the one before. When a job is done, its report and pictures come out as `part-NAME-SCRIPT.zip`, and an interruption costs only the job in which it comes. A job that waits says every few minutes for what, and what the app shows.

`first` does only the parts 1, 3 and 4, and `parts=NAME,NAME` behind it some of them. `points=PART:NAME|NAME` behind that repeats single points of one part. `pictures` does only part 5, `pictures review` only the pictures of each screen by itself, and `pictures small` leaves the small screen of a new machine as it is. `complete steps=NAME,NAME` takes only these steps in this order: `first`, `review`, `trial`, `window`, `screens` and `engine`, where `review` brings only the pictures of each screen by itself. When the connection breaks, `again` behind the same words goes on where the turn was and repeats nothing.

A script that needs the desktop is started by `shown.ps1`, a task of Windows' own PowerShell. That opens a window for a moment, and a menu that is open just then closes. So the jobs of the window run in one go, and nothing else starts on the desktop meanwhile. `shown.ps1` only reads their report every few minutes. They write it with a function of their own, because `Add-Content` fails while somebody reads the file. A part that breaks off without a word is named in the report, and the next one begins. Defender and the updates of Windows stay on, because a person has them too.

A photograph of the screen shows whatever lies on top there. So `pictures review` asks Windows before and after each picture whether another program lies over the window or has the keyboard. If one does, the run ends with its name and `covered.png`. `plant` behind it puts such a window there at the beginning, and the run goes on only when it was noticed.

The results lie in `WORK/runs/NUMBER`: `turn.log`, `window.zip`, `engine.zip`, `pictures.zip`, `review.zip`.

## What no test shows yet

- Windows 10, and Windows on ARM.
- A person who works with a screen reader. The turn writes down what Narrator says.
- A window that moves between two real monitors, and a drive that is really unplugged. The turn takes its sticks away by software.
