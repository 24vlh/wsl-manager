#!/usr/bin/env bash
set -euo pipefail
export PATH="/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin:${PATH:-}"

# =========================
# Git Commit Signing Setup
# =========================
#
# Supports:
#   - Interactive signing setup with no arguments
#   - SSH signing without questions
#   - Explicit GPG signing
#   - Explicit signing opt-out
#   - Read-only report and dry-run modes
#
# Scope:
#   - Global git config only
#   - No key generation, upload, or remote Git host verification
#

METHOD=""
METHOD_FROM_ARGS=false
SIGNING_KEY=""
GPG_KEY=""
DRY_RUN=false
REPORT=false
SIGNING_TX_ACTIVE=false
SIGNING_TX_SUCCESS=false
SIGNING_OLD_FORMAT=""
SIGNING_OLD_SIGNING_KEY=""
SIGNING_OLD_GPGSIGN=""
SIGNING_OLD_ALLOWED=""
SIGNING_OLD_ALLOWED_PRESENT=false

cleanup_signing_transaction() {
  local allowed_file="$HOME/.config/git/allowed_signers"
  if [ "$SIGNING_TX_ACTIVE" = true ] && [ "$SIGNING_TX_SUCCESS" != true ]; then
    git config --global --unset-all gpg.format >/dev/null 2>&1 || true
    git config --global --unset-all user.signingkey >/dev/null 2>&1 || true
    git config --global --unset-all commit.gpgsign >/dev/null 2>&1 || true
    git config --global --unset-all gpg.ssh.allowedSignersFile >/dev/null 2>&1 || true
    [ -z "$SIGNING_OLD_FORMAT" ] || git config --global gpg.format "$SIGNING_OLD_FORMAT"
    [ -z "$SIGNING_OLD_SIGNING_KEY" ] || git config --global user.signingkey "$SIGNING_OLD_SIGNING_KEY"
    [ -z "$SIGNING_OLD_GPGSIGN" ] || git config --global commit.gpgsign "$SIGNING_OLD_GPGSIGN"
    [ -z "$SIGNING_OLD_ALLOWED" ] || git config --global gpg.ssh.allowedSignersFile "$SIGNING_OLD_ALLOWED"
    if [ "$SIGNING_OLD_ALLOWED_PRESENT" != true ] && [ -f "$allowed_file" ]; then
      rm -f -- "$allowed_file"
    fi
  fi
}
trap cleanup_signing_transaction EXIT

log() { echo "[git-signing] $*"; }
warn() { echo "[git-signing][WARN] $*" >&2; }
die() { echo "[git-signing][ERR] $*" >&2; exit 1; }
need() { command -v "$1" >/dev/null 2>&1 || die "missing: $1"; }

usage() {
  cat <<EOF
Usage:
  ./git-signing-setup.sh [mode] [--dry-run|--report]

Modes:
  no arguments          Interactive setup.
  --ssh-default         Configure SSH signing with the current signing key or ~/.ssh/id_ed25519.
  --ssh-key=<path>      Configure SSH signing with an explicit private key path.
  --gpg-key=<id>        Configure GPG signing with an explicit key ID.
  --none                Explicitly disable global commit signing.

Read-only:
  --dry-run             Validate and print intended changes without mutating config/files.
  --report              Print current signing state without gating or mutating.
  --help, -h            Show this help.
EOF
}

set_method() {
  local method="$1"
  if [ -n "$METHOD" ]; then
    die "choose only one signing mode"
  fi
  METHOD="$method"
  METHOD_FROM_ARGS=true
}

