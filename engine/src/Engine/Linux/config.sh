# The settings of this Linux in /etc/wsl.conf. Everything else in the file stays, and the file of before is /etc/wsl.conf.before.
# look | set SERVICES COMPUTER DRIVES PROGRAMS FINDS, each true or false. An empty COMPUTER leaves the name that it has.
file=/etc/wsl.conf
# Somebody can keep the file elsewhere, with a link here. The link stays.
[ ! -L "$file" ] || file=$(readlink -f "$file")
# WSL takes the first line with a key. A value can stand in quotes.
value_of() {
  [ ! -f "$file" ] || SECTION=$1 KEY=$2 awk '
    /^[ \t]*\[/ {part = tolower($0); sub(/#.*/, "", part); gsub(/[][ \t\r]/, "", part); next}
    part == tolower(ENVIRON["SECTION"]) && /=/ && !/^[ \t]*#/ {
      name = $0; sub(/=.*/, "", name); gsub(/[ \t]/, "", name)
      if (tolower(name) == tolower(ENVIRON["KEY"])) {said = $0; sub(/^[^=]*=[ \t]*/, "", said); sub(/[ \t]*(#.*)?\r?$/, "", said); gsub(/"/, "", said); print said; exit}
    }' "$file"
}
# $3 is what WSL does when nothing stands there.
is_on() { said=$(value_of "$1" "$2" | tr '[:upper:]' '[:lower:]'); case ${said:-$3} in true | 1) echo on ;; *) echo off ;; esac; }
write() {
  SECTION=$1 KEY=$2 VALUE=$3 awk '
    function put() {print ENVIRON["KEY"] "=" ENVIRON["VALUE"]; said = 1}
    /^[ \t]*\[/ {
      part = tolower($0); sub(/#.*/, "", part); gsub(/[][ \t\r]/, "", part); print
      if (part == tolower(ENVIRON["SECTION"]) && !said) put()
      next
    }
    part == tolower(ENVIRON["SECTION"]) && /=/ && !/^[ \t]*#/ {
      name = $0; sub(/=.*/, "", name); gsub(/[ \t]/, "", name)
      if (tolower(name) == tolower(ENVIRON["KEY"])) next
    }
    {print}
    END {if (!said) {printf "\n[%s]\n", ENVIRON["SECTION"]; put()}}' "$next" >"$next.1"
  mv -fT "$next.1" "$next"
}
# Only what changes is written, so a line that somebody wrote in another way stays.
change() { [ "$(is_on "$1" "$2" "$4")" = "$(case $3 in true) echo on ;; *) echo off ;; esac)" ] || write "$1" "$2" "$3"; }
name_now() { said=$(value_of network hostname); [ -n "$said" ] || said=$(cat /proc/sys/kernel/hostname); printf '%s' "$said"; }

case $1 in
  look)
    printf 'services\t%s\ncomputer\t%s\n' "$(is_on boot systemd false)" "$(name_now)"
    printf 'drives\t%s\nprograms\t%s\nfinds\t%s\n' "$(is_on automount enabled true)" "$(is_on interop enabled true)" "$(is_on interop appendWindowsPath true)" ;;
  set)
    for word in "$2" "$4" "$5" "$6"; do case $word in true | false) ;; *) echo "unknown value"; exit 3 ;; esac; done
    case $3 in -* | *- | *[!A-Za-z0-9-]*) echo "unknown name"; exit 3 ;; esac
    if [ "$2" = true ] && [ ! -x /lib/systemd/systemd ] && [ ! -x /usr/lib/systemd/systemd ]; then echo "missing systemd"; exit 3; fi
    next=$(dirname "$file")/.wsl.conf.new; trap 'rm -f "$next" "$next.1"' EXIT
    if [ -f "$file" ]; then cp -fp "$file" "$next"; else : >"$next"; fi
    change boot systemd "$2" false
    [ -z "$3" ] || [ "$(name_now)" = "$3" ] || write network hostname "$3"
    change automount enabled "$4" true
    change interop enabled "$5" true
    change interop appendWindowsPath "$6" true
    chmod 644 "$next"
    if [ -f "$file" ] && cmp -s "$file" "$next"; then echo ready; exit 0; fi
    [ ! -f "$file" ] || { cp -fp "$file" "$file.before"; sync "$file.before"; }
    sync "$next"; mv -fT "$next" "$file"; sync ;;
  *) echo "unknown order"; exit 3 ;;
esac
echo ready
