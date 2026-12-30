#!/usr/bin/env bash
set -euo pipefail
export PATH="/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin"
SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"

# wsl-android-sdk.sh - optional Android SDK installer for Linux in WSL.

MODE="install"
UPDATE_MODE=false

STATE_DIR="/var/lib/wsl-android-sdk"
PROFILE_FILE="/etc/profile.d/android-sdk.sh"

ANDROID_SDK_ROOT="/opt/android-sdk"
ANDROID_SDK_ROOT_SET=false
# The tested versions. To move to newer ones, change the values together.
# Google publishes the SHA-1 for this archive in repository2-1.xml.
ANDROID_COMPILE_SDK=36
ANDROID_BUILD_TOOLS=36.0.0
ANDROID_PACKAGE_POLICY="platform-tools,platforms;android-$ANDROID_COMPILE_SDK,build-tools;$ANDROID_BUILD_TOOLS"
ANDROID_CMDLINE_TOOLS_ZIP_URL=https://dl.google.com/android/repository/commandlinetools-linux-14742923_latest.zip
ANDROID_CMDLINE_TOOLS_ZIP_SHA256=04453066b540409d975c676d781da1477479dde3761310f1a7eb92a1dfb15af7
ANDROID_CMDLINE_TOOLS_SHA1=48833c34b761c10cb20bcd16582129395d121b27
ANDROID_LATEST_BACKUP=""
ANDROID_LATEST_EXISTED=false
ANDROID_LATEST_REPLACED=false
ANDROID_INSTALL_SUCCEEDED=false
ANDROID_ROLLBACK_DIR=""
ANDROID_TRANSACTION_READY=false
ANDROID_TRANSACTION_TMP=""
ANDROID_PROFILE_EXISTED=false
ANDROID_SDKMANAGER_EXISTED=false
ANDROID_ADB_EXISTED=false
ANDROID_STATE_TARGETS=()
ANDROID_COMPONENT_TARGETS=()
declare -A ANDROID_STATE_EXISTED=()
declare -A ANDROID_COMPONENT_EXISTED=()
ANDROID_VERIFY_STATE_REQUIRED=true

log() { echo "[wsl-android-sdk] $*"; }
warn() { echo "[wsl-android-sdk][WARN] $*" >&2; }
die() { echo "[wsl-android-sdk][ERR] $*" >&2; exit 1; }
# shellcheck source=scripts/tooling/tooling-lib.sh
source "$SCRIPT_DIR/tooling-lib.sh"

usage() {
  cat <<EOF
Usage:
  sudo ./wsl-android-sdk.sh --install [options]
  ./wsl-android-sdk.sh --verify | --status | --dry-run [options]

Modes:
  --install        Install or converge Android SDK (default)
  --verify         Verify installed Android SDK; no mutation
  --status         Print resolved config and component status
  --dry-run        Validate config and print planned actions; no mutation

Options:
  --update
  --sdk-root=/opt/android-sdk

Package set:
  platform-tools, platforms;android-$ANDROID_COMPILE_SDK, build-tools;$ANDROID_BUILD_TOOLS

Not installed by default:
  Android Studio, emulator, system images, NDK

ADB wrapper backend:
  ANDROID_ADB_BACKEND=auto|linux|windows
EOF
}

selected_mode=""
while [ $# -gt 0 ]; do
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
    --update) UPDATE_MODE=true ;;
    --sdk-root=*)
      ANDROID_SDK_ROOT="${1#*=}"
      ANDROID_SDK_ROOT_SET=true
      ;;
    *)
      echo "[wsl-android-sdk][ERR] Unknown argument: $1" >&2
      echo >&2
      usage >&2
      exit 1
      ;;
  esac
  shift
done

is_root() { [ "$(id -u)" -eq 0 ]; }

ensure_state_dir() {
  [ ! -L "$STATE_DIR" ] || die "Android state directory must not be a symlink: $STATE_DIR"
  [ ! -e "$STATE_DIR" ] || [ -d "$STATE_DIR" ] || die "Android state path is not a directory: $STATE_DIR"
  mkdir -p "$STATE_DIR"
  chmod 755 "$STATE_DIR"
}

state_has() {
  local marker="$1"
  [ -f "$STATE_DIR/$marker.done" ] && [ ! -L "$STATE_DIR/$marker.done" ] || return 1
  if [ "$marker" = 'android_sdk' ]; then
    [ "$(state_read android.sdk.package_policy || true)" = "$ANDROID_PACKAGE_POLICY" ] &&
      [ "$(state_read android.cmdline.url || true)" = "$ANDROID_CMDLINE_TOOLS_ZIP_URL" ] &&
      [ "$(state_read android.cmdline.sha256 || true)" = "$ANDROID_CMDLINE_TOOLS_ZIP_SHA256" ] &&
      [ "$(state_read android.cmdline.sha1 || true)" = "$ANDROID_CMDLINE_TOOLS_SHA1" ] || return 1
  fi
  return 0
}

