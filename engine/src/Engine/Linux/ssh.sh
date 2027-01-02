# Everything about SSH for one login. ssh.sh WORD VALUES... It runs as this login.
# The engine puts "run_text", and for some words "secret", "fresh" and "bytes", before it. So a passphrase never stands in a command line, where every program could read it.
# All of ours lies in ~/.ssh/jsy-linux. What SSH Manager (jsy-ssh-manager) and ssh-install.sh (autoadd) wrote is only read.
# It is one piece in brackets: then "no" ends only this piece, the last word of the engine still comes, and no command here reads the rest of the script.
LC_ALL=C; export LC_ALL
umask 077
tab=$(printf '\t')
ssh=${HOME:?}/.ssh dir=${HOME:?}/.ssh/jsy-linux
run=$dir/run units=$HOME/.config/systemd/user
XDG_RUNTIME_DIR=${XDG_RUNTIME_DIR:-/run/user/$(id -u)}; export XDG_RUNTIME_DIR
SSH_AUTH_SOCK=$dir/agent.sock; export SSH_AUTH_SOCK
secret=${secret-} fresh=${fresh-} bytes=${bytes-} run_text=${run_text-}

no() { echo "no $*"; echo ready; exit 0; }
fits() { case $1 in '' | .* | -* | *[!A-Za-z0-9._-]* | *.pub | config | known_hosts | known_hosts.old | authorized_keys | authorized_keys2 | environment | rc | jsy-* | autoadd) return 1 ;; esac; }
one_line() { case $1 in *"$tab"* | *"
"*) no wrong-words ;; esac; }
own_file() { [ -f "$1" ] && [ ! -L "$1" ]; }
place() { next=$1.jsy-new; cat >"$next"; [ ! -e "$1" ] || chmod --reference="$1" "$next"; sync "$next"; mv -fT -- "$next" "$1"; }
# A file of the person can be a link into a folder with settings. Then the link stays, and the file behind it changes.
real() { if [ -L "$1" ]; then readlink -f -- "$1"; else printf '%s' "$1"; fi; }
quiet_key() { SSH_ASKPASS_REQUIRE=never timeout 60 setsid -w "$@" 2>/dev/null; }
quiet_ssh() { SSH_ASKPASS_REQUIRE=never timeout 45 setsid -w ssh -T -o BatchMode=yes -o ControlPath=none -o ConnectTimeout=15 "$@" 2>&1 </dev/null; }
public_of() { printf '%s\n' "$2" | quiet_key ssh-keygen -y -f "$1"; }
opens_with() { public_of "$1" "$2" >/dev/null; }
print_of() { ssh-keygen -E sha256 -lf "$1" 2>/dev/null </dev/null | awk '{print $2}'; }
has_systemd() { [ -d /run/systemd/system ] && systemctl --user show-environment >/dev/null 2>&1; }
table() { [ ! -f "$dir/$1" ] || cat "$dir/$1"; }
row_of() { table "$1" | awk -F '\t' -v n="$2" '$1 == n'; }
# Take the line with this first word out of a table, and put another one in.
set_line() { { table "$1" | awk -F '\t' -v n="$2" '$1 != n'; [ -z "${3-}" ] || printf '%s\n' "$3"; } | place "$dir/$1"; }
# In a table: what stands in this column and is called OLD is called NEW from now on.
call() { [ ! -f "$dir/$1" ] || table "$1" | awk -F '\t' -v OFS='\t' -v c="$2" -v a="$3" -v b="$4" '$c == a {$c = b} {print}' | place "$dir/$1"; }
mode_of() { mode=$(row_of keys "$1" | cut -f2); echo "${mode:-each}"; }

# A passphrase that is kept, encrypted. What opens it lies beside it, which the person was told before.
keep() {
  command -v openssl >/dev/null || no needs-openssl
  mkdir -p "$dir/kept"; openssl rand -hex 32 >"$dir/kept/$1.key.new"
  printf '%s' "$2" | openssl enc -aes-256-cbc -pbkdf2 -salt -pass "file:$dir/kept/$1.key.new" -out "$dir/kept/$1.enc.new"
  mv -f "$dir/kept/$1.key.new" "$dir/kept/$1.key"; mv -f "$dir/kept/$1.enc.new" "$dir/kept/$1.enc"
}
forget() { rm -f -- "${dir:?}/kept/${1:?}.key" "${dir:?}/kept/${1:?}.enc"; }
drop_key() { rm -f -- "${ssh:?}/${1:?}" "${ssh:?}/${1:?}.pub"; }
load() { printf '%s\n' "$2" | quiet_key ssh-add "$ssh/$1" >/dev/null; }
unload() { [ ! -f "$ssh/$1.pub" ] || ssh-add -d "$ssh/$1.pub" >/dev/null 2>&1 </dev/null || true; }
wake() { [ ! -x "$run" ] || "$run" ready >/dev/null 2>&1 </dev/null || true; }

# ---- What ssh reads

write_config() {
  {
    echo '# Written by WSL Manager. It writes this file anew at each change.'
    table servers | while IFS=$tab read -r name host login port key through; do
      printf '\nHost %s\n  HostName %s\n' "$name" "$host"
      [ "$login" = - ] || printf '  User %s\n' "$login"
      [ "$port" = 22 ] || printf '  Port %s\n' "$port"
      if [ "$key" != - ]; then
        printf '  IdentityFile "%s"\n  IdentitiesOnly yes\n' "$ssh/$key"
        case $(mode_of "$key") in each) echo '  AddKeysToAgent no' ;; *) echo '  AddKeysToAgent yes' ;; esac
      fi
      [ "$through" = - ] || printf '  ProxyJump %s\n' "$through"
    done
    names=$(table servers | cut -f1 | tr '\n' ',' | sed 's/,$//')
    [ -z "$names" ] || printf '\nMatch originalhost %s exec "%s ready"\n  IdentityAgent "%s"\n' "$names" "'$run'" "$dir/agent.sock"
    # For every other name only while nobody else leads ssh to keys. "run" looks at that each time, because SSH Manager can come later.
    printf '\nMatch exec "%s ready-all"\n  IdentityAgent "%s"\n' "'$run'" "$dir/agent.sock"
    ! table keys | grep -q "${tab}use\$" || echo '  AddKeysToAgent yes'
  } | place "$dir/config"
}
lead_ssh() {
  file=$(real "$ssh/config"); [ -f "$file" ] || : >"$file"
  if ! grep -Fxq 'Include jsy-linux/config' "$file"; then
    [ ! -s "$file" ] || [ -e "$dir/config.before" ] || cp -p -- "$file" "$dir/config.before"
    # After the line of SSH Manager, which has to stay the first.
    awk '!done && !/^Include jsy-ssh-manager\/config/ {print "Include jsy-linux/config"; done = 1} {print} END {if (!done) print "Include jsy-linux/config"}' "$file" | place "$file"
  fi
  chmod 600 "$file"
}

