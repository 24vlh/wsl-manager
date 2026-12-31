# Changelog

## 1.0.0-rc.1

The first release candidate.

**What it is**

- An app for Windows 11 that puts Linux on a PC and looks after it. One press installs Ubuntu 26.04 LTS, Debian 13 or CentOS Stream 10, and WSL if it is missing.
- One list says for every Linux whether it works, when it was backed up last and how much room it takes. What needs you stands on top with the button that helps.
- Back up now or automatically, check a backup, go back to it, take single files from it, open it as a second Linux, save it elsewhere, write a note.
- Move a Linux to another drive, copy it, make its disk smaller, convert it from WSL 1, or start afresh with the files that you choose.
- When a Linux doesn't start, the app names the cause and offers the repair. It finds a disk whose drive has another letter and one that is in the recycle bin.
- Developer tools one by one or as a complete setup, Git with its signing key, GitHub, Codex and Claude, for people who write programs.
- When a job is stopped, or the PC turns off in the middle, the row says what is unfinished and offers to go on or to undo it.
- One folder that you can carry along, with everything that the app writes in `Data`.
- English and Romanian, light, dark and high contrast, larger text, and everything with the keyboard.

**How it was tested**

- **On GitHub, each part on an empty computer.** The engine has 491 tests against a model of Windows and WSL. They cut off every job at every step, 36,041 times, and each time it was complete or undone afterwards. Then 76 of its rules were broken on purpose, and a test noticed each one. Every script for Linux ran in containers of the real Ubuntu 26.04 LTS, Debian 13 and CentOS Stream 10, also with everything that comes from the internet. The window with an invented PC passed 167 checks and was measured at every width in Wine, which runs Windows programs on Linux. Two builds from the same source gave the same file.
- **In a clean Windows 11, with the file of this release.** The test starts on a PC without WSL and uses the app as a person does: the first Linux, every job, stops in the middle, ten ways in which a Linux breaks, an automatic backup on a locked PC, and the same on Ubuntu, Debian and CentOS. The page of the [release](https://github.com/24vlh/wsl-manager/releases/tag/v1.0.0-rc.1) says what it showed.

**What to know**

- The program is not signed, so Windows can warn at the first start. Compare the download with `SHA256SUMS.txt`.
- It needs Windows 11 on a PC with an Intel or AMD processor. It should run on Windows 10 22H2, but nobody has tried that. There is no version for ARM64.
- Developer tools are made for Ubuntu 26.04 LTS, Debian 13 and CentOS Stream 10. In another Linux you install them yourself.
- It doesn't make, import, copy or unlock SSH keys, and it keeps no names of servers. It shows which keys open a Linux from another computer and can take that access away.
- WSL can start on a substitute network, and then some connections between Windows and Linux break. **Health** says so and names the steps, but the app can't repair it yet. On one PC several restarts of Windows changed nothing before one brought the usual network back.
- With the first Linux on a PC, WSL opens a window of its own with a welcome and links. It comes once and lies over the app. Close it, and the app is behind it.
- Install the same Linux a second time only when the first one is there. While the first still downloads, the second ends with an error. Nothing is lost, and **Try again** helps.
- When you stop an installation and start it again at once, the app can say that something changed the Linux meanwhile. Nothing changed and nothing is lost. WSL is still clearing away the half one. Press **Try again**.
- An automatic backup needs a PC that is on and a person who is signed in. While it is written, WSL lets nobody open that Linux. The list says **Being backed up** and when it opens again. In our tests that took one to two minutes for about 2.6 GB.
- From an early preview, which had no folder `App`, copy only its folder `Data` into the new folder. Then turn **Messages from Windows** on again in **Settings**.
- Small things that the next version corrects: **Repair WSL** can be pressed while a backup runs, and only then the app says that it has to wait. **Start afresh with your files…** shows "0 B" for a Linux that was downloaded before. In Romanian the title above the last backups is shortened while a page stands beside the list. While stopped or interrupted work on a Linux still waits for **Continue** or **Leave it**, **Health** says that this Linux is busy and that you have to wait. The answer above the list is what helps. Checking a backup can take much longer than making it: in our tests 2.7 GB were written in one to four minutes and checked in three to ten, the longer times while the PC had other work. Nothing is lost, and you can stop it at any time. The written file then stays until you start again, leave the backup or make a new one. **Add an existing Linux** can offer a damaged disk, for example a copy that broke off halfway. Windows refuses it and the disk stays as it was, but the message does not say yet that the disk is damaged.
- **Try Codex…** says "Codex isn't ready" and "codex CLI is not on PATH" for a Codex that WSL Manager itself installed. Codex works all the same, and only this check looks for it in the wrong place. To try it yourself, open that Linux and type `codex --version`. When a version number appears, Codex is there, and `codex` starts it.
- Not tried yet: a person who works with a screen reader, and a window that moves between two real monitors.
