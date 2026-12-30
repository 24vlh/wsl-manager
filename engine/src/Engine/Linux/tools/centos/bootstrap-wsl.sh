#!/usr/bin/env bash
# Sets up this Linux for development. wsl-setup.ps1 runs it for you as root.
# It needs only the files in its own folder. Run it again at any time: it repairs what is missing.
set -euo pipefail
umask 022
export PATH=/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin LC_ALL=C.UTF-8

here=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)
# shellcheck source-path=SCRIPTDIR source=system.sh
source "$here/system.sh"

usage() {
  cat <<EOF2
Run this as root in $SYSTEM_NAME on WSL 2:
  bash bootstrap-wsl.sh --user=NAME [--access=linux|core|full]            Set up or repair
  bash bootstrap-wsl.sh --user=NAME [--access=linux|core|full] --update   Also update all packages and tools
  bash bootstrap-wsl.sh --user=NAME [--access=linux|core|full] --verify   Only check, change nothing
  bash bootstrap-wsl.sh --user=NAME --tools=git,node [--verify|--update]  Add single tools, check them or bring them up to date
  bash bootstrap-wsl.sh --user=NAME --have[=git,node]                     Show which tools are there. Nothing is changed
  bash bootstrap-wsl.sh --user=NAME --remove=prompt,guard                 Take these two settings off again
  bash bootstrap-wsl.sh --stop                                            End a running setup after its current step

linux  Only Linux itself: all updates, the Linux login, systemd and the prompt. Core or full can follow later.
core   Linux plus build tools, Git, Node.js with pnpm, PowerShell and a browser for tests. The default.
full   Core plus Podman, the GitHub CLI, the Codex CLI and the Claude CLI.
The user gets sudo without a password. SSH keys and Git signing have their own scripts.

Single tools for --tools: git, node, python (with pip and venv), podman and build (C and C++ compiler with make). These are
the ones that --have shows. More for developers: terminal (ripgrep, jq, fd, bat and others), pnpm, typescript, angular, nest,
powershell, browser (for tests), gh (GitHub CLI), sandbox (Bubblewrap), codex, claude and cairo. Two are settings and no
programs: prompt shows the folder and the Git branch, and guard blocks npm, npx and yarn, so that only pnpm is used.
Each one brings only what it needs. The login, sudo, wsl.conf and what is installed already stay as they are.

For a program that runs this:
  --events     Standard output holds one JSON object per line and nothing else. All other text goes to standard error.
               step     updates, login, settings, tools, node or checks. Empty before the first step.
                        With --have, and for the checks of --tools, the name of the tool
               state    start and done of a step, with its number in amount and all steps in total
                        progress inside a step, with percent in amount and 100 in total. It starts again when a step
                        installs a second time
                        ok or wrong for one check
                        there or missing for one tool with --have. message is its version. For a missing one it is the
                        version that would come, and amount the download in bytes, 0 when that is not known now
                        finished, stopped or failed as the last line
               code     The reason after wrong, stopped and failed. After missing, the other tools that would come along
               message  One sentence for people
  Exit codes   0 finished, 10 internet, 11 server, 12 space, 13 busy, 14 check, 15 stopped, 1 other
EOF2
}

events=false step='' reported=false
say() { printf '[setup] %s\n' "$*"; }

# event <state> [amount] [total] [code] [message]. One JSON object in one line, only with --events.
event() {
  $events || return 0
  local text=${5:-}
  text=${text//[[:cntrl:]]/ }
  text=${text//\\/\\\\}
  printf '{"step":"%s","state":"%s","amount":%s,"total":%s,"code":"%s","message":"%s"}\n' \
    "$step" "$1" "${2:-0}" "${3:-0}" "${4:-}" "${text//\"/\\\"}" >&3
}

# fail <reason> <text>. Every reason has its own exit code.
declare -A codes=([other]=1 [internet]=10 [server]=11 [space]=12 [busy]=13 [check]=14 [stopped]=15)
fail() {
  reported=true
  if [[ $1 == stopped ]]; then say "$2"; event stopped 0 0 "$1" "$2"
  else printf '[setup][ERROR] %s\n' "$2" >&2; event failed 0 0 "$1" "$2"; fi
  exit "${codes[$1]}"
}
die() { fail other "$*"; }

basic_tools=(git node python podman build)
more_tools=(terminal pnpm typescript angular nest powershell browser gh sandbox codex claude cairo prompt guard)
user='' access='' update=false verify=false stop=false have=false remove=false single=false tools=()
for argument; do
  case $argument in
    --user=*) user=${argument#*=} ;;
    --access=linux|--access=core|--access=full) access=${argument#*=} ;;
    --update) update=true ;;
    --verify) verify=true ;;
    --tools=*) single=true; IFS=, read -ra tools <<<"${argument#*=}" ;;
    --have) single=true have=true tools=("${basic_tools[@]}") ;;
    --have=*) single=true have=true; IFS=, read -ra tools <<<"${argument#*=}" ;;
    --remove=*) single=true remove=true; IFS=, read -ra tools <<<"${argument#*=}" ;;
    --stop) stop=true ;;
    --events) $events || { events=true; exec 3>&1 1>&2; } ;;
    -h|--help) usage; exit 0 ;;
    *) usage >&2; die "Unknown option: $argument" ;;
  esac
