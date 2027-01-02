#!/bin/bash
# Runs inside of a throwaway container, as root. ssh.sh of this folder starts it. Each line says what a person gets.
set -u
H=/home/maria; faults=0
good() { printf '  ok    %s\n' "$1"; }; bad() { printf '  FAULT %s\n%s\n' "$1" "${2-}" | head -n 30; faults=$((faults + 1)); }
as() { runuser -u maria -- env -i HOME=$H USER=maria PATH=/usr/bin:/bin "$@"; }
# As the engine does it: everything through the input, and the secrets in front of the script.
q() { printf "'%s'" "${1//\'/\'\\\'\'}"; }
do_it() { { printf 'secret=%s\nfresh=%s\nbytes=%s\nrun_text=%s\n' "$(q "${S-}")" "$(q "${F-}")" "$(q "${B-}")" "$(q "$(cat /part/ssh-run.sh)")"; cat /part/common.sh /part/ssh.sh; echo; echo 'echo the-end'; } | as /bin/sh -s -- "$@" 2>&1; }
want() { local name=$1 text=$2; shift 2; said=$(do_it "$@"); if grep -q -- "$text" <<<"$said" && [[ $said == *the-end ]]; then good "$name"; else bad "$name" "$said"; fi; }
has() { if grep -q -- "$2" <<<"$3"; then good "$1"; else bad "$1" "$3"; fi; }
hasnt() { if grep -q -- "$2" <<<"$3"; then bad "$1" "$3"; else good "$1"; fi; }
P="it's a \"long\" \$word \\ 1"

want 'an empty login says what is there' '^ssh' look
S=$P want 'make a key that is ready after every start' '^ready' make ed25519 256 id_main 'maria@shop' start
said=$(do_it look); has 'it is listed as kept and ready' "^key	id_main	locked	there	right	start	yes	no" "$said"; has 'it is open' '^loaded' "$said"
S='' want 'make a key without a passphrase' '^ready' make ecdsa 384 plain 'no word' each
S='short word 1' want 'make a key that asks at the first use' '^ready' make rsa 3072 work 'maria@work' use
want 'a taken name is refused' '^no name-taken' make ed25519 256 work x each
want 'a dangerous name is refused' '^no name-wrong' make ed25519 256 ../x x each
S=wrong want 'a wrong passphrase is refused' '^no passphrase-wrong' opens work start
if grep -rFq -- "$P" $H/.ssh; then bad 'no passphrase lies there readable'; else good 'no passphrase lies there readable'; fi

# Two servers on this computer: one that only the other reaches is enough with two ports.
mkdir -p /run/sshd; ssh-keygen -A >/dev/null; useradd -m deploy 2>/dev/null; usermod -p '*' deploy; mkdir -p ~deploy/.ssh; cp $H/.ssh/id_main.pub ~deploy/.ssh/authorized_keys; chown -R deploy: ~deploy/.ssh; chmod 700 ~deploy/.ssh
/usr/sbin/sshd -p 2201 -o PasswordAuthentication=no -o PidFile=/run/a.pid -o LogLevel=DEBUG1 -E /run/a.log; /usr/sbin/sshd -p 2202 -o PasswordAuthentication=no -o PidFile=/run/b.pid -o LogLevel=DEBUG1 -E /run/b.log
want 'name a server' '^ready' server web-1 127.0.0.1 deploy 2201 id_main - -
want 'name one behind it' '^ready' server web-2 127.0.0.1 deploy 2202 id_main web-1 -
want 'a circle is refused' '^no goes-in-circles' server web-1 127.0.0.1 deploy 2201 id_main web-2 web-1
want 'an unknown server lets nobody in' '^said	unknown' test web-1
said=$(do_it identity web-1); has 'it shows its identity first' '^shows	SHA256:' "$said"; print=$(awk -F '\t' '$1 == "shows" {print $2}' <<<"$said")
want 'another identity is not trusted' '^no other-identity' trust web-1 SHA256:nonsense
want 'the right one is' '^trusted' trust web-1 "$print"
want 'the server lets us in' '^said	in' test web-1
said=$(do_it identity web-2); print=$(awk -F '\t' '$1 == "shows" {print $2}' <<<"$said"); want 'the one behind it is trusted through it' '^trusted' trust web-2 "$print"
want 'and lets us in' '^said	in' test web-2
want 'another key is refused with a reason' '^ready' server web-3 127.0.0.1 deploy 2201 plain - -
want '  the reason' '^said	refused' test web-3
want 'a closed port has its reason' '^ready' server web-4 127.0.0.1 deploy 2299 id_main - -; want '  the reason' '^said	closed' test web-4
has 'a plain ssh finds the key by itself' '^deploy$' "$(as ssh -o BatchMode=yes web-1 whoami 2>&1)"

