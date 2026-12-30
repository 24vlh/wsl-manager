# Which programs a Linux has. One line for each: where from, a person chose it (1) or it came along (0), name, version, bytes, what it is. It changes nothing and asks no server.
tab=$(printf '\t')
list=$(mktemp); trap 'rm -f "$list"' EXIT
if command -v dpkg-query >/dev/null; then
  apt-mark showmanual 2>/dev/null >"$list" || true
  dpkg-query -W -f='${db:Status-Abbrev}\t${Package}\t${Version}\t${Installed-Size}\t${binary:Summary}\n' |
    awk -F'\t' -v OFS='\t' 'NR == FNR {sub(/:.*/, "", $1); own[$1] = 1; next} $1 ~ /^.i/ {print "program", ($2 in own) ? 1 : 0, $2, $3, $4 * 1024, $5}' "$list" -
elif command -v rpm >/dev/null; then
  dnf -q -C repoquery --userinstalled --qf '%{name}\n' 2>/dev/null >"$list" || true
  rpm -qa --qf '%{NAME}\t%{VERSION}-%{RELEASE}\t%{LONGSIZE}\t%{SUMMARY}\n' |
    awk -F'\t' -v OFS='\t' 'NR == FNR {own[$1] = 1; next} $1 != "gpg-pubkey" {print "program", ($1 in own) ? 1 : 0, $1, $2, $3, $4}' "$list" -
else echo "missing apt or dnf"; exit 3; fi
# What pnpm and npm added for everybody lies outside of the packages. Its own file says what it is.
for folder in /usr/lib/node_modules /usr/local/lib/node_modules "${PNPM_HOME:-/opt/pnpm}"/global/*/node_modules; do
  for file in "$folder"/*/package.json "$folder"/@*/*/package.json; do
    [ -f "$file" ] || continue
    name=${file#"$folder"/}; name=${name%/package.json}
    # Node.js brings these two itself.
    case $name in npm|corepack|.*) continue ;; esac
    say() { grep -Eom1 "^[[:space:]]*\"$1\"[[:space:]]*:[[:space:]]*\"[^\"]*\"" "$file" | sed 's/.*:[[:space:]]*"//; s/"$//' | tr '\t' ' '; }
    printf 'node%s1%s%s%s%s%s0%s%s\n' "$tab" "$tab" "$name" "$tab" "$(say version || true)" "$tab" "$tab" "$(say description || true)"
  done
done
echo ready
