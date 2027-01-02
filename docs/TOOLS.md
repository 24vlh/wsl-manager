# Developer tools: how the app uses the Linux part of `wsl`

In WSL Manager a person ticks single tools, or chooses a complete setup for one kind of work. What a tool needs comes along, and the app says so before. The work is done by the scripts of the project `wsl`, so both leave the same state.

**The copy.** `engine/src/Engine/Linux/tools/` holds the scripts of `wsl` unchanged, with their digests in `SHA256SUMS`. `python3 -B engine/tools.py take` copies them from `wsl`. Every build checks the digests and says when `wsl` has other ones. Take the final ones before a candidate.

| Folder | What it does |
| --- | --- |
| `ubuntu`, `debian`, `centos` | `bootstrap-wsl.sh` with `system.sh`: single tools, the complete setup, its check, the look of the command line and the guard for pnpm. The keys of Microsoft and Anthropic sign their packages |
| `git` | The name, the address and the settings of Git, and the key that signs |
| `tooling` | Codex and its sandbox, the browsers for tests, the Android SDK |

**The versions.** Each script is made for one version of its system, and its `system.sh` says which: Ubuntu 26.04 LTS, Debian 13 and CentOS Stream 10. In any other Linux, also Ubuntu 24.04 and 22.04 that the app can install, it says that a person installs tools there themselves.

| Call | What it does |
| --- | --- |
| `bootstrap-wsl.sh --user=NAME --have --events` | Changes nothing. One line for each tool: `step` is the tool, `state` is `there` or `missing`, `amount` is the download in bytes, 0 when unknown, `message` is the version |
| `bootstrap-wsl.sh --user=NAME --tools=git,node --events` | Adds these. What the login can start already stays as it is, unless `--update` stands there too. Running it again goes on or repairs. It counts from 0 to 100 for each tool, and the app joins that to one bar |
| `bootstrap-wsl.sh --user=NAME --tools=… --verify --events` | `ok` or `wrong` for each one: the login can really start it |
| `bootstrap-wsl.sh --user=NAME --access=linux`, `core` or `full` | The complete setup. With `--verify` it changes nothing and says for each part whether it is right |
| `bootstrap-wsl.sh --stop` | Ends a running one after its present step |

**Another version of a tool.** The scripts of `wsl` always take the newest. For Node.js, pnpm, TypeScript, the Angular, Nest, Codex, Claude and GitHub CLI and PowerShell the app asks each maker which lines it has (`Versions.cs`) and offers three of them. Python, GCC, Podman, Chrome, Bubblewrap and Cairo have only the version of the system or of their maker. What a person chose stands in Linux in `/etc/wsl-manager-versions`, written by `hold.sh`, which also pins the packages of apt or dnf. At each later call the engine reads that note, puts the line into the orders to pnpm and sets `versions.sh` behind `system.sh`. So every update stays on the chosen line, also years later. A tool that is there already can change its line too, up or down. Then only its own package moves, `versions.sh` allows the older one for it, and nothing else is updated. CentOS brings its own Node.js, which stays while it is the chosen line. Another line comes from NodeSource, and that source is written into `/etc` only after its package has taken the place, because beside the other one it would stop every update. Without a note the scripts go as they are. `systems.sh --online` adds older lines in all three systems, updates everything and looks whether they stayed.

**What single tools leave alone:** logins, rights, passwords, `wsl.conf`, the prompt, and the versions of all other programs. The complete setup changes some of these, and its panel names each one first. `bash engine/systems.sh --online` proves both in the three real systems.

**How the app calls it** (`engine/src/Engine/Tools.cs`, `Extra.cs`, `Linux/tools.sh`, `extra.sh`, `git.sh`): it puts the files, checked by SHA-256, into a new folder below `/run` that only root can read, starts the script as root, reads its lines, and deletes the folder. What belongs to the person, such as the settings of Git, runs with their login. After a crash it calls it again.

**Its exit codes:** 0 done, 10 no internet, 11 the server refuses, 12 no room, 13 busy, 14 the check failed, 15 stopped, 1 anything else.
