#!/usr/bin/env bash
# What is different about CentOS Stream 10. Loaded by bootstrap-wsl.sh, not run by itself.
# shellcheck disable=SC2034 # bootstrap-wsl.sh uses these names
SYSTEM_NAME='CentOS Stream 10'
SYSTEM_ID=centos:10
ADMIN_GROUP=wheel
MASKED_UNITS=(auditd.service audit-rules.service) # The WSL kernel has no audit support.
BROWSER_COMMAND=chromium-browser

BASE_PACKAGES=(sudo passwd shadow-utils curl ca-certificates dnf-plugins-core epel-release)
CORE_PACKAGES=(
  nano gcc-c++ make ripgrep jq fd-find bat yq openssh-clients expect tmpwatch openssl gnupg2
  util-linux e2fsprogs psmisc perl python3 python3-pip unzip zip tar xz rsync shellcheck ncdu
  git nodejs powershell
  chromium alsa-lib atk cups-libs dbus-glib gtk3 libXcomposite libXcursor libXdamage libXext
  libXi libXrandr libxshmfence libXtst libdrm liberation-fonts mesa-libGL nss nss-tools
  nss-softokn nss-softokn-freebl pango
)
FULL_PACKAGES=(podman bubblewrap socat cairo gh)
declare -A TOOL_PACKAGES=([git]=git [node]='nodejs nodejs-npm' [python]='python3 python3-pip' [podman]=podman [build]='gcc-c++ make'
  [terminal]='ripgrep jq fd-find bat yq shellcheck ncdu rsync zip unzip nano expect psmisc' [powershell]=powershell
  [browser]='chromium liberation-fonts' [gh]=gh [sandbox]='bubblewrap socat' [claude]=claude-code [cairo]=cairo)
declare -A TOOL_OPTIONS=()

missing_packages() {
  local name
  for name; do rpm -q --whatprovides "$name" >/dev/null 2>&1 || printf '%s\n' "$name"; done
}

# If another dnf is working, this one ends at once and bootstrap-wsl.sh waits. It asks over 60 servers one after the other. With its own limit of
# 30 seconds for each, one that does not answer holds everything up for long.
dnf_run() { run dnf -y --setopt=exit_on_lock=True --setopt=timeout=15 "$@"; }

install_packages() { dnf_run install "$@"; }

update_packages() { dnf_run --refresh upgrade; }

# All sizes come from the same lists, so they are loaded here with a package that every system has. If they do not arrive, it asks
# again. After silence another try would only take longer.
prepare_offer() {
  local try code
  for try in 1 2 3; do
    code=0
    offer bash >/dev/null || code=$?
    if (( code == 0 || code == 124 || try == 3 )); then break; fi
    sleep 5
  done
}

# offer <packages...>. The bytes to download with everything they need, and the version of the first one.
# What dnf does not know yet is loaded into a folder that goes again. So nothing is changed, and without internet it fails.
offer() {
  # shellcheck disable=SC2154 # bootstrap-wsl.sh sets work
  timeout 120 python3 -I - "$work/dnf" "$@" 2>/dev/null <<'PYTHON'
import sys
import dnf
import dnf.repo
own, names = sys.argv[1], sys.argv[2:]
with dnf.Base() as base:
    base.conf.read()
    base.conf.substitutions.update_from_etc(installroot='/', varsdir=base.conf.varsdir)
    base.conf.cacheonly = True
    base.read_all_repos()
    for source in list(base.repos.iter_enabled()):
        try:
            source.load()
        except dnf.exceptions.RepoError:
            source.basecachedir = own
            source._repo.setSyncStrategy(dnf.repo.SYNC_TRY_CACHE)
            try:
                source.load()
            except dnf.exceptions.RepoError:
                source.disable()
    base.fill_sack()
    for name in names:
        base.install(name)
    base.resolve()
    first = max(base.sack.query().available().filter(name=names[0]).latest())
    print(sum(package.downloadsize for package in base.transaction.install_set), first.version)
PYTHON
}

# add_tool_source <tool>. Most tools come from CentOS itself. The keys of Microsoft and Anthropic come with this folder. A source that
# you added yourself stays.
add_tool_source() {
  local key
  # shellcheck disable=SC2154 # bootstrap-wsl.sh sets here
  case $1 in
    terminal|browser) install_missing epel-release ;;
    powershell)
      ! grep -qs '^baseurl=https://packages.microsoft.com/rhel/10/prod' /etc/yum.repos.d/*.repo || return 0
      key=/etc/pki/rpm-gpg/RPM-GPG-KEY-Microsoft
        install -m 644 "$here/microsoft.asc" "$key"
      put_file /etc/yum.repos.d/microsoft-prod.repo 644 "[packages-microsoft-com-prod]
name=Microsoft Production
baseurl=https://packages.microsoft.com/rhel/10/prod/
enabled=1
gpgcheck=1
repo_gpgcheck=1
gpgkey=file://$key" ;;
    gh)
      [[ ! -f /etc/yum.repos.d/gh-cli.repo ]] || return 0
      install_missing dnf-plugins-core
      dnf_run config-manager --add-repo https://cli.github.com/packages/rpm/gh-cli.repo ;;
    claude)
      if own_claude || grep -qs '^baseurl=https://downloads.claude.ai/' /etc/yum.repos.d/*.repo; then return 0; fi
      key=/etc/pki/rpm-gpg/RPM-GPG-KEY-Claude-Code
      install -m 644 "$here/claude-code.asc" "$key"
      put_file /etc/yum.repos.d/claude-code.repo 644 "[claude-code]
name=Claude Code
baseurl=https://downloads.claude.ai/claude-code/rpm/stable
enabled=1
gpgcheck=1
repo_gpgcheck=1
gpgkey=file://$key" ;;
  esac
}

add_repositories() {
  add_tool_source powershell
  [[ $1 != full ]] || { add_tool_source gh; add_tool_source claude; }
}