done
! { $update && $verify; } || die 'Choose --update or --verify, not both.'
if $single; then
  modes=0
  for argument; do case $argument in --tools=*|--have|--have=*|--remove=*) modes=$((modes + 1)) ;; esac; done
  (( modes == 1 )) || die 'Choose one of --tools, --have and --remove.'
  [[ -z $access ]] || die '--tools, --have and --remove go without --access.'
  if { $have || $remove; } && { $update || $verify; }; then die '--update and --verify go with --tools, not with --have and --remove.'; fi
  (( ${#tools[@]} )) || die 'Name the tools, for example --tools=git,node.'
  for tool in "${tools[@]}"; do
    [[ -n $tool && " ${basic_tools[*]} ${more_tools[*]} " == *" $tool "* ]] || die "There is no tool named $tool. Choose from ${basic_tools[*]} ${more_tools[*]}."
    if $remove && [[ $tool != prompt && $tool != guard ]]; then die 'Only prompt and guard can be taken off. Remove a program with the package manager of this Linux.'; fi
  done
fi
access=${access:-core}
lock=/run/wsl-setup.lock
if $stop; then
  (( EUID == 0 )) || die 'Run this as root.'
  if [[ ! -e $lock ]] || flock -n "$lock" true; then say 'No setup is running.'; exit 0; fi
  read -r running <"$lock" || true
  [[ $running =~ ^[0-9]+$ ]] || die 'The setup is just starting. Try again.'
  kill -TERM "$running"
  say 'The running setup ends after its current step.'
  exit 0
fi
if [[ ! $user =~ ^[a-z_][a-z0-9_-]{0,31}$ ]] || { [[ $user == root ]] && ! $single; }; then
  die 'Give the Linux login with --user. Use lowercase letters, digits, _ or - and start with a letter. root is not allowed.'
fi

# shellcheck disable=SC1091
system=$(. /etc/os-release && printf '%s:%s' "$ID" "${VERSION_ID:-}")
[[ $system == "$SYSTEM_ID" ]] || die "This folder sets up $SYSTEM_NAME. This is $system."
grep -qi microsoft /proc/sys/kernel/osrelease || die 'Run this inside WSL.'
(( EUID == 0 )) || die 'Run this as root.'
if $single; then
  # Single tools change no login, so any that can be opened will do.
  id "$user" >/dev/null 2>&1 || die "There is no login $user in this Linux."
else
  uid=$(id -u "$user" 2>/dev/null || echo 1000)
  if (( uid < 1000 || uid == 65534 )); then
    die "$user is a system account. Choose another login."
  fi
fi

# One setup at a time. The lock ends with this program, also when it is killed. --have only looks and needs none.
if ! $have; then
  exec 9<>"$lock"
  flock -n 9 || fail busy 'Another setup is running in this Linux. Wait until it has ended, then start the same again.'
  echo "$$" >"$lock"
fi
work=$(mktemp -d) stops=0
finish() {
  local code=$?
  rm -rf -- "$work"
  if (( code == 0 )) || $reported; then return; fi
  if $stop; then fail stopped 'Stopped. What is done stays. Start the same again to continue.'; fi
  die 'This step ended with an error. The messages above say why.'
}
trap finish EXIT

conf=/etc/wsl.conf
sudoers=/etc/sudoers.d/99-$user-nopasswd
path_profile=/etc/profile.d/00-local-path.sh
pnpm_home=/usr/local/share/pnpm
pnpm_profile=/etc/profile.d/pnpm.sh
corepack_profile=/etc/profile.d/corepack.sh
prompt_start='# >>> WSL-BOOTSTRAP PS1 START >>>'
prompt_end='# <<< WSL-BOOTSTRAP PS1 END <<<'

sudoers_text="# Managed by bootstrap-wsl.sh. For $user only.
$user ALL=(ALL) NOPASSWD: ALL"
# shellcheck disable=SC2016 # These lines are for the login shell to expand.
path_text='# Managed by bootstrap-wsl.sh. Tools installed on this computer come before the system ones.
export PATH=/usr/local/bin:$PATH'
pnpm_text="# Managed by bootstrap-wsl.sh
export PNPM_HOME=$pnpm_home
export PATH=\"/usr/local/bin:\$PNPM_HOME/bin:\$PNPM_HOME:\$PATH\"
export PNPM_STORE_DIR=$pnpm_home/store
export NPM_CONFIG_STORE_DIR=$pnpm_home/store"
corepack_text='# Managed by bootstrap-wsl.sh
export COREPACK_ENABLE_DOWNLOAD_PROMPT=0'
# shellcheck disable=SC2016 # These lines are for the login shell to expand too.
prompt_text="$prompt_start"'
# Managed by bootstrap-wsl.sh. Shows the folder and the Git branch.
__wsl_bootstrap_prompt_branch=""

__wsl_bootstrap_git_branch() {
  command -v git >/dev/null 2>&1 || return 0
  git rev-parse --is-inside-work-tree >/dev/null 2>&1 || return 0

  local branch=""
  branch="$(git symbolic-ref --quiet --short HEAD 2>/dev/null)" \
    || branch="$(git rev-parse --short HEAD 2>/dev/null)" \
    || return 0

  printf "%s" "$branch"
}

__wsl_bootstrap_set_prompt() {
  local branch_color="" branch_segment=""
  __wsl_bootstrap_prompt_branch="$(__wsl_bootstrap_git_branch)" || __wsl_bootstrap_prompt_branch=""
  if [ -n "$__wsl_bootstrap_prompt_branch" ]; then
    branch_color="\[\e[33m\]"
    case $__wsl_bootstrap_prompt_branch in main|master) branch_color="\[\e[31m\]" ;; esac
    branch_segment=":${branch_color}\${__wsl_bootstrap_prompt_branch}\[\e[0m\]"
  fi
  PS1="\[\e[36m\]\u\[\e[0m\]:\[\e[32m\]\w\[\e[0m\]${branch_segment}# "
}

case ";${PROMPT_COMMAND:-};" in
  *";__wsl_bootstrap_set_prompt;"*) ;;
  *) PROMPT_COMMAND="__wsl_bootstrap_set_prompt${PROMPT_COMMAND:+;$PROMPT_COMMAND}" ;;
