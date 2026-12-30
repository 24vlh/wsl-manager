# What a login has in its home folder and in its Podman volumes, with the room that it takes, for a new Linux beside this one. It runs as this login and changes nothing.
printf 'user\t%s\t%s\n' "$(id -un)" "$(id -u)"; printf 'home\t%s\n' "$HOME"
range=$(awk -F: -v user="$(id -un)" -v uid="$(id -u)" '($1 == user || $1 == uid) && !found {print $2 "\t" $3; found = 1}' /etc/subuid 2>/dev/null || true)
[ -z "$range" ] || printf 'range\t%s\n' "$range"
cd -- "$HOME"
newline='
'
tab=$(printf '\t')
# The images and containers of Podman do not count as data. They can be loaded again, and the volumes come by themselves.
# The pattern stands there twice, because the du of Ubuntu 26.04 compares it with the whole path only.
for item in .[!.]* ..?* *; do
  [ -e "$item" ] || [ -L "$item" ] || continue
  case $item in *"$newline"*|*"$tab"*) echo odd; continue ;; esac
  kind=f; [ ! -d "$item" ] || [ -L "$item" ] || kind=d
  size=$(du -xsk --exclude='.local/share/containers' --exclude='./.local/share/containers' -- "./$item" 2>/dev/null | cut -f1 || true)
  printf 'item\t%s\t%s\t%s\n' "$kind" "$((${size:-0} * 1024))" "$item"
done
if command -v podman >/dev/null; then
  { podman volume ls --format '{{.Name}}' 2>/dev/null || true; } | while IFS= read -r name; do
    said=$(podman volume inspect --format '{{.Driver}} {{len .Options}} {{.Mountpoint}}' "$name" 2>/dev/null) || continue
    where=${said#* * }
    # Only a volume of the usual kind lies on this disk with all of its files.
    case $said in "local 0 "*"/$name/_data") ;; *) printf 'other\t%s\n' "$name"; continue ;; esac
    size=$(podman unshare du -xsk -- "$where" 2>/dev/null | cut -f1 || true)
    printf 'volume\t%s\t%s\t%s\t%s\n' "$name" "$((${size:-0} * 1024))" "$where" "$(podman volume inspect --format '{{json .Labels}}' "$name" | tr '\t' ' ')"
  done
fi
echo ready
