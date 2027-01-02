# Brings the programs of a Linux up to date, with the same commands as the scripts of "wsl". A setting that a person changed stays.
# look: how many wait, each one with its old and its new version, and what they download. load: download them. install: put them in. check: nothing is half done and nothing waits. stop: end the download.
# All of it runs in brackets, so "exit" ends only them. The engine counts a script as ended when it has reached its last line.
(
export DEBIAN_FRONTEND=noninteractive NEEDRESTART_SUSPEND=1 LC_ALL=C
mark=/run/wsl-manager-update.pid
log=$(mktemp /run/wsl-manager.XXXXXX); trap 'rm -f "$log" "$log.code"' EXIT
finish() { echo "ended $1"; exit 0; }

# The programs only say in words what stopped them.
fail() {
  said=$(grep -vE '^[[:space:]]*$' "$log" | tail -n 3 | tr '\n' ' ' | cut -c1-400); echo "said $said"
  has() { grep -qiE "$1" "$log"; }
  if has 'no space left|enough free space|more space needed'; then finish 12; fi
  if has 'could not get lock|unable to (acquire|lock)|exit_on_lock|lock is held|waiting for process|already locked'; then finish 13; fi
  if has 'resolving|resolve host|network is unreachable|no route to host'; then finish 10; fi
  if has 'failed to fetch|failed to download|cannot download|could not connect|timed out|timeout|status code'; then finish 11; fi
  finish 1
}
quiet() { "$@" >>"$log" 2>&1 </dev/null || fail; }

# "at 40" for a line that says how far a program is: apt has lines for programs, dnf counts "(3/12)" and " 3/12".
far() {
  case $1$2 in *[!0-9]*|'') return 0 ;; esac
  [ "$2" -eq 0 ] || echo "at $(($1 * 100 / $2))"
}
tell() {
  while IFS= read -r line; do
    line=${line%"${line##*[! ]}"}
    case $line in
      code:*) echo "${line#code:}" >"$log.code"; continue ;;
      dlstatus:*:*:*|pmstatus:*:*:*) part=${line#*:*:}; far "${part%%[.:]*}" 100; continue ;;
      \(*/*\)*) part=${line#\(}; part=${part%%\)*}; far "${part%/*}" "${part#*/}" ;;
      *\ [0-9]*/[0-9]*) part=${line##* }; far "${part%/*}" "${part#*/}" ;;
    esac
    printf '%s\n' "$line" >>"$log"
  done
}
# Runs a program and passes on how far it is. Its number is written down only while it may be stopped.
follow() {
  can=$1; shift
  {
    "$@" 2>&1 </dev/null & now=$!
    [ "$can" != stops ] || echo "$now" >"$mark"
    code=0; wait "$now" || code=$?
    rm -f "$mark"; echo "code:$code"
  } | tell
  [ "$(cat "$log.code" 2>/dev/null)" = 0 ] || fail
}

if command -v apt-get >/dev/null; then
  waits() {
    all=$(apt-get -s upgrade --with-new-pkgs 2>>"$log" </dev/null) || fail
    count=$(printf '%s\n' "$all" | grep -c '^Inst ' || true)
    # Inst NAME [OLD] (NEW SOURCE), and without a version in brackets for one that comes along for the first time.
    names=$(printf '%s\n' "$all" | sed -nE 's/^Inst ([^ ]+) (\[([^]]*)\] )?\(([^ )]+).*/\1\t\3\t\4/p')
    all=$(apt-get -y upgrade --with-new-pkgs --print-uris 2>>"$log" </dev/null) || fail
    bytes=$(printf '%s\n' "$all" | awk "/^'/ {sum += \$3} END {printf \"%.0f\", sum}")
  }
  with() { apt-get -y -o Dpkg::Options::=--force-confdef -o Dpkg::Options::=--force-confold -o DPkg::Lock::Timeout=30 "$@"; }
  repair() { quiet dpkg --force-confdef --force-confold --configure -a; }
  # Without this option apt reports success when it could not read a list. The updates would be missed.
  lists() { quiet apt-get update -o APT::Update::Error-Mode=any -o DPkg::Lock::Timeout=30; }
  load() { repair; lists; follow stops apt-get -y -o APT::Status-Fd=1 -o DPkg::Lock::Timeout=30 --download-only upgrade --with-new-pkgs; }
  put() { repair; follow stays with -o APT::Status-Fd=1 upgrade --with-new-pkgs; }
  whole() { [ -z "$(dpkg --audit 2>&1)" ]; }
elif command -v dnf >/dev/null; then
  waits() {
    # Only check-update keeps to a lock on a version, as the update itself does. repoquery knows the size. A long name pushes the rest to the next line.
    code=0; all=$(dnf -q check-update 2>>"$log" </dev/null) || code=$?
    [ "$code" -eq 0 ] || [ "$code" -eq 100 ] || fail
    all=$(printf '%s\n' "$all" | awk '/^Obsoleting/ {exit} {for (i = 1; i <= NF; i++) {part[n++] = $i; if (n == 3) {at = match(part[0], /\.[^.]*$/); print substr(part[0], 1, at - 1) "-" part[1] substr(part[0], at); n = 0}}}')
    # shellcheck disable=SC2086
    [ -z "$all" ] || all=$(dnf -q repoquery --latest-limit=1 --qf '%{name} %{downloadsize} %{version}-%{release}\n' $all 2>>"$log" </dev/null) || fail
    count=$(printf '%s\n' "$all" | awk 'NF == 3 {n++} END {print n + 0}'); bytes=$(printf '%s\n' "$all" | awk 'NF == 3 {sum += $2} END {printf "%.0f", sum}')
    names=$(printf '%s\n' "$all" | while read -r name size next; do [ -n "$next" ] || continue; printf '%s\t%s\t%s\n' "$name" "$(rpm -q --qf '%{VERSION}-%{RELEASE}\n' "$name" 2>/dev/null | grep -v ' ' | tail -n 1)" "$next"; done)
  }
  with() { dnf -y --setopt=exit_on_lock=True "$@"; }
  lists() { quiet with --refresh makecache; }
  load() { follow stops dnf -y --setopt=exit_on_lock=True --refresh upgrade --downloadonly; }
  put() { follow stays with upgrade; }
  whole() { rpm -q rpm >/dev/null 2>&1; }
else echo "missing apt or dnf"; finish 3; fi

case $1 in
  look) lists; waits; echo "count $count"; echo "bytes $bytes"; [ -z "$names" ] || printf '%s\n' "$names" | sed 's/^/new /' ;;
  load) load ;;
  install) put ;;
  check) whole || finish 14; waits; [ "$count" -eq 0 ] || { echo "said $count still wait"; finish 14; } ;;
  stop) if now=$(cat "$mark" 2>/dev/null) && grep -qE '^(apt-get|dnf|python3?)' "/proc/$now/comm" 2>/dev/null; then kill "$now" || true; fi ;;
esac
finish 0
)
