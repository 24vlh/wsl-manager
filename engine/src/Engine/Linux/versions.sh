
# From here on by WSL Manager, and only when a person chose the version of a tool: "lines" says which. Everything else is done by the scripts of "wsl" as always.
# A look (--have) changes nothing, so it goes their way.
eval "wsl_$(declare -f add_tool_source)"
fetch() { if command -v curl >/dev/null; then download "$1" "$2"; else run /usr/lib/apt/apt-helper -qq download-file "$1" "$2"; fi; }

# Whether the Node.js that CentOS itself has is there, and with "in_line" whether it is also the chosen one.
system_node() {
  local there
  there=$(rpm -q nodejs 2>/dev/null) || return 1
  [[ $there != *nodesource* && ( -z ${1:-} || $there == nodejs-"${lines[node]}".* ) ]]
}

if [[ -n ${lines[node]:-} ]]; then
  if declare -F add_node_source >/dev/null; then eval "$(declare -f add_node_source | sed "s/node_24[.]x/node_${lines[node]}.x/")"
  elif ! system_node in_line; then TOOL_PACKAGES[node]=nodejs; fi # The one of its maker has npm in it.
fi

add_tool_source() {
  local line=${lines[$1]:-} kind=deb name
  if [[ -z $line ]] || $have; then wsl_add_tool_source "$1"; return; fi
  ! command -v dnf >/dev/null || kind=rpm
  # The lock that hold.sh wrote counts only with this.
  [[ $kind == deb || $1 != @(powershell|claude|gh) ]] || install_missing python3-dnf-plugin-versionlock
  case $1 in
    node)
      if [[ $kind == deb ]]; then
        grep -qs "node_${line}[.]x" "$apt_sources/nodesource.sources" || rm -f "$apt_sources/nodesource.sources"
        wsl_add_tool_source node
      else
        # Beside the Node.js of CentOS this source would stop every update of this Linux. So it counts only when the one of its maker is there.
        if system_node in_line; then rm -f /etc/yum.repos.d/nodesource-nodejs.repo; return; fi
        local source="[nodesource-nodejs]
name=Node.js $line
baseurl=https://rpm.nodesource.com/pub_$line.x/nodistro/nodejs/x86_64
priority=9
enabled=1
gpgcheck=1
gpgkey=https://rpm.nodesource.com/gpgkey/ns-operations-public.key
module_hotfixes=1"
        if system_node; then leave_system_node "$source"; fi
        put_file /etc/yum.repos.d/nodesource-nodejs.repo 644 "$source"
      fi
      move_to_line node nodejs ;;
    gh)
      # Its source has only the newest one. Each release has the package and the digests.
      if ! gh --version 2>/dev/null | grep -qF "version $line "; then
        name=gh_${line}_linux_amd64.$kind
        fetch "https://github.com/cli/cli/releases/download/v$line/$name" "$work/$name"
        fetch "https://github.com/cli/cli/releases/download/v$line/gh_${line}_checksums.txt" "$work/gh.sums"
        ( cd "$work" && grep -F "  $name" gh.sums | sha256sum --quiet -c - ) >&2 || die "The file of the GitHub CLI $line is not the one of its maker."
        local install_options=()
        [[ $kind != deb ]] || install_options=(--allow-downgrades)
        install_packages "$work/$name"
      fi ;;
    *)
      wsl_add_tool_source "$1"
      case $1 in powershell) move_to_line powershell powershell ;; claude) own_claude || move_to_line claude claude-code ;; esac ;;
  esac
}

# From the Node.js of CentOS to the one of its maker, in one go. CentOS has a link where the other one has a folder, and rpm refuses to put the one in place of the other.
# The link goes only when everything is downloaded, and it is back right after a failure. Until the end nothing of the new source lies in /etc.
leave_system_node() {
  local way
  mkdir -p "$work/node"; printf '%s\n' "$1" >"$work/node/nodesource-nodejs.repo"
  way=(--setopt="reposdir=/etc/yum.repos.d,$work/node" distro-sync --allowerasing nodejs)
  dnf_run --downloadonly "${way[@]}"
  # shellcheck disable=SC2016 # The new shell expands these.
  run sh -c 'link=$(readlink "$0") && rm -f "$0"; dnf "$@" && exit; code=$?; [ -z "$link" ] || [ -e "$0" ] || ln -s "$link" "$0"; exit "$code"' /usr/lib/node_modules -y --setopt=exit_on_lock=True "${way[@]}"
}

# Whether a tool that is there is in the line that was chosen for it. Without a choice every one is right.
in_line() {
  local line=${lines[$1]:-} found
  [[ -n $line ]] || return 0
  # Nobody but itself changes this one, and it would stand before the one of the system.
  [[ $1 != claude ]] || ! own_claude || die 'The Claude CLI of this login lies in its home folder and updates itself. Its version can be chosen only there.'
  found=$(tool_version "$1" 2>/dev/null | grep -Eom1 '[0-9]+(\.[0-9]+)+') || return 1
  [[ $found. == "$line".* ]]
}

# Bring a package that is there into the chosen line. Back to an older version neither of the two goes when it is only asked to install.
move_to_line() {
  [[ -z $(missing_packages "$2") ]] && ! in_line "$1" || return 0
  if command -v dnf >/dev/null; then dnf_run distro-sync --allowerasing "$2"
  else
    local install_options=(--allow-downgrades)
    # hold.sh tells apt the line of the others. Node.js has a source for each line, and that alone doesn't lead back.
    [[ $1 != node ]] || set -- node "nodejs=${lines[node]}.*"
    install_packages "$2"
  fi
}
