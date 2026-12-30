# Another right for a login that is there. It counts from the next command with sudo.
id -u "$1" >/dev/null 2>&1 || { echo "missing user"; exit 3; }
say_right "$1" "$2"
echo ready
