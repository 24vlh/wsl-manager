# Security

Report a weakness privately with [Report a vulnerability](https://github.com/24vlh/wsl-manager/security/advisories/new), not in a public issue. Say which version you use, what somebody could do and the steps that show it. Leave out real passwords, keys and personal data. Don't repeat work that could damage a disk just to collect evidence.

The newest version gets the correction. WSL Manager looks for updates only when you press **Look now** in **Settings**, so watch the [releases](https://github.com/24vlh/wsl-manager/releases).

These parts deserve the closest look: the scripts that run as root in Linux, the images and the installer of WSL that the app loads, everything that deletes a disk or takes a Linux off the list, a backup that somebody else made, and the hourly task of Windows.

**What the app cannot protect.** Whoever uses your Windows account can open every Linux in it as administrator, with or without a password. A Linux or a backup from somebody else can run programs that reach your files in Windows, so the app asks first. A backup is not encrypted.