# ---- What starts by itself

settle() {
  [ -n "$run_text" ] || no broken
  printf '%s' "$run_text" >"$run.new"; chmod 700 "$run.new"; mv -f "$run.new" "$run"
  write_config; lead_ssh
  if [ -d /run/systemd/system ]; then
    mkdir -p "$units"
    place "$units/jsy-ssh-agent.service" <<'END'
# Written by WSL Manager.
[Unit]
Description=SSH keys that are open

[Service]
ExecStartPre=-/bin/rm -f %h/.ssh/jsy-linux/agent.sock
ExecStart=/usr/bin/env ssh-agent -D -a %h/.ssh/jsy-linux/agent.sock
END
    place "$units/jsy-ssh-ready.service" <<'END'
# Written by WSL Manager.
[Unit]
Description=Open the SSH keys that are ready after every start

[Service]
Type=oneshot
ExecStart=%h/.ssh/jsy-linux/run ready

[Install]
WantedBy=default.target
END
    place "$units/jsy-tunnel@.service" <<'END'
# Written by WSL Manager.
[Unit]
Description=SSH tunnel %i
StartLimitIntervalSec=0

[Service]
ExecStart=%h/.ssh/jsy-linux/run tunnel %i
Restart=always
RestartSec=10

[Install]
WantedBy=default.target
END
    if has_systemd; then
      systemctl --user daemon-reload
      if table keys | grep -q "${tab}start\$"; then systemctl --user enable jsy-ssh-ready.service >/dev/null 2>&1; else systemctl --user disable jsy-ssh-ready.service >/dev/null 2>&1 || true; fi
    fi
  fi
  hook
}
# A line in the shell only for what needs a terminal: a key that asks in the first window, and tunnels where no systemd starts them.
hook() {
  want=''
  ! table keys | grep -q "${tab}window\$" || want=window
  [ -d /run/systemd/system ] || ! table tunnels | grep -q "${tab}on\$" || want="$want boot"
  for name in .bashrc .zshrc; do
    file=$(real "$HOME/$name"); [ -f "$file" ] || continue
    grep -q '^# >>> jsy-linux >>>$' "$file" || [ -n "$want" ] || continue
    { awk '/^# >>> jsy-linux >>>$/ {skip = 1} !skip {print} /^# <<< jsy-linux <<<$/ {skip = 0}' "$file"
      # shellcheck disable=SC2016
      [ -z "$want" ] || printf '# >>> jsy-linux >>>\n# Written by WSL Manager: SSH keys and tunnels\ncase $- in *i*) for jsy in %s; do [ ! -x ~/.ssh/jsy-linux/run ] || ~/.ssh/jsy-linux/run "$jsy"; done; unset jsy ;; esac\n# <<< jsy-linux <<<\n' "$want"
    } | place "$file"
  done
}
begin() { command -v ssh-keygen >/dev/null || no needs-ssh; mkdir -p "$ssh" "$dir"; chmod 700 "$ssh" "$dir"; }

# ---- Keys

