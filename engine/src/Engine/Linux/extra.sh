# Runs one of the other scripts of the project "wsl": for Git, Android, browser tests and Codex. extra.sh SCRIPT WORDS, or extra.sh stop
# The engine puts their files before this line, packed as text, into the function "files". What the script says goes on, each line after the word "line".
# At the end comes the reason in the script's own words, and the same number for it that the scripts for the tools have.
# Only a login shell knows where Node.js and what pnpm adds lie, for example Codex, and this is none.
PATH=/usr/local/bin:/usr/local/share/pnpm/bin:$PATH; export PATH
command -v bash >/dev/null || { echo "missing bash"; exit 3; }
(
mark=/run/wsl-manager-extra.pid
if [ "$1" = stop ]; then
  # The script ends after the command at which it is, so no package is left half installed, and takes back what it began.
  if now=$(cat "$mark" 2>/dev/null) && tr '\0' ' ' <"/proc/$now/cmdline" 2>/dev/null | grep -q wsl-manager; then kill "$now" || true; fi
  echo "ended 0"; exit 0
fi
# On a full disk the files don't arrive, or only in part. Nothing of that is started.
full() { echo "said There is no space left in /tmp of this Linux"; echo "ended 12"; exit 0; }
dir=$(mktemp -d /tmp/wsl-manager.XXXXXX) || full; trap 'rm -rf "$dir"' EXIT
cd "$dir" && files && sha256sum --quiet -c sums >&2 || full
script=$dir/$1; shift
cd "$HOME"; : >"$dir/said"
{
  bash -c 'trap "exit 130" INT TERM; script=$1; shift; . "$script"' wsl-manager "$script" "$@" </dev/null 2>&1 & now=$!
  [ "$(id -u)" != 0 ] || echo "$now" >"$mark"
  code=0; wait "$now" || code=$?
  [ "$(id -u)" != 0 ] || rm -f "$mark"
  echo "$code" >"$dir/code"
} | while IFS= read -r line || [ -n "$line" ]; do printf '%s\n' "$line" >>"$dir/said"; printf 'line %s\n' "$line"; done
code=$(cat "$dir/code")
if [ "$code" != 0 ]; then
  has() { grep -qiE "$1" "$dir/said"; }
  why=$(grep -E '\]\[ERR(OR)?\]' "$dir/said" | tail -n 1 | sed 's/^\[[^]]*\]\[[A-Z]*\] *//'); [ -n "$why" ] || why=$(grep -vE '^[[:space:]]*$' "$dir/said" | tail -n 1)
  printf 'said %s\n' "$(printf '%s' "$why" | cut -c1-400)"
  if [ "$code" = 130 ] || [ "$code" = 143 ]; then code=15
  elif has '^Supported here: '; then code=3; grep -E '^Supported here: ' "$dir/said" | tail -n 1 | sed 's/^/said /'
  elif has 'no space left|enough free space|more space needed|curl: \(23\)'; then code=12
  elif has 'could not get lock|unable to (acquire|lock)|exit_on_lock|lock is held|waiting for process|already locked'; then code=13
  elif has 'could not resolve|resolving|network is unreachable|no route to host|temporary failure in name'; then code=10
  elif has 'failed to (fetch|download)|cannot download|could not connect|timed out|connection (refused|reset)|curl: \([0-9]+\)|error: failed to connect'; then code=11
  else code=1; fi
fi
echo "ended $code"
)