esac
'"$prompt_end"

as_user() { su - "$user" -c "$1" 3>&- 9>&-; }
user_home() { getent passwd "$user" | cut -d: -f6; }
# A Claude CLI that this login installed by itself updates itself. A second one beside it would only confuse.
own_claude() { [[ -x $(user_home)/.local/bin/claude ]]; }
use_pnpm() {
  export PNPM_HOME=$pnpm_home PNPM_STORE_DIR=$pnpm_home/store NPM_CONFIG_STORE_DIR=$pnpm_home/store
  export COREPACK_ENABLE_DOWNLOAD_PROMPT=0 PATH=/usr/local/bin:$pnpm_home/bin:$pnpm_home:/usr/bin:/bin:/usr/sbin:/sbin
}

# The bytes that have arrived from other computers
arrived() { awk 'NR > 2 { sub(/:/, " "); if ($1 != "lo") sum += $2 } END { printf "%.0f", sum }' /proc/net/dev; }
# Only when apt and dnf begin to install, they write into these files.
installing() { [[ -n $(find /var/log/apt/term.log /var/log/dpkg.log /var/lib/dnf/history.sqlite /var/lib/dnf/history.sqlite-wal -newer "$work/pid" 2>/dev/null) ]]; }

# Without a connection, apt and dnf ask every server they know again and again, for up to 18 minutes. So this looks beside them whether
# anything arrives. If not, and other servers do not answer either, twice in a row, it ends the command, and explain names the reason.
# An installation that has begun needs no connection and goes on.
guard() {
  local before misses=0 pid
  trap '' INT
  before=$(arrived)
  while sleep 10; do
    ! installing || return 0
    if (( $(arrived) - before > 50000 )) || online; then misses=0; else misses=$((misses + 1)); fi
    before=$(arrived)
    (( misses == 2 )) || continue
    ! installing || return 0
    pid=$(<"$work/pid")
    : >"$work/offline"
    kill -TERM -- "-$pid"
    sleep 10
    kill -KILL -- "-$pid"
    return 0
  done
}

# Some commands say nothing for minutes. Then this shows once a minute that the work goes on.
alive() {
  local from=$SECONDS
  trap '' INT
  while kill -0 "$$" 2>/dev/null && command sleep 60 >/dev/null 2>&1 3>&- 5>&- 9>&-; do
    say "Still working. Minutes in this command so far: $(((SECONDS - from) / 60))"
  done
}

# try <command...>. The output stays visible, and the errors are kept to find the reason. The command runs in the
# background and in its own session: Ctrl+C is answered at once and does not break an installation in the middle.
try() {
  # shellcheck disable=SC2016 # The new shell expands these. It writes its number down and becomes the command.
  local code child asked beside=() start=(setsid -w sh -c 'echo "$$" >"$0"; exec "$@"' "$work/pid")
  rm -f "$work/pid" "$work/offline"
  if $events; then
    { trap '' INT; { "${start[@]}" "$@" 2>&1 1>&5 5>&- 3>&- 9>&- | tee "$work/last" >&2; } 5>&1 | progress; } &
  else
    { trap '' INT; { "${start[@]}" "$@" 2>&1 1>&5 5>&- 3>&- 9>&- | tee "$work/last" >&2; } 5>&1; } &
  fi
  child=$!
  alive </dev/null 3>&- 9>&- &
  beside=("$!")
  if [[ $1 == apt-get || $1 == dnf ]]; then
    guard </dev/null >/dev/null 2>&1 3>&- 9>&- &
    beside+=("$!")
  fi
  while :; do
    asked=$stops code=0
    wait "$child" || code=$?
    (( asked != stops )) || break
  done
  kill "${beside[@]}" 2>/dev/null || true
  wait "${beside[@]}" 2>/dev/null || true
  cat "$work/last" >>"$work/errors"
  return "$code"
}

# Passes the output on and turns the counters of apt and dnf into events. Half is the download, half the installation.
progress() {
  local line percent last=0 doing
  while IFS= read -r line; do
    percent=0
    if [[ $line =~ ^(dl|pm)status:[^:]*:([0-9]+) ]]; then
      percent=$((BASH_REMATCH[2] / 2))
      [[ $line == dl* ]] || percent=$((percent + 50))
    else
      printf '%s\n' "$line"
      if [[ $line =~ ^\(([0-9]+)/([0-9]+)\):\  ]]; then percent=$((50 * BASH_REMATCH[1] / BASH_REMATCH[2]))
      elif [[ $line =~ ^\ +(Installing|Upgrading|Cleanup)\ .*\ ([0-9]+)/([0-9]+)\ *$ ]] && (( BASH_REMATCH[3] )); then
        percent=$((50 + 50 * BASH_REMATCH[2] / BASH_REMATCH[3]))
      fi
    fi
    if (( percent > last && percent <= 100 )); then
      last=$percent doing='Installing packages'
      (( percent > 50 )) || doing='Downloading packages'
      event progress "$percent" 100 '' "$doing"
    fi
  done
}

# run <command...>. Waits up to ten minutes for another installation, because a fresh system may be updating itself.
# Corepack gives up at the first request that fails, so it gets two more tries, and a download gets one. Without internet
# nothing is asked again, because a download has already waited a minute for it. The other tools try again by themselves.
run() {
  local code end=$((SECONDS + 600)) told=false left=2
  [[ $1 != curl ]] || left=1
  while :; do
    code=0
    try "$@" || code=$?
    (( code )) || return 0
    if ! $stop && (( left-- > 0 )) && { [[ $1 == curl ]] || grep -Fq 'Error when performing the request' "$work/last"; }; then
      if online; then sleep 5; continue; fi
      : >"$work/offline"
    fi
    if $stop || ! busy "$code" "$work/last" || (( SECONDS >= end )); then explain "$code"; fi
    $told || say 'Another installation or update is running in this Linux. Waiting up to ten minutes for it.'
    told=true
    sleep 5
  done
}
busy() { (( $1 == 200 )) || grep -Eqi 'could not get lock|frontend lock|locked by another process|unable to (lock|acquire)' "$2"; }

