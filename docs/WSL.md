# WSL: what it can do, and where it misleads

Research of 24 December 2026 for WSL 3.0.5, from public sources and the public source code of WSL. [ENGINE.md](ENGINE.md) says what was seen on a real Windows since. Check it again when a new version of WSL is out.

How sure each statement is:

- **[P]** a primary source says it: Microsoft Learn, a release note, a merged pull request or the maker's own documentation.
- **[S]** read in the public source code of WSL 3.0.5.
- **[R]** reported by users in public issues.
- **[I]** our own inference.

## WSL today

### Versions

| Version | Date | State |
| --- | --- | --- |
| 3.1.0 | 2026-12-11 | pre-release |
| **3.0.5** | 2026-11-03 | **newest stable** |
| 3.0.3, 3.0.1 | 2026-10-09, 2026-09-29 | stable, first of the 3 line |
| 2.7.14 | 2026-09-11 | last stable of the 2.7 line |

[P] <https://github.com/microsoft/WSL/releases>. Windows 10 22H2 and Windows 11 are both named in Microsoft's current company guide. Mirrored networking, DNS tunnelling and the firewall settings need Windows 11 22H2. [P] <https://learn.microsoft.com/en-us/windows/wsl/enterprise>

What the newest versions add:

- **3.0.1**: Linux containers (`wslc`) are generally available. First stable version with `wsl --manage <name> --compact` and with "Keep WSL running" in WSL Settings (both came with pre-release 2.9.8). [P]
- **3.0.3**: first stable version in which `--set-sparse true` no longer needs `--allow-unsafe` (change made in pre-release 3.0.2). [P] <https://github.com/microsoft/WSL/pull/41726>
- **3.0.5**: `--compact` works on encrypted disks. Writes no longer become slow after Windows has read the disk file. [P] <https://github.com/microsoft/WSL/pull/42008>, <https://github.com/microsoft/WSL/pull/42057>
- **3.1.0 (pre-release)**, of direct interest to us:
  - `--unregister` of a Linux that was added with `--import-in-place` could delete unrelated neighbouring `rootfs` and `temp` folders. Fixed here, **not in 3.0.5**. <https://github.com/microsoft/WSL/pull/42208>
  - A move to another drive now keeps the right file permissions. <https://github.com/microsoft/WSL/pull/42487>
  - The service no longer crashes when a registered name is too long. <https://github.com/microsoft/WSL/pull/42141>
  - Automatic updates wait while Linux is running. It works only from the update after this one. <https://github.com/microsoft/WSL/pull/42293>
  - `timesyncd` is masked to avoid time jumps. <https://github.com/microsoft/WSL/pull/42427>

### Commands an app can use

"First stable" is the first release on GitHub without the pre-release mark that contains the change.

| Ability | Came with | First stable | Notes |
| --- | --- | --- | --- |
| `--import-in-place <name> <file.vhdx>`, `--import --vhd`, `--export --vhd` | 0.58.0 | 0.58.0 | Disk must be ext4. [P] |
| `--import` of tar.xz | 0.61.4 | 0.61.4 | WSL 2 only at that time. [P] |
| `WSL_UTF8=1` (plain UTF-8 output) | 0.64.0 | 0.64.0 | Without it the output is UTF-16. [P] |
| `safeMode` in `.wslconfig` | 0.66.2 | 0.66.2 | For repairing a Linux in a bad state. Windows 11. [P] |
| `--manage --set-sparse` | 2.0.0 | 2.0.9 | See **Freeing disk space**. Experimental. [P] |
| `autoMemoryReclaim` | 1.3.10 / 2.0.0 | 2.0.9 | Default `dropCache` since 2.1.3. [P] |
| `--manage --move <folder>` | 2.3.11 | 2.3.24 | Refuses while Linux runs. [P][S] |
| WSL Settings app | 2.3.11 | 2.3.24 | [P] |
| `--install --name --location --from-file --no-launch` for tar based Linux, `.wsl` files, `--distribution-id`, `--manage --set-default-user`, `--export` as tar.gz | 2.4.4 | 2.4.10 | Name and location are in Microsoft's November 2024 post. [P] |
| `--manage --resize`, `--export` as tar.xz, `--install --vhd-size --fixed-vhd` | 2.5.1 / 2.5.4 | 2.5.7 | Learn says "2.5 and higher" for resize. [P] |
| `--manage --compact` | 2.9.8 | **3.0.1** | Use 3.0.5 for encrypted disks. [P] |
| `wslc` containers, container API | 2.9.3 | 3.0.1 | [P] |

