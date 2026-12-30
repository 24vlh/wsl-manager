#!/usr/bin/env bash
set -euo pipefail

# The setup scripts save the pnpm folders here. Other installations keep their own.
# shellcheck disable=SC1091
[ ! -r /etc/profile.d/pnpm.sh ] || . /etc/profile.d/pnpm.sh
export PATH="/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin:${PATH:-}" COREPACK_ENABLE_DOWNLOAD_PROMPT=0

MODE="verify"
PROJECT_DIR=""
BROWSERS="chromium"
SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
PROFILE_FILE="/etc/profile.d/wsl-test-tooling.sh"

log() { echo "[wsl-test-tooling] $*"; }
warn() { echo "[wsl-test-tooling][WARN] $*" >&2; }
die() { echo "[wsl-test-tooling][ERR] $*" >&2; exit 1; }
# shellcheck source=scripts/tooling/tooling-lib.sh
source "$SCRIPT_DIR/tooling-lib.sh"

usage() {
  cat <<EOF
Usage:
  ./wsl-test-tooling.sh [--verify|--status|--dry-run] [options]
  sudo ./wsl-test-tooling.sh --install [options]

Modes:
  --install                  Install or converge optional WSL test prerequisites.
  --verify                   Verify test tooling readiness; no mutation (default).
  --status                   Print resolved status; no mutation.
  --dry-run                  Print planned actions; no mutation, no root required.

Options:
  --project-dir=<path>       Project directory to inspect. Defaults to current
                             directory only when it contains package.json.
  --browsers=chromium|all    Playwright browser install scope. Default: chromium.

Scope:
  - WSL-level browser readiness only.
  - Project test frameworks stay project-owned through pnpm dev dependencies.
  - Android SDK stays owned by wsl-android-sdk.sh.
EOF
}

selected_mode=""
while [ "$#" -gt 0 ]; do
  case "$1" in
    --install|--verify|--status|--dry-run)
      [[ -z $selected_mode || $selected_mode == "$1" ]] || die 'Select a single operation.'
      selected_mode=$1 ;;
  esac
  case "$1" in
    --help|-h) usage; exit 0 ;;
    --install) MODE="install" ;;
    --verify) MODE="verify" ;;
    --status) MODE="status" ;;
    --dry-run) MODE="dry-run" ;;
    --project-dir=*) PROJECT_DIR="${1#*=}" ;;
    --project-dir)
      [ "$#" -ge 2 ] || die "--project-dir requires a path"
      PROJECT_DIR="$2"
      shift
      ;;
    --browsers=*) BROWSERS="${1#*=}" ;;
    --browsers)
      [ "$#" -ge 2 ] || die "--browsers requires chromium or all"
      BROWSERS="$2"
      shift
      ;;
    *)
      die "Unknown argument: $1"
      ;;
  esac
  shift
done

is_root() { [ "$(id -u)" -eq 0 ]; }

# The browser and the libraries that Playwright's own browsers need.
browser_packages() {
  case $SYSTEM in
    centos) echo chromium alsa-lib atk cups-libs dbus-glib gtk3 libXcomposite libXcursor \
      libXdamage libXext libXi libXrandr libxshmfence libXtst libdrm liberation-fonts \
      mesa-libGL nss nss-tools nss-softokn nss-softokn-freebl pango fontconfig ;;
    ubuntu) echo google-chrome-stable ;;&  # Chromium is only a snap here, and test tools cannot reach all of it.
    debian) echo chromium ;;&
    *) echo libasound2t64 libatk-bridge2.0-0t64 libcups2t64 libgtk-3-0t64 libxcomposite1 \
      libxcursor1 libxdamage1 libxext6 libxi6 libxrandr2 libxshmfence1 libxtst6 libdrm2 \
      libgbm1 libgl1 libnss3 libnss3-tools libpango-1.0-0 fonts-liberation fontconfig ;;
  esac
}

validate_args() {
  case "$BROWSERS" in
    chromium|all) ;;
    *) die "--browsers must be chromium or all: $BROWSERS" ;;
  esac
}