online() {
  local host
  for host in github.com registry.npmjs.org www.microsoft.com; do
    if command -v curl >/dev/null; then curl -q -s -o /dev/null --max-time 10 --proto '=https' "https://$host" && return 0
    else timeout 10 bash -c ": </dev/tcp/$host/443" 2>/dev/null && return 0; fi
  done
  return 1
}

# Less than 50 MB where packages go. Each package manager has its own words for that.
full() { { df -k --output=avail / /tmp /var /var/cache/dnf /var/cache/apt/archives 2>/dev/null || true; } | awk 'NR > 1 && $1 < 51200 { found = 1 } END { exit !found }'; }

# Finds the reason for a failed command in what it said in this step.
explain() {
  local server broken='could not resolve|temporary failure|failed to fetch|could not connect|unable to connect|connection (timed out|refused|reset)|timed? ?out|curl error|curl: \([0-9]+\)|cannot download|failed to download|ENOTFOUND|EAI_AGAIN|ECONN|ERR_PNPM_FETCH|ERR_PNPM_META|when performing the request' named="https?://[^/ ):\"']+|resolve( host)?:? '?[a-z0-9-]+([.][a-z0-9-]+)+"
  ! $stop || fail stopped 'Stopped. What is done stays. Start the same again to continue.'
  if full || grep -Eqi 'no space left|more space needed|more space on|enough free space|failed writing|curl(:| error) \(23\)' "$work/errors"; then
    fail space 'There is not enough free space in this Linux. Make room, then start the same again.'
  elif grep -Eqi 'read-only file system|input/output error' "$work/errors"; then
    fail space 'Linux cannot write to its disk. The Windows drive that holds it is probably full. Make room, restart WSL, then start the same again.'
  elif busy "$1" "$work/last"; then
    fail busy 'Another installation or update is still running in this Linux. Wait until it has ended, then start the same again.'
  elif [[ -e $work/offline ]] || ! online; then
    fail internet 'There is no internet connection. Check it, then start the same again.'
  elif grep -Eqi "$broken" "$work/errors"; then
    # The one in the last line that says what failed. An earlier one can be a server that answered after another try.
    server=$(grep -Ei "$broken" "$work/errors" | grep -Ei "$named" | tail -1 | grep -Eio "$named" | head -1 | sed -E "s/^resolve( host)?:? '?/https:\/\//I" || true)
    [[ -n $server ]] || server=$(grep -Eom1 'https?://[^/ ):"]+' "$work/errors" | head -1 || true)
    fail server "${server:-A server} does not answer as it should. This is usually over after a while. Start the same again later."
  fi
  die "This step ended with code $1. The messages above say why."
}

# A connection that goes silent for a minute counts as broken. Without that limit curl would wait for ever.
download() { run curl -q -fsSL --speed-limit 1 --speed-time 60 --proto '=https' --tlsv1.2 --output "$2" "$1"; }

# put_file <path> <mode> <text>. Replaces a file that setup owns in one move. Never follows a link.
put_file() {
  local next
  [[ ! -L $1 && ( ! -e $1 || -f $1 ) ]] || die "Not a normal file: $1"
  next=$(mktemp "$1.XXXXXX")
  printf '%s\n' "$3" >"$next"
  chmod "$2" "$next"
  if [[ -f $1 ]] && cmp -s "$next" "$1"; then rm -f -- "$next"; else mv -fT -- "$next" "$1"; fi
}