state_of() {
  head -c 400 "$1" 2>/dev/null | tr -d '\000' | awk '
    NR == 1 && !/^-----BEGIN .*PRIVATE KEY-----/ {exit}
    NR == 1 && /OPENSSH/ {is_openssh = 1; next}
    is_openssh {print ($0 ~ /^b3BlbnNzaC1rZXktdjEAAAAABG5vbmU/ ? "open" : "locked"); exit}
    /ENCRYPTED/ {print "locked"; exit}
    NR == 3 {print "open"; exit}'
}
look_keys() {
  for file in "$ssh"/*; do
    own_file "$file" || continue
    state=$(state_of "$file"); [ -n "$state" ] || continue
    name=${file##*/} half=there
    # An OpenSSH key names its public half in the open. Through the input ssh-keygen cannot look at the .pub beside it.
    inside=$(ssh-keygen -E sha256 -lf /dev/stdin 2>/dev/null <"$file") || inside=''
    if [ ! -f "$file.pub" ]; then half=missing about=$inside
    elif about=$(ssh-keygen -E sha256 -lf "$file.pub" 2>/dev/null </dev/null); then
      [ -z "$inside" ] || [ "$(echo "$inside" | awk '{print $2}')" = "$(echo "$about" | awk '{print $2}')" ] || half=other
    else half=broken about=$inside; fi
    case $(stat -c %a "$file") in 600 | 400) rights=right ;; *) rights=wide ;; esac
    kept=no; [ ! -f "$dir/kept/$name.enc" ] || kept=yes
    mode=$(mode_of "$name"); ! grep -q "^~/.ssh/$name|" "$ssh/autoadd/keys.list" 2>/dev/null || mode=autoadd
    trouble=no; ! grep -Fxq -- "$name" "$dir/trouble" 2>/dev/null || trouble=yes
    printf 'key\t%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\n' "$name" "$state" "$half" "$rights" "$mode" "$kept" "$trouble" "$(stat -c %Y "$file")" "$(printf '%s' "$about" | tr '\t' ' ')"
    [ "$half" != there ] || printf 'public\t%s\t%s\n' "$name" "$(head -n 1 "$file.pub" | tr '\t' ' ')"
  done
  ssh-add -E sha256 -l 2>/dev/null </dev/null | awk '/SHA256:/ {print "loaded\t" $2}' || true
}
need_key() { fits "$1" && own_file "$ssh/$1" && [ -n "$(state_of "$ssh/$1")" ] || no no-key; }
free_name() { fits "$1" || no name-wrong; [ ! -e "$ssh/$1" ] && [ ! -e "$ssh/$1.pub" ] || no name-taken; }
need_word() { [ "$(state_of "$ssh/$1")" = open ] || opens_with "$ssh/$1" "$secret" || no passphrase-wrong; }
is_mode() { case $1 in start | window | use | each) ;; *) echo "unknown way"; exit 3 ;; esac; }
set_mode() {
  if [ "$2" = start ] && [ "$(state_of "$ssh/$1")" = locked ]; then keep "$1" "$secret"; else forget "$1"; fi
  if [ "$2" = each ]; then set_line keys "$1"; else set_line keys "$1" "$1$tab$2"; fi
}
# SSH Manager leads Git by a file of its own, which counts more than what stands here for every project.
manager_signs() { git config --global --get-all includeIf.gitdir:/.path 2>/dev/null | grep -q '/\.ssh/jsy-ssh-manager/git$' && [ -n "$(git config -f "$ssh/jsy-ssh-manager/git" user.signingkey 2>/dev/null)" ]; }
is_signing_key() { case $(git config --global user.signingkey 2>/dev/null || true) in "$ssh/$1" | "$ssh/$1.pub" | "~/.ssh/$1" | "~/.ssh/$1.pub") ;; *) return 1 ;; esac; }

# ---- Servers

need_server() { case $1 in '' | -*) no no-server ;; esac; [ -n "$(row_of servers "$1")" ] || ssh -G "$1" >/dev/null 2>&1 </dev/null || no no-server; }
# The identity that a server shows now, as a line of known_hosts. Neither a key nor a password goes there.
ask_identity() {
  seen=$(mktemp); trap 'rm -f -- "${seen:?}"' EXIT
  said=$(quiet_ssh -o PreferredAuthentications=none -o PubkeyAuthentication=no -o StrictHostKeyChecking=accept-new -o UserKnownHostsFile="$seen" -o GlobalKnownHostsFile=/dev/null -o HashKnownHosts=no -o UpdateHostKeys=no -- "$1" true) || true
  [ -s "$seen" ] || { say_reason "$said"; return 1; }
}
say_reason() {
  case $1 in
    *'IDENTIFICATION HAS CHANGED'*) why=changed ;;
    *'Host key verification failed'* | *'host key is known for'*) why=unknown ;;
    *'bad permissions'* | *'invalid format'* | *'error in libcrypto'*) why=key-broken ;;
    *'Permission denied'* | *'Too many authentication failures'*) why=refused ;;
    *'Could not resolve hostname'* | *'Name or service not known'*) why=no-name ;;
    *'Connection refused'*) why=closed ;;
    *'timed out'* | *'No route to host'* | *'Network is unreachable'*) why=silent ;;
    *'ddress already in use'* | *'remote port forwarding failed'*) why=port-busy ;;
    *) why=other ;;
  esac
  printf 'said\t%s\n' "$why"; printf '%s\n' "$1" | tr '\t' ' ' | tr -d '\r' | tail -n 20 | sed "s/^/ssh$tab/"
}
known_name() { ssh -G "$1" 2>/dev/null </dev/null | awk '$1 == "hostname" {h = $2} $1 == "port" {p = $2} $1 == "hostkeyalias" {a = $2} END {n = a != "" ? a : h; print (p == 22 || a != "" ? n : "[" n "]:" p)}'; }
is_port() { case $1 in '' | 0* | *[!0-9]* | ??????*) return 1 ;; esac; [ "$1" -le 65535 ]; }

