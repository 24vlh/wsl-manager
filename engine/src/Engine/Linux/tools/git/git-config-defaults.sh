#!/usr/bin/env bash
set -euo pipefail
export PATH="/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin:${PATH:-}"

# =========================
# Git Global Defaults Setup
# =========================
#
# Modes:
#   (default) interactive
#   --defaults            : baseline only (non-interactive)
#   --advanced-defaults   : baseline + advanced (non-interactive)
#   --print | --dry-run   : no mutation, print intended changes
#
# The name and email come from --name and --email, or from the current Git settings.
#

DEFAULT_NAME=""
DEFAULT_EMAIL=""

log() { echo "[git-config] $*"; }
die() { echo "[git-config][ERR] $*" >&2; exit 1; }

MODE="interactive"
DRY_RUN="no"
MODE_SET="no"

usage() {
  cat <<EOF
Usage:
  ./git-config-defaults.sh [--defaults|--advanced-defaults] [--name=<name>] [--email=<address>] [--print|--dry-run]

Modes:
  --defaults            baseline only, non-interactive
  --advanced-defaults   baseline + advanced defaults, non-interactive
  --print, --dry-run    print intended changes without mutating config

Without --name and --email, the script keeps the identity that Git has now.

Everybody who sees a commit sees its name and email, also years later. Both can be private:
  --name   any name works, such as your user name on GitHub
  --email  GitHub gives you an address that hides yours, in the form NUMBER+NAME@users.noreply.github.com.
           It stands on https://github.com/settings/emails under "Keep my email addresses private"
EOF
}

while [ $# -gt 0 ]; do
  case "$1" in
    --help|-h)
      usage
      exit 0
      ;;
    --defaults)
      [ "$MODE_SET" = "no" ] || die "choose only one mode"
      MODE="defaults"
      MODE_SET="yes"
      ;;
    --advanced-defaults)
      [ "$MODE_SET" = "no" ] || die "choose only one mode"
      MODE="advanced-defaults"
      MODE_SET="yes"
      ;;
    --print|--dry-run)
      DRY_RUN="yes"
      ;;
    --name=*) DEFAULT_NAME="${1#*=}" ;;
    --email=*) DEFAULT_EMAIL="${1#*=}" ;;
    *)
      die "Unknown argument: $1"
      ;;
  esac
  shift
done

# shellcheck source=scripts/git/git-lib.sh
source "$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)/git-lib.sh"

command -v git >/dev/null 2>&1 || die "git not found on PATH"
[ "$(id -u)" -ne 0 ] || die "Run as the target WSL user, not root/sudo"
CURRENT_NAME="$(git_get user.name)"
CURRENT_EMAIL="$(git_get user.email)"
DEFAULT_NAME="${DEFAULT_NAME:-$CURRENT_NAME}"
DEFAULT_EMAIL="${DEFAULT_EMAIL:-$CURRENT_EMAIL}"
if [[ $MODE != interactive || $DRY_RUN == yes ]] && [[ -z $DEFAULT_NAME || -z $DEFAULT_EMAIL ]]; then
  die 'Git has no name or email yet. Add --name="Your Name" --email=you@example.com'
fi
[[ ! $DEFAULT_NAME$DEFAULT_EMAIL =~ [[:cntrl:]] ]] || die 'Invalid Git name or email.'
[[ -z $DEFAULT_EMAIL || $DEFAULT_EMAIL =~ ^[^[:space:]@]+@[^[:space:]@]+$ ]] || die "Invalid email address: $DEFAULT_EMAIL"

apply() {
  if [ "$DRY_RUN" = "yes" ]; then
    printf 'git config --global'
    printf ' %q' "$@"
    printf '\n'
  else
    git config --global "$@"
  fi
}

unset_global() {
  if [ "$DRY_RUN" = "yes" ]; then
    printf 'git config --global --unset-all %q || true\n' "$1"
  else
    git config --global --unset-all "$1" || [[ $? == 5 ]] || die "Cannot clear $1"
  fi
}

