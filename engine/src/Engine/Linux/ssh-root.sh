# What only the administrator can do for SSH: ssh-root.sh LOGIN get|stay. get: the programs, from the publisher of this Linux. stay: services of this login begin with Linux.
# It is one piece in brackets, so that no command here reads the rest of the script.
(
case $2 in
  get)
    want=''
    command -v ssh >/dev/null && command -v ssh-keygen >/dev/null || want=ssh
    command -v openssl >/dev/null || want="$want openssl"
    if [ -n "$want" ]; then
      if command -v apt-get >/dev/null; then
        export DEBIAN_FRONTEND=noninteractive
        apt-get -qq -o DPkg::Lock::Timeout=120 update
        apt-get -qq -y --no-install-recommends -o DPkg::Lock::Timeout=120 install openssh-client openssl >/dev/null
      elif command -v dnf >/dev/null; then dnf -q -y install openssh-clients openssl >/dev/null
      else echo 'no needs-ssh'; fi
    fi ;;
  stay) if [ -d /run/systemd/system ] && command -v loginctl >/dev/null; then loginctl enable-linger "$1"; fi ;;
  *) echo 'unknown word'; exit 3 ;;
esac
echo ready
) </dev/null
