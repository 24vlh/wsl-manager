# Another login, or one less. The administrator of Linux, those of its programs and the one that opens it stay.
# add NAME RIGHT, RIGHT is "asks" or "none" | remove NAME USUAL, or remove NAME USUAL files. USUAL is the number that Windows opens when Linux names nobody itself.
order=$1 user=$2
case $user in '' | -* | *[!a-z0-9_-]* | [0-9]*) echo "unknown name"; exit 3 ;; esac
[ ${#user} -le 32 ] || { echo "unknown name"; exit 3; }
case $order in
  add)
    if getent passwd "$user" >/dev/null || getent group "$user" >/dev/null; then echo "taken name"; exit 3; fi
    # A folder of a login that was there before belongs to somebody else's number.
    [ ! -e "/home/$user" ] && [ ! -L "/home/$user" ] || { echo "taken folder"; exit 3; }
    useradd -m -s /bin/bash "$user"
    # Nobody else here can look into it. Debian and Ubuntu leave it open otherwise.
    chmod 700 "/home/$user"
    if [ "$3" = asks ]; then
      admins=sudo; getent group sudo >/dev/null || admins=wheel
      if ! { usermod -aG "$admins" "$user" && ( say_right "$user" asks ); }; then userdel -r "$user" 2>/dev/null || true; echo "missing sudo"; exit 3; fi
    fi ;;
  remove)
    line=$(getent passwd "$user") || { echo "missing user"; exit 3; }
    number=$(printf %s "$line" | cut -d: -f3) home=$(printf %s "$line" | cut -d: -f6)
    { [ "$number" -ge 1000 ] && [ "$number" -lt 65534 ]; } || { echo "system user"; exit 3; }
    [ "$(own_login)" != "$user" ] || { echo "usual user"; exit 3; }
    [ -n "$(own_login)" ] || [ "$number" != "$3" ] || { echo "usual user"; exit 3; }
    # Only its own folder below /home, and nothing on another disk that lies in it. This is looked at before anything goes.
    if [ "${4:-}" = files ]; then
      [ "$home" = "/home/$user" ] && [ -d "$home" ] && [ ! -L "$home" ] || { echo "other folder"; exit 3; }
      ! HOME_OF=$home awk 'index($5 "/", ENVIRON["HOME_OF"] "/") == 1 {found = 1} END {exit !found}' /proc/self/mountinfo || { echo "other disk"; exit 3; }
    fi
    pkill -KILL -u "$number" 2>/dev/null || true
    left=50; while pgrep -u "$number" >/dev/null 2>&1 && [ $left -gt 0 ]; do sleep 0.1; left=$((left - 1)); done
    crontab -r -u "$user" 2>/dev/null || true
    rm -f "/etc/sudoers.d/99-$user"
    userdel "$user"
    [ -s "/var/mail/$user" ] || rm -f "/var/mail/$user"
    ! getent group "$user" >/dev/null || groupdel "$user" 2>/dev/null || true
    [ "${4:-}" != files ] || rm -rf --one-file-system -- "$home" ;;
  *) echo "unknown order"; exit 3 ;;
esac
sync
echo ready
