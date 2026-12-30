# A new Linux becomes ready to use: a login, its right to administer, the settings for WSL. It runs as root, needs no internet and can run again at any time.
user=$1 right=$2
admins=sudo; getent group sudo >/dev/null || admins=wheel
if ! id "$user" >/dev/null 2>&1; then useradd -m -s /bin/bash -G "$admins" "$user"; fi
say_right "$user" "$right"
next=/etc/.wsl.conf.new
printf '[boot]\nsystemd=true\n[user]\ndefault=%s\n' "$user" >"$next"; chmod 644 "$next"; sync "$next"; mv -fT "$next" /etc/wsl.conf
sync
echo "ready $(id -u "$user")"
