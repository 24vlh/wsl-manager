#!/usr/bin/env bash
# Packs the last build for a person: pack.sh FOLDER [LABEL]. The label stands in the name of the archive only. Without one it is the version with the number of the build.
# The archive holds one folder "wsl-manager": the program at the top, App with everything that it needs and the licences of all parts, and an empty Data. JSY Desktop builds this layout.
# The same build gives the same archive. SHA256SUMS.txt lies beside it.
# A package with the version as its name is for other people, so it needs the released JSY Desktop. With another one give it a label, such as 1.0.0-rc.1-preview.
set -euo pipefail
. "$(dirname "$0")/../work.sh"
version=$(sed -n 's|.*<Version>\(.*\)</Version>.*|\1|p' "$project/Directory.Build.props"); own=$version.build.$(sed -n 's|.*<PackedBuild>\(.*\)</PackedBuild>.*|\1|p' "$project/Directory.Build.props"); label=${2:-$own}
if [ "$label" = "$own" ]; then
  grep -q "WSL-Manager-$own-win-x64.zip" "$project/README.md" || { echo "The README names another archive than WSL-Manager-$own-win-x64.zip." >&2; exit 1; }
  python3 -B "$project/app/packages.py" --is "$copy/app/out/jsy.sha256" || { echo "This build has JSY Desktop $(head -1 "$copy/app/out/jsy.sha256"), not the release that Directory.Build.props and app/packages.py name. Build without JSY_DESKTOP, or give a label." >&2; exit 1; }
fi
python3 -B - "$copy" "$NUGET_PACKAGES" "$(realpath -m "$1")" "$label" "$version" "$project" "$HOME" <<'PY'
import hashlib, json, sys, zipfile
from pathlib import Path
copy, packages, folder, label, version = Path(sys.argv[1]), Path(sys.argv[2]), Path(sys.argv[3]), sys.argv[4], sys.argv[5]
build, program, top = copy / "app/out/app", "WSL Manager", "wsl-manager"
there = sorted(entry.name for entry in build.iterdir())
if there != ["App", "Data", program + ".exe"]: sys.exit("The build has to hold App, Data and the program. It has " + ", ".join(there) + ". Build it with the JSY Desktop that Directory.Build.props names.")
if any((build / "Data").iterdir()): sys.exit("Data is not empty in the build")
names = sorted(file.relative_to(build).as_posix() for file in build.rglob("*") if file.is_file())
# The parts of the program, from the list that .NET made for it, and .NET itself by the names of its folders.
used = {name.lower(): number for name, _, number in (library.partition("/") for library in json.loads((copy / f"app/out/obj/WslManager/Release/net10.0-windows/win-x64/{program}.deps.json").read_text())["libraries"])}
for part in ("Microsoft.NETCore.App", "Microsoft.WindowsDesktop.App"):
    number, = (entry.name for entry in (build / "App/runtime/shared" / part).iterdir()); used[f"{part}.runtime.win-x64".lower()] = number
if any("testing" in part or part == "checks" for part in used) or any("Testing" in name or "Checks" in name for name in names): sys.exit("A part of the checks is in the program")
# Each part with its licence, from exactly the packages of this build. An empty one has the licence of a part that is named. A new part stops here until somebody names its licence.
LICENCES = {"wsl manager": {"WSL Manager": copy / "LICENSE"}, "wslmanager.engine": {}, "wslmanager.engine.reference": {},
            "jsy.desktop.wpf": {"JSY Desktop": "LICENSE", "IBM Plex": "OFL.txt"}, "jsy.desktop.administrator": {},
            "microsoft.netcore.app.runtime.win-x64": {".NET": "LICENSE.TXT", ".NET notices": "THIRD-PARTY-NOTICES.TXT"}, "microsoft.windowsdesktop.app.runtime.win-x64": {"WPF": "LICENSE"}}
strange = sorted(set(used) - set(LICENCES))
if strange: sys.exit("Nobody has named the licence of: " + ", ".join(strange))
licences = {title: (file if isinstance(file, Path) else packages / package / used[package] / file).read_bytes() for package, texts in LICENCES.items() for title, file in texts.items()}
# What a person gets says its version, and nothing of the computer on which it was built.
main = (build / (program + ".exe")).read_bytes()
if (version + "\0").encode("utf-16le") not in main: sys.exit(f"The program is not {version}. Build it again.")
for name in names:
    data = (build / name).read_bytes(); plain = data.replace(b"\0", b"")
    for trace in {str(copy), sys.argv[6], sys.argv[7]}:
        if trace.encode() in data or trace.encode() in plain: sys.exit(f"{name} names the folder {trace}")
folder.mkdir(parents=True, exist_ok=True)
archive = folder / f"WSL-Manager-{label}-win-x64.zip"; size = 0; when = (2026, 12, 30, 0, 0, 0)
with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as package:
    # Each file has the same date, so the same build gives the same archive.
    for name, data in [*((name, (build / name).read_bytes()) for name in names), *((f"App/Licences/{title}.txt", text) for title, text in sorted(licences.items()))]:
        package.writestr(zipfile.ZipInfo(f"{top}/{name}", when), data, zipfile.ZIP_DEFLATED); size += len(data)
    empty = zipfile.ZipInfo(f"{top}/Data/", when); empty.external_attr = 0x10; package.writestr(empty, b"")
digest = hashlib.sha256(archive.read_bytes()).hexdigest()
(folder / "SHA256SUMS.txt").write_text(f"{digest}  {archive.name}\n")
print(f"{digest}  {archive.name}, {archive.stat().st_size / 1e6:.0f} MB, {size / 1e6:.0f} MB unpacked, {len(names)} files and {len(licences)} licences, program {hashlib.sha256(main).hexdigest()[:12]}")
PY
