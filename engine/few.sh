#!/bin/bash
# Run only the tests whose names hold these words, after check.sh has built them. few.sh "WORDS" "WORDS"
. "$(dirname "${BASH_SOURCE[0]}")/../work.sh"
cd "$copy/engine"; export TMPDIR=/dev/shm/wsl-manager-few-$$; mkdir -p $TMPDIR; trap 'rm -rf -- "$TMPDIR"' EXIT; bad=0
for words in "$@"; do echo "--- $words"; "${limit[@]}" timeout 100 out/bin/Checks/Release/net10.0/Checks "$words" 2>&1 | tail -8 | cut -c1-500; [ "${PIPESTATUS[0]}" = 0 ] || bad=1; done
exit $bad