# ---- Tunnels

# After a new start of Linux the number in the file can belong to another program.
loop_lives() { tr '\000' ' ' 2>/dev/null <"/proc/$(cat "$dir/up/$1" 2>/dev/null || echo none)/cmdline" | grep -q "jsy-linux/run wait_loop $1 "; }
# "runs" only while ssh really lives. Its time is the one of the connection.
tunnel_state() {
  if has_systemd; then
    systemctl --user show "jsy-tunnel@$1.service" -p ActiveState -p SubState -p ExecMainStartTimestamp 2>/dev/null | awk -F= '$1 == "ActiveState" {a = $2} $1 == "SubState" {s = $2} $1 == "ExecMainStartTimestamp" {t = $2} END {print (s == "running" ? "runs" : a == "activating" ? "tries" : "stopped") "\t" t}' | { IFS=$tab read -r is since; printf '%s\t%s\n' "$is" "$([ -z "$since" ] || date -d "$since" +%s 2>/dev/null || true)"; }
  elif loop_lives "$1"; then if [ -f "$dir/up/$1.on" ]; then printf 'runs\t%s\n' "$(stat -c %Y "$dir/up/$1.on")"; else printf 'tries\t\n'; fi
  else printf 'stopped\t\n'; fi
}
# Whether something on this Linux listens at the port. 0A is "listens" in /proc.
listens() { hex=$(printf ':%04X' "$1"); cat /proc/net/tcp /proc/net/tcp6 2>/dev/null | awk -v p="$hex\$" '$4 == "0A" && $2 ~ p {found = 1} END {exit !found}'; }
end_tunnel() {
  if has_systemd; then systemctl --user stop "jsy-tunnel@$1.service" >/dev/null 2>&1 || true; fi
  if loop_lives "$1"; then kill "$(cat "$dir/up/$1")" 2>/dev/null || true; fi
  rm -f -- "${dir:?}/up/${1:?}" "${dir:?}/up/${1:?}.on"
}
# What the last try said and when, and since when the person trusts a server. Only for their eyes.
note() { [ ! -d "$dir" ] || set_line "$1" "$2" "$2$tab${3-}$tab$(date +%s)"; }
unnote() { for list in tested trusted; do [ ! -f "$dir/$list" ] || set_line "$list" "$1"; done; }
is_number() { case $1 in '' | *[!0-9]*) echo "unknown number"; exit 3 ;; esac; }

# ---- Git

need_git() { command -v git >/dev/null || no needs-git; }
git_number() { printf '%s' "$1" | cksum | cut -d' ' -f1; }
sign_with() { # FILE on|off, then where: --global or -f FILE
  key=$ssh/$1.pub always=$([ "$2" = on ] && echo true || echo false); shift 2
  git config "$@" gpg.format ssh; git config "$@" gpg.ssh.program "$dir/sign"; git config "$@" user.signingkey "$key"; git config "$@" commit.gpgsign "$always"; git config "$@" tag.gpgsign "$always"
  # shellcheck disable=SC2016
  printf '#!/bin/sh\n# Written by WSL Manager. Git signs with the keys that are open.\nexec "$HOME/.ssh/jsy-linux/run" sign "$@"\n' | place "$dir/sign"; chmod 700 "$dir/sign"
}
write_account_ssh() { # NUMBER KEY: an ssh that knows only the key of this account
  printf '# Written by WSL Manager.\nMatch exec "%s ready"\n  IdentityAgent "%s"\n  IdentityFile "%s"\n  IdentitiesOnly yes\n  AddKeysToAgent %s\n' "'$run'" "$dir/agent.sock" "$ssh/$2" "$([ "$(mode_of "$2")" = each ] && echo no || echo yes)" | place "$dir/git-$1.ssh"
}
# Everything that GitHub CLI says goes without a question. "gh" can be missing.
quiet_gh() { GH_PROMPT_DISABLED=1 NO_COLOR=1 timeout 45 gh "$@" 2>/dev/null </dev/null; }
quiet_git() { there=$1; shift; lead=$(git -C "$there" config --get core.sshCommand 2>/dev/null || echo ssh); GIT_TERMINAL_PROMPT=0 SSH_ASKPASS_REQUIRE=never GIT_SSH_COMMAND="$lead -o BatchMode=yes -o StrictHostKeyChecking=yes -o ConnectTimeout=15" timeout 60 setsid -w git -C "$there" "$@" 2>&1 </dev/null; }

