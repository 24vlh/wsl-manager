# Notes which version of a tool a person chose, and keeps the package manager on it: hold.sh TOOL=LINE ... A line such as 26 takes every 26.x. Without a line the newest counts again.
# The note is for the next call of the scripts of "wsl" (versions.sh), also in years. Only root writes it, and everybody may read it.
note=/etc/wsl-manager-versions
old=$(cat "$note" 2>/dev/null || true)
for choice; do
  case ${choice%%=*}:${choice#*=} in *[!a-z0-9.:]*|:*) echo "unknown choice"; exit 3 ;; esac
done
new=$(printf '%s\n' "$old" | while IFS= read -r line; do
  keep=1; for choice; do [ "${choice%%=*}" != "${line%%=*}" ] || keep=''; done
  [ -z "$keep" ] || [ -z "$line" ] || printf '%s\n' "$line"
done; for choice; do [ -z "${choice#*=}" ] || printf '%s\n' "$choice"; done)
if [ -n "$new" ]; then printf '%s\n' "$new" >"$note.new"; chmod 644 "$note.new"; mv -fT "$note.new" "$note"; else rm -f "$note"; fi

# What came with pnpm has the line in the order itself, and Node.js has a source of its own for each line. The other packages need a word to the package manager.
packages() { printf '%s\n' "$1" | while IFS= read -r line; do case ${line%%=*} in powershell) echo "powershell ${line#*=}" ;; claude) echo "claude-code ${line#*=}" ;; gh) echo "gh ${line#*=}" ;; esac; done; }
if [ -d /etc/apt/preferences.d ]; then
  pins=/etc/apt/preferences.d/wsl-manager
  rm -f "$pins"
  packages "$new" | while read -r package line; do printf 'Package: %s\nPin: version %s*\nPin-Priority: 1001\n\n' "$package" "$(printf '%s' "$line" | sed 's/\.*$/./; s/^\([0-9]*\.[0-9]*\.[0-9]*\)\.$/\1/')"; done >"$pins.new"
  if [ -s "$pins.new" ]; then mv -fT "$pins.new" "$pins"; else rm -f "$pins.new"; fi
elif [ -d /etc/dnf ]; then
  locks=/etc/dnf/plugins/versionlock.list
  mkdir -p /etc/dnf/plugins; touch "$locks"
  lock() { packages "$1" | while read -r package line; do case $line in *.*.*) echo "$package-0:$line-*" ;; *) echo "$package-0:$line.*" ;; esac; done; }
  # A star in place of the epoch fits nothing, and dnf does not say so.
  # Only our own lines go. A lock that somebody else made stays.
  lock "$old" >"$locks.old"
  grep -vxF -f "$locks.old" "$locks" >"$locks.new" || true
  lock "$new" >>"$locks.new"
  cat "$locks.new" >"$locks"; rm -f "$locks.new" "$locks.old"
  # Our source of Node.js goes with its line, unless the one that is there comes from it. CentOS has its own, and the two don't fit together. The name of a source of somebody else is another one.
  if ! printf '%s\n' "$new" | grep -q '^node=' && ! rpm -q nodejs 2>/dev/null | grep -q nodesource && grep -qs '^name=Node\.js [0-9]*$' /etc/yum.repos.d/nodesource-nodejs.repo; then rm -f /etc/yum.repos.d/nodesource-nodejs.repo; fi
fi
echo held
