#!/bin/bash
# Build and run all tests of the engine. They use a WSL of their own in memory and never touch the real one. check.sh [PART OF A NAME]
# Without a name four equal parts run side by side, each with its own limit of memory. PARTS is another number of them. check.sh 2/4 runs only the second of four.
# At the end whole.sh counts whether every test ran in one of them.
. "$(dirname "${BASH_SOURCE[0]}")/../work.sh"
python3 -B "$project/engine/tools.py" || exit 1
bring; cd "$copy/engine"
for what in src/Cli tests; do build build $what -c Release || exit 1; done
export TMPDIR=/dev/shm/wsl-manager-$$; mkdir -p $TMPDIR; trap 'rm -rf -- "$TMPDIR"' EXIT
checks() { "${limit[@]}" timeout 1200 out/bin/Checks/Release/net10.0/Checks "$@" 8>&-; }
parts=${PARTS:-4}; if [ $# -gt 0 ] || [ "$parts" = 1 ]; then checks "$@"; exit; fi
running=(); for part in $(seq "$parts"); do checks "$part/$parts" > "$TMPDIR/$part.txt" 2>&1 & running+=($!); done
bad=0; for part in $(seq "$parts"); do wait "${running[part-1]}" || bad=1; sed "s|^|$part/$parts  |" "$TMPDIR/$part.txt"; done
bash "$project/engine/whole.sh" "$TMPDIR"/[0-9]*.txt || bad=1
exit $bad
