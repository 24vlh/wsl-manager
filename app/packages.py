"""Fetches the release of JSY Desktop that belongs to this version, and checks its packages: packages.py FOLDER. Files that are there already are only checked.
packages.py --is FILE says whether the digests in FILE are those of this release. app/pack.sh asks that before it packs a version for other people."""
import hashlib
import re
import sys
from pathlib import Path
from urllib.request import urlopen

# The name of a package has the number of its build, the release has not.
VERSION = re.search(r'<JsyDesktop [^>]*>(.+?)</JsyDesktop>', (Path(__file__).resolve().parents[1] / 'Directory.Build.props').read_text())[1]
RELEASE = 'v' + VERSION.partition('.build.')[0]
# From SHA256SUMS.txt of the release.
DIGESTS = {
    'JSY.Desktop.Wpf': '081f2f2242848fccca764c53685e1c3066e9bdbcd8719c263b9736322727cba7',
    'JSY.Desktop.Testing': '297b74c4ceeca5a8782870deeb4b1df06056030e6ecb68ae8d180dadce750eed',
    'JSY.Desktop.Administrator': '581386fef895cc736c9b593968bc1c1f9944d3ad221daee786dde0a4544cc0ce',
}


def digest(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


if __name__ == '__main__':
    if sys.argv[1] == '--is':
        found = {name: sha for sha, name in (line.split() for line in Path(sys.argv[2]).read_text().splitlines())}
        sys.exit(found != {f'{name}.{VERSION}.nupkg': sha for name, sha in DIGESTS.items()})
    folder = Path(sys.argv[1])
    folder.mkdir(parents=True, exist_ok=True)
    for name, expected in DIGESTS.items():
        file = folder / f'{name}.{VERSION}.nupkg'
        if not file.exists():
            with urlopen(f'https://github.com/24vlh/jsy-desktop/releases/download/{RELEASE}/{file.name}', timeout=60) as response:
                data = response.read(16 << 20)
            if digest(data) != expected:
                sys.exit(f'{file.name} is not the package that this version expects. Nothing was kept.')
            file.write_bytes(data)
        elif digest(file.read_bytes()) != expected:
            sys.exit(f'{file} is not the package that this version expects. Remove it, and it is fetched again.')
