#!/bin/bash
# The jobs and scripts of the engine inside of the real Debian, Ubuntu and CentOS, in containers without rights and without a network. systems.sh [SYSTEM] [--online]
# SYSTEM can also be a part of what stands at the head of each result, such as "chosen versions" or "Ubuntu, 24".
# With --online they have the internet, and the engine adds all developer tools and brings the programs up to date. About 20 minutes, three boxes for each system side by side.
# The files of the publishers (about 1.2 GB) stay in WORK/systems. The containers and everything temporary lie in a folder of this test alone in the home folder,
# because the disk of the projects can be small. It goes at the end, also when the test is cut off. What a killed one left goes at the next start.
. "$(dirname "${BASH_SOURCE[0]}")/../work.sh"
command -v podman >/dev/null || { echo "This test needs Podman." >&2; exit 1; }
bring; cd "$copy/engine"; mkdir -p "$WORK/systems"
export BOXES_HOME="$HOME/.cache/wsl-manager-systems"
clean() {
  # Only the containers in this folder. Those of others have another one.
  podman --root "$BOXES_HOME/boxes" --runroot "$BOXES_HOME/run" rm --all --force --time 0 >/dev/null 2>&1 8>&-
  podman unshare rm -rf --one-file-system -- "$BOXES_HOME" 8>&-
}
run=''
trap clean EXIT; trap '[ -z "$run" ] || { kill "$run"; wait "$run"; }; exit 130' INT TERM HUP
clean; mkdir -p "$BOXES_HOME/tmp"
build build tests -c Release || exit 1
# 200 MB for its own data. A job that keeps a large file in memory ends with an error.
DOTNET_GCHeapHardLimit=C800000 TMPDIR="$BOXES_HOME/tmp" "${limit[@]}" nice -n 10 timeout 3000 out/bin/Checks/Release/net10.0/Checks --systems "$WORK/systems" "$@" 8>&- &
run=$!; wait "$run"
