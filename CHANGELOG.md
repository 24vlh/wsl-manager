# Changelog

## 1.0.0-rc.1

The first release candidate. Its complete test is running, so there is no download yet.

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

The complete test is running. What it showed stands here before the release.

**What to know**

- The program is not signed, so Windows can warn at the first start. Compare the download with `SHA256SUMS.txt`.
- It needs Windows 11 on a PC with an Intel or AMD processor. It should run on Windows 10 22H2, but nobody has tried that. There is no version for ARM64.
- Developer tools are made for Ubuntu 26.04 LTS, Debian 13 and CentOS Stream 10. In another Linux you install them yourself.
- It doesn't make, import, copy or unlock SSH keys, and it keeps no names of servers. It shows which keys open a Linux from another computer and can take that access away.
- WSL can start on a substitute network, and then some connections between Windows and Linux break. **Health** says so and names the steps, but the app can't repair it yet. On one PC several restarts of Windows changed nothing before one brought the usual network back.
- With the first Linux on a PC, WSL opens a window of its own with a welcome and links. It comes once and lies over the app. Close it, and the app is behind it.
- Install the same Linux a second time only when the first one is there. While the first still downloads, the second ends with an error. Nothing is lost, and **Try again** helps.
- An automatic backup needs a PC that is on and a person who is signed in.
- From an early preview, which had no folder `App`, copy only its folder `Data` into the new folder. Then turn **Messages from Windows** on again in **Settings**.
- Not tried yet: a person who works with a screen reader, and a window that moves between two real monitors.
