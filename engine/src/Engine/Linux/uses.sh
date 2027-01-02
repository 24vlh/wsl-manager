# What runs in this Linux and which other disks are connected in it, as plain facts from /proc. It only reads and needs no program that a small system leaves out.
# Of the words behind a command only the name of a script leaves Linux. The others can hold passwords.
set +e
LC_ALL=C; export LC_ALL
printf 'me\t%s\n' "$$"
awk '$1 == "btime" {print "boot\t" $2}' /proc/stat
grep -sH '' /proc/[0-9]*/stat | sed 's|^/proc/[0-9]*/stat:|stat\t|'
grep -sH '^0:' /proc/[0-9]*/cgroup | sed 's|^/proc/\([0-9]*\)/cgroup:0::|group\t\1\t|'
grep -sHaz '' /proc/[0-9]*/cmdline | tr '\n\t\000' '  \n' | awk '
  function name(path) {sub(/^.*\//, "", path); return path}
  {
    match($0, /^\/proc\/[0-9]+\/cmdline:/); pid = substr($0, 7, RLENGTH - 15); word = substr($0, RLENGTH + 1)
    if (pid != last) {
      last = pid; ends = 0; first = word; program = name(word); sub(/^-/, "", program)
      reads = program ~ /^(node|deno|bun|python[0-9.]*|perl|ruby|php|java|dotnet|lua|Rscript|bash|sh|dash|zsh|fish|ksh)$/
      print "call\t" pid "\t" substr(first, 1, 200); next
    }
    if (word == "wsl-manager-stays") print "stays\t" pid
    if (!reads || ends) next
    if (word ~ /^-[a-z]*[ce]$/ || word ~ /^--?(eval|print|command)/) {ends = 1; print "inline\t" pid; next}
    if (word ~ /^-/) next
    ends = 1; print "script\t" pid "\t" substr(name(word), 1, 80)
  }'
find /proc/[0-9]*/cwd -maxdepth 0 -printf 'in\t%h\t%u\t%l\n' 2>/dev/null | sed 's|\t/proc/|\t|'
{ awk 'FNR > 1 && $4 == "0A" {n = split($2, at, ":"); print "listen", $10, at[n]}' /proc/net/tcp /proc/net/tcp6 2>/dev/null
  find /proc/[0-9]*/fd -lname 'socket:*' -printf 'fd %h %l\n' 2>/dev/null; } | awk '
  $1 == "listen" {port[$2] = $3; next}
  {split($2, path, "/"); id = $3; gsub(/[^0-9]/, "", id); if (id in port) print "port\t" path[3] "\t" port[id]}' | sort -u
sed 's/^/mount\t/' /proc/self/mountinfo
df -PlB1 2>/dev/null | awk 'NR > 1 {print "room\t" $2 "\t" $4 "\t" $0}'
echo ready
