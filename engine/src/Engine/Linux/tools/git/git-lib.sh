#!/usr/bin/env bash
# Used by the other scripts in this folder.

# Compare a private key with its .pub file. OpenSSH and unencrypted keys need no
# passphrase. ssh-keygen asks for it in a terminal when an older encrypted PEM key needs it.
signing_pair_matches() {
  local key=$1 a b
  b=$(ssh-keygen -E sha256 -lf "$key.pub" 2>/dev/null | awk '{print $2}')
  [[ $b == SHA256:* ]] || return 1
  # Read through a descriptor. Given a filename, ssh-keygen would read the .pub file instead.
  a=$(ssh-keygen -E sha256 -lf /dev/fd/3 3< "$key" 2>/dev/null | awk '{print $2}') || a=''
  if [[ $a != SHA256:* ]]; then
    a=$(ssh-keygen -y -f "$key" | ssh-keygen -E sha256 -lf - | awk '{print $2}') || return 1
  fi
  [[ $a == "$b" ]]
}

git_get() {
  git config --global "$1" 2>/dev/null || true
}