# Tunnels
mkdir -p /tmp/site; echo 'behind the server' >/tmp/site/index.html; (cd /tmp/site && python3 -m http.server 3000 --bind 127.0.0.1 >/dev/null 2>&1 &) ; sleep 1
get() { python3 -c "import urllib.request as u; print(u.urlopen('http://127.0.0.1:$1', timeout=5).read().decode().strip())" 2>&1 | tail -n 1; }
# A tunnel that came too early tries again every 10 seconds, and a busy computer needs longer for the first try.
soon() { local said; for _ in $(seq 30); do said=$(get "$1"); case $said in *"behind the server"*) break;; esac; sleep 1; done; echo "$said"; }
want 'save a tunnel' '^ready' tunnel 1 'Baza de date' local web-1 5433 localhost:3000 on
want 'start it' '^ready' tunnel-start 1; hasnt '  without a fault' '^no' "$said"
has 'something behind the server is here' 'behind the server' "$(get 5433)"
has 'it says that it runs, since when' '^tunnel	1	Baza de date	local	web-1	5433	localhost:3000	on	runs	[0-9]' "$(do_it look)"
want 'one more at the same port is refused' '^no port-taken' tunnel 2 Other local web-1 5433 localhost:3000 off
want 'a remote one' '^ready' tunnel 3 'Show' remote web-1 8080 localhost:3000 off; want '  starts' '^ready' tunnel-start 3; has '  and shows mine there' 'behind the server' "$(get 8080)"
want 'a SOCKS one' '^ready' tunnel 4 'Browse' socks web-1 1080 - off; want '  starts' '^ready' tunnel-start 4; hasnt '  without a fault' '^no' "$said"
want 'a tunnel through a server that refuses' '^ready' tunnel 5 Bad local web-3 5999 localhost:3000 off; want '  says why' '^said	refused' tunnel-start 5
want 'a server in use stays' '^no in-use' server-away web-1
want 'stop one' '^ready' tunnel-stop 4; has '  it stopped' '^tunnel	4	.*	stopped' "$(do_it look)"

# Git
if command -v git >/dev/null; then
  as git config --global user.name 'Maria Pop'; as git config --global user.email maria@example.com; as git config --global init.defaultBranch main
  want 'sign every commit' '^ready' sign id_main on; want 'a trial commit is signed and right' '^signed' sign-try
  runuser -u deploy -- git init -q --bare ~deploy/shop.git; as git init -q $H/shop; as git -C $H/shop commit -q --allow-empty -m one 2>&1; as git -C $H/shop remote add origin https://example.invalid/shop.git
  has 'a real commit has its signature' 'gpgsig' "$(as git -C $H/shop cat-file commit HEAD)"
  want 'a project goes over to SSH' '^leads' project $H/shop web-1:shop.git; want 'a push would be taken' '^pushes' push-try $H/shop
  hasnt '  and nothing was sent' main "$(runuser -u deploy -- git -C ~deploy/shop.git branch)"
  has 'a real push works' 'main' "$(as git -C $H/shop push -u origin main 2>&1)"
  want 'a wrong address comes back' '^no not-led' project $H/shop web-4:shop.git; has '  it is the old one' 'web-1:shop.git' "$(as git -C $H/shop remote get-url origin)"
  as mkdir -p $H/work; S='short word 1' want 'another account for a folder' '^ready' load work; want '  saved' '^ready' account $H/work 'Maria Work' maria@work.example work on
  want '  signs there' '^signed' sign-try $H/work; as git init -q $H/work/plan
  has '  with its own address' maria@work.example "$(as git -C $H/work/plan config user.email)"; has '  and the first one elsewhere' maria@example.com "$(as git -C $H/shop config user.email)"
  want '  its key stays while it is used' '^no in-use' remove work
