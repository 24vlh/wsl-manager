# A command that reads a stream from Windows. wsl.exe can lose the last words and the exit code of one that ends before it has read everything.
# So both stay here too, in memory where there is one, because the disk can be what is full. $0 is a name that nobody can guess, the rest is the command.
umask 077
for folder in /dev/shm /tmp; do
  (: > "$folder/$0") 2>/dev/null || continue
  "$@" > "$folder/$0" 2>&1
  code=$?
  [ "$code" -ne 0 ] || { rm -f "$folder/$0"; exit 0; }
  head -c 4000 "$folder/$0" >&2
  echo "exit $code" > "$folder/$0.end"
  exit "$code"
done
exec "$@"
