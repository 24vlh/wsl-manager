# Who can open this Linux and administer it, one fact in each line, its parts separated by a tab. It only reads.
# A password, its hash or a private key is never given back, only whether there is one.
LC_ALL=C; export LC_ALL
tab=$(printf '\t')
printf 'own\t%s\n' "$(own_login)"
command -v passwd >/dev/null && printf 'tool\tpasswd\n'

# Logins of people, root, and every other one that a password opens.
logins=$(awk -F: -v OFS='\t' '
  FILENAME == "/etc/shadow" {secret[$1] = $2; next}
  {
    word = $2 == "x" ? (($1 in secret) ? secret[$1] : "!") : $2
    password = word == "" ? "empty" : word ~ /^[!*]/ ? "none" : "set"
    if ($3 == 0 || $3 >= 1000 && $3 < 65534 || password != "none") print $1, $3, password, $7, $6
  }' /etc/shadow /etc/passwd)
printf '%s\n' "$logins" | while IFS=$tab read -r user uid password shell home; do
  printf 'login\t%s\t%s\t%s\t%s\n' "$user" "$uid" "$password" "$shell"
  if command -v sudo >/dev/null; then sudo -l -U "$user" 2>/dev/null </dev/null | WHO=$user awk '{print "may\t" ENVIRON["WHO"] "\t" $0}' || true; fi
  [ -d "$home/.ssh" ] || continue
  for file in "$home/.ssh/authorized_keys" "$home/.ssh/authorized_keys2"; do
    [ ! -f "$file" ] || WHO=$user FILE=$file awk '!/^[ \t]*#/ && /(ssh|ecdsa|sk)[a-z0-9@.-]*[ \t]+AAAA/ {sub(/\r$/, ""); print "opens\t" ENVIRON["WHO"] "\t" ENVIRON["FILE"] "\t" $0}' "$file"
  done
  for file in "$home"/.ssh/*; do
    [ -f "$file" ] || continue
    # An OpenSSH key without a passphrase names its cipher "none" right at the start.
    state=$(head -c 400 "$file" | tr -d '\000' | awk '
      NR == 1 && !/^-----BEGIN .*PRIVATE KEY-----/ {exit}
      NR == 1 && /OPENSSH/ {is_openssh = 1; next}
      is_openssh {print ($0 ~ /^b3BlbnNzaC1rZXktdjEAAAAABG5vbmU/ ? "open" : "locked"); exit}
      /ENCRYPTED/ {print "locked"; exit}
      NR == 3 {print "open"; exit}')
    [ -n "$state" ] || continue
    public=$([ ! -f "$file.pub" ] || head -n 1 "$file.pub")
    printf 'private\t%s\t%s\t%s\t%s\t%s\n' "$user" "$file" "$state" "$(stat -c %Y "$file")" "$public"
  done
done

for file in /etc/sudoers /etc/sudoers.d/*; do
  # sudo leaves out files with a dot or a ~ at the end.
  case ${file#/etc/sudoers.d/} in /etc/sudoers) ;; *.* | *~ | '*') continue ;; esac
  [ -f "$file" ] && FILE=$file awk '!/^[ \t]*(#|@|$|Defaults|[A-Z][a-z]+_Alias)/ {print "rule\t" ENVIRON["FILE"] "\t" $0}' "$file"
done

if command -v sshd >/dev/null; then
  server=off
  for unit in ssh.socket ssh.service sshd.service; do ! systemctl is-enabled -q "$unit" 2>/dev/null || server=on; done
  printf 'server\t%s\n' "$server"
fi
echo ready
