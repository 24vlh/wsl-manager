#!/bin/bash
# Everything about SSH in the real shells, with a real server, in throwaway containers. ssh.sh [debian|ubuntu|centos] [systemd|plain]
# A server writes to the log of the kernel where that has one, and CentOS ends the connection when it may not. So the boxes get that right, as WSL gives it.
# Nothing of this computer is given to them but the scripts, to read. The first time it builds three images with the internet. The checks have no network.
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd); part=$(mktemp -d); trap 'podman rm -f -t 0 $(podman ps -aq --filter "label=wsl-manager-ssh=$$") >/dev/null 2>&1; rm -rf -- "${part:?}"' EXIT
cp "$here"/src/Engine/Linux/{common,ssh,ssh-run}.sh "$here/tests/ssh-in-box.sh" "$part/"; chmod -R a+rX "$part"
declare -A from=([debian]=docker.io/library/debian:13 [ubuntu]=docker.io/library/ubuntu:24.04 [centos]=quay.io/centos/centos:stream10)
packages='openssh-server git openssl python3 systemd procps'
one() {
  local system=$1 way=$2 image=localhost/wsl-manager-ssh-$1 box
  box=$(podman run -d --label "wsl-manager-ssh=$$" --network none --cap-add AUDIT_WRITE -v "$part:/part:ro" $([ "$way" = systemd ] && echo --systemd=always || echo --init) "$image" $([ "$way" = systemd ] && echo /sbin/init || echo sleep infinity)) || return 1
  podman exec "$box" sh -c 'useradd -m -s /bin/bash maria; mkdir -p ~maria/.ssh; printf "Host mine\n  HostName 192.0.2.9\n  User maria\n" >~maria/.ssh/config; chown -R maria: ~maria'
  if [ "$way" = systemd ]; then podman exec "$box" sh -c 'for i in $(seq 60); do [ -S /run/systemd/private ] && break; sleep 0.5; done; timeout 60 systemctl is-system-running --wait >/dev/null 2>&1; systemctl stop ssh.socket ssh sshd 2>/dev/null; loginctl enable-linger maria; for i in $(seq 40); do [ -S /run/user/$(id -u maria)/bus ] && break; sleep 0.5; done' ; fi
  podman exec "$box" bash /part/ssh-in-box.sh
}
systems=(debian ubuntu centos) ways=(plain systemd)
for word in "$@"; do case $word in plain | systemd) ways=("$word") ;; *) systems=("$word") ;; esac; done
for system in "${systems[@]}"; do
  podman image exists "localhost/wsl-manager-ssh-$system" || { case $system in centos) how="dnf -y -q install $packages" ;; *) how="apt-get update -qq && apt-get install -y -qq $packages dbus-user-session libpam-systemd" ;; esac
    printf 'FROM %s\nRUN %s\n' "${from[$system]}" "$how" | DEBIAN_FRONTEND=noninteractive podman build -q -t "localhost/wsl-manager-ssh-$system" - >/dev/null || exit 1; } &
done; wait
code=0; pids=()
for system in "${systems[@]}"; do for way in "${ways[@]}"; do one "$system" "$way" >"$part/$system-$way.log" 2>&1 & pids+=($!); done; done
for pid in "${pids[@]}"; do wait "$pid" || code=1; done
for log in "$part"/*.log; do echo "== $(basename "$log" .log)"; if [ $# -gt 0 ]; then cat "$log"; else grep -A 30 FAULT "$log"; tail -n 1 "$log"; fi; done
exit "$code"
