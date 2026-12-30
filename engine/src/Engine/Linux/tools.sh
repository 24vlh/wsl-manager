# Runs the Linux part of the project "wsl", which adds the developer tools. The engine puts its files before this line, packed as text, into the function "files".
# They lie in a folder that only root can read, that is new for every call and goes at the end.
command -v bash >/dev/null || { echo "missing bash"; exit 3; }
dir=$(mktemp -d /run/wsl-manager.XXXXXX); trap 'rm -rf "$dir"' EXIT
cd "$dir"; files; sha256sum --quiet -c sums >&2
cd /
# A program that this one starts must not read the rest of this script.
code=0; bash "$dir/bootstrap-wsl.sh" "$@" --events </dev/null 2>"$dir/said" || code=$?
# What a package manager said last is the only thing that explains a failure nobody foresaw. The last line is one of the script and says less.
[ "$code" = 0 ] || grep -vE '^[[:space:]]*$|\]\[ERROR\]' "$dir/said" | tail -n 4 | cut -c1-300 | sed 's/^/said /'
echo "ended $code"
