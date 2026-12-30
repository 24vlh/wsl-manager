# A new folder in the home of the login, for files from a backup. It has a name of the app until everything is in it. put.sh WORD THE-NAME-UNTIL-THEN [NAME]
case $2 in */*) echo "wrong folder"; exit 3 ;; .wsl-manager-*.unfinished) half=$2 ;; *) echo "wrong folder"; exit 3 ;; esac
cd -- "$HOME"
is_there() { [ -e "$1" ] || [ -L "$1" ]; }
clear_half() {
  is_there "$half" || return 0
  # A folder from the backup can forbid even its owner to change it.
  [ -L "$half" ] || chmod -R u+rwX -- "$half"
  rm -rf -- "$half"
}
case $1 in
  begin) clear_half; mkdir -m 700 -- "$half"; echo "room $(df -Pk . | awk 'NR == 2 {print $4}')"; echo "home $PWD" ;;
  whole) sync; echo ready ;;
  free) name=$3; more=2; while is_there "$name"; do name="$3 ($more)"; more=$((more + 1)); done
    if is_there "$half"; then echo "free $name"; else echo named; fi ;;
  name) if is_there "$half"; then ! is_there "$3" || { echo "taken"; exit 3; }; mv -nT -- "$half" "$3"; sync; fi
    [ -d "$3" ] || { echo "missing folder"; exit 3; }; echo ready ;;
  end) clear_half; echo ready ;;
  *) echo "unknown word"; exit 3 ;;
esac