expand_user_path() {
  local path="$1"
  case "$path" in
    \~) printf '%s\n' "$HOME" ;;
    \~/*) printf '%s/%s\n' "$HOME" "${path#\~/}" ;;
    *) printf '%s\n' "$path" ;;
  esac
}

reject_whitespace_or_control() {
  local label="$1"
  local value="$2"
  if printf '%s' "$value" | grep -qE '[[:cntrl:][:space:]]'; then
    die "$label must not contain whitespace or control characters: $value"
  fi
}

while [ $# -gt 0 ]; do
  case "$1" in
    --help|-h)
      usage
      exit 0
      ;;
    --report)
      REPORT=true
      ;;
    --dry-run)
      DRY_RUN=true
      ;;
    --ssh-default)
      set_method "ssh"
      SIGNING_KEY=""
      ;;
    --ssh-key=*)
      set_method "ssh"
      SIGNING_KEY="${1#*=}"
      ;;
    --gpg-key=*)
      set_method "gpg"
      GPG_KEY="${1#*=}"
      ;;
    --none)
      set_method "none"
      ;;
    *)
      die "Unknown argument: $1"
      ;;
  esac
  shift
done

# shellcheck source=scripts/git/git-lib.sh
source "$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)/git-lib.sh"
need git
[ "$(id -u)" -ne 0 ] || die "Run as the target WSL user, not root/sudo"
# Keep the key that Git signs with now. Otherwise take the usual name.
DEFAULT_SSH_KEY="$HOME/.ssh/id_ed25519"
if [[ $(git_get gpg.format) == ssh && -f $(git_get user.signingkey) ]]; then DEFAULT_SSH_KEY="$(git_get user.signingkey)"; fi
if [ "$METHOD" = 'ssh' ] && [ -z "$SIGNING_KEY" ]; then SIGNING_KEY="$DEFAULT_SSH_KEY"; fi

if $REPORT && { $DRY_RUN || [ -n "$METHOD" ]; }; then
  die "--report cannot be combined with signing modes or --dry-run"
fi

apply_git_config() {
  if $DRY_RUN; then
    printf 'git config --global'
    printf ' %q' "$@"
    printf '\n'
  else
    git config --global "$@"
  fi
}

unset_git_config() {
  local key="$1"
  if $DRY_RUN; then
    printf 'git config --global --unset-all %q || true\n' "$key"
  else
    git config --global --unset-all "$key" || [[ $? == 5 ]] || die "Cannot clear $key"
  fi
}

report_state() {
  local name email signing backend signing_key allowed signers_status
  name="$(git_get user.name)"
  email="$(git_get user.email)"
  signing="$(git_get commit.gpgsign)"
  backend="$(git_get gpg.format)"
  signing_key="$(git_get user.signingkey)"
  allowed="$(git_get gpg.ssh.allowedSignersFile)"
  signers_status="not-configured"
  if [ -n "$allowed" ]; then
    if [ -f "$allowed" ] && [ ! -L "$allowed" ]; then
      signers_status="present"
    elif [ -L "$allowed" ]; then
      signers_status="symlink"
    else
      signers_status="missing"
    fi
  fi

  cat <<EOF
[git-signing][REPORT] user.name=$name
[git-signing][REPORT] user.email=$email
[git-signing][REPORT] commit.gpgsign=$signing
[git-signing][REPORT] gpg.format=$backend
[git-signing][REPORT] gpg.program=$(git_get gpg.program)
[git-signing][REPORT] user.signingkey=$signing_key
[git-signing][REPORT] gpg.ssh.allowedSignersFile=$allowed
[git-signing][REPORT] allowed_signers.status=$signers_status
EOF
}

validate_ssh_key() {
  local key="$1" pub_file
  [ -n "$key" ] || die "SSH signing key path is required"
  [[ ! "$key" =~ [[:cntrl:]] ]] || die 'Invalid SSH signing key path.'
  key="$(expand_user_path "$key")"
  pub_file="$key.pub"

  case "$key" in
    *.pub) die "SSH signing requires the private key, not a .pub file: $key" ;;
  esac
  [ -f "$key" ] || die "SSH signing key not found: $key. Choose your key with --ssh-key=<path>"
  [ ! -L "$key" ] || die "SSH signing key must not be a symlink: $key"

  [[ ! -L "$pub_file" && $(stat -c %h "$key") == 1 ]] || die 'Refusing a linked SSH signing key or companion.'
  if [ -e "$pub_file" ]; then
    [ -f "$pub_file" ] || die "SSH signing public key companion is not a regular file: $pub_file"
    [ ! -L "$pub_file" ] || die "SSH signing public key must not be a symlink: $pub_file"
    [[ $(stat -c %h "$pub_file") == 1 ]] || die "Refusing a hard-linked public companion."
    signing_pair_matches "$key" ||
      die "The files do not belong together, or the passphrase is wrong: $key and $pub_file"
  else
    die "Missing public key. Create it with: ssh-keygen -y -f $key > $pub_file"
  fi

  readlink -f "$key"
}

public_key_line() {
  local private_key="$1"
  local public_key="$private_key.pub"

  awk 'NF >= 2 {print $1" "$2; exit}' "$public_key"
}

# preflight_allowed_signers has already checked an existing file.
configure_allowed_signers() {
  local private_key="$1"
  local allowed_dir="$HOME/.config/git"
  local allowed_file="$allowed_dir/allowed_signers"
  local email pubkey

  email="$(git_get user.email)"
  reject_whitespace_or_control "git user.email principal" "$email"
  pubkey="$(public_key_line "$private_key" || true)"
  [ -n "$pubkey" ] || die "No local public-key source is available for $private_key"

  if [ -f "$allowed_file" ]; then
    if $DRY_RUN; then
      printf 'chmod 600 %q\n' "$allowed_file"
    else
      chmod 600 "$allowed_file"
    fi
    apply_git_config gpg.ssh.allowedSignersFile "$allowed_file"
    log "allowed_signers already exists; preserving it"
    return
  fi

  if $DRY_RUN; then
    printf 'mkdir -p %q\n' "$allowed_dir"
    printf 'chmod 700 %q\n' "$allowed_dir"
    printf 'printf %%s\\\\n %q >%q\n' "$email $pubkey" "$allowed_file"
    printf 'chmod 600 %q\n' "$allowed_file"
  else
    mkdir -p "$allowed_dir"
    chmod 700 "$allowed_dir"
    printf '%s\n' "$email $pubkey" >"$allowed_file"
    chmod 600 "$allowed_file"
  fi
  apply_git_config gpg.ssh.allowedSignersFile "$allowed_file"
  log "Local SSH signature verification enabled"
}

preflight_allowed_signers() {
  local private_key="$1" allowed_file="$HOME/.config/git/allowed_signers" pubkey email
  email="$(git_get user.email)"
  pubkey="$(public_key_line "$private_key" || true)"
  [ -n "$pubkey" ] || die "No local public-key source is available for $private_key"
  if [ -e "$allowed_file" ] && [ ! -f "$allowed_file" ]; then die "allowed_signers exists but is not a regular file: $allowed_file"; fi
  [[ ! -f $allowed_file || $(stat -c %h "$allowed_file") == 1 ]] || die 'Refusing a hard-linked allowed_signers file.'
  [ ! -L "$allowed_file" ] || die "allowed_signers must not be a symlink: $allowed_file"
  if [ -f "$allowed_file" ] && ! awk -v principal="$email" -v key_type="${pubkey%% *}" -v key_data="${pubkey#* }" \
    '$1 == principal && $2 == key_type && $3 == key_data { found = 1 } END { exit(found ? 0 : 1) }' "$allowed_file"; then
    die "allowed_signers has other entries, but none for $email and this key. Add this line to $allowed_file: $email $pubkey"
  fi
}

configure_ssh_signing() {
  local key
  need ssh-keygen
  key="$(validate_ssh_key "$SIGNING_KEY")"

  [[ ! -L "$HOME/.ssh" && ! -L "$HOME/.config" && ! -L "$HOME/.config/git" ]] || die 'Refusing to modify linked SSH or Git configuration directories.'
  [ -n "$(git_get user.email)" ] || die 'Git has no email yet. Run git-config-defaults.sh first.'
  preflight_allowed_signers "$key"
  if ! $DRY_RUN; then
    SIGNING_OLD_FORMAT="$(git_get gpg.format)"
    SIGNING_OLD_SIGNING_KEY="$(git_get user.signingkey)"
    SIGNING_OLD_GPGSIGN="$(git_get commit.gpgsign)"
    SIGNING_OLD_ALLOWED="$(git_get gpg.ssh.allowedSignersFile)"
    [ -e "$HOME/.config/git/allowed_signers" ] && SIGNING_OLD_ALLOWED_PRESENT=true
    SIGNING_TX_ACTIVE=true
  fi

  if $DRY_RUN; then
    printf 'chmod 700 %q\n' "$HOME/.ssh"
    printf 'chmod 600 %q\n' "$key"
    if [ -f "$key.pub" ]; then
      printf 'chmod 644 %q\n' "$key.pub"
    fi
  else
    chmod 700 "$HOME/.ssh"
    chmod 600 "$key"
    [ ! -f "$key.pub" ] || chmod 644 "$key.pub"
  fi

  apply_git_config gpg.format ssh
  apply_git_config user.signingkey "$key"
  apply_git_config commit.gpgsign true
  configure_allowed_signers "$key"
  SIGNING_TX_SUCCESS=true
  log "SSH signing enabled with the selected key"
}

configure_gpg_signing() {
  need gpg
  [ -n "$GPG_KEY" ] || die "GPG key ID is required"
  reject_whitespace_or_control "GPG key ID" "$GPG_KEY"
  if ! $DRY_RUN; then
    gpg --list-secret-keys "$GPG_KEY" >/dev/null 2>&1 || die "GPG secret key not found: $GPG_KEY"
  fi
  apply_git_config gpg.program gpg
  unset_git_config gpg.format
  apply_git_config user.signingkey "$GPG_KEY"
  apply_git_config commit.gpgsign true
  log "GPG signing enabled with the selected key"
}

configure_none() {
  apply_git_config commit.gpgsign false
  unset_git_config user.signingkey
  unset_git_config gpg.format
  unset_git_config gpg.program
  unset_git_config gpg.ssh.allowedSignersFile
  log "Global Git commit signing explicitly disabled"
}

interactive_select_method() {
  echo
  log "Git commit signing configuration"
  echo
  cat <<'EOF'
Git supports commit signing via:

1) SSH (recommended)
   - Uses existing SSH keys
   - Simple, fast, WSL-friendly
   - Supported by GitHub, GitLab

2) GPG
   - Traditional PGP signing
   - Heavier setup, key management required
EOF

  read -rp "Choose signing method [ssh/gpg/none] (default: none): " METHOD
  METHOD="${METHOD:-none}"
  case "$METHOD" in
    none|ssh|gpg) ;;
    *) die "Invalid choice: $METHOD" ;;
  esac
}

interactive_select_ssh_key() {
  local default_key="$DEFAULT_SSH_KEY"
  if [ -f "$default_key" ]; then
    echo "Detected SSH key: $default_key"
    read -rp "Use this key for Git signing? [Y/n] " ans
    ans="${ans:-Y}"
    if [[ "$ans" =~ ^[Yy]$ ]]; then
      SIGNING_KEY="$default_key"
    fi
  fi

  if [ -z "${SIGNING_KEY:-}" ]; then
    read -rp "Enter path to SSH private key (no .pub): " SIGNING_KEY
  fi
}

interactive_select_gpg_key() {
  need gpg
  echo
  log "Available GPG keys:"
  echo
  gpg --list-secret-keys --keyid-format=long || die "No GPG keys found"
  echo
  read -rp "Enter GPG key ID to use for signing: " GPG_KEY
}

if $REPORT; then
  report_state
  exit 0
fi

if [ -z "$METHOD" ]; then
  if $DRY_RUN; then
    METHOD="ssh"
    METHOD_FROM_ARGS=true
    SIGNING_KEY="$DEFAULT_SSH_KEY"
  else
    interactive_select_method
  fi
fi

case "$METHOD" in
  none)
    if $METHOD_FROM_ARGS; then
      configure_none
    else
      log "No signing configured"
    fi
    ;;
  ssh)
    [ -n "$SIGNING_KEY" ] || interactive_select_ssh_key
    configure_ssh_signing
    ;;
  gpg)
    [ -n "$GPG_KEY" ] || interactive_select_gpg_key
    configure_gpg_signing
    ;;
  *)
    die "Invalid signing method: $METHOD"
    ;;
esac
