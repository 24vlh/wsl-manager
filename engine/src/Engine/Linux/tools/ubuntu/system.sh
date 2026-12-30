#!/usr/bin/env bash
# What is different about Ubuntu 26.04 LTS. Loaded by bootstrap-wsl.sh, not run by itself.
# shellcheck disable=SC2034 # bootstrap-wsl.sh uses these names
SYSTEM_NAME='Ubuntu 26.04 LTS'
SYSTEM_ID=ubuntu:26.04
ADMIN_GROUP=sudo
MASKED_UNITS=()
BROWSER_COMMAND=google-chrome # Chromium is only a snap here, and test tools cannot reach all of it.

BASE_PACKAGES=(sudo passwd curl ca-certificates)
CORE_PACKAGES=(
  nano g++ make ripgrep jq fd-find bat yq openssh-client expect openssl gnupg
  util-linux e2fsprogs psmisc perl python3 python3-pip python3-venv unzip zip tar xz-utils
  rsync shellcheck ncdu git nodejs powershell
  google-chrome-stable fonts-liberation
)
FULL_PACKAGES=(podman bubblewrap socat libcairo2 gh)
declare -A TOOL_PACKAGES=([git]=git [node]=nodejs [python]='python3 python3-pip python3-venv' [podman]=podman [build]='g++ make'
  [terminal]='ripgrep jq fd-find bat yq shellcheck ncdu rsync zip unzip nano expect psmisc' [powershell]=powershell
  [browser]='google-chrome-stable fonts-liberation' [gh]=gh [sandbox]='bubblewrap socat' [claude]=claude-code [cairo]=libcairo2)
declare -A TOOL_OPTIONS=([python]=--no-install-recommends) # pip would bring a compiler along.

export DEBIAN_FRONTEND=noninteractive
# The sources and keys of apt. A look works with copies.
apt_sources=/etc/apt/sources.list.d apt_keys=/etc/apt/keyrings apt_lists=/var/lib/apt/lists apt_look=()
index_current=false

missing_packages() {
  local name
  for name; do
    [[ $(dpkg-query -W -f '${Status}' "$name" 2>/dev/null) == 'install ok installed' ]] || printf '%s\n' "$name"
  done
}

# A setting that you changed stays, without a question in the middle of an update.
keep_settings=(--force-confdef --force-confold)
finish_interrupted() { run dpkg "${keep_settings[@]}" --configure -a; }
apt() {
  local options=("${keep_settings[@]/#/-oDpkg::Options::=}")
  # shellcheck disable=SC2154 # bootstrap-wsl.sh sets events
  ! $events || [[ $1 == update ]] || options+=(-o APT::Status-Fd=1)
  run apt-get -y "${options[@]}" "$@"
}

install_packages() {
  finish_interrupted
  if ! $index_current; then apt update; index_current=true; fi
  # shellcheck disable=SC2154 # bootstrap-wsl.sh sets install_options
  apt install "${install_options[@]}" "$@"
}

update_packages() {
  finish_interrupted
  # Without this option, apt reports success when it could not read a package list. The updates would be missed.
  apt update -o APT::Update::Error-Mode=any
  index_current=true
  apt upgrade --with-new-pkgs
}

