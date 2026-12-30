# How much the files of this Linux take on its disk, and how much of it are packages that can be loaded again.
df -PB1 / | awk 'NR == 2 {print "used\t" $3}'
find /var/cache/apt/archives /var/cache/dnf /var/cache/libdnf5 -xdev -type f \( -name '*.deb' -o -name '*.rpm' \) -printf '%b\n' 2>/dev/null | awk '{blocks += $1} END {print "packages\t" blocks * 512}' || true
echo ready