(
word=$1; shift
case $word in
  look)
    printf 'me\t%s\n' "$(id -un)"
    ! command -v ssh >/dev/null || printf 'ssh\t%s\n' "$(ssh -V 2>&1 | head -n 1)"
    ! command -v openssl >/dev/null || echo openssl
    ! command -v git >/dev/null || echo git
    [ ! -d /run/systemd/system ] || echo systemd
    printf 'home\t%s\n' "$HOME"
    awk -F: '$3 >= 1000 && $3 < 60000 && $7 !~ /(nologin|false)$/ {print "login\t" $1}' /etc/passwd
    [ ! -d "$ssh/jsy-ssh-manager" ] || echo ssh-manager
    ! command -v git >/dev/null || ! manager_signs || echo manager-signs
    if command -v ssh-keygen >/dev/null && [ -d "$ssh" ]; then
      wake; look_keys
      for file in "$ssh"/jsy-ssh-manager/*.pub; do [ ! -f "$file" ] || printf 'foreign\t%s\t%s\n' "$(print_of "$file")" "$(head -n 1 "$file" | cut -d' ' -f3- | tr '\t' ' ')"; done
      table servers | sed "s/^/server$tab/"
      # Names that the person wrote themself, and those of SSH Manager. They are shown and never changed.
      for file in "$ssh/config" "$ssh/jsy-ssh-manager/config"; do
        [ ! -f "$file" ] || awk -v kind="$([ "$file" = "$ssh/config" ] && echo own || echo managers)" 'tolower($1) == "host" {for (i = 2; i <= NF; i++) if ($i !~ /[*?!"]/) print $i, kind}' "$file"
      done | awk '$2 == "own" || !($1 in all) {all[$1] = $2} END {for (one in all) print all[one], one}' | sort -k 2 | while read -r kind name; do
        ssh -G "$name" 2>/dev/null </dev/null | NAME=$name KIND=$kind awk '$1 == "hostname" {h = $2} $1 == "user" {u = $2} $1 == "port" {p = $2} $1 == "identityfile" && f == "" {f = $2} $1 == "proxyjump" {j = $2} END {print ENVIRON["KIND"] "\t" ENVIRON["NAME"] "\t" h "\t" u "\t" p "\t" f "\t" (j == "" || j == "none" ? "-" : j)}'
      done
      table tunnels | while IFS= read -r row; do printf 'tunnel\t%s\t%s\n' "$row" "$(tunnel_state "${row%%"$tab"*}")"; done
      table accounts | sed "s/^/account$tab/"
      table tested | sed "s/^/tested$tab/"; table trusted | sed "s/^/trusted$tab/"
    fi ;;

  make) # KIND BITS FILE COMMENT MODE, secret
    begin; is_mode "$5"; free_name "$3"; one_line "$4"; one_line "$secret"
    printf '%s\n%s\n' "$secret" "$secret" | quiet_key ssh-keygen -q -t "$1" -b "$2" -C "$4" -f "$ssh/$3" >/dev/null && opens_with "$ssh/$3" "$secret" || { drop_key "$3"; no not-made; }
    set_mode "$3" "$5"; settle; wake; [ "$5" = each ] || load "$3" "$secret" || true ;;
  take) # FILE MODE, bytes in base64, secret
    begin; is_mode "$2"; free_name "$1"; new=$dir/new-key
    { printf '%s' "$bytes" | base64 -d | tr -d '\r'; echo; } | sed '/^$/d' >"$new"
    [ -n "$(state_of "$new")" ] || { rm -f -- "${new:?}"; no not-a-key; }
    public=$(public_of "$new" "$secret") || { rm -f -- "${new:?}"; no passphrase-wrong; }
    mark=$(printf '%s\n' "$public" | ssh-keygen -E sha256 -lf /dev/stdin | awk '{print $2}')
    for file in "$ssh"/*.pub; do if own_file "${file%.pub}" && [ "$(print_of "$file")" = "$mark" ]; then rm -f -- "${new:?}"; printf 'same\t%s\n' "$(basename "$file" .pub)"; no there-already; fi; done
    printf '%s\n' "$public" >"$ssh/$1.pub"; chmod 644 "$ssh/$1.pub"; mv -nT "$new" "$ssh/$1"; sync
    set_mode "$1" "$2"; settle; wake; [ "$2" = each ] || load "$1" "$secret" || true ;;
  give) # FILE: its private half, for another Linux of the same person. The engine gives it straight on and keeps nothing.
    need_key "$1"; printf 'bytes\t%s\n' "$(base64 <"$ssh/$1" | tr -d '\n')" ;;
  repair) # FILE, secret
    begin; need_key "$1"; chmod 600 "$ssh/$1"; need_word "$1"; public=$(public_of "$ssh/$1" "$secret") || no passphrase-wrong
    if [ "$(printf '%s' "$public" | awk '{print $1, $2}')" != "$(awk 'NR == 1 {print $1, $2}' "$ssh/$1.pub" 2>/dev/null)" ]; then
      # A half of another key is no rubbish. It stays beside it.
      [ ! -e "$ssh/$1.pub" ] || mv -nT "$ssh/$1.pub" "$ssh/$1.pub.before-$(date +%s)"
      printf '%s\n' "$public" >"$ssh/$1.pub"
    fi
    chmod 644 "$ssh/$1.pub" ;;
  name) # FILE NEW
    begin; need_key "$1"; free_name "$2"; ! grep -q "^~/.ssh/$1|" "$ssh/autoadd/keys.list" 2>/dev/null || no of-autoadd
    # Both names lead to the key until everything names the new one.
    ln -- "$ssh/$1" "$ssh/$2"; [ ! -f "$ssh/$1.pub" ] || cp -p -- "$ssh/$1.pub" "$ssh/$2.pub"
    for end in key enc; do [ ! -f "$dir/kept/$1.$end" ] || mv -f "$dir/kept/$1.$end" "$dir/kept/$2.$end"; done
    call keys 1 "$1" "$2"; call servers 5 "$1" "$2"; call accounts 4 "$1" "$2"; settle
    table accounts | while IFS=$tab read -r folder _ _ key always; do
      [ "$key" = "$2" ] || continue
      number=$(git_number "$folder"); write_account_ssh "$number" "$2"; sign_with "$2" "$always" -f "$dir/git-$number.config"
    done
    ! is_signing_key "$1" || git config --global user.signingkey "$ssh/$2.pub"
    drop_key "$1"; sync ;;
  remove) # FILE
    begin; need_key "$1"; [ -z "$(table accounts | awk -F '\t' -v k="$1" '$4 == k')" ] || no in-use; ! grep -q "^~/.ssh/$1|" "$ssh/autoadd/keys.list" 2>/dev/null || no of-autoadd
    unload "$1"; forget "$1"; set_line keys "$1"; call servers 5 "$1" -; settle
    if is_signing_key "$1"; then git config --global --unset user.signingkey; git config --global commit.gpgsign false; fi
    drop_key "$1"; sync ;;
  opens) # FILE MODE, secret when it is kept
    begin; is_mode "$2"; need_key "$1"; [ "$2" != start ] || need_word "$1"; set_mode "$1" "$2"; settle; wake
    [ "$2" != start ] || load "$1" "$secret" || true ;;
  forget) begin; need_key "$1"; set_mode "$1" use; settle ;;
  change) # FILE, secret and fresh
    begin; need_key "$1"; need_word "$1"; one_line "$fresh"; cp -p -- "$ssh/$1" "$dir/before-change"
    { [ "$(state_of "$ssh/$1")" = open ] || printf '%s\n' "$secret"; printf '%s\n%s\n' "$fresh" "$fresh"; } | quiet_key ssh-keygen -q -p -f "$dir/before-change" >/dev/null && opens_with "$dir/before-change" "$fresh" || { rm -f -- "${dir:?}/before-change"; no not-changed; }
    mv -fT "$dir/before-change" "$ssh/$1"
    if [ "$(mode_of "$1")" = start ]; then set=$secret; secret=$fresh; set_mode "$1" start; secret=$set; fi
    sync ;;
  load) # FILE, secret. Without one: what is kept
    begin; need_key "$1"; [ -x "$run" ] || settle; wake
    if [ -z "$secret" ] && [ -f "$dir/kept/$1.enc" ]; then secret=$(openssl enc -d -aes-256-cbc -pbkdf2 -pass "file:$dir/kept/$1.key" -in "$dir/kept/$1.enc" 2>/dev/null) || no passphrase-wrong; fi
    need_word "$1"; load "$1" "$secret" || no not-loaded ;;
  unload) begin; need_key "$1"; unload "$1" ;;
  unload-all) begin; for file in "$ssh"/*.pub; do ! own_file "${file%.pub}" || unload "$(basename "$file" .pub)"; done ;;

  server) # NAME HOST LOGIN PORT KEY THROUGH OLD
    begin; for part in "$@"; do one_line "$part"; done
    case $1 in '' | -* | *[!A-Za-z0-9._-]*) no name-wrong ;; esac
    case $2 in '' | -* | *[!A-Za-z0-9.:_-]*) no address-wrong ;; esac
    case $3 in -) ;; '' | -* | *[!A-Za-z0-9._@-]*) no login-wrong ;; esac
    is_port "$4" || no port-wrong
    [ "$5" = - ] || need_key "$5"; [ "$6" = - ] || need_server "$6"
    [ "$1" = "$7" ] || [ -z "$(row_of servers "$1")" ] || no name-taken
    at=$6 steps=0; while [ -n "$at" ] && [ "$at" != - ]; do [ "$at" != "$1" ] && [ "$at" != "$7" ] && [ "$steps" -lt 20 ] || no goes-in-circles; at=$(row_of servers "$at" | cut -f6); steps=$((steps + 1)); done
    if [ "$7" != - ] && [ "$7" != "$1" ]; then set_line servers "$7"; call servers 6 "$7" "$1"; call tunnels 4 "$7" "$1"; fi
    unnote "$7"
    # Another address is another server. With another login or key only the last try counts no more.
    case $(row_of servers "$1" | cut -f2,4) in "$2$tab$4") [ ! -f "$dir/tested" ] || set_line tested "$1" ;; *) unnote "$1" ;; esac
    set_line servers "$1" "$1$tab$2$tab$3$tab$4$tab$5$tab$6"; settle ;;
  server-away) # NAME
    begin; [ -z "$(table servers | awk -F '\t' -v n="$1" '$6 == n'; table tunnels | awk -F '\t' -v n="$1" '$4 == n')" ] || no in-use
    set_line servers "$1"; unnote "$1"; settle ;;
  identity) # NAME: what it shows now, and what is known
    need_server "$1"; wake
    if ask_identity "$1"; then
      ssh-keygen -E sha256 -lf "$seen" </dev/null | awk '{print "shows\t" $2 "\t" $NF}'
      ssh-keygen -F "$(known_name "$1")" 2>/dev/null </dev/null | grep -v '^#' | ssh-keygen -E sha256 -lf /dev/stdin 2>/dev/null | awk '{print "known\t" $2 "\t" $NF}' || true
    fi ;;
  trust) # NAME PRINT: only when it still shows this one
    begin; need_server "$1"; wake; known=$(known_name "$1")
    if ask_identity "$1"; then
      [ "$(print_of "$seen")" = "$2" ] || no other-identity
      [ ! -f "$ssh/known_hosts" ] || ssh-keygen -R "$known" >/dev/null 2>&1 </dev/null || true
      NAME=$known awk '{$1 = ENVIRON["NAME"]; print}' "$seen" >>"$ssh/known_hosts"; chmod 600 "$ssh/known_hosts"; note trusted "$1"; echo trusted
    fi ;;
  test) # NAME [git]. A Git site lets nobody run a command, and says who it sees.
    need_server "$1"; wake
    why=in
    if [ "${2-}" = git ]; then
      said=$(quiet_ssh -o StrictHostKeyChecking=yes -- "$1") || true
      case $said in *'successfully authenticated'* | *'Welcome to GitLab'* | *'authenticated via'* | *'You can use git'*) printf 'said\tin\n' ;; *) say_reason "$said" ;; esac
      printf '%s\n' "$said" | sed -n -e 's/^Hi \([A-Za-z0-9._-]*\)!.*/\1/p' -e 's/^Welcome to GitLab, @\([A-Za-z0-9._-]*\)!.*/\1/p' -e 's/^Hi there, \([A-Za-z0-9._-]*\)!.*/\1/p' | head -n 1 | sed "s/^/sees$tab/"
    elif said=$(quiet_ssh -o StrictHostKeyChecking=yes -- "$1" true); then printf 'said\tin\n'; else say_reason "$said"; fi
    note tested "$1" "$why" ;;

  tunnel) # NUMBER NAME KIND SERVER PORT GOAL START
    begin; is_number "$1"; for part in "$@"; do one_line "$part"; done; need_server "$4"
    case $3 in local | remote | socks) ;; *) echo "unknown kind"; exit 3 ;; esac
    is_port "$5" || no port-wrong
    [ "$3" = socks ] || { case ${6%:*} in '' | -* | *[!A-Za-z0-9.:_-]*) no goal-wrong ;; esac; is_port "${6##*:}" || no goal-wrong; }
    [ -z "$(table tunnels | awk -F '\t' -v n="$1" -v k="$3" -v s="$4" -v p="$5" '$1 != n && $5 == p && (k == "remote" ? $3 == "remote" && $4 == s : $3 != "remote")')" ] || no port-taken
    end_tunnel "$1"; set_line tunnels "$1" "$1$tab$2$tab$3$tab$4$tab$5$tab$6$tab$7"; settle
    if has_systemd; then if [ "$7" = on ]; then systemctl --user enable "jsy-tunnel@$1.service" >/dev/null 2>&1; else systemctl --user disable "jsy-tunnel@$1.service" >/dev/null 2>&1 || true; fi; fi ;;
  tunnel-start) # NUMBER
    begin; is_number "$1"; row=$(row_of tunnels "$1"); [ -n "$row" ] || no no-tunnel
    kind=$(echo "$row" | cut -f3) server=$(echo "$row" | cut -f4) port=$(echo "$row" | cut -f5); wake
    case $(tunnel_state "$1") in runs*) echo ready; exit 0 ;; esac
    # What stops it is asked first, so that the person reads a reason.
    said=$(quiet_ssh -o StrictHostKeyChecking=yes -- "$server" true) || case $said in *'not available'* | *'not allowed to execute'* | *'nologin'*) ;; ?*) say_reason "$said"; no not-started ;; esac
    [ "$kind" = remote ] || ! listens "$port" || { printf 'said\tport-busy\n'; no not-started; }
    if has_systemd; then systemctl --user start "jsy-tunnel@$1.service"; else "$run" begin "$1" >/dev/null 2>&1 </dev/null; fi
    if [ "$kind" = remote ]; then sleep 3; else tries=75; until listens "$port" || [ "$tries" = 0 ]; do tries=$((tries - 1)); sleep 0.2; done; fi
    if [ "$kind" != remote ] && ! listens "$port" || [ "$(tunnel_state "$1" | cut -f1)" != runs ]; then
      if has_systemd; then said=$(journalctl --user -u "jsy-tunnel@$1.service" -n 5 -o cat --no-pager 2>/dev/null || true); else said=$(cat "$dir/up/$1.said" 2>/dev/null || true); fi
      end_tunnel "$1"; say_reason "$said"; no not-started
    fi ;;
  tunnel-stop) begin; is_number "$1"; end_tunnel "$1" ;;
  tunnel-away) begin; is_number "$1"; if has_systemd; then systemctl --user disable "jsy-tunnel@$1.service" >/dev/null 2>&1 || true; fi; end_tunnel "$1"; set_line tunnels "$1"; settle ;;

  git) # [FOLDER]: name, address and signature of this login, and its projects with their address. They are looked for at home, or in this folder
    need_git; case ${1-} in '') ;; /*) [ -d "$1" ] || no folder-wrong ;; *) no folder-wrong ;; esac
    printf 'is\tname\t%s\nis\tmail\t%s\nis\tsigns\t%s\nis\tformat\t%s\nis\tkey\t%s\n' "$(git config --global user.name || true)" "$(git config --global user.email || true)" "$(git config --global --type=bool commit.gpgsign || true)" "$(git config --global gpg.format || true)" "$(git config --global user.signingkey || true)"
    { timeout 60 find "${1:-$HOME}" -xdev -maxdepth 6 \( -name node_modules -o -name .cache -o -name .local -o -name .npm -o -name .cargo \) -prune -o -name .git -prune -print 2>/dev/null || true; } | head -n 300 | while IFS= read -r file; do
      url=$(git -C "${file%/.git}" remote get-url origin 2>/dev/null) || continue
      printf 'project\t%s\t%s\n' "${file%/.git}" "$url"
    done ;;
  who) # NAME ADDRESS
    need_git; one_line "$1"; one_line "$2"; git config --global user.name "$1"; git config --global user.email "$2" ;;
  github) # Who is signed in, and the keys that GitHub knows of them. Everybody can read both lists.
    command -v gh >/dev/null || no needs-gh
    who=$(quiet_gh api user --jq .login) || who=''
    printf 'sees\t%s\n' "$who"
    if [ -n "$who" ]; then
      for list in keys:access ssh_signing_keys:sign; do
        said=$(quiet_gh api --paginate "users/$who/${list%:*}" --jq '.[].key') || continue
        [ -z "$said" ] || printf '%s\n' "$said" | sed "s/^/${list#*:}$tab/"
        echo "knows-${list#*:}"
      done
    fi ;;
  register) # FILE TITLE authentication|signing
    need_key "$1"; one_line "$2"; command -v gh >/dev/null || no needs-gh; [ -f "$ssh/$1.pub" ] || no no-key
    if said=$(GH_PROMPT_DISABLED=1 NO_COLOR=1 timeout 45 gh ssh-key add "$ssh/$1.pub" --title "$2" --type "$3" 2>&1 </dev/null); then echo registered; else
      case $said in *scope* | *'HTTP 404'* | *'HTTP 403'*) no needs-right ;; *'already'*) no key-elsewhere ;; *) printf '%s\n' "$said" | sed "s/^/ssh$tab/"; no not-registered ;; esac
    fi ;;

  sign) # FILE on|off: every commit of this login
    begin; need_git; need_key "$1"; ! manager_signs || no manager-signs; settle; sign_with "$1" "$2" --global ;;
  sign-try) # [FOLDER]: a commit in a folder of its own, which goes again. It is checked as others would check it.
    need_git; wake; trial=$(mktemp -d "${1:-${TMPDIR:-/tmp}}/.jsy-trial-XXXXXX") || no folder-wrong; trap 'rm -rf -- "${trial:?}"' EXIT
    git init -q "$trial" 2>/dev/null; mail=$(git -C "$trial" config user.email) || no no-name; key=$(git -C "$trial" config user.signingkey) || no no-key
    case $key in '~/'*) key=$HOME/${key#??} ;; esac; [ -f "${key%.pub}.pub" ] || no no-key
    printf '%s %s\n' "$mail" "$(cut -d' ' -f1,2 "${key%.pub}.pub")" >"$trial/allowed"
    if said=$(quiet_git "$trial" commit -q --allow-empty -S -m Trial) && said=$(git -C "$trial" -c "gpg.ssh.allowedSignersFile=$trial/allowed" -c gpg.ssh.program=ssh-keygen verify-commit HEAD 2>&1 </dev/null); then echo signed; else say_reason "$said"; no not-signed; fi ;;
  account) # FOLDER NAME ADDRESS KEY on|off
    begin; need_git; for part in "$@"; do one_line "$part"; done; need_key "$4"; folder=${1%/}; case $folder in /*) ;; *) no folder-wrong ;; esac
    set_line accounts "$folder" "$folder$tab$2$tab$3$tab$4$tab$5"; settle; number=$(git_number "$folder"); file=$dir/git-$number.config
    write_account_ssh "$number" "$4"
    git config -f "$file" user.name "$2"; git config -f "$file" user.email "$3"; git config -f "$file" core.sshCommand "ssh -F '$dir/git-$number.ssh'"; sign_with "$4" "$5" -f "$file"
    git config --global "includeIf.gitdir:$folder/.path" "$file" ;;
  account-away) # FOLDER
    begin; need_git; folder=${1%/}; number=$(git_number "$folder"); git config --global --unset-all "includeIf.gitdir:$folder/.path" 2>/dev/null || true
    rm -f -- "${dir:?}/git-${number:?}.ssh" "${dir:?}/git-${number:?}.config"; set_line accounts "$folder" ;;
  project) # FOLDER ADDRESS: lead a project to another address, and take it back when nobody lets us in there
    need_git; one_line "$2"; case $2 in '' | -*) no address-wrong ;; esac; wake
    old=$(git -C "$1" remote get-url origin 2>/dev/null) || no no-project; git -C "$1" remote set-url origin "$2"
    if said=$(quiet_git "$1" ls-remote -q origin); then echo leads; else git -C "$1" remote set-url origin "$old"; say_reason "$said"; no not-led; fi ;;
  push-try) # FOLDER: whether a push would be taken. Nothing is sent
    need_git; wake
    if said=$(quiet_git "$1" push -n --no-verify origin HEAD:refs/heads/jsy-trial); then echo pushes; else say_reason "$said"; no not-pushed; fi ;;
  *) echo "unknown word"; exit 3 ;;
esac
echo ready
) </dev/null