state_read() {
  local key="$1"
  if [ -r "$STATE_DIR/$key" ] && [ ! -L "$STATE_DIR/$key" ]; then
    cat "$STATE_DIR/$key"
  fi
}

state_mark() {
  local target="$STATE_DIR/$1.done" tmp
  [ ! -L "$target" ] || die "Android state marker must not be a symlink: $target"
  [ ! -e "$target" ] || [ -f "$target" ] || die "Android state marker must be a regular file: $target"
  tmp="$(mktemp "$STATE_DIR/.$1.done.XXXXXX")"
  : >"$tmp"
  chmod 644 "$tmp"
  mv -f -- "$tmp" "$target"
}

state_note() {
  local target="$STATE_DIR/$1" tmp
  [ ! -L "$target" ] || die "Android state note must not be a symlink: $target"
  [ ! -e "$target" ] || [ -f "$target" ] || die "Android state note must be a regular file: $target"
  tmp="$(mktemp "$STATE_DIR/.$1.XXXXXX")"
  printf "%s\n" "$2" >"$tmp"
  chmod 644 "$tmp"
  mv -f -- "$tmp" "$target"
}

load_recorded_state() {
  local value

  if ! $ANDROID_SDK_ROOT_SET; then
    value="$(state_read android.sdk.root || true)"
    [ -z "$value" ] || ANDROID_SDK_ROOT="$value"
  fi
}