# The output of the package manager stays visible, so a failure shows its reason.
install_options=()
install_missing() {
  local -a missing
  mapfile -t missing < <(missing_packages "$@")
  (( ${#missing[@]} )) || return 0
  say "Installing ${#missing[@]} packages: ${missing[*]}"
  install_packages "${missing[@]}"
  mapfile -t missing < <(missing_packages "$@")
  (( ! ${#missing[@]} )) || die "Still missing after the installation: ${missing[*]}. The package manager's messages above say why."
}

# Prints the value WSL reads for a key in wsl.conf.
conf_value() {
  [[ -f $conf ]] || return 0
  awk -v section="$1" -v key="$2" '
    /^[ \t]*\[/ { s = $0; sub(/[#;].*/, "", s); gsub(/[][ \t\r]/, "", s); inside = tolower(s) == section; next }
    inside && /=/ {
      k = $0; sub(/=.*/, "", k); gsub(/[ \t]/, "", k)
      if (tolower(k) == key) { sub(/^[^=]*=/, ""); sub(/#.*/, ""); gsub(/[" \t\r]/, ""); print; exit }
    }' "$conf"
}

# Changes one value and leaves the rest of wsl.conf as it is. The old file is saved first.
set_conf_value() {
  [[ $(conf_value "$1" "$2") != "$3" ]] || return 0
  [[ -e $conf ]] || put_file "$conf" 644 ''
  if ! $conf_saved; then
    local copy
    copy=$conf.backup-$(date +%Y%m%d-%H%M%S)
    cp -p -- "$conf" "$copy"
    conf_saved=true
    say "Saved your previous wsl.conf as $copy"
  fi
  put_file "$conf" 644 "$(awk -v section="$1" -v key="$2" -v value="$3" -v has="$(conf_value "$1" "$2")" '
    /^[ \t]*\[/ {
      s = $0; sub(/[#;].*/, "", s); gsub(/[][ \t\r]/, "", s); inside = tolower(s) == section
      print
      if (inside && has == "" && !done) { print key "=" value; done = 1 }
      next
    }
    inside && !done && /=/ { k = $0; sub(/=.*/, "", k); gsub(/[ \t]/, "", k); if (tolower(k) == key) { print key "=" value; done = 1; next } }
    { print }
    END { if (!done) print "[" section "]\n" key "=" value }' "$conf")"
}
conf_saved=false

unit_masked() {
  ! systemctl cat "$1" >/dev/null 2>&1 || [[ $(systemctl is-enabled "$1" 2>/dev/null) == masked ]]
}

current_prompt() { sed -n "/^$prompt_start\$/,/^$prompt_end\$/p" "$(user_home)/.bashrc" 2>/dev/null; }

setup_user() {
  if ! id "$user" >/dev/null 2>&1; then
    say "Creating the Linux login $user"
    useradd -m -s /bin/bash -G "$ADMIN_GROUP" "$user"
  fi
  local check
  check=$(mktemp)
  printf '%s\n' "$sudoers_text" >"$check"
  visudo -cf "$check" >/dev/null || die 'The sudo rule is not valid. It was not saved.'
  rm -f -- "$check"
  put_file "$sudoers" 440 "$sudoers_text"
}

setup_shell() {
  local file next
  put_file "$path_profile" 644 "$path_text"
  file=$(user_home)/.bashrc
  [[ $(current_prompt) != "$prompt_text" ]] || return 0
  [[ ! -L $file ]] || die "Your .bashrc is a link. Add the prompt yourself or replace the link: $file"
  [[ -f $file ]] || install -m 644 -o "$user" -g "$(id -g "$user")" /dev/null "$file"
  [[ -z $(current_prompt) || $(current_prompt | tail -n 1) == "$prompt_end" ]] ||
    die "$file has the line '$prompt_start' without its end '$prompt_end'. Delete the old prompt there, then run setup again."
  next=$(mktemp "$file.XXXXXX")
  # The last expression ends a last line that has no line break.
  { sed -e "/^$prompt_start\$/,/^$prompt_end\$/d" -e "\$a\\" "$file"; printf '%s\n' "$prompt_text"; } >"$next"
  chmod --reference="$file" "$next"
  chown --reference="$file" "$next"
  mv -fT -- "$next" "$file"
}

setup_wsl() {
  local unit
  set_conf_value user default "$user"
  set_conf_value boot systemd true
  for unit in "${MASKED_UNITS[@]}"; do
    unit_masked "$unit" || { systemctl disable --now "$unit" >/dev/null 2>&1 || true; systemctl mask "$unit"; }
    systemctl reset-failed "$unit" >/dev/null 2>&1 || true
  done
}

# Takes the prompt out of .bashrc again. Everything else in the file stays.
remove_prompt() {
  local file next
  file=$(user_home)/.bashrc
  [[ -n $(current_prompt) ]] || return 0
  [[ ! -L $file ]] || die "Your .bashrc is a link. Take the prompt out yourself: $file"
  [[ $(current_prompt | tail -n 1) == "$prompt_end" ]] ||
    die "$file has the line '$prompt_start' without its end '$prompt_end'. Delete the old prompt there yourself."
  next=$(mktemp "$file.XXXXXX")
  sed -e "/^$prompt_start\$/,/^$prompt_end\$/d" "$file" >"$next"
  chmod --reference="$file" "$next"
  chown --reference="$file" "$next"
  mv -fT -- "$next" "$file"
}

setup_command_names() {
  # Debian and Ubuntu install these two under other names.
  local pair
  for pair in fd:fdfind bat:batcat; do
    command -v "${pair%:*}" >/dev/null || ln -s "$(command -v "${pair#*:}")" "/usr/local/bin/${pair%:*}"
  done
}

setup_npm_guard() {
  local name target
  for name in npm npx yarn; do
    target=/usr/local/bin/$name
    if [[ -e $target && $(readlink -f -- "$target") != */corepack/dist/* ]] && ! grep -q 'package-manager commands npm, npx, and yarn are restricted' "$target"; then
      die "$target is not from this setup. Move it away, then run setup again."
    fi
    cmp -s "$here/npm-guard.sh" "$target" || { rm -f -- "$target"; install -m 755 "$here/npm-guard.sh" "$target"; }
  done
}

# After that npm, npx and yarn are the programs of the system again.
remove_npm_guard() {
  local name target
  for name in npm npx yarn; do
    target=/usr/local/bin/$name
    if [[ -f $target && ! -L $target ]] && grep -q 'package-manager commands npm, npx, and yarn are restricted' "$target"; then rm -f -- "$target"; fi
  done
  if command -v corepack >/dev/null; then corepack enable yarn; fi
}

# These tools report errors in their normal output.
run_node() { run sh -c 'exec "$@" >&2' sh "$@"; }

setup_pnpm() {
  use_pnpm
  command -v corepack >/dev/null || WSL_BOOTSTRAP_ALLOW_NPM=1 run_node npm install -g corepack
  if $update || ! pnpm --version >/dev/null 2>&1; then
    corepack enable
    run_node corepack prepare pnpm@latest --activate
    # Corepack remembers the version for each login.
    ! $update || run_node su - "$user" -c 'COREPACK_ENABLE_DOWNLOAD_PROMPT=0 corepack prepare pnpm@latest --activate'
  fi
  install -d -m 755 "$pnpm_home" "$pnpm_home/bin" "$pnpm_home/global" "$pnpm_home/store"
  put_file "$pnpm_profile" 644 "$pnpm_text"
  put_file "$corepack_profile" 644 "$corepack_text"
  pnpm config set global-dir "$pnpm_home/global" --global
  pnpm config set global-bin-dir "$pnpm_home/bin" --global
  pnpm config set store-dir "$pnpm_home/store" --global
}

# The store belongs to the login, because pnpm writes into it for every project.
give_pnpm() {
  chown -R "$user:$(id -gn "$user")" "$pnpm_home/store"
  as_user 'mkdir -p -m 700 ~/.config ~/.config/pnpm'
  as_user "PATH=/usr/local/bin:$pnpm_home/bin:/usr/bin:/bin COREPACK_ENABLE_DOWNLOAD_PROMPT=0 pnpm config set store-dir $pnpm_home/store"
}

setup_node() {
  setup_pnpm
  if $update || ! commands_present tsc nest ng >/dev/null; then
    say 'Installing TypeScript, the Nest CLI and the Angular CLI'
    run_node pnpm add -g typescript @nestjs/cli @angular/cli
  fi
  if [[ $access == full ]] && { $update || ! command -v codex >/dev/null; }; then
    say 'Installing the Codex CLI'
    run_node pnpm add -g @openai/codex
  fi
  give_pnpm
  setup_npm_guard
}

# check <text> <command...>. Shows one line per check and counts the failures.
failures=0
check() {
  local text=$1 output code=0
  shift
  output=$("$@" 2>&1) || code=$?
  ! $stop || fail stopped 'Stopped. Start the same again to continue.'
  if (( ! code )); then
    output=$text${output:+: ${output%%$'\n'*}}
    printf '[OK]    %s\n' "$output"
    event ok 0 0 '' "$output"
  else
    failures=$((failures + 1))
    # For a program that is not there, bash names itself and a line of this file. The name of the program is what helps.
    [[ ! $output =~ ([^ :]+):\ command\ not\ found ]] || output="missing ${BASH_REMATCH[1]}"
    output=$text${output:+: $output}
    printf '[WRONG] %s\n' "$output"
    event wrong 0 0 check "$output"
  fi
}

commands_present() {
  local name missing=()
  for name; do command -v "$name" >/dev/null || missing+=("$name"); done
  (( ! ${#missing[@]} )) || { echo "missing ${missing[*]}"; return 1; }
}
same_text() { [[ -f $1 && $(<"$1") == "$2" ]] || { echo "$1 is missing or was changed"; return 1; }; }
conf_is() { local value; value=$(conf_value "$1" "$2"); [[ $value == "$3" ]] || { echo "[$1] $2 is ${value:-not set} in $conf, expected $3"; return 1; }; }
node_ready() {
  local major
  major=$(node -p 'process.versions.node.split(".")[0]') && node --version
  (( major >= 22 )) || { echo 'Version 22 or newer is needed.'; return 1; }
}
pnpm_ready() {
  as_user 'pnpm --version' || return 1
  [[ $(as_user 'pnpm store path' | tail -1) == "$pnpm_home/store"/* ]] || { echo "The store is not in $pnpm_home/store."; return 1; }
  [[ -z $(find "$pnpm_home/store" ! -user "$user" -print -quit) ]] || { echo "Some files in $pnpm_home/store do not belong to $user."; return 1; }
}
npm_guarded() {
  local name
  for name in npm npx yarn; do
    ! as_user "$name --version" >/dev/null 2>&1 || { echo "$name is not blocked"; return 1; }
  done
  WSL_BOOTSTRAP_ALLOW_NPM=1 npm --version >/dev/null
}
codex_sandbox() {
  # Runs one local command in the sandbox. It needs no login and calls no model.
  # shellcheck disable=SC2016 # The user's shell expands these.
  as_user 'set -e; cd /tmp; home=$(mktemp -d "$HOME/.wsl-codex-check.XXXXXXXX"); trap '\''rm -rf -- "$home"'\'' EXIT; export CODEX_HOME=$home; codex --version; codex sandbox -- /bin/true'
}

check_all() {
  local unit
  use_pnpm
  if ! id "$user" >/dev/null 2>&1; then die "The Linux login $user does not exist. Run setup first."; fi
  check "$user can use sudo without a password" as_user 'sudo -n true'
  check "$user is the default login in wsl.conf" conf_is user default "$user"
  check 'systemd is switched on in wsl.conf' conf_is boot systemd true
  ! $verify || check 'systemd is running' test -d /run/systemd/system
  for unit in "${MASKED_UNITS[@]}"; do check "$unit is off, WSL cannot run it" unit_masked "$unit"; done
  check 'Search path' same_text "$path_profile" "$path_text"
  check 'Prompt with the Git branch' test "$(current_prompt)" = "$prompt_text"
  [[ $access != linux ]] || return 0
  check 'Command line tools' commands_present diff cmp expect fuser flock g++ make rg jq fd bat yq shellcheck python3 pip3 \
    unzip zip tar xz rsync ncdu nano ssh openssl gpg perl curl lsblk blkid findmnt mount mkfs.ext4 e2label e2fsck unshare \
    nsenter wipefs base64
  check 'Git' git --version
  # shellcheck disable=SC2016 # PowerShell expands this.
  check 'PowerShell' pwsh -NoLogo -NoProfile -NonInteractive -Command '"$($PSVersionTable.PSVersion)"'
  check 'Node.js' node_ready
  check 'Corepack' corepack --version
  check 'pnpm' pnpm_ready
  check 'pnpm login settings' same_text "$pnpm_profile" "$pnpm_text"
  check 'TypeScript, Nest and Angular' commands_present tsc nest ng
  check 'npm, npx and yarn are switched off' npm_guarded
  check 'Browser' as_user "$BROWSER_COMMAND --version"
  if [[ $access == full ]]; then
    check 'Podman' podman --version
    check 'GitHub CLI' gh --version
    check 'Python environments and Cairo' python3 -c 'import venv, ctypes; ctypes.CDLL("libcairo.so.2")'
    check 'Codex and its sandbox' codex_sandbox
    # shellcheck disable=SC2016 # The user's shell expands these.
    check 'Claude CLI' as_user 'PATH=$HOME/.local/bin:$PATH; claude --version'
  fi
}

# Single tools. One is there when the login can start it, no matter who installed it. The first line is its version.
# Each one is installed by itself, with the other tools that it cannot do without.
declare -A tool_names=([git]=Git [node]=Node.js [python]='Python with pip and venv' [podman]=Podman [build]='Compiler and make'
  [terminal]='Command line tools' [pnpm]=pnpm [typescript]=TypeScript [angular]='Angular CLI' [nest]='Nest CLI' [powershell]=PowerShell
  [browser]='Browser for tests' [gh]='GitHub CLI' [sandbox]='Bubblewrap' [codex]='Codex CLI' [claude]='Claude CLI' [cairo]=Cairo
  [prompt]='Prompt with the Git branch' [guard]='npm, npx and yarn are blocked')
declare -A tool_needs=([pnpm]=node [typescript]='node pnpm' [angular]='node pnpm' [nest]='node pnpm' [codex]='node pnpm sandbox' [guard]='node pnpm')
declare -A node_packages=([pnpm]=pnpm [typescript]=typescript [angular]=@angular/cli [nest]=@nestjs/cli [codex]=@openai/codex)
terminal_commands=(rg jq fd bat yq shellcheck ncdu rsync zip unzip nano expect fuser)

tool_version() {
  local try
  # shellcheck disable=SC2016 # The user's shell expands these.
  case $1 in
    python) try='python3 -c "import ensurepip, venv" && python3 -m pip --version >/dev/null && python3 --version' ;;
    build) try='make --version >/dev/null && g++ -dumpfullversion' ;;
    terminal) printf -v try 'command -v %s >/dev/null && ' "${terminal_commands[@]}"; try+=true ;;
    # Corepack would download pnpm for a login that never used it. Whoever only looks downloads nothing.
    pnpm) try='pnpm --version'; ! $have || try="COREPACK_ENABLE_NETWORK=0 $try" ;;
    typescript) try='tsc --version' ;;
    # Angular prints a drawing around its version.
    angular) try='NG_CLI_ANALYTICS=false ng version 2>/dev/null | grep -m1 "Angular CLI"' ;;
    powershell) try='pwsh --version' ;;
    browser) try="$BROWSER_COMMAND --version" ;;
    sandbox) try='command -v socat >/dev/null && bwrap --unshare-user --unshare-pid --proc /proc --dev /dev --ro-bind / / -- /bin/true && bwrap --version' ;;
    claude) try='PATH=$HOME/.local/bin:$PATH; claude --version' ;;
    cairo) cairo_version; return ;;
    prompt) [[ $(current_prompt) == "$prompt_text" ]]; return ;;
    guard) npm_guarded >/dev/null 2>&1; return ;;
    *) try="$1 --version" ;;
  esac
  as_user "$try" </dev/null | sed -n 1p
}

# The number is part of the file name, for example 11804 for 1.18.4.
cairo_version() {
  local file
  # It reads the whole list. Whoever stops at the first hit ends ldconfig while that still writes, and then a Cairo that is there counts as missing.
  file=$(ldconfig -p | awk '!found && /libcairo[.]so[.]2 / { sub(/.*=> /, ""); print; found = 1 }') && file=$(readlink -f -- "$file") || return 1
  file=${file##*.so.2.} file=${file%%.*}
  [[ $file =~ ^[0-9]+$ ]] || return 1
  echo "$((file / 10000)).$((file / 100 % 100)).$((file % 100))"
}

# The tools that were asked for, each after what it needs.
with_needs() {
  local tool need all=()
  for tool; do
    for need in ${tool_needs[$tool]:-} "$tool"; do [[ " ${all[*]} " == *" $need "* ]] || all+=("$need"); done
  done
  printf '%s\n' "${all[@]}"
}

# pnpm and what it installs belong to the whole system, so root has to find a Node.js too. One from the home folder is not enough.
require_node() {
  if ! command -v node >/dev/null; then
    add_tool_source node
    read -ra packages <<<"${TOOL_PACKAGES[node]}"
    install_missing "${packages[@]}"
  fi
  node_ready >/dev/null || die "Node.js $(node --version) of this system is too old for this tool. Version 22 or newer is needed."
}

install_tool() {
  local tool=$1 packages
  case $tool in
    prompt) setup_shell; return ;;
    guard) setup_npm_guard; return ;;
    pnpm|typescript|angular|nest|codex)
      require_node
      setup_pnpm
      if [[ $tool != pnpm ]]; then run_node pnpm add -g "${node_packages[$tool]}"; fi
      give_pnpm
      return ;;
  esac
  add_tool_source "$tool"
  read -ra packages <<<"${TOOL_PACKAGES[$tool]}"
  read -ra install_options <<<"${TOOL_OPTIONS[$tool]:-}"
  # The package manager replaces what is there with the newest version when it is asked for the same again.
  if $update; then say "Updating ${packages[*]}"; install_packages "${packages[@]}"; fi
  install_missing "${packages[@]}"
  # shellcheck disable=SC2034 # system.sh uses it
  install_options=()
  [[ $tool != terminal ]] || setup_command_names
}

install_tools() {
  local tool
  for tool in "${tools[@]}"; do
    # A Claude CLI in the home folder of the login updates itself.
    if $update && [[ $tool == claude ]] && own_claude; then say 'The Claude CLI of this login updates itself.'; continue; fi
    if ! $update && tool_version "$tool" >/dev/null 2>&1; then say "${tool_names[$tool]} is there already and stays as it is."; continue; fi
    ! $stop || fail stopped 'Stopped. What is done stays. Start the same again to continue.'
    say "${tool_names[$tool]}"
    install_tool "$tool"
  done
}

remove_tools() {
  local tool
  for tool in "${tools[@]}"; do
    if [[ $tool == prompt ]]; then remove_prompt; else remove_npm_guard; fi
  done
}

check_tools() {
  local tool step
  for tool in "${tools[@]}"; do
    step=$tool
    if $remove; then check "Taken off: ${tool_names[$tool]}" is_off "$tool"; else check "${tool_names[$tool]}" tool_version "$tool"; fi
  done
}
is_off() {
  if [[ $1 == prompt ]]; then [[ -z $(current_prompt) ]]; return; fi
  if grep -qs 'package-manager commands npm, npx, and yarn are restricted' /usr/local/bin/npm; then return 1; fi
}

# tool_offer <tool>. The bytes to download and the version that would come, as far as that is known now.
tool_offer() {
  local packages
  case $1 in
    prompt|guard) echo 0 ;;
    pnpm|typescript|angular|nest|codex)
      command -v curl >/dev/null || return 1
      # The registry of npm knows the newest version. Its number is enough here, so the answer is cut off after it.
      echo "0 $(curl -q -s --max-time 10 --proto '=https' "https://registry.npmjs.org/${node_packages[$1]}/latest" | grep -Eom1 '"version":"[0-9][^"]*"' | head -1 | cut -d'"' -f4)" ;;
    *)
      read -ra packages <<<"${TOOL_OPTIONS[$1]:-} ${TOOL_PACKAGES[$1]}"
      offer "${packages[@]}" ;;
  esac
}

show_tools() {
  local tool step version bytes need along
  local -A there=()
  # What is asked for first, so that the newest versions are looked up only for what is missing.
  for tool in $(with_needs "${tools[@]}"); do
    ! $stop || fail stopped 'Stopped. Nothing was changed.'
    if version=$(tool_version "$tool" 2>/dev/null); then there[$tool]="v$version"; fi
  done
  local missing=()
  for tool in "${tools[@]}"; do [[ -n ${there[$tool]:-} ]] || missing+=("$tool"); done
  (( ! ${#missing[@]} )) || prepare_offer "${missing[@]}"
  for tool in "${tools[@]}"; do
    ! $stop || fail stopped 'Stopped. Nothing was changed.'
    step=$tool bytes=0
    if [[ -n ${there[$tool]:-} ]]; then
      version=$(grep -Eom1 '[0-9]+(\.[0-9]+)+' <<<"${there[$tool]}" || true)
      printf '%-30s there    %s\n' "${tool_names[$tool]}" "$version"
      event there 0 0 '' "$version"
    else
      along=''
      for need in ${tool_needs[$tool]:-}; do [[ -n ${there[$need]:-} ]] || along+=${along:+,}$need; done
      read -r bytes version <<<"$(tool_offer "$tool" || true)" || true
      [[ $bytes =~ ^[0-9]+$ ]] || bytes=0
      printf '%-30s missing  %s\n' "${tool_names[$tool]}" "$version"
      event missing "$bytes" 0 "$along" "$version"
    fi
  done
}

check_everything() {
  if $single; then check_tools; else check_all; fi
  (( ! failures )) || fail check "Checks that failed: $failures. Run setup again to repair what is wrong."
}

# next <id> <text>. A stop counts here, between two steps, so nothing is left half done.
steps=(updates login settings tools node checks) number=0
[[ $access != linux ]] || steps=(updates login settings checks)
next() {
  [[ -z $step ]] || event 'done' "$number" "${#steps[@]}"
  ! $stop || fail stopped "Stopped after step $number of ${#steps[@]}. What is done stays. Start the same again to continue."
  number=$((number + 1)) step=$1
  : >"$work/errors"
  printf '\n[setup] Step %s of %s: %s\n' "$number" "${#steps[@]}" "$2"
  event start "$number" "${#steps[@]}" '' "$2"
}
end() {
  event 'done' "$number" "${#steps[@]}"
  step=''
  event finished 0 0 '' "$1"
  say "$1"
}

trap 'stop=true stops=$((stops + 1)); echo; say "Stopping after this step. An installation that has begun is finished first."' INT TERM
if $have; then
  show_tools
  event finished 0 0 '' 'Nothing was changed.'
  exit 0
fi
what=$access
! $single || what="only ${tools[*]}"
if $verify; then
  say "Checking $SYSTEM_NAME for $user, $what. Nothing is changed."
  steps=(checks)
  next checks 'Checks'
  check_everything
  end 'Everything is in place.'
  exit 0
fi

say "Setting up $SYSTEM_NAME for $user, $what."
if $single; then
  steps=(tools checks)
  if $remove; then
    next tools 'Settings'
    remove_tools
  else
    mapfile -t tools < <(with_needs "${tools[@]}")
    next tools 'Packages'
    install_tools
  fi
  next checks 'Checks'
  check_everything
  end "$($remove && echo 'The settings are off.' || echo 'The tools are ready.')"
  exit 0
fi
next updates 'Updates and basic packages'
# Without your login this is a new system. It gets all updates first.
if $update || ! id "$user" >/dev/null 2>&1; then update_packages; fi
install_missing "${BASE_PACKAGES[@]}"
next login 'Linux login'
setup_user
next settings 'WSL settings and prompt'
setup_wsl
setup_shell
if [[ $access != linux ]]; then
  next tools 'Packages. The first time this is the longest step'
  add_repositories "$access"
  packages=("${CORE_PACKAGES[@]}")
  [[ $access == core ]] || packages+=("${FULL_PACKAGES[@]}")
  [[ $access == core ]] || own_claude || packages+=(claude-code)
  install_missing "${packages[@]}"
  setup_command_names
  next node 'Node.js tools'
  setup_node
fi
next checks 'Checks'
check_everything
printf '\n'
! $conf_saved || say 'wsl.conf changed. It counts from the next start of this distribution.'
end 'Setup is finished.'
