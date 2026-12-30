# What the other scripts here share. The engine puts it before each of them.
set -eu
umask 022
PATH=/usr/sbin:/usr/bin:/sbin:/bin; export PATH

# What a login may do as administrator: "free" is asked nothing, "asks" has to type its password. The file is the last one that sudo reads, so it decides over the rules before it, and those stay as they are.
say_right() {
  command -v visudo >/dev/null || { echo "missing sudo"; exit 3; }
  case $2 in free) tag=NOPASSWD ;; asks) tag=PASSWD ;; *) echo "unknown right"; exit 3 ;; esac
  rule="/etc/sudoers.d/.99-$1.new"
  printf '%s ALL=(ALL:ALL) %s: ALL\n' "$1" "$tag" >"$rule"; chmod 440 "$rule"; visudo -cf "$rule" >/dev/null
  sync "$rule"; mv -fT "$rule" "/etc/sudoers.d/99-$1"
}

# The login that Linux names itself. Nothing when Windows decides it.
own_login() {
  [ ! -f /etc/wsl.conf ] || awk '/^[ \t]*\[/ {in_user = ($0 ~ /^[ \t]*\[user\]/)} in_user && /^[ \t]*default[ \t]*=/ {sub(/^[^=]*=[ \t]*/, ""); sub(/[ \t\r]+$/, ""); print; exit}' /etc/wsl.conf
}