fi

# Changes
S=$P F='another long word' want 'change the passphrase' '^ready' change id_main; hasnt '  without a fault' '^no' "$said"
want 'rename the key' '^ready' name id_main id_shop; has '  the server follows' '^server	web-1	127.0.0.1	deploy	2201	id_shop' "$(do_it look)"
! command -v git >/dev/null || want '  the signature too' '^signed' sign-try
want 'unload it' '^ready' unload id_shop; want '  then it is not open' '^said	refused' test web-1; want 'load it with what is kept' '^ready' load id_shop; want '  then it is' '^said	in' test web-1

# A new start of Linux: nothing of this login runs, and the agent is gone.
if [ -d /run/systemd/system ]; then
  # Where systemd was not ready at the first key, an agent of its own runs beside it. It ends with Linux, but not with the service of the login.
  echo "  note  the agent of systemd is $(as env XDG_RUNTIME_DIR=/run/user/$(id -u maria) systemctl --user is-active jsy-ssh-agent)"
  systemctl stop user@$(id -u maria); pkill -u maria; sleep 1; systemctl start user@$(id -u maria)
  has 'after a start the tunnel is there by itself' 'behind the server' "$(soon 5433)"
else pkill -u maria; sleep 1; as bash -ic true </dev/null >/dev/null 2>&1; has 'after a start the first terminal brings the tunnel' 'behind the server' "$(soon 5433)"; fi
has 'after a start ssh gets in without a question' '^deploy$' "$(as ssh -o BatchMode=yes web-1 whoami 2>&1)"
! command -v git >/dev/null || want 'after a start Git signs without a question' '^signed' sign-try
hasnt 'a key that asks is not open' "$(ssh-keygen -lf $H/.ssh/work.pub | awk '{print $2}')" "$(do_it look | grep ^loaded)"

