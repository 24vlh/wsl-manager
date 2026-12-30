# Who opens this Linux when nobody is named, and behind "gone" for whom it looked in vain. It runs as the one who opens it.
# WSL opens a Linux as root when its usual login isn't there, and does not say so. Seen in Windows with WSL 3.0.5.
id -un
wanted=$(own_login); [ -n "$wanted" ] || wanted=$1
if [ "$(id -u)" = 0 ] && command -v getent >/dev/null && ! getent passwd "$wanted" >/dev/null; then echo "gone $wanted"; fi