resolve_project_dir() {
  if [ -n "$PROJECT_DIR" ]; then
    [ -d "$PROJECT_DIR" ] || die "Project directory not found: $PROJECT_DIR"
    PROJECT_DIR="$(cd "$PROJECT_DIR" && pwd -P)"
    return 0
  fi

  if [ -f package.json ]; then
    PROJECT_DIR="$(pwd -P)"
  fi
}

resolve_chromium_cmd() {
  local cmd
  for cmd in google-chrome chromium chromium-browser; do
    if command -v "$cmd"; then return 0; fi
  done
  return 1
}

status_line() {
  local key="$1"
  local value="$2"
  printf '[wsl-test-tooling][STATUS] %-28s %s\n' "$key" "$value"
}

project_has_package_json() {
  [ -n "$PROJECT_DIR" ] && [ -f "$PROJECT_DIR/package.json" ]
}

project_playwright_packages() {
  project_has_package_json || return 1
  command -v node >/dev/null 2>&1 || return 1

  node -e '
const fs = require("fs");
const path = process.argv[1];
const pkg = JSON.parse(fs.readFileSync(path, "utf8"));
const fields = ["dependencies", "devDependencies", "optionalDependencies"];
const names = ["@playwright/test", "playwright", "playwright-core"];
const found = [];
for (const field of fields) {
  const deps = pkg[field] || {};
  for (const name of names) {
    if (Object.prototype.hasOwnProperty.call(deps, name) && !found.includes(name)) {
      found.push(name);
    }
  }
}
process.stdout.write(found.join(" "));
process.exit(found.length === 0 ? 1 : 0);
' "$PROJECT_DIR/package.json"
}

project_owner() {
  stat -c '%U' "$PROJECT_DIR"
}

run_project_command() {
  local owner home name
  local -a keep=()

  project_has_package_json || die "Project directory has no package.json: ${PROJECT_DIR:-none}"
  owner="$(project_owner)" || die "Cannot resolve project owner: $PROJECT_DIR"
  [ "$owner" != 'root' ] || die "Refusing to run a project command against a root-owned project: $PROJECT_DIR"
  id "$owner" >/dev/null 2>&1 || die "Refusing to run a project command; project owner is not a resolvable user: $owner"

  if is_root; then
    home=$(getent passwd "$owner" | cut -d: -f6)
    for name in LANG PNPM_HOME PNPM_STORE_DIR NPM_CONFIG_STORE_DIR COREPACK_ENABLE_DOWNLOAD_PROMPT; do
      [ -z "${!name:-}" ] || keep+=("$name=${!name}")
    done
    # The sudo of Ubuntu 26.04 can stop for good when another program reads the output, so root changes to the login itself.
    # Without --norc bash takes an input that is a socket for a login from another computer and reads the .bashrc of the person.
    # shellcheck disable=SC2016
    runuser -u "$owner" -- env -i "HOME=$home" "USER=$owner" "LOGNAME=$owner" "PATH=$PATH" "${keep[@]}" \
      bash --norc -c 'cd "$1" || exit 1; shift; exec "$@"' wsl-test-tooling "$PROJECT_DIR" "$@"
    return
  fi

  [ "$owner" = "$(id -un)" ] || die "Refusing to run a project command as $(id -un); project owner is $owner: $PROJECT_DIR"
  (cd "$PROJECT_DIR" && "$@")
}

print_playwright_install_command() {
  if [ "$BROWSERS" = "chromium" ]; then
    printf "%s\n" "pnpm exec playwright install chromium"
  else
    printf "%s\n" "pnpm exec playwright install"
  fi
}

nearest_existing_parent() {
  local path="$1"
  while [ ! -e "$path" ] && [ "$path" != "/" ]; do
    path="$(dirname "$path")"
  done
  printf "%s\n" "$path"
}

