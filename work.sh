# Every script of this project reads this file first. It keeps this folder clean: builds and tests work in a copy of it.
# WORK          where the copy, the results and everything temporary lie. Without it that is .work in this folder, which Git leaves out
# DOTNET_ROOT   the folder of the .NET SDK that global.json names. Without it ~/.dotnet and the dotnet of your path are tried
# JSY_DESKTOP   a folder with other packages of JSY Desktop, to try them. Without it app/packages.py fetches the release that belongs to this version
project=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
export WORK=${WORK:-$project/.work}; copy=$WORK/source; mkdir -p "$copy"
# The number of JSY Desktop stands in the name of its package. The projects read it as the property JsyDesktop.
jsy=${JSY_DESKTOP:-}; jsy=${jsy%/}
if [ "$jsy" ]; then
  JsyDesktop=$(basename "$(ls "$jsy"/JSY.Desktop.Wpf.*.nupkg 2>/dev/null | sort -V | tail -1)" .nupkg); export JsyDesktop=${JsyDesktop#JSY.Desktop.Wpf.}
else
  JsyDesktop=$(sed -n 's|.*<JsyDesktop [^>]*>\(.*\)</JsyDesktop>.*|\1|p' "$project/Directory.Build.props"); export JsyDesktop; jsy=$WORK/jsy-desktop/$JsyDesktop
fi
# The tests get a limit of memory where systemd can give one. LIMIT names another size, 0 means none.
LIMIT=${LIMIT:-6G}; limit=(); [ "$LIMIT" != 0 ] && systemctl --user is-system-running 2>/dev/null | grep -qE 'running|degraded' && limit=(systemd-run --user --scope -q -p "MemoryMax=$LIMIT" -p MemorySwapMax=0)

sdk=$(sed -n 's/.*"version": "\([^"]*\)".*/\1/p' "$project/global.json"); found=''
for folder in "${DOTNET_ROOT:-}" "$HOME/.dotnet" "$(dirname "$(readlink -f "$(command -v dotnet || echo /)")")"; do
  [ -d "$folder/sdk/$sdk" ] && { found=$folder; break; }
done
[ "$found" ] || { echo "The .NET SDK $sdk is missing. Get it from https://dotnet.microsoft.com/download/dotnet/10.0 and set DOTNET_ROOT to its folder." >&2; exit 1; }
export DOTNET_ROOT=$found PATH="$found:$PATH" DOTNET_CLI_HOME="$WORK/home" NUGET_PACKAGES="$WORK/packages" NUGET_HTTP_CACHE_PATH="$WORK/home/http" NUGET_SCRATCH="$WORK/tmp/nuget" TMPDIR="$WORK/tmp"
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=1 DOTNET_CLI_UI_LANGUAGE=en DOTNET_GENERATE_ASPNET_CERTIFICATE=false MSBUILDDISABLENODEREUSE=1
mkdir -p "$TMPDIR"

# All builds use the same folders, so the next one waits for the one before. A helper of the compiler lives on after a build, so it must not hold the lock.
alone() { exec 8>"$WORK/lock"; flock -n 8 || { echo "Waiting for another build or test of this project"; flock 8; }; }
dotnet() { command dotnet "$@" 8>&-; }

# The present source as a copy, and the places of the packages. What lies in WORK/feed is taken from there. Without it the packages of Microsoft come from nuget.org, those of JSY never.
bring() {
  # A file that changed gets the present time, also when an older state comes back. The compiler looks at the time and would take the old build for a fresh one.
  alone; rsync -rlp --checksum --delete --exclude=/app/out --exclude=/engine/out --exclude=/artifacts --exclude=/feed --exclude=/NuGet.config --exclude='/.*' "$project/" "$copy/"
  mkdir -p "$copy/feed"; cp -u "$WORK"/feed/microsoft.*.nupkg "$copy/feed/" 2>/dev/null || true
  local far='' rule=''
  if ! compgen -G "$copy/feed/microsoft.*.nupkg" >/dev/null; then
    far='<add key="nuget.org" value="https://api.nuget.org/v3/index.json"/>'; rule='<packageSource key="nuget.org"><package pattern="Microsoft.*"/></packageSource>'
  fi
  cat > "$copy/NuGet.config" <<C
<configuration>
  <packageSources><clear/><add key="here" value="feed"/>$far</packageSources>
  <packageSourceMapping><clear/><packageSource key="here"><package pattern="*"/></packageSource>$rule</packageSourceMapping>
</configuration>
C
}
# The packages of JSY Desktop, for the window. The folder is app in the copy. Two builds can have the same name, so those of the one before go when the digest is another one.
library() {
  [ "${JSY_DESKTOP:-}" ] || python3 -B "$project/app/packages.py" "$jsy" || exit 1
  [ "$JsyDesktop" ] || { echo "$jsy has no packages of JSY Desktop." >&2; exit 1; }
  local sums; sums=$(cd "$jsy" && sha256sum JSY.Desktop.{Wpf,Testing,Administrator}."$JsyDesktop".nupkg) || exit 1
  mkdir -p out; [ "$sums" = "$(cat out/jsy.sha256 2>/dev/null)" ] && return
  rm -rf "$NUGET_PACKAGES"/jsy.desktop.* "$copy"/feed/JSY.* out/obj out/bin
  cp "$jsy"/JSY.Desktop.{Wpf,Testing,Administrator}."$JsyDesktop".nupkg "$copy/feed/"; echo "$sums" > out/jsy.sha256
}
# The warnings and errors of a build, each one once.
build() { dotnet "$@" -nologo -v q 2>&1 | grep -E "error|warn" | sort -u | sed 's/\[[^][]*csproj\]//' | cut -c1-330 | head -"${LINES_SHOWN:-20}"; return "${PIPESTATUS[0]}"; }
