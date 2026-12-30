#!/usr/bin/env bash
set -euo pipefail
export PATH="/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin:${PATH:-}"

usage() {
  cat <<'EOF'
Usage:
  npm-guard.sh --help
  npm|npx|yarn ...

Fail closed when npm, npx, or yarn are typed in this WSL environment.
Use pnpm for project package management instead.
EOF
}

invoked_cmd="$(basename "$0")"
cmd="$invoked_cmd"
case "$invoked_cmd" in
  npm|npx|yarn) ;;
  *)
    case "${1:-}" in
      -h|--help)
        usage
        exit 0
        ;;
    esac
    echo 'Use this guard through npm, npx or yarn.' >&2
    exit 64
    ;;
esac

if [ "${WSL_BOOTSTRAP_ALLOW_NPM:-}" = "1" ]; then
  for candidate in "/usr/bin/$cmd" "/bin/$cmd"; do
    if [[ -f $candidate && -x $candidate && ! $candidate -ef $0 ]]; then
      exec "$candidate" "$@"
    fi
  done

  echo "$cmd restriction bypass requested, but system $cmd was not found." >&2
  exit 127
fi

cat >&2 <<'MSG'
JavaScript package-manager commands npm, npx, and yarn are restricted in this WSL environment.
Use pnpm instead:
  pnpm install
  pnpm add <pkg>
  pnpm run <script>
  pnpm dlx <pkg>      in place of npx
If a program cannot do without them, allow it once:
  WSL_BOOTSTRAP_ALLOW_NPM=1 npm install
MSG
exit 64
