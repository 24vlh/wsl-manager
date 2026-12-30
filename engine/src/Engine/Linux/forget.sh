# Take back one SSH key. It runs as the login that has it. "opens": this line leaves the list of keys that open this Linux. "private": the key and its public half are deleted for good.
kind=$1 file=$2 line=$3
case $kind in
  opens)
    next="$file.new"; rm -f -- "$next"
    (umask 077; LINE=$line awk '{now = $0; sub(/\r$/, "", now)} now != ENVIRON["LINE"]' "$file" >"$next")
    chmod --reference="$file" "$next"; sync "$next"; mv -fT -- "$next" "$file" ;;
  private) rm -f -- "$file" "$file.pub" ;;
  *) echo "unknown kind"; exit 3 ;;
esac
sync
echo ready