`--no-launch` and `--web-download` are older than the public release notes. No version was found for them. The switch `--export --format tar|tar.gz|tar.xz|vhd` is in the 3.0.5 help text. The version that introduced the word `--format` was not confirmed.

Sources: release notes above, <https://learn.microsoft.com/en-us/windows/wsl/basic-commands>, <https://learn.microsoft.com/en-us/windows/wsl/disk-space>, <https://devblogs.microsoft.com/commandline/whats-new-in-the-windows-subsystem-for-linux-in-november-2024>, help text in <https://github.com/microsoft/WSL/blob/3.0.5/localization/strings/en-US/Resources.resw>.

### Behaviour that the help text does not tell

All [S], from `LxssUserSession.cpp` and `WslClient.cpp` of 3.0.5:

- **`--export`, `--compact`, `--set-version` and `--unregister` stop a running Linux without asking.** `--move`, `--resize` and `--set-sparse` refuse with "not stopped". Our app must warn before the first group.
- `--compact` works in this order: stop, attach the disk inside WSL, run `e2fsck -f -y -E discard`, detach, then call the Windows function `CompactVirtualDisk`. The check with `-y` repairs a damaged file system without a question. A failed check does not stop the compaction.
- `--compact` reports no percentage and has no cancel. A maintainer wrote during review that Ctrl+C ends only the command while the service goes on. <https://github.com/microsoft/WSL/pull/40481>
- `--move` uses the Windows file move. It reports no progress. On another drive it copies and then deletes.
- `--list --verbose` can also answer `Installing`, `Uninstalling`, `Converting`, `Exporting` and `Compacting`.
- `wsl --install` asks for administrator rights only when a Windows component is missing. It starts a second, elevated `--install --no-distribution` for that. Installing a further Linux needs none.
- After an import, the default user is taken from the settings inside the Linux. If there are none, it starts as root. Users meet this often. [R] <https://github.com/microsoft/WSL/issues/7884>. Save the user with the backup and set it again with `--set-default-user`.

There is still no machine-readable output for `wsl.exe`. The request is from 2020. [P: open] <https://github.com/microsoft/WSL/issues/6235>. The registry key `HKCU\Software\Microsoft\Windows\CurrentVersion\Lxss` holds name, folder, disk file name, default user, state, flavour, version, Start menu shortcut and Terminal profile. [S] Microsoft's own page reads it to find the disk. [P] <https://learn.microsoft.com/en-us/windows/wsl/disk-space>

### The official catalogue

`DistributionInfo.json` in the WSL repository lists name, friendly name, address and SHA-256 for x64 and ARM64. In 3.0.5: Ubuntu, Debian, Fedora, openSUSE, SUSE, Kali, Arch, AlmaLinux, Rocky Linux Plus and eLxr in the new format. [P] <https://github.com/microsoft/WSL/blob/3.0.5/distributions/DistributionInfo.json>. It has no download size, no logo and no end-of-support date. An app that adds these is ahead of the command line. [I]

A tar based Linux is a `.wsl` file. `/etc/wsl-distribution.conf` inside it sets the first-run command, default user, default name, icon and Terminal profile. [P] <https://learn.microsoft.com/en-us/windows/wsl/build-custom-distro>. Microsoft's sample first-run script skips its question when user 1000 already exists. An app can therefore install with `--no-launch`, create the user and never show a console. [I] Each distribution writes its own script, so this must be tried for each one.

