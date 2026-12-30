#!/bin/bash
# Makes the small disks of the tests with the usual tools of Linux, so that reading them is checked against what others write. They hold invented files.
# It runs in a container and needs the internet once: podman run --rm -v "$PWD:/disks" docker.io/library/debian:trixie bash /disks/make.sh
set -e
apt-get -qq update >/dev/null; DEBIAN_FRONTEND=noninteractive apt-get -qq install --no-install-recommends qemu-utils e2fsprogs fdisk >/dev/null 2>&1
cd "$(mktemp -d)"
tree() { # a system with many files in etc, so that the folder needs more than one block
  mkdir -p "$1/etc" "$1/usr/lib" "$1/usr/bin" "$1/home/maria"; ln -s usr/bin "$1/bin"
  echo 'root:x:0:0:root:/root:/bin/bash' >"$1/etc/passwd"
  for i in $(seq 400); do echo "$i" >"$1/etc/a-file-with-a-rather-long-name-$i.conf"; done
}
disk() { qemu-img convert -f raw -O vhdx -o "subformat=dynamic,block_size=$2" "$1.raw" "$1.vhdx"; gzip -9n <"$1.vhdx" >"/disks/$1.vhdx.gz"; }
# As WSL makes it: blocks of 4 KB, os-release is a link.
tree debian; printf 'PRETTY_NAME="Debian GNU/Linux 13 (trixie)"\nNAME="Debian GNU/Linux"\nVERSION_ID="13"\nID=debian\n' >debian/usr/lib/os-release; ln -s ../usr/lib/os-release debian/etc/os-release
mke2fs -q -t ext4 -b 4096 -d debian debian.raw 200M; e2fsck -fyD debian.raw >/dev/null || [ $? = 1 ]; disk debian 1M
# Grown far: the descriptions of the groups are spread over the disk, and os-release lies behind the first ones. The link leads from the top.
tree ubuntu; printf 'NAME="Ubuntu"\nVERSION_ID="24.04"\nID=ubuntu\n' >ubuntu/usr/lib/os-release; ln -s /usr/lib/os-release ubuntu/etc/os-release
mke2fs -q -t ext4 -b 1024 -N 640 -O meta_bg,^resize_inode,^flex_bg -d ubuntu ubuntu.raw 320M; disk ubuntu 2M
debugfs -R 'stat /usr/lib/os-release' ubuntu.raw 2>/dev/null | head -1; dumpe2fs -h ubuntu.raw 2>/dev/null | grep -E 'Inodes per group|First meta|features'
# An old one: ext3 with blocks of 1 KB, os-release is a file in etc.
tree old; printf "ID='centos'\nVERSION_ID='7'\n" >old/etc/os-release; mke2fs -q -t ext3 -b 1024 -d old old.raw 60M; disk old 1M
# The same with the places of today, spread over the disk.
mke2fs -q -t ext4 -b 1024 -d old spread.raw 60M; disk spread 1M; debugfs -R 'stat /etc' spread.raw 2>/dev/null | grep -A3 EXTENTS | cut -c1-200
# A data disk of WSL has the same file system and no system.
mkdir -p data/projects/site; echo '<p>Hello</p>' >data/projects/site/index.html; mke2fs -q -t ext4 -b 4096 -d data data.raw 60M; disk data 1M
# A disk of Windows has parts.
truncate -s 60M parts.raw; printf 'label: gpt\nsize=20M\n' | sfdisk -q parts.raw; disk parts 1M
ls -l /disks/*.gz *.vhdx
