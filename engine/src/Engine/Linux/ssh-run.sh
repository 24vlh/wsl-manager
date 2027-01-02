#!/bin/sh
# Written by WSL Manager. Opens the SSH keys of this login when ssh or Git needs them. It asks nobody, except "window" and "sign" in a terminal.
# run ready | ready-all | fill | window | sign WORDS... | tunnel NUMBER | boot
umask 077
dir=${HOME:?}/.ssh/jsy-linux sock=${HOME:?}/.ssh/jsy-linux/agent.sock
SSH_AUTH_SOCK=$sock; export SSH_AUTH_SOCK
XDG_RUNTIME_DIR=${XDG_RUNTIME_DIR:-/run/user/$(id -u)}; export XDG_RUNTIME_DIR
tab=$(printf '\t')

answers() { code=0; timeout 5 ssh-add -l >/dev/null 2>&1 || code=$?; [ "$code" -lt 2 ]; }
# Another agent has another socket, so this names the one that runs now.
which_agent() { stat -Lc '%d %i %Z' "$sock" 2>/dev/null; }
mode_keys() { [ ! -f "$dir/keys" ] || while IFS=$tab read -r file mode; do [ "$mode" != "$1" ] || printf '%s\n' "$file"; done <"$dir/keys"; }
print_of() { ssh-keygen -E sha256 -lf "$HOME/.ssh/$1.pub" 2>/dev/null </dev/null | awk '{print $2}'; }
is_loaded() { mark=$(print_of "$1"); [ -n "$mark" ] && ssh-add -E sha256 -l 2>/dev/null | grep -Fq -- "$mark"; }
kept() { openssl enc -d -aes-256-cbc -pbkdf2 -pass "file:$dir/kept/$1.key" -in "$dir/kept/$1.enc" 2>/dev/null; }
load_kept() {
  if [ -f "$dir/kept/$1.enc" ]; then word=$(kept "$1") || return 1; else word=''; fi
  printf '%s\n' "$word" | SSH_ASKPASS_REQUIRE=never timeout 10 setsid -w ssh-add "$HOME/.ssh/$1" >/dev/null 2>&1
}

# Once for each agent. A key that the person unloads stays unloaded until the next start.
fill() {
  answers || return 1
  now=$(which_agent); [ "$now" != "$(cat "$dir/filled" 2>/dev/null)" ] || return 0
  : >"$dir/trouble"
  mode_keys start | while IFS= read -r file; do is_loaded "$file" || load_kept "$file" || printf '%s\n' "$file" >>"$dir/trouble"; done
  printf '%s' "$now" >"$dir/filled"
}

ready() {
  exec 9>"$dir/lock"; flock -w 20 9 || return 1
  if ! answers; then
    # ssh-install.sh of "wsl" may lead an agent already. Two of them would each know a half.
    other=$(sed -n "s/^export SSH_AUTH_SOCK='\(.*\)'\$/\1/p" "$HOME/.ssh/autoadd/agent.env" 2>/dev/null)
    if [ -S "$other" ] && { ln -sfn "$other" "$sock"; answers; }; then :
    elif systemctl --user cat jsy-ssh-agent.service >/dev/null 2>&1 9>&- && timeout 20 systemctl --user restart jsy-ssh-agent.service 2>/dev/null 9>&-; then
      tries=50; until answers || [ "$tries" = 0 ]; do tries=$((tries - 1)); sleep 0.1; done
    else
      rm -f -- "${sock:?}"; setsid ssh-agent -a "$sock" >/dev/null 2>&1 </dev/null 9>&-
    fi
  fi
  fill; code=$?
  exec 9>&-; return "$code"
}

# The first terminal after a start asks for these, and no later one.
window() {
  [ -t 0 ] || return 0
  ready; now=$(which_agent); [ "$now" != "$(cat "$dir/asked" 2>/dev/null)" ] || return 0
  printf '%s' "$now" >"$dir/asked"
  for file in $(mode_keys window); do is_loaded "$file" || ssh-add "$HOME/.ssh/$file" || true; done
}

# Git calls this in place of ssh-keygen.
sign() {
  ready; want=''; before=''
  for word in "$@"; do [ "$before" != -f ] || want=$word; before=$word; done
  file=${want##*/}; file=${file%.pub}
  if [ "$1 $2" = '-Y sign' ] && [ -n "$file" ] && ! is_loaded "$file" && mode_keys use | grep -Fxq -- "$file" && { : </dev/tty; } 2>/dev/null; then ssh-add "$HOME/.ssh/$file" </dev/tty >&2 || true; fi
  # A key that is not open is asked for by ssh-keygen itself. For that it needs the private half in place of the public one.
  if [ "$1 $2" = '-Y sign' ] && [ -f "$HOME/.ssh/$file" ] && ! is_loaded "$file"; then
    left=$#; before=''
    while [ "$left" -gt 0 ]; do word=$1; shift; [ "$before" != -f ] || word=$HOME/.ssh/$file; before=$word; set -- "$@" "$word"; left=$((left - 1)); done
  fi
  exec ssh-keygen "$@"
}

# number, name, kind, server, port here, goal, start
tunnel() {
  ready
  IFS=$tab read -r _ _ kind server port goal _ <<END
$(awk -F '\t' -v n="$1" '$1 == n' "$dir/tunnels")
END
  case $kind in local) set -- -L "127.0.0.1:$port:$goal" ;; remote) set -- -R "$port:$goal" ;; socks) set -- -D "127.0.0.1:$port" ;; *) return 3 ;; esac
  exec ssh -N -T -o BatchMode=yes -o StrictHostKeyChecking=yes -o ExitOnForwardFailure=yes -o ConnectTimeout=15 -o ServerAliveInterval=20 -o ServerAliveCountMax=3 -o ControlPath=none "$@" -- "$server"
}
# Without systemd: one loop for each tunnel, with its number in a file. The loop ends when that file goes.
loop() {
  mine=$dir/up/$1
  trap 'kill "$child" 2>/dev/null; exit 0' TERM INT HUP
  while [ "$(cat "$mine" 2>/dev/null)" = "$$" ]; do
    "$0" tunnel "$1" </dev/null >/dev/null 2>"$dir/up/$1.said" & child=$!; : >"$mine.on"
    wait "$child" || true; rm -f -- "${mine:?}.on"; sleep 5 & child=$!; wait "$child"
  done
}
lives() { tr '\000' ' ' 2>/dev/null <"/proc/$(cat "$dir/up/$1" 2>/dev/null || echo none)/cmdline" | grep -q "jsy-linux/run wait_loop $1 "; }
# What begins with Linux where no systemd does it: at the first terminal.
boot() { [ ! -f "$dir/tunnels" ] || awk -F '\t' '$7 == "on" {print $1}' "$dir/tunnels" | while read -r number; do lives "$number" || "$0" begin "$number"; done; }
begin() {
  mkdir -p "$dir/up"; rm -f -- "${dir:?}/up/${1:?}"; setsid "$0" wait_loop "$1" >/dev/null 2>&1 </dev/null &
  tries=50; until [ -s "$dir/up/$1" ] || [ "$tries" = 0 ]; do tries=$((tries - 1)); sleep 0.1; done
}

case $1 in
  ready | fill | window | boot) "$1" ;;
  ready-all) ! grep -Eiq '^[[:space:]]*IdentityAgent|jsy-ssh-manager' "$HOME/.ssh/config" 2>/dev/null && ready ;;
  sign) shift; sign "$@" ;;
  tunnel | begin) "$1" "$2" ;;
  wait_loop) echo "$$" >"$dir/up/$2"; loop "$2" ;;
  *) exit 3 ;;
esac
