# The name, the address and the signing of Git for this login. git.sh look | name NAME ADDRESS. The scripts of "wsl" do the rest.
# Without Git it says nothing. It never ends early, because the engine takes its last line as proof that it came to the end.
command -v git >/dev/null || set -- none
get() { git config --global "$1" 2>/dev/null | head -n 1 | tr '\t' ' ' || true; }
case $1 in
  look)
    printf 'git\t%s\n' "$(git --version | sed 's/^git version //')"
    for word in user.name user.email commit.gpgsign gpg.format user.signingkey pull.rebase init.defaultbranch merge.conflictstyle diff.algorithm core.autocrlf; do printf 'is\t%s\t%s\n' "$word" "$(get "$word")"; done
    key=$(get user.signingkey); case $key in '~/'*) key=$HOME/${key#??} ;; esac
    if [ -n "$key" ] && [ -f "$key" ]; then echo "there"; fi
    # A key can sign when both of its halves are here.
    for file in "$HOME"/.ssh/*.pub; do
      [ -f "$file" ] && [ -f "${file%.pub}" ] || continue
      if said=$(ssh-keygen -E sha256 -lf "$file" 2>/dev/null); then printf 'key\t%s\t%s\t%s\n' "${file%.pub}" "$(printf '%s' "$said" | awk '{print $2}')" "$(printf '%s' "$said" | cut -d' ' -f3- | tr '\t' ' ')"; fi
    done
    # A key of GnuPG that is valid and can sign, with its fingerprint and its owner. Without its folder there is none, and GnuPG would only make the folder.
    if command -v gpg >/dev/null && [ -d "$HOME/.gnupg" ]; then
      gpg --batch --list-secret-keys --with-colons 2>/dev/null | awk -F: '
        $1 == "sec" { id = $2 !~ /[erd]/ && $12 ~ /S/ ? $5 : ""; mark = "" }
        $1 == "fpr" && id != "" && mark == "" { mark = $10 }
        $1 == "uid" && id != "" { gsub(/\\x3a/, ":", $10); gsub(/\t/, " ", $10); printf "key\tgpg:%s\t%s\t%s\n", id, mark, $10; id = "" }'
    fi ;;
  name) git config --global user.name "$2"; git config --global user.email "$3" ;;
  none) ;;
  *) echo "unknown word"; exit 3 ;;
esac
echo ready
