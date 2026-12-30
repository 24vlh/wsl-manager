#!/usr/bin/env bash
# Shared by the scripts in this folder. Load it, don't run it.
# Finds out which Linux this is and installs packages with its own package manager.

# Sets SYSTEM to centos, ubuntu or debian. Prints the reason and fails for anything else.
tooling_system() {
  local id version
  grep -qi microsoft /proc/sys/kernel/osrelease 2>/dev/null || { echo 'Run this inside WSL.' >&2; return 1; }
  # shellcheck disable=SC1091
  read -r id version < <(. /etc/os-release && printf '%s %s\n' "${ID:-unknown}" "${VERSION_ID:-0}")
  case "$id:${version%%.*}" in
    centos:1[0-9]|ubuntu:2[4-9]|debian:1[3-9]) SYSTEM=$id ;;
    *) echo "Supported here: CentOS Stream 10, Ubuntu 24.04 and Debian 13 or newer. Found $id $version." >&2; return 1 ;;
  esac
}

# It asks nothing, so it gets no input. With a terminal as its input, apt reads that terminal. The sudo of Ubuntu 26.04
# (sudo-rs 0.2.13) can then leave it stopped for good if a pipe or another program reads the output.
tooling_install() {
  if [[ $SYSTEM == centos ]]; then
    dnf install -y "$@"
  else
    apt-get update
    DEBIAN_FRONTEND=noninteractive apt-get install -y "$@"
  fi
} </dev/null

# Whether any of three known servers answers
tooling_online() {
  local host
  for host in github.com registry.npmjs.org www.microsoft.com; do
    curl -q -s -o /dev/null --max-time 10 --proto '=https' "https://$host" && return 0
  done
  return 1
}

# tooling_download <address> <file>. A connection that goes silent for a minute counts as broken. Without that limit curl would
# wait for ever. It asks once more, and only when the internet is still there.
tooling_download() {
  local try
  for try in 1 2; do
    curl -q -fL --speed-limit 1 --speed-time 60 --proto '=https' --tlsv1.2 --output "$2" "$1" && return 0
    (( try == 1 )) || break
    tooling_online || { echo 'There is no internet connection. Check it, then start the same again.' >&2; return 1; }
    echo 'The download broke off. Trying it once more.' >&2
  done
  return 1
}