# Repair
mv $H/.ssh/plain.pub /tmp/; chmod 644 $H/.ssh/plain; said=$(do_it look); has 'a missing half and wide rights are named' '^key	plain	open	missing	wide' "$said"
want 'repair it' '^ready' repair plain; has '  both are right' '^key	plain	open	there	right' "$(do_it look)"
cp $H/.ssh/work.pub $H/.ssh/plain.pub; has 'a half of another key is named' '^key	plain	open	other' "$(do_it look)"; want '  repair keeps it beside' '^ready' repair plain; has '  the other half stays' before "$(ls $H/.ssh)"
# Another identity
printf 'y\n' | ssh-keygen -q -t ed25519 -N '' -f /etc/ssh/ssh_host_ed25519_key >/dev/null; kill "$(cat /run/a.pid)"; sleep 1; /usr/sbin/sshd -p 2201 -o PasswordAuthentication=no -o PidFile=/run/a.pid -o LogLevel=DEBUG1 -E /run/a.log
want 'a server with another identity is named' '^said	changed' test web-1
# Take from elsewhere
ssh-keygen -q -t ed25519 -N 'from there' -C old@pc -f /tmp/there; B=$(sed 's/$/\r/' /tmp/there | base64 -w0) S='from there' want 'bring in a key with the line ends of Windows' '^ready' take there each; hasnt '  without a fault' '^no' "$said"
B=$(base64 -w0 /tmp/there) S='from there' want 'the same key is not brought twice' '^no there-already' take again each
B=$(echo nonsense | base64) want 'something else is no key' '^no not-a-key' take again each
want 'remove a key' '^ready' remove there; hasnt '  it is gone' '^key	there	' "$(do_it look)"
# What asks, asks in a terminal. This types the passphrase there and says how often it was asked.
terminal() { as python3 - "$@" <<'PY'
import os, pty, select, sys, time
word, command = sys.argv[1], sys.argv[2:]; pid, fd = pty.fork()
if pid == 0: os.execvp(command[0], command)
seen = new = b''; asked = 0; end = time.time() + 25
while time.time() < end:
    if not select.select([fd], [], [], 1)[0]: continue
    try: part = os.read(fd, 4096)
    except OSError: break
    if not part: break
    seen += part; new += part
    if b'assphrase for' in new and new.rstrip().endswith(b':'): asked += 1; new = b''; os.write(fd, word.encode() + b'\n')
print(seen.decode(errors='replace')); print('asked', asked)
PY
}
W='short word 1'; cat $H/.ssh/work.pub >>~deploy/.ssh/authorized_keys
want 'a server for the key that asks at the first use' '^ready' server web-5 127.0.0.1 deploy 2202 work - -; print=$(do_it identity web-5 | awk -F '\t' '$1 == "shows" {print $2}'); want '  a changed identity is trusted after looking' '^trusted' trust web-5 "$print"
do_it unload work >/dev/null; has '  it asks once' '^asked 1' "$(terminal "$W" ssh web-5 whoami)"; has '  and then no more' '^asked 0' "$(terminal "$W" ssh web-5 whoami)"
S=$W want 'the same key asks each time' '^ready' opens work each; do_it unload work >/dev/null
has '  once' '^asked 1' "$(terminal "$W" ssh web-5 whoami)"; has '  and again' '^asked 1' "$(terminal "$W" ssh web-5 whoami)"
want 'the same key asks in the first window' '^ready' opens work window; rm -f $H/.ssh/jsy-linux/asked
has '  there it asks' '^asked 1' "$(terminal "$W" bash -ic true)"; has '  and in the next one not' '^asked 0' "$(terminal "$W" bash -ic true)"; has '  then ssh gets in' '^asked 0' "$(terminal "$W" ssh web-5 whoami)"
want 'back to each time' '^ready' opens work each; hasnt '  the shell has no line of ours left' jsy-linux "$([ -d /run/systemd/system ] && cat $H/.bashrc)"
# SSH Manager leads ssh already. Its line stays the first, and ours counts only for our names.
mkdir -p $H/.ssh/jsy-ssh-manager; printf 'Host vault-1\n  HostName 192.0.2.7\n  User admin\n  Port 2222\nMatch all\n' >$H/.ssh/jsy-ssh-manager/config; chown -R maria: $H/.ssh
sed -i '1i Include jsy-ssh-manager/config' $H/.ssh/config
has 'a server of SSH Manager is shown as one of it' '^managers	vault-1	192.0.2.7	admin	2222	' "$(do_it look)"; hasnt '  and not as written by hand' '^own	vault-1' "$(do_it look)"
hasnt 'SSH Manager comes later: other names go at once' jsy-linux "$(as ssh -G other.example 2>/dev/null | grep -i identityagent)"
sed -i '/^Include jsy-linux/d' $H/.ssh/config
want 'SSH Manager is there before' '^ready' opens work each; has '  its line stays the first' '^Include jsy-ssh-manager/config' "$(head -n 1 $H/.ssh/config)"; has '  ours is the second' '^Include jsy-linux/config' "$(sed -n 2p $H/.ssh/config)"
hasnt '  other names are not led to our keys' jsy-linux "$(as ssh -G other.example | grep -i identityagent)"; has '  ours are' jsy-linux "$(as ssh -G web-5 | grep -i identityagent)"
if command -v git >/dev/null; then
  as git config -f $H/.ssh/jsy-ssh-manager/git user.signingkey 'key::ssh-ed25519 AAAA'; as git config --global includeIf.gitdir:/.path $H/.ssh/jsy-ssh-manager/git
  want 'SSH Manager signs, so this does not pretend to' '^no manager-signs' sign id_shop on; has '  and it is said' '^manager-signs' "$(do_it look)"
  as git config --global --unset-all includeIf.gitdir:/.path
