
# From here on by WSL Manager, and only when a person chose the version of a tool: "lines" says which. Everything else is done by the scripts of "wsl" as always.
# A look (--have) changes nothing, so it goes their way.
eval "wsl_$(declare -f add_tool_source)"
fetch() { if command -v curl >/dev/null; then download "$1" "$2"; else run /usr/lib/apt/apt-helper -qq download-file "$1" "$2"; fi; }

if [[ -n ${lines[node]:-} ]]; then
  if declare -F add_node_source >/dev/null; then eval "$(declare -f add_node_source | sed "s/node_24[.]x/node_${lines[node]}.x/")"
  else TOOL_PACKAGES[node]=nodejs; fi # The one of its maker has npm in it.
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
        put_file /etc/yum.repos.d/nodesource-nodejs.repo 644 "[nodesource-nodejs]
name=Node.js $line
baseurl=https://rpm.nodesource.com/pub_$line.x/nodistro/nodejs/x86_64
priority=9
enabled=1
gpgcheck=1
gpgkey=https://rpm.nodesource.com/gpgkey/ns-operations-public.key
module_hotfixes=1"
      fi ;;
    gh)
      # Its source has only the newest one. Each release has the package and the digests.
      if ! gh --version 2>/dev/null | grep -qF "version $line "; then
        name=gh_${line}_linux_amd64.$kind
        fetch "https://github.com/cli/cli/releases/download/v$line/$name" "$work/$name"
        fetch "https://github.com/cli/cli/releases/download/v$line/gh_${line}_checksums.txt" "$work/gh.sums"
        ( cd "$work" && grep -F "  $name" gh.sums | sha256sum --quiet -c - ) >&2 || die "The file of the GitHub CLI $line is not the one of its maker."
        install_packages "$work/$name"
      fi ;;
    *) wsl_add_tool_source "$1" ;;
  esac
}
