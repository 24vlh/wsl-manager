#!/bin/bash
# Says whether the parts of one run hold every test of the engine once: whole.sh FILE FILE. Each file is what one part said.
# A part that is missing, one that is there twice or a test that no part took is an error.
cat "$@" | sed -nE 's/.*\b([0-9]+) passed, ([0-9]+) failed, .*, part ([0-9]+) of ([0-9]+), ([0-9]+) tests in all.*/\3 \4 \5 \1 \2/p' | sort -n | awk '
  { if ($1 != NR || (NR > 1 && ($2 != parts || $3 != all))) odd = 1; parts = $2; all = $3; ran += $4 + $5 }
  END {
    if (odd || NR == 0 || NR != parts || ran != all) { printf "NOT WHOLE  %d parts of %d ran %d of %d tests\n", NR, parts, ran, all; exit 1 }
    printf "%d tests, each in one of %d parts\n", all, parts
  }'