# add_source <name> <address> <suite> <key address or file>. An update also renews the signing key.
add_source() {
  local file source=$apt_sources/$1.sources key=$apt_keys/$1.asc
  # A source that you added yourself stays. The same address with two keys would stop apt.
  for file in "$apt_sources"/*.{list,sources}; do
    [[ $file == "$source" ]] || ! grep -qs "^[^#]*$2" "$file" || return 0
  done
  [[ $4 != *.gpg ]] || key=${key%.asc}.gpg
  # shellcheck disable=SC2154 # bootstrap-wsl.sh sets update
  ! [[ -s $source && -s $key ]] || $update || return 0
  install -d -m 755 "$apt_keys"
  # A new Debian has no curl. apt can load a file by itself, and that is enough for a key.
  if [[ $4 == /* ]]; then cp -- "$4" "$key.new"
  elif command -v curl >/dev/null; then download "$4" "$key.new"
  else run /usr/lib/apt/apt-helper -qq download-file "$4" "$key.new"; fi
  chmod 644 "$key.new"
  mv -fT -- "$key.new" "$key"
  put_file "$source" 644 "Types: deb
URIs: $2
Suites: $3
Components: main
Architectures: amd64
Signed-By: $key"
  index_current=false
}

# The version that apt would install. The name counts exactly: apt takes g++ for a pattern when it knows no such package.
candidate() {
  apt-cache "${apt_look[@]}" policy "$1" | awk -v name="$1:" '/^[^ ]/ { inside = $0 == name }
    inside && $1 == "Candidate:" && $2 ~ /^[0-9]/ { sub(/^[0-9]+:/, "", $2); match($2, /^[0-9.]+/); print substr($2, 1, RLENGTH) }'
}

# Whether apt knows this tool already. The Node.js of the system itself does not count.
known_offer() {
  [[ -n $(candidate "${TOOL_PACKAGES[$1]%% *}") ]] || return 1
  [[ $1 != node || $(apt-cache policy nodejs) == *deb.nodesource.com* ]]
}

# prepare_offer <tools...>. A system that was never updated knows no packages, and only the setup adds the sources of some tools. For a
# look, both are loaded into a folder that goes again. So nothing is changed, and without internet the size stays unknown.
prepare_offer() {
  local tool unknown=()
  for tool; do
    [[ -z ${TOOL_PACKAGES[$tool]:-} ]] || known_offer "$tool" || unknown+=("$tool")
  done
  (( ${#unknown[@]} )) || return 0
  # shellcheck disable=SC2154 # bootstrap-wsl.sh sets work
  local area=$work/apt
  mkdir -p "$area/sources" "$area/keys" "$area/lists/partial" "$area/cache/archives/partial"
  cp -r "$apt_sources/." "$area/sources"
  # The lists that are here already save time. What cannot be copied is loaded below. They keep their date, because apt
  # asks the server for what is newer than that.
  cp -r --preserve=timestamps "$apt_lists/." "$area/lists" 2>/dev/null || true
  apt_sources=$area/sources apt_keys=$area/keys
  apt_look=(-o "Dir::Etc::sourceparts=$area/sources" -o "Dir::State::lists=$area/lists" -o "Dir::Cache=$area/cache" -o APT::Sandbox::User=root)
  # A failure here is no result, so it says nothing.
  # shellcheck disable=SC2030 # Only here
  for tool in "${unknown[@]}"; do ( events=false; add_tool_source "$tool" ) >/dev/null 2>&1 || true; done
  # A list that does not arrive is only a warning for apt, and the sizes would be wrong. As an error it can be asked for again.
  # After 90 seconds of silence another try would only take longer.
  local try code
  for try in 1 2 3; do
    code=0
    timeout 90 apt-get "${apt_look[@]}" -qq -o APT::Update::Error-Mode=any update >/dev/null 2>&1 || code=$?
    if (( code == 0 || code == 124 || try == 3 )); then break; fi
    sleep 5
  done
}

# offer [option] <packages...>. The bytes to download with everything they need, and the version of the first one.
offer() {
  local bytes version options=()
  [[ $1 != -* ]] || { options=("$1"); shift; }
  # Another Node.js than this one is never installed.
  if [[ $1 == nodejs && $(apt-cache "${apt_look[@]}" policy nodejs) != *deb.nodesource.com* ]]; then echo '0 24'; return; fi
  version=$(candidate "$1")
  [[ -n $version ]] || return 1
  bytes=$(apt-get "${apt_look[@]}" -qq -o Debug::NoLocking=1 --print-uris install "${options[@]}" "$@" 2>/dev/null | awk '{ sum += $3 } END { print sum + 0 }')
  echo "$bytes $version"
}

add_node_source() {
  # The Node.js of the system itself cannot run the current pnpm. What you installed yourself is not removed for you.
  local node
  node=$(dpkg-query -W -f '${Status} ${Version}' nodejs 2>/dev/null) || true
  [[ $node != 'install ok installed '* || $node == *nodesource* ]] ||
    die "Node.js ${node##* } from $SYSTEM_NAME cannot run the tools of this setup. Remove it in Linux, then run setup again: sudo apt remove nodejs npm node-corepack libnode-dev"
  # Angular and Corepack need a newer Node.js than this system has. This is Node.js 24 LTS.
  add_source nodesource https://deb.nodesource.com/node_24.x nodistro https://deb.nodesource.com/gpgkey/nodesource.gpg.key
}

# add_tool_source <tool>. Most tools come from the system itself. The keys of Microsoft and Anthropic come with this folder.
add_tool_source() {
  # shellcheck disable=SC2154 # bootstrap-wsl.sh sets here
  case $1 in
    node) add_node_source ;;
    powershell) add_source microsoft-prod https://packages.microsoft.com/ubuntu/26.04/prod resolute "$here/microsoft.asc" ;;
    browser) add_source google-chrome https://dl.google.com/linux/chrome/deb stable https://dl.google.com/linux/linux_signing_key.pub ;;
    gh) add_source github-cli https://cli.github.com/packages stable https://cli.github.com/packages/githubcli-archive-keyring.gpg ;;
    claude) own_claude || add_source claude-code https://downloads.claude.ai/claude-code/apt/stable stable "$here/claude-code.asc" ;;
  esac
}

add_repositories() {
  local tool
  for tool in node powershell browser; do add_tool_source "$tool"; done
  [[ $1 != full ]] || for tool in gh claude; do add_tool_source "$tool"; done
}
