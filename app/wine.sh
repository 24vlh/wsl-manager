#!/bin/bash
# Run the checks of the window in Wine, on Linux and without a virtual machine. It needs Podman. Nothing appears on a desktop and nothing outside the container can be reached.
#   bash app/wine.sh                  every check. With words only the checks that have them in their name
#   bash app/wine.sh widths           every screen at every width
#   bash app/wine.sh pictures FOLDER  every screen as a picture. Names of screens in ONLY_SCREENS, with commas, take only those
#   bash app/wine.sh review FOLDER    every screen by itself in every look and language, with the place of every button
# SHARE=2/4 takes the second of four equal parts of widths, pictures or review, for four computers.
# It proves the flows. How Windows draws, speaks and gives the keyboard can only be seen there, so the checks run on a real Windows before a release.
. "$(dirname "${BASH_SOURCE[0]}")/../work.sh"
image=localhost/wsl-manager-wine; parts=${PARTS:-6}; out="$WORK/wine"
# Without a change in its folder this takes a second.
podman build -q -t $image "$project/app/wine" 8>&- >/dev/null || exit 1
( set -e; bring; cd "$copy/app"; library
  build publish WslManager.Tests/WslManager.Tests.csproj -c Release -p:InWine=true -o out/wine.new --disable-build-servers
  rm -rf "$out"; mkdir -p "$out/results"; mv out/wine.new "$out/app" ) || exit 1
to=(); mode=("$@"); many=$((parts * 4))
case "${1:-}" in widths) mode=(widths);; pictures) mkdir -p "$2"; to=(-v "$(realpath "$2"):/out"); mode=(drawn /out);;
  review) mkdir -p "$2"; to=(-v "$(realpath "$2"):/out"); mode=(review /out); many=${MANY:-120};; esac
one() { podman run --rm --network none --cap-drop all --security-opt no-new-privileges --memory 3g --memory-swap 3g --pids-limit 1000 -e ONLY_SCREENS="${ONLY_SCREENS:-}" -v "$out/app:/app:ro" "${to[@]}" $image /run.sh "$@" 8>&-; }
# A few checks by name need no share.
case "${1:-widths}" in widths|pictures|review) ;; *) many=1;; esac
running=0; share=${SHARE:-1/1}
[ "$share" = 1/1 ] || [ $# -gt 0 ] || { echo "The checks prove together that nothing was left out, so they stay on one computer." >&2; exit 1; }
for part in $(seq "${share%/*}" "${share#*/}" $many); do
  ( one "${mode[@]}" "$part/$many" > "$out/results/$part.txt" 2>&1; echo "exit $?" >> "$out/results/$part.txt" ) &
  (( ++running >= parts )) && { wait -n; ((running--)); }
done; wait
cat "$out"/results/*.txt | grep -av "^0 screens\|^All 0 checks\|^exit 0\|^REACHED\|^WANTED\|^$"
bad=$(grep -aL "^exit 0" "$out"/results/*.txt | wc -l)
# Every check together uses everything that the window can ask and order. What none of them reached has no button, or nobody has tried it.
if [ $# = 0 ]; then
  names() { cat "$out"/results/*.txt | tr -d '\r' | sed -n "s/^$1 //p" | tr ' ' '\n' | sort -u; }
  never=$(comm -13 <(names REACHED) <(names WANTED))
  [ "$(names WANTED | wc -l)" -gt 50 ] || never="The list of what the window can do is missing."
  if [ -n "$never" ]; then sed 's/^/NO WAY  /' <<< "$never"; ((bad++)); else echo "Each of the $(names WANTED | wc -l) questions and orders of the window was used."; fi
fi
echo "$many parts, $bad with a fault"; exit $((bad > 0))
