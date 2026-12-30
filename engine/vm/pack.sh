#!/bin/bash
# Build the command line for Windows and pack it for the VM into WORK/runs/NUMBER. pack.sh NUMBER
# Only the packed file stays. The runs before it go once they have their result, so read that first.
. "$(dirname "${BASH_SOURCE[0]}")/../../work.sh"; set -e
bring; cd "$copy/engine"; rm -rf -- out/publish; run=$WORK/runs/${1:?NUMBER}; mkdir -p "$run"
build publish src/Cli -c Release -r win-x64 --self-contained true -o out/publish -p:DebugType=none -p:InvariantGlobalization=true
(cd out/publish && python3 -I -c "
import zipfile,sys,os
with zipfile.ZipFile(sys.argv[1],'w',zipfile.ZIP_DEFLATED) as z:
    for n in sorted(os.listdir('.')): z.write(n,n)" "$run/cli.zip")
sha256sum out/publish/WslManager.Engine.dll out/publish/wsl-manager.dll "$run/cli.zip" | sed "s|$WORK/||" | tee "$run/build.sha256"
rm -r --one-file-system -- out/publish out/bin/Cli out/obj/Cli
for old in "$WORK"/runs/*/; do [ "$old" = "$run/" ] || ! tail -qn 1 "$old/turn.log" 2>/dev/null | grep -q "DONE, VM" || rm -r --one-file-system -- "$old"; done
