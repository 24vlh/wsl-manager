#!/bin/bash
# Build the window with its checks into WORK/source/app/out/publish, and the app as a person gets it into WORK/source/app/out/app.
. "$(dirname "${BASH_SOURCE[0]}")/../work.sh"; set -e
bring; cd "$copy/app"; mkdir -p out
library
python3 words.py; python3 -B "$project/engine/tools.py"
rm -rf out/publish.new out/app.new
build publish WslManager.Tests/WslManager.Tests.csproj -c Release -o out/publish.new --disable-build-servers
build publish WslManager/WslManager.csproj -c Release -o out/app.new --disable-build-servers
rm -rf out/publish out/app; mv out/publish.new out/publish; mv out/app.new out/app
echo "built with JSY Desktop $JsyDesktop $(head -1 out/jsy.sha256 | cut -c1-16)"; sha256sum "out/app/WSL Manager.exe" "out/publish/WSL Manager.dll" out/publish/WslManager.Engine.dll out/publish/Checks.dll
# Nothing that the engine can do stays hidden: a person gets to all of it from the window, or engine/tests/ways.txt says why not.
(cd ../engine; build build tests -c Release)
../engine/out/bin/Checks/Release/net10.0/Checks --ways "out/publish/WSL Manager.dll" WslManager/Words/App.json ../engine/src/Engine/Linux/tools ../engine/tests/ways.txt
