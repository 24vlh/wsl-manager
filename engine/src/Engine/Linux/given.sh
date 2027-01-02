# What give.sh left behind: the exit code first, then the words.
for folder in /dev/shm /tmp; do
  [ -f "$folder/$1.end" ] || continue
  cat "$folder/$1.end"
  head -c 4000 "$folder/$1"
  rm -f "$folder/$1" "$folder/$1.end"
  exit 0
done
