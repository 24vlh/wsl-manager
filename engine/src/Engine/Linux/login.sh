# After a restore or a copy Windows starts a Linux as root when its own settings name nobody. This names the login it had. Everything else in the file stays.
# LOGIN, or #NUMBER for the one that the list of Windows had. The number counts only when Linux names nobody itself.
user=$1
case $user in '#'*) user=$(own_login); [ -n "$user" ] || user=$(getent passwd "${1#?}" | cut -d: -f1) ;; esac
id -u "$user" >/dev/null 2>&1 || { echo "missing user"; exit 3; }
if [ "$(own_login)" != "$user" ]; then
  touch /etc/wsl.conf; next=/etc/.wsl.conf.new
  awk -v user="$user" '
    /^[ \t]*\[/ {in_user = ($0 ~ /^[ \t]*\[user\]/); print; if (in_user && !said) {print "default=" user; said = 1}; next}
    in_user && /^[ \t]*default[ \t]*=/ {next}
    {print}
    END {if (!said) printf "\n[user]\ndefault=%s\n", user}' /etc/wsl.conf >"$next"
  chmod 644 "$next"; sync "$next"; mv -fT "$next" /etc/wsl.conf; sync
fi
echo "ready $(id -u "$user") $user"