validate_sdk_config() {
  case "$ANDROID_SDK_ROOT" in
    /*) ;;
    *) die "Android SDK root must be an absolute Linux path: $ANDROID_SDK_ROOT" ;;
  esac

  [[ "$ANDROID_SDK_ROOT" =~ ^/[A-Za-z0-9._/-]+$ ]] || die "Android SDK root must not contain whitespace or shell metacharacters: $ANDROID_SDK_ROOT"
  case "$ANDROID_SDK_ROOT" in
    "/"|"/opt"|"/usr"|"/usr/local"|"/home"|"/var"|"/tmp"|"/mnt")
      die "Android SDK root is too broad: $ANDROID_SDK_ROOT"
      ;;
    */../*|*/..|*/./*|*/.)
      die "Android SDK root must not contain relative path segments: $ANDROID_SDK_ROOT"
      ;;
  esac

  local sdk_root_real="$ANDROID_SDK_ROOT"
  if command -v realpath >/dev/null 2>&1; then
    sdk_root_real="$(realpath -m "$ANDROID_SDK_ROOT")"
  fi

  case "$ANDROID_SDK_ROOT" in
    /mnt/*) die "Android SDK root must be Linux-native, not a Windows mount: $ANDROID_SDK_ROOT" ;;
  esac
  case "$sdk_root_real" in
    /mnt/*) die "Android SDK root resolves to a Windows mount: $sdk_root_real" ;;
  esac

  [[ $sdk_root_real == "$ANDROID_SDK_ROOT" ]] || die 'Use a canonical SDK path without linked parents or repeated separators.'
  [[ $ANDROID_SDK_ROOT =~ ^/[A-Za-z0-9._-]+/ ]] || die 'Choose a dedicated SDK directory below a top-level directory.'
  for component in cmdline-tools platform-tools platforms build-tools; do
    [[ ! -L "$ANDROID_SDK_ROOT/$component" ]] || die "Linked Android SDK component: $component"
  done
  [ ! -L "$ANDROID_SDK_ROOT" ] || die "Android SDK root must not be a symlink: $ANDROID_SDK_ROOT"
  [ ! -L "$STATE_DIR" ] || die "Android state directory must not be a symlink: $STATE_DIR"
  [ ! -L "$PROFILE_FILE" ] || die "Android environment profile must not be a symlink: $PROFILE_FILE"
}

sdkmanager_bin() {
  printf "%s\n" "$ANDROID_SDK_ROOT/cmdline-tools/latest/bin/sdkmanager"
}

sdk_complete() {
  [ -x "$(sdkmanager_bin)" ] \
    && [ -x "$ANDROID_SDK_ROOT/platform-tools/adb" ] \
    && [ -x "$ANDROID_SDK_ROOT/build-tools/$ANDROID_BUILD_TOOLS/aapt2" ] \
    && [ -d "$ANDROID_SDK_ROOT/platforms/android-$ANDROID_COMPILE_SDK" ]
}

sanity_checks() {
  tooling_system || exit 1
  [ "$MODE" != install ] || is_root || die "Run this with sudo: sudo bash $0 --install"
  load_recorded_state
  validate_sdk_config
}

dry_run() {
  load_recorded_state
  validate_sdk_config

  echo "mode: dry-run"
  echo "mutation: no"
  echo "requires_root: no"
  echo "sdk_root: $ANDROID_SDK_ROOT"
  echo "compile_sdk: $ANDROID_COMPILE_SDK"
  echo "build_tools: $ANDROID_BUILD_TOOLS"
  echo "package_policy: $ANDROID_PACKAGE_POLICY"
  echo "cmdline_tools_url: $ANDROID_CMDLINE_TOOLS_ZIP_URL"
  echo "cmdline_tools_sha256: $ANDROID_CMDLINE_TOOLS_ZIP_SHA256"
  echo "cmdline_tools_sha1: $ANDROID_CMDLINE_TOOLS_SHA1"
  echo "profile: $PROFILE_FILE"
  echo "state_dir: $STATE_DIR"
  echo "system_packages: curl ca-certificates unzip zip and the Java 21 development kit"
  echo "sdk_packages: $ANDROID_PACKAGE_POLICY"
  echo "sdkmanager_link: /usr/local/bin/sdkmanager -> $(sdkmanager_bin)"
  echo "adb_wrapper: /usr/local/bin/adb"
  echo "adb_backend_env: ANDROID_ADB_BACKEND=auto|linux|windows"
  echo "not_installed_by_default: Android Studio, emulator, system images, NDK"
  echo "install_only_mutations: system packages, SDK download, license acceptance, sdkmanager packages, profile/state/link writes"
}

install_system_deps() {
  log "installing Android SDK host dependencies"
  local java=openjdk-21-jdk-headless
  [[ $SYSTEM != centos ]] || java='java-21-openjdk-devel'
  tooling_install curl ca-certificates unzip zip "$java"
}

configure_env_profile() {
  mkdir -p /etc/profile.d
  local profile_tmp
  profile_tmp="$(mktemp /etc/profile.d/.android-sdk.XXXXXX)"
  cat >"$profile_tmp" <<EOF
# Managed by wsl-android-sdk
export ANDROID_SDK_ROOT=$ANDROID_SDK_ROOT
export ANDROID_HOME=$ANDROID_SDK_ROOT
export PATH=$ANDROID_SDK_ROOT/cmdline-tools/latest/bin:\$PATH
EOF
  chmod 644 "$profile_tmp"
  if ! mv -f -- "$profile_tmp" "$PROFILE_FILE"; then
    rm -f -- "$profile_tmp"
    die "Unable to publish Android environment profile: $PROFILE_FILE"
  fi

  export ANDROID_SDK_ROOT="$ANDROID_SDK_ROOT"
  export ANDROID_HOME="$ANDROID_SDK_ROOT"
  export PATH="$ANDROID_SDK_ROOT/cmdline-tools/latest/bin:$PATH"
}

snapshot_rollback_target() {
  local target="$1" backup="$2" kind="$3"
  if [ -L "$target" ]; then
    [ "$kind" = 'symlink' ] || die "Refusing to replace symlinked managed target: $target"
    mkdir -p "$(dirname "$backup")"
    cp -a -- "$target" "$backup" || die "Unable to preserve $target"
    return 0
  fi
  if [ -e "$target" ]; then
    if [ "$kind" = 'directory' ] && [ ! -d "$target" ]; then
      die "Managed SDK target is not a directory: $target"
    fi
    if [ "$kind" = 'file' ] && [ ! -f "$target" ]; then
      die "Managed target is not a regular file: $target"
    fi
    mkdir -p "$(dirname "$backup")"
    cp -a -- "$target" "$backup" || die "Unable to preserve $target"
    return 0
  fi
  return 1
}

begin_android_transaction() {
  local target backup rel state_file
  mkdir -p "$ANDROID_SDK_ROOT" "$STATE_DIR" /usr/local/bin /etc/profile.d
  [ ! -L "$ANDROID_SDK_ROOT" ] || die "Android SDK root must not be a symlink: $ANDROID_SDK_ROOT"
  ANDROID_ROLLBACK_DIR="$(mktemp -d "$ANDROID_SDK_ROOT/.rollback.XXXXXX")"

  target="$PROFILE_FILE"
  if [ -e "$target" ] || [ -L "$target" ]; then
    [ ! -L "$target" ] || die "Refusing to replace symlinked Android environment profile: $target"
    grep -Fqx '# Managed by wsl-android-sdk' "$target" || die "Refusing to replace unmanaged environment profile: $target"
  fi
  if snapshot_rollback_target "$target" "$ANDROID_ROLLBACK_DIR/profile" file; then
    ANDROID_PROFILE_EXISTED=true
  fi

  target=/usr/local/bin/sdkmanager
  if [ -e "$target" ] || [ -L "$target" ]; then
    [ -L "$target" ] || die "Refusing to replace unmanaged /usr/local/bin/sdkmanager"
    [ "$(readlink -f "$target")" = "$(sdkmanager_bin)" ] || die "Refusing to replace an unexpected sdkmanager link: $target"
    snapshot_rollback_target "$target" "$ANDROID_ROLLBACK_DIR/sdkmanager" symlink || true
    ANDROID_SDKMANAGER_EXISTED=true
  fi

  target=/usr/local/bin/adb
  case "$(adb_launcher_status "$target")" in
    missing) ;;
    current)
      snapshot_rollback_target "$target" "$ANDROID_ROLLBACK_DIR/adb" file || die "Unable to preserve $target"
      ANDROID_ADB_EXISTED=true
      ;;
    *) die "Refusing to replace unmanaged /usr/local/bin/adb" ;;
  esac

  ANDROID_COMPONENT_TARGETS=(
    platform-tools
    "platforms/android-$ANDROID_COMPILE_SDK"
    "build-tools/$ANDROID_BUILD_TOOLS"
  )
  for rel in "${ANDROID_COMPONENT_TARGETS[@]}"; do
    target="$ANDROID_SDK_ROOT/$rel"
    backup="$ANDROID_ROLLBACK_DIR/sdk/$rel"
    if snapshot_rollback_target "$target" "$backup" directory; then
      ANDROID_COMPONENT_EXISTED["$rel"]=true
    else
      ANDROID_COMPONENT_EXISTED["$rel"]=false
    fi
  done

  ANDROID_STATE_TARGETS=(android_sdk.done android.sdk.enabled android.sdk.root android.sdk.compile android.sdk.build_tools android.sdk.package_policy android.cmdline.url android.cmdline.sha256 android.cmdline.sha1)
  for state_file in "${ANDROID_STATE_TARGETS[@]}"; do
    target="$STATE_DIR/$state_file"
    backup="$ANDROID_ROLLBACK_DIR/state/$state_file"
    if snapshot_rollback_target "$target" "$backup" file; then
      ANDROID_STATE_EXISTED["$state_file"]=true
    else
      ANDROID_STATE_EXISTED["$state_file"]=false
    fi
  done
  ANDROID_TRANSACTION_READY=true
}

remove_rollback_target() {
  local target="$1"
  if [ -L "$target" ]; then
    rm -f -- "$target"
  elif [ -e "$target" ]; then
    rm -rf -- "$target"
  fi
}

restore_android_transaction() {
  local rel target backup state_file
  for rel in "${ANDROID_COMPONENT_TARGETS[@]}"; do
    target="$ANDROID_SDK_ROOT/$rel"
    remove_rollback_target "$target"
    if [ "${ANDROID_COMPONENT_EXISTED[$rel]:-false}" = true ]; then
      backup="$ANDROID_ROLLBACK_DIR/sdk/$rel"
      [ -e "$backup" ] && mv -f -- "$backup" "$target"
    fi
  done

  remove_rollback_target "$PROFILE_FILE"
  if $ANDROID_PROFILE_EXISTED && [ -e "$ANDROID_ROLLBACK_DIR/profile" ]; then mv -f -- "$ANDROID_ROLLBACK_DIR/profile" "$PROFILE_FILE"; fi
  remove_rollback_target /usr/local/bin/sdkmanager
  if $ANDROID_SDKMANAGER_EXISTED && [ -e "$ANDROID_ROLLBACK_DIR/sdkmanager" ]; then mv -f -- "$ANDROID_ROLLBACK_DIR/sdkmanager" /usr/local/bin/sdkmanager; fi
  remove_rollback_target /usr/local/bin/adb
  if $ANDROID_ADB_EXISTED && [ -e "$ANDROID_ROLLBACK_DIR/adb" ]; then mv -f -- "$ANDROID_ROLLBACK_DIR/adb" /usr/local/bin/adb; fi

  for state_file in "${ANDROID_STATE_TARGETS[@]}"; do
    target="$STATE_DIR/$state_file"
    rm -f -- "$target"
    if [ "${ANDROID_STATE_EXISTED[$state_file]:-false}" = true ]; then
      backup="$ANDROID_ROLLBACK_DIR/state/$state_file"
      [ -e "$backup" ] && mv -f -- "$backup" "$target"
    fi
  done
}

download_cmdline_tools() {
  log "installing Android cmdline-tools into $ANDROID_SDK_ROOT"
  local tmpdir stage_dir latest_dir backup_dir actual_sha1 actual_sha256
  tmpdir="$(mktemp -d)"
  mkdir -p "$ANDROID_SDK_ROOT/cmdline-tools"
  stage_dir="$(mktemp -d "$ANDROID_SDK_ROOT/cmdline-tools/.latest.stage.XXXXXX")"
  latest_dir="$ANDROID_SDK_ROOT/cmdline-tools/latest"
  backup_dir="$ANDROID_SDK_ROOT/cmdline-tools/.managed-backup.$$.latest"
  if [ -L "$latest_dir" ]; then
    rm -rf -- "$tmpdir" "$stage_dir"
    die "Refusing to replace symlinked Android cmdline-tools/latest"
  fi
  if [ -e "$latest_dir" ] && { [ ! -d "$latest_dir" ] || [ ! -x "$latest_dir/bin/sdkmanager" ]; }; then
    rm -rf -- "$tmpdir" "$stage_dir"
    die "Refusing to replace an unmanaged Android cmdline-tools/latest directory"
  fi
  if [ -d "$latest_dir" ] && ! grep -Fqx 'Managed by wsl-android-sdk' "$latest_dir/.wsl-managed-android-cmdline-tools" 2>/dev/null; then
    rm -rf -- "$tmpdir" "$stage_dir"
    die "Refusing to replace an Android cmdline-tools/latest directory without its managed marker"
  fi
  if ! (
    cd "$tmpdir" || exit 1
    tooling_download "$ANDROID_CMDLINE_TOOLS_ZIP_URL" commandlinetools.zip || exit 1
    actual_sha256="$(sha256sum commandlinetools.zip | awk '{print $1}')"
    [ "$actual_sha256" = "$ANDROID_CMDLINE_TOOLS_ZIP_SHA256" ] || die "Android cmdline-tools SHA-256 mismatch: expected $ANDROID_CMDLINE_TOOLS_ZIP_SHA256, got $actual_sha256"
    actual_sha1="$(sha1sum commandlinetools.zip | awk '{print $1}')"
    [ "$actual_sha1" = "$ANDROID_CMDLINE_TOOLS_SHA1" ] || die "Android cmdline-tools checksum mismatch: expected $ANDROID_CMDLINE_TOOLS_SHA1, got $actual_sha1"
    unzip -q commandlinetools.zip || exit 1
    [ -d cmdline-tools ] || die "Android cmdline-tools archive structure changed (missing cmdline-tools dir)"
    [ -x cmdline-tools/bin/sdkmanager ] || die "Android cmdline-tools archive is missing sdkmanager"
    mv cmdline-tools "$stage_dir/installed"
  ); then
    rm -rf "$tmpdir"
    rm -rf "$stage_dir"
    die "Android cmdline-tools install failed"
  fi
  rm -rf "$tmpdir"
  if [ -e "$latest_dir" ]; then
    [ ! -e "$backup_dir" ] || die "Managed Android rollback directory already exists: $backup_dir"
    mv "$latest_dir" "$backup_dir"
    ANDROID_LATEST_EXISTED=true
  else
    ANDROID_LATEST_EXISTED=false
  fi
  if ! mv "$stage_dir/installed" "$latest_dir"; then
    [ ! -e "$backup_dir" ] || mv "$backup_dir" "$latest_dir"
    rm -rf "$stage_dir"
    die "Android cmdline-tools replacement failed; previous latest was restored when possible"
  fi
  ANDROID_LATEST_REPLACED=true
  ANDROID_LATEST_BACKUP="$backup_dir"
  if ! printf '%s\n' 'Managed by wsl-android-sdk' >"$latest_dir/.wsl-managed-android-cmdline-tools"; then
    die "Unable to write the Android cmdline-tools managed marker"
  fi
  rmdir "$stage_dir" 2>/dev/null || true
}

render_adb_wrapper() {
  cat <<EOF
#!/usr/bin/env bash
# Managed by wsl-android-sdk
set -e

LOCAL_ADB="$ANDROID_SDK_ROOT/platform-tools/adb"

is_wsl() {
  grep -qi microsoft /proc/sys/kernel/osrelease 2>/dev/null
}

find_windows_adb() {
  if [ -n "\${WSL_WINDOWS_ADB_EXE:-}" ] && [ -x "\${WSL_WINDOWS_ADB_EXE}" ]; then
    printf "%s\n" "\${WSL_WINDOWS_ADB_EXE}"
    return 0
  fi

  windows_local_appdata="\$(cmd.exe /d /c echo %LOCALAPPDATA% 2>/dev/null | tr -d '\r' || true)"
  if [ -n "\$windows_local_appdata" ] && command -v wslpath >/dev/null 2>&1; then
    for candidate in \
      "\$(wslpath -u "\$windows_local_appdata\\Android\\Sdk\\platform-tools\\adb.exe" 2>/dev/null || true)" \
      "\$(wslpath -u "\$windows_local_appdata\\Android\\sdk\\platform-tools\\adb.exe" 2>/dev/null || true)"
    do
      [ -x "\$candidate" ] || continue
      printf "%s\n" "\$candidate"
      return 0
    done
  fi

  return 1
}

select_adb() {
  case "\${ANDROID_ADB_BACKEND:-auto}" in
    linux)
      printf "%s\n" "\$LOCAL_ADB"
      return 0
      ;;
    windows)
      if is_wsl && windows_adb="\$(find_windows_adb)"; then
        printf "%s\n" "\$windows_adb"
        return 0
      fi
      echo "ANDROID_ADB_BACKEND=windows was requested, but no usable Windows adb.exe was found." >&2
      echo "Set WSL_WINDOWS_ADB_EXE to an executable adb.exe path or install Windows platform-tools." >&2
      return 1
      ;;
    auto)
      if is_wsl && windows_adb="\$(find_windows_adb)"; then
        printf "%s\n" "\$windows_adb"
        return 0
      fi
      printf "%s\n" "\$LOCAL_ADB"
      return 0
      ;;
    *)
      echo "Unsupported ANDROID_ADB_BACKEND: \${ANDROID_ADB_BACKEND}" >&2
      echo "Expected: auto, linux, or windows" >&2
      exit 64
      ;;
  esac
}

ADB_BIN="\$(select_adb)"
exec "\$ADB_BIN" "\$@"
EOF
}

adb_launcher_status() {
  local target=$1
  if [[ ! -e $target && ! -L $target ]]; then
    echo missing
  elif [[ ! -f $target || ! -s $target || -L $target || $(stat -c '%u:%a:%h' -- "$target") != 0:755:1 ]]; then
    echo unmanaged
  elif cmp -s -- "$target" <(render_adb_wrapper); then
    echo current
  else
    echo unmanaged
  fi
}

install_adb_wrapper() {
  local wrapper_tmp
  wrapper_tmp="$(mktemp /usr/local/bin/.adb.XXXXXX)"
  if ! render_adb_wrapper >"$wrapper_tmp"; then
    rm -f -- "$wrapper_tmp"
    die "Unable to stage /usr/local/bin/adb"
  fi
  chmod 755 "$wrapper_tmp"
  if ! mv -Tf -- "$wrapper_tmp" /usr/local/bin/adb; then
    rm -f -- "$wrapper_tmp"
    die "Unable to publish /usr/local/bin/adb"
  fi
}

configure_tool_links() {
  if [ -x "$(sdkmanager_bin)" ]; then
    local link_tmp
    link_tmp="$(mktemp /usr/local/bin/.sdkmanager.XXXXXX)"
    rm -f "$link_tmp"
    if ! ln -s "$(sdkmanager_bin)" "$link_tmp"; then
      rm -f -- "$link_tmp"
      die "Unable to stage /usr/local/bin/sdkmanager"
    fi
    if ! mv -Tf -- "$link_tmp" /usr/local/bin/sdkmanager; then
      rm -f -- "$link_tmp"
      die "Unable to publish /usr/local/bin/sdkmanager"
    fi
  fi
  if [ -x "$ANDROID_SDK_ROOT/platform-tools/adb" ]; then
    install_adb_wrapper
  fi
}

accept_licenses() {
  local sdkmanager
  sdkmanager="$(sdkmanager_bin)"
  [ -x "$sdkmanager" ] || die "sdkmanager unavailable: $sdkmanager"

  log "accepting Android SDK licenses"
  set +e
  set +o pipefail
  yes | "$sdkmanager" --sdk_root="$ANDROID_SDK_ROOT" --licenses >/dev/null 2>&1
  local license_rc="${PIPESTATUS[1]}"
  set -o pipefail
  set -e
  [ "$license_rc" -eq 0 ] || die "Android SDK license acceptance failed (sdkmanager exit $license_rc)"
}

install_sdk_packages() {
  local sdkmanager try
  local -a sdk_packages=()
  sdkmanager="$(sdkmanager_bin)"
  [ -x "$sdkmanager" ] || die "sdkmanager unavailable: $sdkmanager"

  IFS=',' read -r -a sdk_packages <<< "$ANDROID_PACKAGE_POLICY"
  log "installing Android SDK packages: $ANDROID_PACKAGE_POLICY"
  # The program of Google can end without an error code when a download broke off, so what counts is that the parts are there. It fetches only what is missing.
  for try in 1 2 3; do
    "$sdkmanager" --sdk_root="$ANDROID_SDK_ROOT" "${sdk_packages[@]}" || true
    ! sdk_complete || return 0
    [ "$try" = 3 ] || tooling_online || die "There is no internet connection. Check it, then run this again. What has arrived stays"
    [ "$try" = 3 ] || { warn "a part of the Android SDK did not arrive. Trying again"; sleep "${ANDROID_RETRY_SECONDS:-5}"; }
  done
  die "failed to download the Android SDK from dl.google.com in three tries. What has arrived stays. Run this again when the connection works"
}

mark_installed() {
  ensure_state_dir
  state_mark android_sdk
  state_note android.sdk.enabled "true"
  state_note android.sdk.root "$ANDROID_SDK_ROOT"
  state_note android.sdk.compile "$ANDROID_COMPILE_SDK"
  state_note android.sdk.build_tools "$ANDROID_BUILD_TOOLS"
  state_note android.sdk.package_policy "$ANDROID_PACKAGE_POLICY"
  state_note android.cmdline.url "$ANDROID_CMDLINE_TOOLS_ZIP_URL"
  state_note android.cmdline.sha256 "$ANDROID_CMDLINE_TOOLS_ZIP_SHA256"
  state_note android.cmdline.sha1 "$ANDROID_CMDLINE_TOOLS_SHA1"
}

verify_sdk() {
  local failures=0

  log "verifying Android SDK"

  for cmd in java keytool curl unzip zip; do
    if ! command -v "$cmd" >/dev/null 2>&1; then
      warn "required dependency missing: $cmd"
      failures=$((failures + 1))
    fi
  done

  if [ ! -x "$(sdkmanager_bin)" ]; then
    warn "sdkmanager missing: $(sdkmanager_bin)"
    failures=$((failures + 1))
  elif ! "$(sdkmanager_bin)" --version >/dev/null 2>&1; then
    warn "sdkmanager is present but not runnable"
    failures=$((failures + 1))
  fi

  if [ ! -x "$ANDROID_SDK_ROOT/platform-tools/adb" ]; then
    warn "adb missing: $ANDROID_SDK_ROOT/platform-tools/adb"
    failures=$((failures + 1))
  fi

  if [ ! -x "$ANDROID_SDK_ROOT/build-tools/$ANDROID_BUILD_TOOLS/aapt2" ]; then
    warn "aapt2 missing: $ANDROID_SDK_ROOT/build-tools/$ANDROID_BUILD_TOOLS/aapt2"
    failures=$((failures + 1))
  fi

  if [ ! -d "$ANDROID_SDK_ROOT/platforms/android-$ANDROID_COMPILE_SDK" ]; then
    warn "Android platform missing: $ANDROID_SDK_ROOT/platforms/android-$ANDROID_COMPILE_SDK"
    failures=$((failures + 1))
  fi

  if [ ! -f "$PROFILE_FILE" ]; then
    warn "environment profile missing: $PROFILE_FILE"
    failures=$((failures + 1))
  fi

  if ! command -v sdkmanager >/dev/null 2>&1; then
    warn "sdkmanager not discoverable on PATH"
    failures=$((failures + 1))
  fi

  if ! command -v adb >/dev/null 2>&1; then
    warn "adb not discoverable on PATH"
    failures=$((failures + 1))
  fi

  case "$(adb_launcher_status /usr/local/bin/adb)" in
    current) ;;
    *) die "Missing or unmanaged /usr/local/bin/adb" ;;
  esac

  if [ "${ANDROID_ADB_BACKEND:-auto}" = 'windows' ] && ! ANDROID_ADB_BACKEND=windows adb version >/dev/null 2>&1; then
    warn "ANDROID_ADB_BACKEND=windows was requested, but the Windows adb.exe backend is not usable"
    failures=$((failures + 1))
  fi

  if $ANDROID_VERIFY_STATE_REQUIRED && ! state_has android_sdk; then
    warn "Android SDK state marker missing"
    failures=$((failures + 1))
  fi

  if [ "$failures" -ne 0 ]; then
    die "Android SDK verification failed ($failures issue(s))"
  fi

  log "verify complete"
}

print_status() {
  local complete="no"
  if sdk_complete; then
    complete="yes"
  fi

  echo "mode: $MODE"
  echo "sdk_root: $ANDROID_SDK_ROOT"
  echo "compile_sdk: $ANDROID_COMPILE_SDK"
  echo "build_tools: $ANDROID_BUILD_TOOLS"
  echo "package_policy: $ANDROID_PACKAGE_POLICY"
  echo "cmdline_tools_url: $ANDROID_CMDLINE_TOOLS_ZIP_URL"
  echo "cmdline_tools_sha1: $ANDROID_CMDLINE_TOOLS_SHA1"
  echo "profile: $PROFILE_FILE"
  echo "state_dir: $STATE_DIR"
  echo "state_present: $(state_has android_sdk && echo yes || echo no)"
  echo "adb_launcher: $(adb_launcher_status /usr/local/bin/adb)"
  echo "complete: $complete"
}

install_android_sdk() {
  begin_android_operation
  begin_android_transaction
  install_system_deps
  configure_env_profile
  mkdir -p "$ANDROID_SDK_ROOT/cmdline-tools"
  chmod 755 "$ANDROID_SDK_ROOT"

  local need_cmdline_tools=false
  if [ ! -x "$(sdkmanager_bin)" ] || $UPDATE_MODE; then
    need_cmdline_tools=true
  fi

  if $need_cmdline_tools; then
    download_cmdline_tools
  fi

  configure_tool_links
  accept_licenses
  install_sdk_packages
  configure_tool_links
  chmod -R a+rX "$ANDROID_SDK_ROOT"

  sdk_complete || die "Android SDK component verification failed after install"
  # Verify all components before publishing the state marker. The transaction
  # restores the previous marker if a later write or cleanup fails.
  ANDROID_VERIFY_STATE_REQUIRED=false
  verify_sdk
  ANDROID_VERIFY_STATE_REQUIRED=true
  mark_installed
  verify_sdk
  ANDROID_INSTALL_SUCCEEDED=true
  finish_android_operation
}

begin_android_operation() {
  ANDROID_INSTALL_SUCCEEDED=false
  ANDROID_TRANSACTION_READY=false
  ANDROID_ROLLBACK_DIR=""
  ANDROID_TRANSACTION_TMP="$(mktemp -d)"
  trap android_transaction_cleanup EXIT
  trap 'exit 130' INT TERM
}

android_transaction_cleanup() {
  if ! $ANDROID_INSTALL_SUCCEEDED; then
    if $ANDROID_TRANSACTION_READY; then
      restore_android_transaction
    fi
    if $ANDROID_LATEST_REPLACED; then
      rm -rf -- "$ANDROID_SDK_ROOT/cmdline-tools/latest"
      if $ANDROID_LATEST_EXISTED && [ -e "$ANDROID_LATEST_BACKUP" ]; then
        mv -- "$ANDROID_LATEST_BACKUP" "$ANDROID_SDK_ROOT/cmdline-tools/latest"
      fi
    fi
  else
    if [ -n "$ANDROID_LATEST_BACKUP" ] && [ -e "$ANDROID_LATEST_BACKUP" ]; then
      rm -rf -- "$ANDROID_LATEST_BACKUP"
    fi
  fi
  [ -z "$ANDROID_ROLLBACK_DIR" ] || rm -rf -- "$ANDROID_ROLLBACK_DIR"
  [ -z "$ANDROID_TRANSACTION_TMP" ] || rm -rf -- "$ANDROID_TRANSACTION_TMP"
}

finish_android_operation() {
  trap - EXIT INT TERM
  android_transaction_cleanup
}

refresh_android_state() {
  begin_android_operation
  begin_android_transaction
  configure_env_profile
  configure_tool_links
  verify_sdk
  ANDROID_INSTALL_SUCCEEDED=true
  finish_android_operation
}

if $UPDATE_MODE && [[ $MODE == verify || $MODE == status ]]; then die 'Cannot update during read-only checks.'; fi

case "$MODE" in
  dry-run)
    dry_run
    ;;
  install)
    sanity_checks
    if state_has android_sdk && ! $UPDATE_MODE && sdk_complete; then
      log "Android SDK already installed; refreshing environment links"
      refresh_android_state
      exit 0
    fi
    install_android_sdk
    ;;
  verify)
    sanity_checks
    verify_sdk
    ;;
  status)
    sanity_checks
    print_status
    ;;
  *)
    die "unsupported mode: $MODE"
    ;;
esac
