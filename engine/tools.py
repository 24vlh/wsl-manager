"""The scripts of the project "wsl" that add developer tools, set up Git and look at data disks. This project holds a fixed copy and changes nothing in it.

python3 engine/tools.py take    Copy those for the tools from "wsl" and write down their digests
python3 engine/tools.py         Check that the copy is whole. Every build does. It says when "wsl" has other ones

"wsl" is a clone of https://github.com/24vlh/wsl beside this folder, or the one that WSL_PROJECT names. Nobody needs it for a build.

The disk tool is not taken by "take". It is one file in three projects, and its digest also stands in engine/src/Engine/Names.cs.
Whoever takes a new one runs the engine tests and engine/systems.sh, because the engine reads its answers.
"""
import hashlib
import os
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from work import project

HERE = project / 'engine/src/Engine/Linux/tools'
WSL = Path(os.environ.get('WSL_PROJECT') or project.parent / 'wsl')
THERE = WSL / 'scripts'
SYSTEMS = 'ubuntu', 'debian', 'centos'
# Each file here, with its place in "wsl". A system needs what adds the tools, what is different in it, and the files that these two put in place.
FILES = {f'{system}/{name}': f'linux/{system}/{name}' for system in SYSTEMS for name in ('bootstrap-wsl.sh', 'system.sh', 'npm-guard.sh', 'microsoft.asc', 'claude-code.asc')} | {file: file for file in (
    'git/git-config-defaults.sh', 'git/git-lib.sh', 'git/git-signing-setup.sh',
    'tooling/codex-wsl-doctor.sh', 'tooling/tooling-lib.sh', 'tooling/wsl-android-sdk.sh', 'tooling/wsl-test-tooling.sh')}

DISK_TOOL, DISK_TOOL_THERE = project / 'engine/src/Engine/Linux/wsl-disk.py', WSL / 'scripts/disk/wsl-disk.py'


def digest(file: Path) -> str:
    return hashlib.sha256(file.read_bytes()).hexdigest()


def digests(there: bool = False) -> dict[str, str]:
    return {file: digest(THERE / place if there else HERE / file) for file, place in FILES.items()}


if __name__ == '__main__':
    sums = HERE / 'SHA256SUMS'
    if sys.argv[1:] == ['take']:
        for file, place in FILES.items():
            (HERE / file).parent.mkdir(parents=True, exist_ok=True)
            (HERE / file).write_bytes((THERE / place).read_bytes())
        sums.write_text(''.join(f'{digest}  {file}\n' for file, digest in digests().items()))
    noted = {file: digest for digest, file in (line.split() for line in sums.read_text().splitlines())}
    # A script that nobody carries on purpose would still go into the app.
    if sorted(noted) != sorted(str(file.relative_to(HERE)) for file in HERE.glob('*/*')) or digests() != noted:
        sys.exit('The scripts of "wsl" in engine/src/Engine/Linux/tools are not those of SHA256SUMS. Take them again: python3 engine/tools.py take')
    # A script names what lies beside it as $here/NAME. One that is missing would only show when a person adds that tool.
    for file in FILES:
        for name in re.findall(r'\$here/([\w.-]+)', (HERE / file).read_text(encoding='utf-8')) if file.endswith('.sh') else ():
            if f'{file.split("/")[0]}/{name}' not in FILES:
                sys.exit(f'engine/src/Engine/Linux/tools/{file} needs {name}, and nothing brings it. Add it to FILES in engine/tools.py')
    names = [re.search(r"^SYSTEM_NAME='(.+)'$", (HERE / system / 'system.sh').read_text(encoding='utf-8'), re.M)[1] for system in SYSTEMS]
    if (own := digest(DISK_TOOL)) not in (project / 'engine/src/Engine/Names.cs').read_text(encoding='utf-8'):
        sys.exit(f'engine/src/Engine/Linux/wsl-disk.py is {own}, and engine/src/Engine/Names.cs expects another one')
    newer = THERE.is_dir() and digests(there=True) != noted
    print(f'tools for {", ".join(names)}' + ('. "wsl" HAS OTHER SCRIPTS NOW, take them before a candidate' if newer else ''))
    if DISK_TOOL_THERE.is_file() and digest(DISK_TOOL_THERE) != own:
        print('"wsl" HAS ANOTHER wsl-disk.py NOW, take it before a candidate')