fi
# What others wrote
has 'the settings of the person stay' '^Host mine' "$(cat $H/.ssh/config)"; has '  and are shown' '^own	mine	192.0.2.9	maria	22' "$(do_it look)"
# What is known without a new try
do_it test web-5 >/dev/null; said=$(do_it look); has 'the last try of a server is kept' '^tested	web-3	refused	[0-9]' "$said"; has '  of each' '^tested	web-5	[a-z]' "$said"; has 'whose keys these are' '^me	maria$' "$said"; has 'since when it is trusted too' '^trusted	web-5		[0-9]' "$said"; has 'the people of this Linux are named' '^login	maria' "$said"; hasnt '  and no service' '^login	root\|^login	sshd\|^login	nobody' "$said"
want 'a server with another address begins again' '^ready' server web-5 127.0.0.2 deploy 2202 work - web-5; said=$(do_it look); hasnt '  without the last try' '^tested	web-5	' "$said"; hasnt '  and without trust' '^trusted	web-5	' "$said"
if command -v git >/dev/null; then
  want 'name and address' '^ready' who 'Maria P' maria.p@example.com; said=$(do_it git); has '  are there' '^is	name	Maria P$' "$said"; has '  the address too' '^is	mail	maria.p@example.com$' "$said"; has '  the key that signs' '^is	key	.*/.ssh/id_shop' "$said"
  has 'the projects with their address' "^project	$H/shop	web-1:shop.git$" "$said"
  want 'another folder is looked through' '^ready' git /opt; hasnt '  and only that one' '^project' "$said"; want 'a folder that is not there' '^no folder-wrong' git /nowhere
  want 'GitHub CLI is missing' '^no needs-gh' github
  # A GitHub CLI of our own, because these boxes have no network. It knows one key, and may add keys only after "allowed" is there.
  cat >/usr/bin/gh <<'GH'
#!/bin/sh
case "$1 $2 $3" in 'api user --jq') echo maria-pop ;; 'api --paginate users/maria-pop/keys') echo 'ssh-ed25519 AAAAknown' ;; 'api --paginate users/maria-pop/ssh_signing_keys') exit 1 ;;
  'ssh-key add'*) [ -e /tmp/allowed ] || { echo 'HTTP 404: Not Found. This API operation needs the "admin:public_key" scope.' >&2; exit 1; }; echo "$*" >/tmp/added ;; *) exit 9 ;; esac
GH
  chmod 755 /usr/bin/gh; rm -f /tmp/allowed /tmp/added
  said=$(do_it github); has 'who is signed in' '^sees	maria-pop' "$said"; has '  which keys GitHub knows' '^access	ssh-ed25519 AAAAknown' "$said"; has '  that it answered' '^knows-access' "$said"; hasnt '  and that it did not for signatures' '^knows-sign' "$said"
  want 'without the right nothing is added' '^no needs-right' register id_shop maria@shop authentication
  touch /tmp/allowed; want 'with it the key is added' '^registered' register id_shop 'maria@shop' signing; has '  the public half, with its title and its kind' "ssh-key add $H/.ssh/id_shop.pub --title maria@shop --type signing" "$(cat /tmp/added)"
fi
[ "$faults" = 0 ] && echo 'everything is right' || { echo "$faults faults. What the server said:"; grep -av '^debug1' /run/a.log | sort | uniq -c | sort -rn | head -n 30; exit 1; }