### Rename

There is **no supported way**. No command exists in 3.0.5. The request has been open since 2019. [P: open] <https://github.com/microsoft/WSL/issues/4241>. The two ways in use:

1. Change `DistributionName` in the registry while WSL is stopped. Many users report that it works. [R] The Start menu shortcut and the Terminal profile keep the old name, because their paths are stored separately. [S]
2. Copy the disk, add the copy with `--import-in-place` under the new name, check it, then remove the old one. Every step is documented. It needs the space twice.

### WSL Settings

It edits `.wslconfig`: memory, processors, swap, disk default size, networking, GUI apps, kernel, sparse, idle times. It does not list, install, back up, move or repair a Linux. [S] A request for backup and restore in it has been open since 2024. [P: open] <https://github.com/microsoft/WSL/issues/11804>. Microsoft recommends the app over editing the file by hand. [P] <https://learn.microsoft.com/en-us/windows/wsl/wsl-config>

Company policies can lock networking, firewall, kernel, nested virtualization, `--mount`, WSL 1, containers or WSL itself. [P] <https://learn.microsoft.com/en-us/windows/wsl/intune>. Show such a setting as locked and say why. [I]

### Is there an API?

| Interface | Use for us |
| --- | --- |
| WSL container API, package `Microsoft.WSL.Containers` (C#, C, C++) | Runs Linux **containers** in its own session. It does not manage installed Linux systems. It can check for missing components and install them with `WslcService`. Learn (16 October 2026) marks only the C++/WinRT part as preview. A search extract of the wsl.dev reference still called the whole API a preview. [P] <https://learn.microsoft.com/en-us/windows/wsl/wsl-container>, <https://wsl.dev/api-reference/> |
| WSL plugin API | A signed DLL that is registered for the whole machine. It gets events when the VM or a Linux starts and stops. Not suitable for a portable app. [P] <https://learn.microsoft.com/en-us/windows/wsl/wsl-plugins> |
| `wslapi.h` | Old launcher API: register, unregister, read and set default user, launch. [P] <https://learn.microsoft.com/en-us/windows/win32/api/wslapi/> |
| COM service `ILxssUserSession` | Internal. A maintainer calls it "internal and ships with the product". It changes without a new identity. Do not use it. [P] <https://github.com/microsoft/WSL/pull/40481> |

`wsl.exe` plus reading the registry remains the right base. [I]

## Freeing disk space

| Way | Administrator | Linux must stop | Risk seen |
| --- | --- | --- | --- |
| **`wsl --manage <name> --compact`**, 3.0.1 or later | No check for it in the code, the file is opened as the calling user [S]. Not tried | It is stopped for you [S] | No damage report found so far. The command is four months old. One user went from 68 to 12 GB [R] |
| Own call to `CompactVirtualDisk` with the disk detached | None in the documentation. It runs with the caller's rights [P] | Yes, otherwise `ERROR_SHARING_VIOLATION` [R] | Only empties blocks that are zero or already released, so a trim must come first |
| `diskpart` / `compact vdisk` | Yes | Yes | One new report of an unreadable disk afterwards, on WSL 2.6.3, 17 December 2026. Passed on to the Windows team [R] |
| `Optimize-VHD` | Hyper-V module, so not on Windows Home | Yes, or attached read-only [P] | `Full` and `Quick` need the disk attached read-only |
| Sparse disk (`--set-sparse true`, `sparseVhd`) | No | To switch it | **Real damage reports, see below** |
| Export and import again | No | Yes | Needs the space twice. Other managers have lost user data here |

Sources: <https://github.com/microsoft/WSL/pull/40481>, <https://github.com/microsoft/WSL/issues/40243>, <https://learn.microsoft.com/en-us/windows/win32/api/virtdisk/nf-virtdisk-compactvirtualdisk>, <https://learn.microsoft.com/en-us/powershell/module/hyper-v/optimize-vhd>, <https://github.com/microsoft/WSL/issues/42545>.

Microsoft documents that a compaction "can be safely interrupted and re-run later". [P] The function also works asynchronously, so an own call could offer progress and cancel. [P for the parameter, I for the use]

### Why not sparse

The warning became softer while the reports became worse:

- 2.5.6 (April 2025) put sparse behind `--allow-unsafe` because of possible data damage. [P]
- 3.0.2 removed that need. The text now says only "Sparse VHDs are currently experimental". [P]
- October to December 2026: disks could not be opened after the Windows drive had run full (three people). [R] <https://github.com/microsoft/WSL/issues/41837>
- December 2026: a sparse disk broke into 1.07 million pieces in five weeks. Windows then refused writes with 528 GB free. A WSL contributor confirmed the NTFS limit and advised against sparse on NTFS for such work. [P: contributor's answer] <https://github.com/microsoft/WSL/issues/42581>
- November 2026: a sparse disk keeps part of the space that Linux released. [R] <https://github.com/microsoft/WSL/issues/42179>

Docker stopped compacting its WSL disk in 4.59 "to improve stability". No later note about switching it on again was found. [P] <https://docs.docker.com/desktop/release-notes/>

### Advice

1. Offer `--compact` on 3.0.1 or later. On older versions, offer the WSL update first.
2. Before: show the size of the disk file, the used space inside Linux and the likely gain. Check free space, power supply and that no other program holds the disk. Say that Linux will stop.
3. Offer a safety copy when none is recent. The first step repairs the file system without asking.
4. After: start Linux once, compare the size and show the real gain.
5. Never switch sparse on. If a disk is sparse, say so and offer to switch it off.
6. Docker's `docker_data.vhdx` is not covered by `--compact`. [R] Say so and point to Docker's own cleaning.

Used space inside Linux: `wsl.exe --system -d <name> df -h /mnt/wslg/distro`. [P] It starts the Linux, so ask only when it already runs or the user wants it.

## What people suffer from with WSL

By votes in the WSL repository: disk space never returned (#4699, 1,200), slow Windows files (#4197), network bridge (#4150), memory (#4166), dead after hibernation (#8696), VPN and DNS (#5068, #10380, #13724), name change (#4241), deletion without warning (#9932). [P: public issue list]

New in 2026: **Windows Update installs WSL by itself and stops running Linux systems without a word.** People lost work and databases. One received a pre-release version. [R] <https://github.com/microsoft/WSL/issues/41970>, <https://github.com/microsoft/WSL/issues/42237>. Microsoft's own change for 3.1.0 confirms that automatic updates end running work. [P] <https://github.com/microsoft/WSL/pull/42293>

### What an app can detect and fix

WSL errors carry the step that failed, for example `Wsl/Service/CreateInstance/MountDisk/HCS/ERROR_FILE_CORRUPT`. Read the **step and the last code**. The same last code means different things in different steps.

| Sign | Cause | App can fix | Source |
| --- | --- | --- | --- |
| `0x8007019e`, `0x80040154` after a Windows update, "optional component" | Windows component off | **Yes**, `wsl --install --no-distribution`, one administrator prompt, restart | [P] |
| `0x80370102`, `HCS_E_HYPERV_NOT_INSTALLED` | Virtual Machine Platform off, hypervisor off at startup, or virtualization off in the firmware | **First two yes**, one prompt and a restart. **Firmware: explain only** | [P] |
| `0x1bc`, `0x800701bc` | Old kernel | **Yes**, `wsl --update` | [P] |
| `CreateVm` with `ERROR_FILE_NOT_FOUND` | WSL's own files are missing. Linux is intact | **Try** to reinstall WSL. In that report the normal repair did not bring them back | [R] #40968 |
| `MountDisk` or `MountVhd` with file or path not found | Drive disconnected or folder moved | **Yes**: ask to connect the drive, or find the disk and add it again. Never create an empty one | [I] |
| `ERROR_SHARING_VIOLATION` | Another program holds the disk | **Mostly**: name the program, stop WSL after a question, try again | [P] |
| Compressed folder | NTFS compression on the disk's folder | **Yes**, switch it off for that folder | [P] |
| Mounted read-only | File system needs repair after a sudden stop | **Yes, after a copy**: attach the disk and run `e2fsck`, as Learn describes. Needs administrator rights | [P] |
| `ERROR_FILE_CORRUPT`, `0x80070570` | The disk file itself is damaged | **No**. Copy it first, then offer the last backup. No automatic attempt | [R] |
| `0x800701c0` | Disk reached through a link folder after 3.0.1 | Update WSL or use the real path | [R] #41737, closed as fixed |
| No network, "no more endpoints" | Internet Connection Sharing service disabled | **Yes**, set it back to manual, one prompt | [P] |
| Names do not resolve, VPN | NAT and VPN | **Often**: check `dnsTunneling` and `autoProxy`, offer `mirrored` as a trial with a way back. Some VPNs do not work with mirrored | [P] |
| Memory stays high | Cache, limit of 50 % of the PC | **Yes**: `autoMemoryReclaim`, a sensible `memory` limit | [P] |
| Linux stops by itself | Idle limits of 15 and 60 seconds | **Yes**, `instanceIdleTimeout=-1` and `vmIdleTimeout` | [P] |
| Wrong time after sleep | Time drift. Better since 2.1.1, more in 3.1.0 | **Partly**: compare clocks, correct, else restart Linux | [P for the versions, I for the fix] |
| Everything hangs after standby | Several open faults | **Partly**: `wsl --shutdown`, then `--shutdown --force` with a clear warning. Microsoft's help says it can lose data | [P] |
| No Linux in the list | Another Windows account or Windows Admin Protection | **Explain** | [P] |

Sources: <https://learn.microsoft.com/en-us/windows/wsl/troubleshooting>, <https://learn.microsoft.com/en-us/windows/wsl/disk-space>, WSL message texts in the source.

**A wrong login stops nothing.** Read in the public source of WSL (`src/linux/init/init.cpp`): when `default=` in `wsl.conf` names nobody, Linux opens as the login of the list of Windows, and without that as root. So "a wrong setting" is never why a Linux does not start. What does stop it: no shell or no program for the start, a damaged disk, a full drive, or a system that hangs.

**`wsl --set-version NAME 2`** (`LxssUserSession.cpp`): it makes the new disk beside the folder `rootfs` and copies the files. Then the entry leads to the disk, and at last the folder goes. When the command is ended, it takes the half disk away. After a power cut the half disk stays, and WSL refuses to begin while it lies there.

### After a new Windows installation

The Linux is not lost when its `ext4.vhdx` is still there, for example on a second drive or in `Windows.old`. `--import-in-place` adds it again. [P for the command, I for the use] The new Windows knows neither the name nor the default user. So write a small description next to each disk and each backup: name, default user, Linux version, WSL version, size and SHA-256. The app can then search drives for disks without an owner and offer them. No product examined does this.

Never add the only copy in place and remove it later with `--unregister`. That deletes the disk file. Before 3.1.0 it could also delete neighbouring folders.

## Common beliefs that are wrong now

- "WSL cannot shrink its disk." It can since 3.0.1.
- "`--compact` needs a stopped Linux." It stops it for you, without a question.
- "Sparse is safe now, because the warning is gone." The reports say the opposite.
- "Run `fstrim` first." `--compact` releases the free blocks itself.
- "WSL is updated only by `wsl --update`." Windows Update installs it too.
- "Unregister only removes the entry." It deletes the disk, also after `--import-in-place`.
- "The new WSL API manages Linux systems." It manages containers.
- "WSL Settings manages Linux systems." It edits one settings file.
- "Move with export, unregister, import." Microsoft's own FAQ still says so. `--manage --move` avoids the deletion step.