verify_pnpm_store() {
  local store_path
  local parent

  if ! store_path="$(pnpm store path 2>/dev/null | tail -n 1)"; then
    die "pnpm store path failed"
  fi

  [ -n "$store_path" ] || die "pnpm store path is empty"

  [[ $store_path != /mnt/* ]] || die "Keep the pnpm store on Linux, not on a Windows drive: $store_path"
  if [ -n "$PROJECT_DIR" ] && [[ $store_path == "$PROJECT_DIR"/* ]]; then
    die "Keep the pnpm store outside the project: $store_path"
  fi

  if [ -d "$store_path" ]; then
    [ -w "$store_path" ] || die "pnpm store is not writable: $store_path"
    log "pnpm store writable: $store_path"
    return 0
  fi

  parent="$(nearest_existing_parent "$store_path")"
  [ -d "$parent" ] || die "nearest pnpm store parent is not a directory: $parent"
  [ -w "$parent" ] || die "nearest pnpm store parent is not writable: $parent"
  warn "pnpm store does not exist yet, but nearest parent is writable: $store_path"
}

verify_base_readiness() {
  local cmd
  local chromium_cmd

  for cmd in node pnpm; do
    command -v "$cmd" >/dev/null 2>&1 || die "Missing $cmd. Install Node.js and pnpm first."
  done

  pnpm -v >/dev/null || die "pnpm is not usable non-interactively"
  verify_pnpm_store

  chromium_cmd="$(resolve_chromium_cmd)" || die "chromium browser missing"
  "$chromium_cmd" --version >/dev/null 2>&1 || die "chromium browser is not runnable: $chromium_cmd"
  log "chromium runnable: $chromium_cmd"

  if command -v sdkmanager >/dev/null 2>&1 && command -v adb >/dev/null 2>&1; then
    log "Android SDK tools detected; Android remains owned by wsl-android-sdk.sh"
  else
    warn "Android SDK tools not detected; install only when needed with wsl-android-sdk.sh"
  fi
}

install_system_prereqs() {
  local virtual_display=xvfb
  local -a packages

  is_root || die "Install mode requires root: sudo $0 --install"
  log "installing the test browser and its libraries"
  mapfile -t packages < <(browser_packages | tr ' ' '\n')
  if [[ $SYSTEM == centos ]]; then
    tooling_install epel-release
    virtual_display=xorg-x11-server-Xvfb
  fi
  if [[ $SYSTEM == ubuntu ]] && ! apt-cache show google-chrome-stable >/dev/null 2>&1; then
    # Google's own package also adds its update source.
    local chrome=/var/cache/apt/archives/google-chrome-stable_current_amd64.deb
    tooling_download "https://dl.google.com/linux/direct/${chrome##*/}" "$chrome"
    packages[0]=$chrome
  fi
  tooling_install "${packages[@]}"
  tooling_install "$virtual_display" || warn "optional package unavailable, continuing without it: $virtual_display"
}

configure_browser_profile() {
  local chromium_cmd
  chromium_cmd="$(resolve_chromium_cmd)" || die "chromium browser missing after install"

  [[ ! -L $PROFILE_FILE && ( ! -e $PROFILE_FILE || -f $PROFILE_FILE ) ]] || die "Unsafe browser profile $PROFILE_FILE"
  [[ $chromium_cmd == /* && -x $chromium_cmd ]] || die 'Expected a Chromium executable'
  (
    local tmp
    tmp=$(mktemp "$PROFILE_FILE.XXXXXX")
    trap 'rm -f -- "$tmp"' EXIT
    printf '# Managed by wsl-test-tooling\nexport CHROME_BIN=%q\n' "$chromium_cmd" > "$tmp"
    chmod 644 "$tmp"
    mv -fT -- "$tmp" "$PROFILE_FILE"
  )
  log "configured CHROME_BIN profile: $PROFILE_FILE"
}

print_project_recommendations() {
  [ -n "$PROJECT_DIR" ] || return 0

  if ! project_has_package_json; then
    warn "Project directory has no package.json: $PROJECT_DIR"
    return 0
  fi

  cat <<EOF
[wsl-test-tooling] Project has no Playwright dependency. Project-owned options:
  pnpm add -D @playwright/test playwright
  $(print_playwright_install_command)

Angular browser-mode unit tests:
  pnpm add -D @vitest/browser-playwright playwright

Angular E2E scaffolding:
  pnpm exec ng add playwright-ng-schematics
EOF
}

install_project_playwright_browsers() {
  local packages
  local -a install_args=()

  [ -n "$PROJECT_DIR" ] || return 0

  if ! project_has_package_json; then
    warn "Project directory has no package.json; skipping project Playwright install: $PROJECT_DIR"
    return 0
  fi

  if ! packages="$(project_playwright_packages)"; then
    print_project_recommendations
    return 0
  fi

  log "Project Playwright dependency detected: $packages"
  if [ "$BROWSERS" = "chromium" ]; then
    install_args=(chromium)
  fi

  log "running project-local Playwright browser install"
  run_project_command pnpm exec playwright install "${install_args[@]}"
}

verify_project_playwright() {
  local packages
  local output

  [ -n "$PROJECT_DIR" ] || return 0

  if ! project_has_package_json; then
    warn "Project directory has no package.json: $PROJECT_DIR"
    return 0
  fi

  if ! packages="$(project_playwright_packages)"; then
    print_project_recommendations
    return 0
  fi

  log "Project Playwright dependency detected: $packages"
  if ! output="$(run_project_command pnpm exec playwright --version 2>&1)"; then
    printf "%s\n" "$output" >&2
    die "project-local Playwright is not runnable"
  fi
  log "$output"
}

print_status() {
  local cmd
  local chromium_cmd
  local packages

  status_line "mode" "$MODE"
  status_line "project_dir" "${PROJECT_DIR:-none}"
  status_line "browsers" "$BROWSERS"
  status_line "profile" "$PROFILE_FILE $([ -f "$PROFILE_FILE" ] && printf present || printf missing)"

  for cmd in node corepack pnpm; do
    if command -v "$cmd" >/dev/null 2>&1; then
      status_line "cmd:${cmd}" "$(command -v "$cmd")"
    else
      status_line "cmd:${cmd}" "missing"
    fi
  done

  if chromium_cmd="$(resolve_chromium_cmd)"; then
    status_line "cmd:chromium" "$chromium_cmd"
  else
    status_line "cmd:chromium" "missing"
  fi

  if command -v sdkmanager >/dev/null 2>&1 && command -v adb >/dev/null 2>&1; then
    status_line "optional_android" "tools detected"
  else
    status_line "optional_android" "not installed; use wsl-android-sdk.sh when needed"
  fi

  if project_has_package_json; then
    if packages="$(project_playwright_packages)"; then
      status_line "project_playwright" "$packages"
    else
      status_line "project_playwright" "not declared"
    fi
  elif [ -n "$PROJECT_DIR" ]; then
    status_line "project_package_json" "missing"
  fi
}

dry_run() {
  local packages

  echo "mode: dry-run"
  echo "mutation: no"
  echo "requires_root_for_install: yes"
  echo "project_dir: ${PROJECT_DIR:-none}"
  echo "browsers: $BROWSERS"
  echo "profile: $PROFILE_FILE"
  echo "system_packages: $(browser_packages | tr '\n' ' ')and a virtual display"
  echo "android: not installed here; use wsl-android-sdk.sh when needed"

  if project_has_package_json; then
    if packages="$(project_playwright_packages)"; then
      echo "project_playwright: $packages"
      if [ "$BROWSERS" = "chromium" ]; then
        echo "project_command: pnpm exec playwright install chromium"
      else
        echo "project_command: pnpm exec playwright install"
      fi
    else
      echo "project_playwright: not declared"
      echo "project_recommendation: pnpm add -D @playwright/test playwright"
    fi
  elif [ -n "$PROJECT_DIR" ]; then
    echo "project_package_json: missing"
  fi
}

install_tooling() {
  install_system_prereqs
  configure_browser_profile
  verify_base_readiness
  install_project_playwright_browsers
  verify_project_playwright
  log "optional WSL test tooling install complete"
}

main() {
  validate_args
  tooling_system || exit 1
  resolve_project_dir

  case "$MODE" in
    dry-run)
      dry_run
      ;;
    status)
      print_status
      ;;
    verify)
      verify_base_readiness
      verify_project_playwright
      log "optional WSL test tooling verification complete"
      ;;
    install)
      install_tooling
      ;;
    *)
      die "Unknown mode: $MODE"
      ;;
  esac
}

main "$@"
