#!/usr/bin/env bash
set -euo pipefail

# A read-only diagnostic for the Codex CLI running inside this personal WSL
# workspace. It deliberately does not create or edit MCP configuration and
# does not interact with the Windows desktop app.
MODE='report'

usage() {
  cat <<'EOF'
Usage:
  codex-wsl-doctor.sh [--report|--verify|--update]

--report  Read-only local status (default).
--verify  Read-only status plus `codex doctor` and a sandbox smoke check.
--update  Explicitly run the locally installed `codex update`, then --verify.

This helper never writes ~/.codex/config.toml, never creates an MCP server, and
never changes the Windows Codex/ChatGPT desktop application. A desktop-injected
mcp_servers.codex_app transport error must be handled by updating/restarting the
desktop app separately and by explicitly updating this WSL CLI when requested.
EOF
}

die() { echo "[codex-wsl-doctor][ERR] $*" >&2; exit 1; }
status() { printf '[codex-wsl-doctor] %-22s %s\n' "$1" "$2"; }

selected_mode=""
while [[ "$#" -gt 0 ]]; do
  case "$1" in
    --report|--status|--verify|--update)
      [[ -z $selected_mode || $selected_mode == "$1" ]] || die 'Select a single operation.'
      selected_mode=$1 ;;
  esac
  case "$1" in
    --report|--status) MODE='report' ;;
    --verify) MODE='verify' ;;
    --update) MODE='update' ;;
    -h|--help) usage; exit 0 ;;
    *) die "Unknown argument: $1" ;;
  esac
  shift
done

is_wsl() { grep -qi microsoft /proc/sys/kernel/osrelease 2>/dev/null; }
codex_config_status() {
  local config="$HOME/.codex/config.toml"
  if [[ ! -e "$config" ]]; then status 'user_mcp_config' 'absent (desktop-injected connector is not repo-managed)'; return; fi
  [[ -f "$config" && ! -L "$config" ]] || { status 'user_mcp_config' 'present but not a regular file'; return; }
  if awk '
    /^[[:space:]]*#/ { next }
    /^[[:space:]]*\[[[:space:]]*mcp_servers[.]codex_app[[:space:]]*\][[:space:]]*(#.*)?$/ { found = 1 }
    END { exit(found ? 0 : 1) }
  ' "$config"; then
    status 'user_mcp_config' 'contains codex_app section; inspect it manually if transport errors persist'
  else
    status 'user_mcp_config' 'present; no codex_app section found'
  fi
}
userns_status() {
  if [[ -r /proc/sys/user/max_user_namespaces ]]; then status 'max_user_namespaces' "$(< /proc/sys/user/max_user_namespaces)"; else status 'max_user_namespaces' 'not exposed'; fi
  if [[ -r /proc/sys/kernel/unprivileged_userns_clone ]]; then status 'unprivileged_userns' "$(< /proc/sys/kernel/unprivileged_userns_clone)"; else status 'unprivileged_userns' 'not exposed'; fi
}
sandbox_smoke() {
  command -v bwrap >/dev/null 2>&1 || die 'bwrap is missing; run codex-sandbox-prereqs.sh --install explicitly.'
  bwrap --unshare-user --unshare-pid --proc /proc --dev /dev --ro-bind / / -- /bin/true \
    || die 'bwrap isolated sandbox smoke failed.'
  status 'bwrap_smoke' 'passed'
}
# The sandbox comes first, because `codex doctor` ends with an error as long as nobody has signed in.
checks() {
  sandbox_smoke
  codex doctor
}
report() {
  status 'inside_wsl' "$(is_wsl && echo yes || echo no)"
  if command -v codex >/dev/null 2>&1; then
    status 'codex_path' "$(command -v codex)"
    status 'codex_version' "$(codex --version 2>/dev/null || echo unavailable)"
  else
    status 'codex_path' 'missing'
  fi
  if command -v bwrap >/dev/null 2>&1; then status 'bwrap' "$(bwrap --version 2>/dev/null | head -n 1)"; else status 'bwrap' 'missing'; fi
  userns_status
  codex_config_status
}

case "$MODE" in
  report) report ;;
  verify)
    report
    command -v codex >/dev/null 2>&1 || die 'codex CLI is not on PATH.'
    codex --version >/dev/null || die 'Codex version check failed.'
    checks
    ;;
  update)
    command -v codex >/dev/null 2>&1 || die 'codex CLI is not on PATH.'
    codex update
    MODE='verify'
    report
    codex --version >/dev/null || die 'Codex version check failed.'
    checks
    ;;
esac
