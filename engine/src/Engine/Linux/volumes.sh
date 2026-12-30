# Empty Podman volumes for this login. volumes.sh begin says where they lie. volumes.sh make NAME [LABEL=VALUE]... makes one, and one that is only half filled goes before. volumes.sh whole
case $1 in
  begin) echo "root $(podman info --format '{{.Store.VolumePath}}')" ;;
  make) name=$2; shift 2
    if podman volume exists "$name"; then podman volume rm -f "$name" >/dev/null; fi
    for label; do set -- "$@" --label "$label"; shift; done
    podman volume create "$@" "$name" >/dev/null ;;
  whole) sync ;;
  *) echo "unknown word"; exit 3 ;;
esac
echo ready
