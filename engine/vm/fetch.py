#!/usr/bin/env python3
"""The big files of a turn, loaded once on this PC: Ubuntu and CentOS as the engine would choose them now, each named by its SHA-256.
Debian stays out, so that the turn also tests a download. A file that is there and right is not loaded again, and an older one goes."""
import hashlib, json, re, subprocess, sys
from pathlib import Path
sys.dont_write_bytecode = True; sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from work import work
files = work / 'files'; files.mkdir(parents=True, exist_ok=True)
CURL = ['curl', '--disable', '--fail', '--silent', '--show-error', '--location', '--proto', '=https', '-A', 'curl', '--retry', '5', '--retry-all-errors']
CENTOS = 'https://mirror.stream.centos.org/SIGs/10-stream/altimages/images/wsl/x86_64/'
def text(address): return subprocess.run([*CURL, address], check=True, capture_output=True, text=True).stdout
def digest(path): return hashlib.file_digest(path.open('rb'), 'sha256').hexdigest()
every = json.loads(text('https://raw.githubusercontent.com/microsoft/WSL/master/distributions/DistributionInfo.json'))['ModernDistributions']
ubuntu = next(one for one in every['Ubuntu'] if one['Name'] == 'Ubuntu-26.04')['Amd64Url']
newest = max(re.findall(r'(?m)^([a-f0-9]{64})\s+\*?(CentOS-Stream-Image-WSL-Base\.x86_64-10-\d{12}\.wsl)\r?$', text(CENTOS + 'SHA256SUM')), key=lambda one: one[1])
wanted = {ubuntu['Sha256'].lower().removeprefix('0x'): ubuntu['Url'], newest[0]: CENTOS + newest[1]}
for old in files.glob('*.wsl'):
    if old.stem not in wanted: old.unlink()
for sha, address in wanted.items():
    path = files / (sha + '.wsl')
    if not path.exists() or digest(path) != sha:
        half = path.with_suffix('.half')
        subprocess.run([*CURL, '--continue-at', '-', '--output', str(half), address], check=True)
        if digest(half) != sha: half.unlink(); raise SystemExit('Not the right file: ' + address)
        half.rename(path)
    print(path.name, path.stat().st_size, address.rsplit('/', 1)[1], flush=True)
