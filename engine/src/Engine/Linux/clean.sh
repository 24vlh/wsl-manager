# Delete the packages that were loaded for earlier installations. They are loaded again when they are needed.
if command -v apt-get >/dev/null; then apt-get clean; elif command -v dnf >/dev/null; then dnf -q clean packages; fi
sync
echo ready