apply_identity() {
  [[ -z $CURRENT_NAME || $CURRENT_NAME == "$DEFAULT_NAME" ]] || log "Replacing user.name: $CURRENT_NAME"
  [[ -z $CURRENT_EMAIL || $CURRENT_EMAIL == "$DEFAULT_EMAIL" ]] || log "Replacing user.email: $CURRENT_EMAIL"
  apply user.name  "$DEFAULT_NAME"
  apply user.email "$DEFAULT_EMAIL"
}

# =========================
# BASELINE DEFAULTS
# =========================
apply_basics() {
  apply_identity
  apply init.defaultBranch main
  apply pull.rebase true
  apply rebase.autoStash true
  unset_global pull.ff
}

# =========================
# ADVANCED DEFAULTS
# =========================
apply_advanced() {
  apply push.default simple
  apply diff.algorithm histogram
  apply merge.conflictstyle zdiff3
  apply core.autocrlf input
}

# =========================
# PRINT-ONLY MODE
# =========================
if [ "$DRY_RUN" = "yes" ]; then
  echo
  log "Dry-run / print mode"
  echo

  case "$MODE" in
    advanced-defaults) apply_basics; apply_advanced ;;
    defaults|interactive) apply_basics ;;
  esac

  echo
  log "No changes were applied"
  exit 0
fi

# =========================
# NON-INTERACTIVE MODES
# =========================
if [ "$MODE" = "defaults" ]; then
  echo
  log "Applying baseline defaults (non-interactive)"
  echo

  apply_basics

  echo
  log "Done."
  exit 0
fi

if [ "$MODE" = "advanced-defaults" ]; then
  echo
  log "Applying FULL defaults (baseline + advanced, non-interactive)"
  echo

  apply_basics
  apply_advanced

  echo
  log "Done."
  exit 0
fi

# =========================
# INTERACTIVE MODE
# =========================

echo
log "Git global identity configuration"
echo

echo "Current global user.name : ${CURRENT_NAME:-<not set>}"
echo "Current global user.email: ${CURRENT_EMAIL:-<not set>}"
echo

cat <<'EOF'
Everybody who sees a commit sees this name and email, also years later. Both can be private.
Name:  any name works, such as your user name on GitHub.
Email: GitHub gives you an address that hides yours, such as 12345678+name@users.noreply.github.com.
       It stands on https://github.com/settings/emails under "Keep my email addresses private".

EOF
read -rp "Name for commits${DEFAULT_NAME:+ [$DEFAULT_NAME]}: " answer
DEFAULT_NAME="${answer:-$DEFAULT_NAME}"
read -rp "Email for commits${DEFAULT_EMAIL:+ [$DEFAULT_EMAIL]}: " answer
DEFAULT_EMAIL="${answer:-$DEFAULT_EMAIL}"
[[ -n $DEFAULT_NAME && ! $DEFAULT_NAME =~ [[:cntrl:]] ]] || die 'Git needs a name.'
[[ $DEFAULT_EMAIL =~ ^[^[:space:]@]+@[^[:space:]@]+$ ]] || die "Invalid email address: $DEFAULT_EMAIL"
echo
cat <<'EOF'
Git pull strategy:

rebase   – linear history (recommended)
merge    – explicit merge commits
ff-only  – safest, strict
EOF

read -rp "Select pull strategy [rebase/merge/ff-only] (default: rebase): " STRATEGY
STRATEGY="${STRATEGY:-rebase}"

case "$STRATEGY" in
  rebase|merge|ff-only) ;;
  *) die "Invalid strategy: $STRATEGY" ;;
esac
apply_identity
apply init.defaultBranch main
case "$STRATEGY" in
  rebase)
    unset_global pull.ff
    apply pull.rebase true
    apply rebase.autoStash true
    ;;
  merge)
    apply pull.rebase false
    unset_global pull.ff
    unset_global rebase.autoStash
    ;;
  ff-only)
    apply pull.ff only
    unset_global pull.rebase
    unset_global rebase.autoStash
    ;;
  *)
    die "Invalid strategy: $STRATEGY"
    ;;
esac

echo
read -rp "Configure optional advanced Git defaults? [y/N] " ADV
ADV="${ADV:-N}"

if [[ "$ADV" =~ ^[Yy]$ ]]; then
  echo
  apply_advanced
fi

echo
log "Git configuration complete"
