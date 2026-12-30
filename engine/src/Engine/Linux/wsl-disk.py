"""Connect, disconnect and format WSL data disks inside one Linux distribution.

WSL Disk Manager and scripts/disk use this same file unchanged. Windows attaches and
detaches the VHDX. This part recognises it by its VHDX identity, never by a device name.

A connected disk has one marked line in /etc/fstab, so it is mounted again when WSL wakes up
from idle: WSL attaches its earlier disks before Linux starts. A real start of WSL attaches
nothing. Linux then runs this file with "boot", which connects the disks that have Auto-mount
and removes what is left of the others.

A folder name is written down in a list before it is made and locked, and crossed out only
after it is free again. So whenever Linux or the PC stops in between, the next start knows
the name and finishes the work.
"""
import contextlib
import errno
import fcntl
import json
import os
from pathlib import Path
import pwd
import re
import shutil
import stat
import struct
import subprocess
import sys
import tempfile
import time
from uuid import UUID

ROOT = Path('/')
PROC = Path('/proc')
BLOCKS = Path('/sys/class/block')
TABLE = Path('/etc/fstab')
RUN = Path('/run')
SYSTEMD = Path('/run/systemd/system')
# mount and systemd ignore options that start with x- unless they know them.
MARK = 'x-wsl-disk='
MADE = 'x-wsl-disk-made='
SHELLS = 'bash', 'dash', 'fish', 'ksh', 'sh', 'tcsh', 'zsh'
BOOK = Path('/etc/wsl-disks.json')
NAMES = Path('/etc/wsl-disk-names.json')
CONF = Path('/etc/wsl.conf')
PROGRAM = Path('/usr/local/lib/wsl-disk.py')
UNIT = Path('/etc/systemd/system/wsl-disks.service')
WANTED = Path('/etc/systemd/system/sysinit.target.wants/wsl-disks.service')
COMMAND = f'/usr/bin/python3 -I -B {PROGRAM} boot'
# The first command in a new terminal waits until systemd is ready, and so for this service, but only for ten seconds.
# After them WSL opens the terminal without the disks and without a session of systemd. So this step has to be quick.
SERVICE = f'''[Unit]
Description=Connect WSL data disks
Documentation=file:{PROGRAM}
ConditionPathExists={PROGRAM}
DefaultDependencies=no
After=local-fs.target
Before=sysinit.target shutdown.target
Conflicts=shutdown.target

[Service]
Type=oneshot
ExecStart={COMMAND}
TimeoutStartSec=90

[Install]
WantedBy=sysinit.target
'''
# Folders that belong to Linux or a common program, even when they are empty.
STANDARD = 'afs cdrom efi initrd media misc mnt net nix opt selinux snap srv'.split()
DRAFT = '.wsl-disk-'  # The start of a file name that is not finished yet.
RESERVED = 'bin boot dev etc home lib lib32 lib64 libx32 proc root run sbin sys tmp usr var wsl'.split()


class Refusal(Exception):
    """facts go into the answer beside the message, for a program that shows them in its own way."""

    def __init__(self, code, message='', **facts):
        super().__init__(code)
        self.code, self.message, self.facts = code, message, facts


def require(condition, code, message=''):
    if not condition:
        raise Refusal(code, message)


def run(*command, timeout=60):
    return subprocess.run(command, stdin=subprocess.DEVNULL, capture_output=True, timeout=timeout,
                          env={'PATH': '/usr/sbin:/usr/bin:/sbin:/bin', 'LC_ALL': 'C'}, check=False)


def said(result):
    lines = result.stderr.decode(errors='replace').strip().splitlines()
    return re.sub(r'[^\x20-\x7e]', ' ', lines[0])[:200] if lines else 'no details'


def unwritten(result, folder):
    """A note if sync failed. Linux reports a lost write only once, so whoever asks must tell the user."""
    failed = result.returncode == 1 and said(result).startswith('sync: ')  # Not an error of nsenter.
    return [f'Linux could not confirm that everything was written to the disk at {folder}: {said(result)}. '
            'The files changed last may be missing or damaged, even if a check of the disk finds no errors.'] if failed else []


# Disks

def image_id(page):
    # The complete Microsoft T10 identifier is the VHDX's own virtual disk ID.
    if len(page) < 4 or page[1] != 0x83 or int.from_bytes(page[2:4], 'big') != len(page) - 4:
        return None
    ids, i = [], 4
    while i + 4 <= len(page):
        code, kind, _, size = page[i:i+4]
        value = page[i+4:i+4+size]
        if len(value) != size:
            return None
        if (code & 15, kind & 63, size) == (1, 1, 24) and value[:8] == b'MSFT    ':
            ids.append(UUID(bytes_le=value[8:]))
        i += size + 4
    return str(ids[0]) if i == len(page) and len(ids) == 1 and ids[0].int else None


def devices():
    """(name, number, sequence, image, capacity) for every whole disk in the WSL kernel."""
    found = []
    for entry in sorted(BLOCKS.iterdir()):
        if not re.fullmatch(r'(?:sd|vd|xvd)[a-z]+', entry.name) or (entry/'partition').exists():
            continue
        try:
            image = image_id((entry/'device/vpd_pg83').read_bytes())
        except OSError:
            image = None
        try:
            number, sequence = ((entry/part).read_text().strip() for part in ('dev', 'diskseq'))
            size = int((entry/'size').read_text()) * 512
        except FileNotFoundError:
            continue  # Detached while reading.
        require(sequence.isdecimal() and re.fullmatch(r'\d+:\d+', number), 'identity')
        found.append((entry.name, number, sequence, image, size))
    return found


def attached(image):
    found = [disk for disk in devices() if disk[3] == image]
    require(len(found) < 2, 'duplicate', 'Linux sees two attached disks with the same VHDX identity. Detach the copy first.')
    return found[0] if found else None


def raw(number):
    return os.makedev(*map(int, number.split(':')))


def check_device(disk, capacity):
    name, number, _, _, size = disk
    entry = BLOCKS / name
    info = os.stat('/dev/' + name, follow_symlinks=False)
    require(size == capacity and stat.S_ISBLK(info.st_mode) and info.st_rdev == raw(number), 'identity',
            'The attached disk does not match the VHDX file.')
    require((entry/'ro').read_text().strip() == '0', 'readonly', 'The disk is attached read-only.')
    require(not any((entry/'holders').iterdir()) and not any(entry.glob('*/partition')), 'filesystem',
            'The disk has partitions or belongs to a volume group. Only a whole ext4 disk is supported.')
    return '/dev/' + name


def probe(device):
    result = run('blkid', '-p', '-o', 'export', '--', device, timeout=15)
    require(result.returncode in (0, 2), 'filesystem', 'Linux could not read the disk: ' + said(result))
    return dict(line.split('=', 1) for line in result.stdout.decode(errors='replace').splitlines() if '=' in line)


def blank(device):
    """True if the disk holds nothing at its start, its end and the places of ext4's spare headers.

    A disk with a damaged first header looks empty to blkid and wipefs."""
    with open(device, 'rb') as file:
        size = file.seek(0, os.SEEK_END)
        spare = [group * 8 * block * block for block in (1024, 2048, 4096) for group in (1, 3, 5, 7, 9)]
        for start, length in [(0, 4 << 20), (max(0, size - (1 << 20)), 1 << 20), *((start, 4096) for start in spare if start < size)]:
            file.seek(start)
            if any(file.read(length)):
                return False
    return True


def ext4(device, uuid):
    data = probe(device)
    if not data:
        require(not blank(device), 'blank', 'The disk is empty. Format it before connecting it.')
        raise Refusal('filesystem', 'Linux finds no filesystem on this disk, but the disk is not empty. It may be damaged, so '
                      'do not format it if you need its files. Nothing was changed.')
    require(data.get('TYPE') == 'ext4' and 'PTTYPE' not in data and data.get('UUID'), 'filesystem',
            'The disk does not hold a single ext4 filesystem.')
    require(uuid in ('-', data['UUID']), 'filesystem',
            'The filesystem UUID differs from the saved one. This may be another disk or a replaced copy.')
    return data


def free(device):
    """Linux grants exclusive use only if no namespace and no other distribution mounts the disk."""
    for _ in range(12):
        try:
            os.close(os.open(device, os.O_RDONLY | os.O_EXCL | os.O_CLOEXEC))
            return True
        except OSError as error:
            if error.errno != errno.EBUSY:
                raise
        time.sleep(0.25)
    return False


def superblock(device):
    """How many errors Linux found while the disk was used, and whether an error makes it read-only. A check that only reads
    does not say this: it answers that all is well, and the mark stays until a repair."""
    with open(device, 'rb') as file:
        file.seek(1024)
        data = file.read(1024)
    state, reaction, count = (int.from_bytes(data[at:at + size], 'little') for at, size in ((58, 2), (60, 2), (404, 4)))
    return dict(errors=max(count, state >> 1 & 1), stops=reaction == 2)


def protect(device):
    """ext4 goes on writing after it found an error, unless the disk says otherwise. With this it becomes read-only at once, wherever
    it is mounted, by whom, and also after idle. Returns a note when Linux cannot write that down."""
    if superblock(device)['stops']:
        return []
    result = run('tune2fs', '-e', 'remount-ro', device) if shutil.which('tune2fs') else None
    return [] if result and not result.returncode else ['After an error on this disk Linux would go on writing to it. That could not be changed: ' +
                                                        (said(result) if result else 'tune2fs is missing. It belongs to e2fsprogs.')]


def damage(errors, stopped=False):
    """What to tell about a disk on which Linux found errors, or None."""
    return None if not errors else 'Linux found errors in the filesystem of this disk. ' + (
        'It takes no more changes, so nothing gets worse. ' if stopped else '') + 'Save the files that matter, then repair it before you go on.'


# Mounts

# Linux 6.15 and later leave "rw" on a disk that takes no more changes. Only one of these words of ext4 tells it: after an error, and after the drive went away.
STOPPED = {'emergency_ro', 'shutdown'}


def told(path):
    """What Linux says in a file of /proc. Read as text, Python would end a line at a carriage return too, and a folder name can hold one."""
    return path.read_bytes().decode(errors='replace')


def rows(text):
    """Every mount as (device number, folder on the disk, folder in Linux, filesystem, whether it takes changes).

    Linux puts one space between the fields and one line feed after each mount, and nothing else counts:
    a mount without a source, as containers have them, leaves its field empty, and names can hold other signs at which Python would cut."""
    found = []
    for line in filter(None, text.split('\n')):
        fields, filesystem = line.split(' - ', 1)
        _, _, number, root, folder, flags, *_ = fields.split(' ')
        kind, _, options = filesystem.split(' ')[:3]
        root, folder = (re.sub(r'\\([0-7]{3})', lambda m: chr(int(m[1], 8)), part) for part in (root, folder))
        options = set(options.split(','))
        found.append((number, root, folder, kind, 'rw' in flags.split(',') and 'rw' in options and not options & STOPPED))
    return found


class View:
    """One mount namespace. WSL's root mount is private, so each keeps its own copies."""

    def __init__(self, name, path):
        self.name, self.path, self.process = name, path, None
        self.main = self.wsl = self.container = False
        self.podman = None  # Its helper, when it runs in this view.

    def text(self):
        if self.process:
            return told(self.process/'mountinfo')
        result = run('nsenter', '--mount=' + str(self.path), 'cat', '/proc/self/mountinfo')
        require(result.returncode == 0, 'namespace', 'Linux could not read one of its mount views: ' + said(result))
        return result.stdout.decode(errors='replace')

    def rows(self):
        return rows(self.text())

    def locked(self):
        """An account made this view for itself. Linux then locks every mount that it was made with: nobody can unmount one alone, root neither."""
        try:
            handle = os.open(self.path, os.O_RDONLY)
        except OSError:
            return False  # Its last program ended meanwhile.
        try:
            account = fcntl.ioctl(handle, 0xb701)  # NS_GET_USERNS
            try:
                return not os.path.samestat(os.fstat(account), os.stat('/proc/self/ns/user'))
            finally:
                os.close(account)
        finally:
            os.close(handle)

    def follows(self, number):
        """Whether the disk goes from here by itself when it goes from the view that this one was copied from. That depends on the mount under it."""
        mounts = [(fields[0], fields[1], fields[2], fields[6:]) for fields in (line.split(' - ', 1)[0].split(' ') for line in self.text().split('\n') if line)]
        linked = {name for name, _, _, more in mounts if any(part.startswith('master:') for part in more)}
        return all(under in linked for _, under, device, _ in mounts if device == number)

    def stays(self, number):
        """Whether this view keeps the disk, whatever happens elsewhere."""
        return self.container or not self.wsl and self.locked() and not self.follows(number)

    def run(self, *command):
        return run('nsenter', '--mount=' + str(self.path), *command)


def is_windows(process):
    """WSL's file server. The real user is a Windows program such as Explorer or an editor."""
    return os.readlink(process/'exe') == '/init' and b'plan9' in (process/'cmdline').read_bytes()


def called(process):
    return re.sub('[^A-Za-z0-9._-]', '_', (process/'comm').read_text(errors='replace').strip())[:16]


# Rootless Podman starts one of these with its first command. It keeps a view with a copy of every disk of that moment, also after the last container.
PODMAN = 'catatonit', 'podman_pause'


def views():
    """The main view first, then WSL's other views, then those of services and containers.

    WSL separates normal and administrator programs. It holds both views open even when
    no program runs in them, so looking at programs alone would miss one."""
    main = View(os.readlink(PROC/'1/ns/mnt'), PROC/'1/ns/mnt')
    found = {main.name: main}
    main.main, main.wsl, main.process = True, True, PROC/'1'
    for process in sorted(PROC.glob('[0-9]*'), key=lambda p: int(p.name)):
        try:
            key = os.readlink(process/'ns/mnt')
            view = found.setdefault(key, View(key, process/'ns/mnt'))
            view.process = view.process or process
            if called(process) in PODMAN:
                view.podman = view.podman or process
            if os.readlink(process/'exe') != '/init':
                continue
            for handle in (process/'fd').iterdir():
                try:
                    key = os.readlink(handle)
                except OSError:
                    continue
                if key.startswith('mnt:['):
                    found.setdefault(key, View(key, handle)).wsl = True
        except (FileNotFoundError, ProcessLookupError, PermissionError):
            continue
    return sorted(found.values(), key=lambda view: (not view.main, not view.wsl))


def mounted(number):
    """[(view, row)] for every place in this distribution that mounts the disk."""
    found, main = [], None
    for view in views():
        try:
            table = view.rows()
        except (OSError, Refusal):
            if view.wsl:
                raise
            continue  # The program ended while reading.
        root = [row[0] for row in table if row[2] == '/'][-1:]
        main = main or root
        view.container = root != main
        found += [(view, row) for row in table if row[0] == number]
    return found


def holding(number):
    """The processes with an open file, a mapped file or their current folder on the disk."""
    device, found = raw(number), []
    mapped = '%02x:%02x' % (os.major(device), os.minor(device))
    for process in sorted(PROC.glob('[0-9]*'), key=lambda p: int(p.name)):
        try:
            hit = any(line.split(' ', 4)[3:4] == [mapped] for line in told(process/'maps').split('\n'))
            for file in [] if hit else [process/'cwd', process/'root', *(process/'fd').iterdir()]:
                try:
                    if file.stat().st_dev == device:
                        hit = True
                        break
                except OSError:
                    continue
            if hit:
                found.append(process)
        except OSError:
            continue
    return found


def begun(process):
    """[terminal, start] of a program. Its number and its start together name it for good, because Linux uses a number again."""
    parts = (process/'stat').read_text(errors='replace').rpartition(')')[2].split()
    return int(parts[4]), int(parts[19])


def is_terminal(process, name, terminal):
    """A shell in which somebody types. One that runs a script is an ordinary program, and nobody would find a window for it."""
    if not terminal or name not in SHELLS:
        return False
    rest = (process/'cmdline').read_bytes().split(b'\0')[1:-1]
    while rest and rest[0].startswith(b'-'):
        rest = rest[2 if rest[0] in (b'--rcfile', b'--init-file') else 1:]
    return not rest


def works_in(process, number):
    """The folder on the disk that the program works in, or the one of a file that it has open."""
    for file in process/'cwd', process/'root', *(process/'fd').iterdir():
        with contextlib.suppress(OSError):
            if file.stat().st_dev == raw(number):
                place = os.readlink(file)
                return place if file.is_dir() else os.path.dirname(place)
    return ''


def runs_as(process):
    """Who started a program. In a view of its own it can look like root, but not from here."""
    return owner(int(re.search(r'^Uid:\s+(\d+)', told(process/'status'), re.M)[1]))


def containers(person):
    """The names of the containers that run under an account. Beside each runs a conmon of Podman, which was given the name."""
    found = set()
    for process in PROC.glob('[0-9]*'):
        with contextlib.suppress(OSError):  # It ended meanwhile.
            if called(process) == 'conmon' and runs_as(process) == person:
                words = told(process/'cmdline').split('\0')
                name = next((after for word, after in zip(words, words[1:]) if word in ('-n', '--name')), '')
                found.add(re.sub('[^A-Za-z0-9._-]', '_', name) or 'one without a name')
    return sorted(found)


def holders(number, places=(), stuck=None):
    """Everything that keeps the disk from leaving, each once: id, start, name, kind, place and since. Looking changes nothing.

    kind says what the person can do. A program is closed, in its terminal when it is one, and windows only in Windows.
    A container is stopped where it was started. It counts with its first program, also when no file is open.
    copy is a program that only keeps a copy of the disk, and podman one that does it for containers. Both have their words, and podman the containers that run.
    stuck is a view in which Linux could not unmount the disk.
    """
    on = int(re.search(r'^btime (\d+)', (PROC/'stat').read_text(), re.M)[1])
    found, keeping = {}, []
    inside = {view.name for view, _ in places if view.container}
    helpers = {view.podman.name for view, _ in places if view.podman and not view.container}
    for view, row in places:
        if view.process and view.stays(number):
            keeping.append((view.process if view.container else view.podman or view.process, row[2], 'copy'))
        elif view.process and view is stuck and not view.wsl:
            keeping.append((view.process, row[2], 'program'))
    for process, place, kind in [*((process, '', '') for process in holding(number)), *keeping]:
        with contextlib.suppress(OSError):  # It ended meanwhile.
            if is_windows(process):  # A Windows program reaches the files through WSL. Only Windows can end it.
                found.setdefault(0, dict(id=0, start=0, name='Windows', kind='windows', place='', since=0))
                continue
            if int(process.name) in found:
                continue
            name, (terminal, start) = called(process), begun(process)
            kind = ('podman' if process.name in helpers else 'container' if os.readlink(process/'ns/mnt') in inside else
                    kind or ('terminal' if is_terminal(process, name, terminal) else 'program'))
            item = dict(id=int(process.name), start=start, name=name, kind=kind, place=place or works_in(process, number), since=on + start // os.sysconf('SC_CLK_TCK'))
            if kind == 'podman':
                person = runs_as(process)
                item['containers'] = running = containers(person)
                item['words'] = (f'Podman still holds this disk with its helper {name} ({process.name}). Run this in Linux as {person}: podman system migrate. ' +
                                 (f'It stops the containers of {person} that run now: {names(running)}.' if running else f'No container of {person} runs, so nothing is lost.') + ' Then disconnect again.')
            elif kind == 'copy':
                item['words'] = (f'{name} ({process.name}) keeps a copy of this disk from the time it started, and Linux lets nobody else remove that. '
                                 f'Close {name}, then disconnect again.')
            found[item['id']] = item
    return list(found.values())


def names(programs):
    more = len(programs) - 5
    return ', '.join(programs[:5]) + (f' and {more} more' if more > 0 else '')


def in_use(found):
    """Who holds the disk and the way out, in words. The list is the same that a program gets."""
    busy = ['a Windows program with a folder or file open there' if item['kind'] == 'windows' else f'{item["name"]} ({item["id"]})' for item in found if 'words' not in item]
    return ' '.join([*([f'In use by {names(busy)}. Close the program or leave the folder, then disconnect again.'] if busy else []), *(item['words'] for item in found if 'words' in item)])


# The mount folder

def check_name(folder):
    parts = folder.split('/')
    require(len(folder) <= 240 and re.fullmatch(r'(/[A-Za-z0-9_][A-Za-z0-9_.-]*)+', folder)
            and parts[1] not in RESERVED and folder not in ('/mnt', '/media', '/opt', '/srv')
            and (parts[1] != 'mnt' or (len(parts[2]) > 1 and not parts[2].startswith('wsl'))), 'path',
            'Choose a folder such as /data or /srv/data. System folders and Windows drive folders are not allowed.')


def check_overlap(folder, table):
    for _, _, other, *_ in table:
        require(other == '/' or (other != folder and not other.startswith(folder + '/')
                                 and not folder.startswith(other + '/')), 'occupied',
                f'Another disk or service is mounted at {other}.')


def check_folder(folder):
    """The missing parts of the folder, after proving that the path to it is safe and that it is empty."""
    current, missing = ROOT, []
    for part in folder.split('/')[1:]:
        current /= part
        try:
            info = current.lstat()
        except FileNotFoundError:
            missing.append(current)
            continue
        # The last folder may belong to someone else, because it is locked before the disk covers it.
        require(stat.S_ISDIR(info.st_mode) and (current == ROOT/folder[1:] or for_root(info)), 'folder',
                f'{current} must be a normal folder owned by root that others cannot change.')
    require(missing or not any(current.iterdir()), 'occupied',
            f'{folder} already contains files. Move them or choose another folder.')
    return missing


def for_root(info):
    return info.st_uid == ROOT.stat().st_uid and not info.st_mode & 0o022


@contextlib.contextmanager
def beneath(folder):
    """The mount folder itself, also while a disk covers it. A copy of the root mount holds no other mounts."""
    import ctypes
    calls = ctypes.CDLL(None, use_errno=True)
    root = calls.syscall(428, -100, os.fsencode(ROOT), 1 | os.O_CLOEXEC)  # open_tree(AT_FDCWD, ROOT, OPEN_TREE_CLONE)
    if root < 0:
        raise OSError(ctypes.get_errno(), 'open_tree')
    try:
        handle = os.open(folder[1:], os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=root)
        try:
            yield handle
        finally:
            os.close(handle)
    finally:
        os.close(root)


def seal(folder, wanted):
    """Lock the empty folder under the disk, or unlock it. Returns whether that worked.

    After a real start it takes a moment until the disk is back, and Windows Explorer does not
    wait for it. A file written into the folder in that moment would vanish under the disk.
    """
    try:
        with beneath(folder) as handle:
            old = struct.unpack('i4x', fcntl.ioctl(handle, 0x80086601, bytes(8)))[0]  # FS_IOC_GETFLAGS
            new = old | 0x10 if wanted else old & ~0x10  # FS_IMMUTABLE_FL
            if new != old:
                fcntl.ioctl(handle, 0x40086602, struct.pack('i4x', new))  # FS_IOC_SETFLAGS
        return True
    except (OSError, ImportError):
        return False


def hidden(folder):
    """True if files lie in the folder under the disk. They were written while the disk was missing."""
    try:
        with beneath(folder) as handle:
            return bool(os.listdir(handle))
    except (OSError, ImportError):
        return False


def content(path):
    return path.read_bytes().decode('utf-8', 'surrogateescape')


# The start rule in /etc/fstab

def new_rule(image, uuid, folder, made=0):
    # nofail and the short wait let Linux start without the disk. The last mark counts the folders made for it.
    made = f',{MADE}{made}' if made > 1 else ''
    return f'UUID={uuid} {folder} ext4 nodev,nosuid,nofail,x-systemd.device-timeout=1s,{MARK}{image}{made} 0 0\n'


def folders_made(text, rule):
    found = re.search(MADE + r'(\d+)', text.splitlines()[(rule[0] + rule[1]) // 2])
    return int(found[1]) if found else 1


def read_table():
    try:
        require(stat.S_ISREG(TABLE.lstat().st_mode), 'fstab', '/etc/fstab is not a normal file.')
        return content(TABLE)
    except FileNotFoundError:
        return None


def rules(text):
    """(first line, last line, source, folder, image) for each entry. Only managed entries have an image.

    An entry wrapped in BEGIN WSL and END WSL comments counts as managed too, with both comments."""
    found, begin, lines = [], None, (text or '').splitlines()
    for number, line in enumerate(lines):
        fields = line.split()
        if line.startswith('# BEGIN WSL '):
            begin = number
        elif line.startswith('# END WSL '):
            begin = None
        elif fields and not fields[0].startswith('#'):
            require(len(fields) >= 3, 'fstab', f'Line {number + 1} of /etc/fstab is incomplete.')
            image = next((part[len(MARK):] for part in (fields[3] if len(fields) > 3 else '').split(',')
                          if part.startswith(MARK)), None)
            first, last = number, number
            if begin == number - 1 and number + 1 < len(lines) and \
                    lines[number+1] == lines[begin].replace('# BEGIN', '# END', 1):
                first, last, image = begin, number + 1, image or '-'
            found.append((first, last, fields[0].replace('"', '').replace("'", ''), fields[1], image))
    return found


def names_disk(source, uuid, label):
    key, _, value = source.partition('=')
    if source.startswith('/dev/disk/by-'):
        key, value = source[len('/dev/disk/by-'):].split('/', 1)
    return key.lower() == 'uuid' and value.lower() == uuid or bool(label) and key.lower() == 'label' and value == label


def replace(path, text, mode=0o644):
    """Write a file in one step and keep the owner and rights of an existing one."""
    path.parent.mkdir(parents=True, exist_ok=True)
    handle, name = tempfile.mkstemp(prefix=DRAFT, dir=path.parent)
    try:
        with open(handle, 'w', encoding='utf-8', errors='surrogateescape', newline='') as file:
            file.write(text)
            file.flush()
            try:
                info = path.stat()
                os.fchown(handle, info.st_uid, info.st_gid)
                mode = stat.S_IMODE(info.st_mode)
            except FileNotFoundError:
                pass
            os.fchmod(handle, mode)
            os.fsync(handle)
        os.replace(name, path)
        folder = os.open(path.parent, os.O_RDONLY | os.O_DIRECTORY)
        os.fsync(folder)
        os.close(folder)
    finally:
        Path(name).unlink(missing_ok=True)


def change_table(before, drop, add=''):
    """Replace /etc/fstab in one step. Every line outside the dropped rules stays as it was."""
    lines = (before or '').splitlines(keepends=True)
    for first, last, *_ in reversed(drop):
        del lines[first:last+1]
    # A changed rule keeps its place, because a later line may need this disk.
    place = drop[0][0] if drop else len(lines)
    if add and place and not lines[place-1].endswith('\n'):
        lines[place-1] += '\n'
    after = ''.join(lines[:place] + [add] + lines[place:])
    if after == (before or ''):
        return
    require(read_table() == before, 'fstab', '/etc/fstab changed at the same time. Try again.')
    replace(TABLE, after)
    if SYSTEMD.exists():
        run('systemctl', 'daemon-reload')


# Auto-mount and the step at the start of Linux

def boot_id():
    return (PROC/'sys/kernel/random/boot_id').read_text().strip()


def read_book():
    """{'disks': [{image, uuid, folder, path, paused}], 'session': {boot, witness} or None}"""
    try:
        book = json.loads(BOOK.read_text(encoding='utf-8'))
        for item in book['disks']:
            require(all(isinstance(item[key], str) for key in ('image', 'uuid', 'folder', 'path')), 'book')
        return dict(disks=book['disks'], session=book.get('session'))
    except FileNotFoundError:
        return dict(disks=[], session=None)
    except (ValueError, KeyError, TypeError, Refusal):
        raise Refusal('book', f'{BOOK} is damaged. Correct or delete it, then set Auto-mount again.') from None


def write_book(book):
    if book['disks']:
        replace(BOOK, json.dumps(dict(about='WSL data disks with Auto-mount. Change this with the disk tool.', **book),
                                 indent=1, ensure_ascii=False) + '\n')
    else:
        BOOK.unlink(missing_ok=True)


def listed(book, image):
    return next((item for item in book['disks'] if item['image'] == image), None)


def read_names():
    """[{folder, made, image, files}] for every folder that this file made and locked for a disk."""
    try:
        names = json.loads(NAMES.read_text(encoding='utf-8'))['names']
        return [name for name in names if isinstance(name['folder'], str) and isinstance(name['made'], int) and isinstance(name['image'], str)]
    except (FileNotFoundError, ValueError, KeyError, TypeError):
        return []  # A damaged list must not stop a disconnect. The search for locked folders finds the same names.


def write_names(names):
    if names:
        replace(NAMES, json.dumps(dict(about='Folder names reserved for WSL data disks. The disk tool frees them.', names=names), indent=1, ensure_ascii=False) + '\n')
    else:
        NAMES.unlink(missing_ok=True)


def inside(folder):
    """What lies in the folder. Something else in its place counts as content too."""
    place = ROOT/folder[1:]
    if place.is_dir() and not place.is_symlink():
        return sorted(os.listdir(place))
    return [place.name] if os.path.lexists(place) else []


def reserve(folder, made, image):
    """Write the name down before anything is made, so that no locked folder can be forgotten."""
    write_names([name for name in read_names() if name['folder'] != folder] + [dict(folder=folder, made=max(made, 1), image=image)])


def release(folder, made=1):
    """Remove the folder, then cross out its name. Returns False if it has files. Then the name stays with that note."""
    names = read_names()
    name = next((name for name in names if name['folder'] == folder), None)
    gone = remove_folder(folder, max(made, name['made'] if name else 1))
    if name and gone:
        write_names([other for other in names if other is not name])
    elif name and not name.get('files') and inside(folder):
        name['files'] = True
        write_names(names)
    return gone


def boot_command(text, add):
    """wsl.conf with or without our start command. Someone else's command always stays."""
    lines = [line for line in (text or '').splitlines(keepends=True) if line.strip() != 'command=' + COMMAND]
    section, header, taken = '', None, False
    for number, line in enumerate(lines):
        words = line.split('#')[0].strip()
        if words.startswith('['):
            section = words.strip('[] ').lower()
            header = number if section == 'boot' and header is None else header
        elif section == 'boot' and words.partition('=')[0].strip().lower() == 'command':
            taken = True
    if add and not taken:
        if lines and header in (None, len(lines) - 1) and not lines[-1].endswith('\n'):
            lines[-1] += '\n'
        if header is None:
            lines += ['[boot]\n', f'command={COMMAND}\n']
        else:
            lines.insert(header + 1, f'command={COMMAND}\n')
    elif not add and header == len(lines) - 1 and lines != (text or '').splitlines(keepends=True):
        del lines[header]  # The section was added with the command.
    return ''.join(lines)


def foreign_command():
    """True if wsl.conf runs another command at the start, so that ours had no place there."""
    return CONF.exists() and COMMAND not in content(CONF) and boot_command(content(CONF), True) == content(CONF)


def check_start():
    # Without systemd and without the command nothing would connect the disk.
    require(SYSTEMD.exists() or not foreign_command(), 'start', 'Auto-mount cannot work here yet. This distribution has no systemd, and '
            f'/etc/wsl.conf already runs another [boot] command. Add this to that command first: {COMMAND}')


def start_notes():
    return [f'If Windows Explorer starts Linux, this disk returns only after you open a terminal, because /etc/wsl.conf already runs '
            f'another [boot] command. To change that, add this to the command: {COMMAND}'] if foreign_command() else []


def install(wanted):
    """Put the start step into Linux, or remove every trace of it after the last disk.

    The program goes in first and out last, so that no start command ever points to a missing file."""
    old = content(CONF) if CONF.exists() else ''
    new = boot_command(old, wanted)
    if wanted:
        source = (globals().get('SOURCE') or Path(__file__).read_bytes()).decode()
        if [content(path) if path.exists() else None for path in (PROGRAM, UNIT)] != [source, SERVICE]:
            replace(PROGRAM, source, 0o755)
            replace(UNIT, SERVICE)
        if not WANTED.is_symlink():
            WANTED.parent.mkdir(parents=True, exist_ok=True)
            WANTED.symlink_to(UNIT)
    if new != old:
        # Without systemd, and when Windows Explorer starts Linux, only this command runs.
        if new:
            replace(CONF, new)
        else:
            CONF.unlink()
    if not wanted:
        for path in (WANTED, UNIT, PROGRAM):
            path.unlink(missing_ok=True)


def tidy():
    for folder in {path.parent for path in (TABLE, BOOK, NAMES, CONF, PROGRAM, UNIT)}:
        for draft in folder.glob(DRAFT + '*'):
            draft.unlink(missing_ok=True)  # Linux stopped while writing it.
    # A folder with files waits for a person, so the start step has nothing left to do for it.
    install(bool(read_book()['disks']) or any(not name.get('files') for name in read_names()) or any(rule[4] for rule in rules(read_table())))


def windows_tool():
    for _, _, folder, kind, _ in rows(told(PROC/'1/mountinfo')):
        path = Path(folder)/'Windows/System32/wsl.exe'
        if kind in ('9p', 'drvfs', 'virtiofs') and path.is_file():
            return path
    raise Refusal('interop', 'Linux does not see the Windows system drive, so it cannot ask Windows for the disk.')


def ask_windows(*arguments, limit=60):
    """Attach or detach a VHDX from inside Linux. WSL is free to do so once this distribution runs."""
    program = windows_tool()
    link = RUN/'WSL/1_interop'
    for _ in range(40):
        if link.exists():
            break
        time.sleep(0.25)
    try:
        result = subprocess.run(['/init', str(program), 'wsl.exe', *arguments], cwd=program.parent,
                                stdin=subprocess.DEVNULL, capture_output=True, timeout=limit, check=False,
                                env={'PATH': '/usr/bin:/bin', 'WSL_INTEROP': str(link), 'WSL_UTF8': '1', 'WSLENV': 'WSL_UTF8'})
    except subprocess.TimeoutExpired:
        raise Refusal('attach', f'Windows did not answer within {limit} seconds about {arguments[1]}.') from None
    text = (result.stdout + result.stderr).replace(b'\0', b'').decode(errors='replace')
    return result.returncode, ' '.join(text.split())[:300]


FAULTS = Refusal, OSError, subprocess.TimeoutExpired


def explain(error):
    return getattr(error, 'message', '') or (f'Linux did not finish {error.cmd[0]} in time.' if hasattr(error, 'cmd') else str(error))


def attach(items):
    """Attach the files of these disks. Returns what went wrong, by image.

    Windows hears about all of them at once. One after another took 20 seconds for three disks at a slow start,
    and then WSL had already opened the terminal without them."""
    from concurrent.futures import ThreadPoolExecutor
    began, problems = time.monotonic(), {item['image']: 'The place of the file is not known. Connect the disk once from Windows.' for item in items if not item['path']}
    before, expected = {disk[2] for disk in devices()}, {item['image'] for item in items}
    left = [item for item in items if item['path']]

    def ask(item, limit):
        try:
            return ask_windows('--mount', item['path'], '--vhd', '--bare', limit=limit)
        except FAULTS as error:
            return None, explain(error)
    for limit in 60, 40:
        if not left:
            break
        with ThreadPoolExecutor(len(left)) as pool:
            answers = dict(zip((item['image'] for item in left), pool.map(ask, left, [limit] * len(left))))
        taken = any(answer[0] == 0 for answer in answers.values())
        for turn in range(40 if taken else 4):
            here = devices()
            left = [item for item in left if not any(disk[3] == item['image'] for disk in here)]
            waiting = [item for item in left if answers[item['image']][0] == 0]
            strangers = [disk for disk in here if disk[3] and disk[2] not in before and disk[3] not in expected]
            if not left or turn > 3 and len(strangers) >= len(waiting):
                break  # Everything is here, or other disks arrived instead. Do not keep Linux waiting.
            time.sleep(0.25)
        again = []
        for item in left:
            code, text = answers[item['image']]
            if code is None:
                problems[item['image']] = text
            elif 'FILE_NOT_FOUND' in text or 'PATH_NOT_FOUND' in text:
                problems[item['image']] = f'Windows found no file at {item["path"]}. If you moved it, connect it from its new place.'
            elif code:
                problems[item['image']] = f'WSL could not attach {item["path"]}. {text}'
                again.append(item)
            else:
                problems[item['image']] = f'The file at {item["path"]} is not the disk that was connected before.'
                with contextlib.suppress(*FAULTS):
                    ask_windows('--unmount', item['path'])  # Another disk now has this name. Do not hold its file.
        # Right after a stop Windows can still hold a file, and a busy WSL refuses for a moment. Once more, while there is time.
        left = again if time.monotonic() - began < 20 else []
        if left:
            time.sleep(1)
    here = {disk[3] for disk in devices()}
    return {image: text for image, text in problems.items() if image not in here}


def seen(image):
    try:
        return bool(attached(image))
    except Refusal:
        return True  # Attached twice. The next step says so.


def boot():
    """Runs once at every start of this distribution, however it was started."""
    note = RUN/'wsl-disk-boot.json'
    if note.exists():
        return {}
    problems, book, now = {}, read_book(), boot_id()
    # A disk that you disconnected stays away until WSL really starts again. A small marker
    # disk, attached at that moment, comes back after idle but not after a real start.
    session = book['session']
    marker = session and session.get('witness')
    known = [rule[4] for rule in rules(read_table()) if rule[4] not in (None, '-')]
    if any(not seen(image) for image in [*known, *([marker] if marker else [])]):
        time.sleep(0.5)  # The kernel may still be finding the disks.
    same = bool(session) and (session['boot'] == now or bool(marker and seen(marker)))
    book['session'] = dict(session, boot=now) if same else None
    for item in book['disks']:
        if not same:
            item.pop('paused', None)
    if session:
        write_book(book)
    for image in dict.fromkeys(known):
        disk = None
        try:
            before, disk = read_table(), attached(image)
            own = [rule for rule in rules(before) if rule[4] == image]
            if disk:
                connect(image, disk[4], own[0][3], own[0][2].partition('=')[2])
            else:
                forget(before, own, [rule[3] for rule in own])
        except FAULTS as error:
            if disk or not listed(book, image):  # Otherwise its name could not be freed, but the disk may still come back.
                problems[image] = explain(error)
    with contextlib.suppress(*FAULTS):
        finish()  # Whatever is wrong here, the disks with Auto-mount still have to come back.
    away = []
    for item in book['disks']:
        if item.get('paused') or item['image'] in problems:
            continue
        try:
            if not attached(item['image']):
                away.append(item)
        except FAULTS as error:
            problems[item['image']] = explain(error)
    try:
        problems.update(attach(away))
    except FAULTS as error:
        problems.update({item['image']: explain(error) for item in away})
    for item in book['disks']:
        if item.get('paused') or item['image'] in problems:
            continue
        try:
            connect(item['image'], attached(item['image'])[4], item['folder'], item['uuid'])
        except FAULTS as error:
            problems[item['image']] = explain(error)
    note.write_text(json.dumps(problems))
    tidy()
    for text in problems.values():
        print(text, file=sys.stderr)
    return {}


def finish():
    """Free the names of a connect or disconnect that stopped halfway. Their disk has no line and is not mounted."""
    ruled = {os.path.normpath(rule[3]) for rule in rules(read_table())}
    for name in read_names():
        folder = name['folder']
        with contextlib.suppress(*FAULTS):  # The name stays in the list, and the next time tries again.
            if folder not in ruled and not (name.get('files') and inside(folder)) and not covered(folder):
                release(folder)


def covered(folder):
    return next((row for view in views() if view.wsl for row in view.rows() if row[2] == folder), None)


def auto_mount(image, wanted, path=''):
    """Change the flag of a known disk. It belongs to this disk, distribution and folder."""
    book = read_book()
    item = listed(book, image)
    if wanted:
        check_start()
        rule = next((rule for rule in rules(read_table()) if rule[4] == image), None)
        disk = attached(image)
        if disk and not rule:
            # Something else mounted it, so there is no rule. Take over the mount as it is.
            folder = next((row[2] for view, row in mounted(disk[1]) if view.main and row[1] == '/'), None)
            if folder:
                return connect(image, disk[4], folder, '-', 'on', path)
        if rule and disk:
            fresh = dict(image=image, uuid=rule[2].partition('=')[2], folder=rule[3], path=path or (item or {}).get('path', ''))
            book['disks'] = [entry for entry in book['disks'] if entry is not item] + [fresh]
        else:
            require(item, 'missing', 'Connect the disk first. Auto-mount needs to know its folder.')
            item['path'] = path or item['path']
    else:
        book['disks'] = [entry for entry in book['disks'] if entry is not item]
    write_book(book)
    tidy()
    return dict(state='auto', auto=wanted, notes=start_notes() if wanted else [])


# Actions

def mount(view, device, folder, number):
    # systemd may mount a returning disk by its rule at the same moment.
    here = (number, '/', folder)
    if any(row[:3] == here for row in view.rows()):
        return False
    result = view.run('mount', '-i', '-t', 'ext4', '-o', 'rw,nodev,nosuid', '--', device, folder)
    if result.returncode and any(row[:3] == here for row in view.rows()):
        return False
    require(result.returncode == 0, 'mount', 'Linux could not mount the disk: ' + said(result))
    return True


def connect(image, capacity, folder, uuid, auto='keep', path=''):
    check_name(folder)
    disk = attached(image)
    require(disk, 'missing', 'The disk is not attached to WSL.')
    device, number = check_device(disk, capacity), disk[1]
    data = ext4(device, uuid)
    uuid = data['UUID']
    with contextlib.suppress(*FAULTS):
        finish()  # An earlier stop may still hold the folder.
    before, book = read_table(), read_book()
    if auto == 'on':
        check_start()
    old = []
    for rule in rules(before):
        same = rule[4] == image or names_disk(rule[2], uuid, data.get('LABEL'))
        if same and rule[4]:
            old.append(rule)
        else:
            require(not rule[4] or os.path.normpath(rule[3]) != folder, 'occupied',
                    f'Another disk uses {folder}. Disconnect it first, or choose another folder.')
            require(not same and os.path.normpath(rule[3]) != folder, 'fstab',
                    f'Line {rule[0] + 1} of /etc/fstab already uses this disk or folder. Remove that line, then connect again.')
    places = mounted(number)
    # Normal and administrator programs need their own mount. One of them may already have it.
    ready = {view.name for view, row in places if view.wsl and row[1:3] == ('/', folder)}
    for view, row in places:
        # Folders of this disk that you bound to other places do not matter while the disk itself is in place.
        require(not view.wsl or ready, 'elsewhere', f'The disk is already mounted at {row[2]}. Disconnect it first.')
    require(places or free(device), 'other', 'Another WSL distribution uses this disk. Disconnect it there first.')
    targets = [view for view in views() if view.wsl and view.name not in ready]
    made, done, earlier = [], [], read_names()
    try:
        for view in targets:
            check_overlap(folder, view.rows())
        missing = [] if ready else check_folder(folder)
        # The folders made on the way count from the first attempt, also when it stopped halfway.
        count = max([len(missing), *(folders_made(before, rule) for rule in old if rule[3] == folder),
                     *(name['made'] for name in earlier if name['folder'] == folder)])
        install(True)  # First, so that the next start can clean up after everything that follows.
        reserve(folder, count, image)
        if not ready:
            for part in missing:
                made.append(part)
                part.mkdir(mode=0o755)
            place, locked = ROOT/folder[1:], seal(folder, True)
            require(locked or for_root(place.stat()), 'folder', f'{folder} must belong to root, and others must not be able to change it.')
            require(not any(place.iterdir()), 'occupied', f'{folder} already contains files. Move them or choose another folder.')
        else:
            # This tool or something else mounted it. After a real start nothing may lie in its way.
            require(auto != 'on' or not hidden(folder), 'occupied', f'Auto-mount cannot work yet. {folder} holds files that were written '
                    'while the disk was missing, and the disk hides them now. Disconnect the disk, move those files, then connect it again.')
            seal(folder, True)
        errors = superblock(device)['errors']
        care = [] if places else protect(device)  # Linux takes this only from a disk that nothing mounts.
        for view in targets:
            if mount(view, device, folder, number):
                done.append(view)
        for view, row in mounted(number):
            require(not view.wsl or row[2] != folder or row == (number, '/', folder, 'ext4', True), 'readonly',
                    damage(errors, True) or 'Linux mounted the disk read-only. Check the filesystem before using it.')
        require(attached(image) == disk, 'identity', 'The disk changed while connecting it.')
        change_table(before, old, new_rule(image, uuid, folder, count))
        for rule in old:
            if rule[3] != folder:
                with contextlib.suppress(*FAULTS):  # The disk is connected. The next look frees the earlier name.
                    release(rule[3], folders_made(before, rule))
    except BaseException:
        for view in reversed(done):
            view.run('umount', '-i', '--', folder)
        if not ready:
            seal(folder, False)
        for part in reversed(made):
            try:
                part.rmdir()
            except OSError:
                pass
        with contextlib.suppress(OSError, Refusal):
            if ready or not os.path.lexists(ROOT/folder[1:]):
                write_names(earlier)
            tidy()
        raise
    # One folder belongs to one disk. An earlier disk must not come back in place of this one.
    item = listed(book, image)
    others = [entry for entry in book['disks'] if entry is not item and entry['folder'] == folder]
    wanted = [entry for entry in book['disks'] if entry is not item and entry not in others]
    if auto == 'on' or item and auto != 'off':
        wanted.append(dict(image=image, uuid=uuid, folder=folder, path=path or (item or {}).get('path', '')))
    if wanted != book['disks']:
        book['disks'] = wanted
        write_book(book)
    on = bool(listed(book, image))
    notes = [f'Auto-mount was turned off for {entry["path"] or "another disk"}, because it used {folder} too.' +
             ('' if on else ' It is not on for this disk.') for entry in others]
    return dict(state='connected', folder=folder, uuid=uuid, label=data.get('LABEL', ''), auto=on,
                notes=[*filter(None, [damage(errors)]), *care, *notes, *(start_notes() if on else [])])


def put_back(removed, device, folder):
    for view, (_, root, target, *_) in reversed(removed):
        if root == '/':
            view.run('mount', '-i', '-t', 'ext4', '-o', 'rw,nodev,nosuid', '--', device, target)
        else:
            view.run('mount', '--bind', '--', folder + root, target)


def remove_folder(path, made):
    """Remove an empty folder and the empty ones made on the way to it. Returns False if it has content."""
    place = ROOT/path[1:]
    seal(path, False)
    try:
        place.rmdir()  # Removes only an empty folder.
    except FileNotFoundError:
        pass
    except OSError:
        return False
    with contextlib.suppress(OSError):
        for parent in list(place.parents)[:made - 1]:
            parent.rmdir()
    return True


def forget(before, own, folders, uuid='', label=''):
    """Remove the rules and the empty folders. Returns the folders kept and the lines someone else wrote."""
    made = {os.path.normpath(rule[3]): (folders_made(before, rule), rule[4]) for rule in own}
    noted = {name['folder'] for name in read_names()}
    for path in made.keys() - noted:  # An earlier version connected it and kept no list.
        install(True)
        reserve(path, *made[path])
    change_table(before, own)
    kept = []
    for path in dict.fromkeys(map(os.path.normpath, folders)):
        if not release(path, made.get(path, (1,))[0]):
            kept.append(path)
    return kept, [rule[0] + 1 for rule in rules(read_table()) if names_disk(rule[2], uuid, label)] if uuid else []


def disconnect(image, capacity):
    disk = attached(image)
    before, book = read_table(), read_book()
    table = rules(before)
    label = uuid = ''
    places, notes = [], []
    if disk:
        device, number = check_device(disk, capacity), disk[1]
        data = probe(device)
        uuid, label = data.get('UUID', ''), data.get('LABEL', '')
        places = mounted(number)
        require(not any(row[2] == '/' for _, row in places), 'identity', 'This is a system disk.')
    own = [rule for rule in table if rule[4] == image or rule[4] and names_disk(rule[2], uuid, label)]
    folders = [row[2] for view, row in places if view.wsl and row[1] == '/'] + [rule[3] for rule in own] + \
              [name['folder'] for name in read_names() if name['image'] == image]
    folder = folders[0] if folders else None
    if disk:
        if found := holders(number, places):
            raise Refusal('busy', in_use(found), programs=found)
        # What is left there goes along with ours, and Linux would refuse to unmount it alone.
        linked = {view.name for view, _ in places if not view.wsl and view.locked()}
        try:
            for view, row in places[:1]:
                notes = unwritten(view.run('sync', '-f', '--', row[2]), row[2])  # Only this disk. Others may be busy for long.
        except subprocess.TimeoutExpired:
            raise Refusal('busy', 'Linux is still writing to this disk. Nothing was changed. Wait a little, then disconnect again.') from None
        # Bind mounts first, then copies kept by services, then WSL's views, the main one last.
        # Within each group the newest mount goes first, because it may lie inside an older one.
        removed = []
        for view, row in sorted(reversed(places), key=lambda place: (place[1][1] == '/', place[0].wsl, place[0].main)):
            if view.name in linked:
                continue
            try:
                result = view.run('umount', '-i', '--', row[2])
                problem = said(result) if result.returncode else None
            except subprocess.TimeoutExpired:
                problem = 'it took more than 60 seconds'
            if problem:
                found = holders(number, places, stuck=view)
                put_back(removed, device, folder)
                raise Refusal('busy', ' '.join([in_use(found) or f'Linux could not unmount {row[2]}: {problem}', *notes]), programs=found)
            removed.append((view, row))
        if linked and (left := mounted(number)):
            found = holders(number, left, stuck=left[0][0])
            put_back(removed, device, folder)
            raise Refusal('busy', in_use(found) or f'Linux still shows this disk at {left[0][1][2]}. Everything is as before.', programs=found)
        # Another distribution may still mount it. It is free here, so finish here and say so.
        shared = not free(device)
        require(attached(image) == disk, 'identity', 'The disk changed while disconnecting it.')
    kept, left = forget(before, own, folders, uuid, label)
    item = listed(book, image)
    if item:
        item['paused'] = True
        session = book['session'] or {}
        book['session'] = session if session.get('boot') == boot_id() else dict(boot=boot_id(), witness=None)
        write_book(book)
    with contextlib.suppress(*FAULTS):
        finish()  # What another disk left halfway.
    tidy()
    return dict(state='detached' if not disk else 'shared' if shared else 'attached', folder=folder, kept=kept, lines=left,
                auto=bool(item), notes=notes, names=[proof(path) for path in dict.fromkeys(map(os.path.normpath, folders))])


# Names that are still reserved

def locked(path):
    try:
        handle = os.open(path, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
        try:
            return bool(struct.unpack('i4x', fcntl.ioctl(handle, 0x80086601, bytes(8)))[0] & 0x10)
        finally:
            os.close(handle)
    except OSError:
        return False


def explained(folder):
    """(code, words) if this empty folder has a reason to exist or cannot be judged, or None if nothing explains it."""
    place, parts = ROOT/folder[1:], folder.split('/')[1:]
    try:
        check_name(folder)
    except Refusal:
        return 'system', 'It is a system folder or a folder for Windows drives.'
    if len(parts) == 1 and parts[0] in STANDARD:
        return 'system', 'It is a standard folder of Linux.'
    if re.fullmatch('/wsl[A-Pa-p]{6}', folder):
        return 'system', 'WSL makes such folders for itself when Linux starts.'
    try:
        info = place.lstat()
        if not for_root(info) or info.st_gid != ROOT.stat().st_gid:
            return 'owner', f'It belongs to {owner(info.st_uid)}, or others can change it. Disks only leave folders of root.'
        unit = folder[1:].replace('-', '\\x2d').replace('/', '-')
        if any((ROOT/base/'systemd/system'/(unit + kind)).exists() for base in ('etc', 'run', 'usr/lib') for kind in ('.mount', '.automount')):
            return 'unit', 'systemd mounts something there when it is needed.'
        for tool in (('rpm', '-qf'), ('dpkg', '-S')):
            if shutil.which(tool[0]):
                answer = run(*tool, folder, timeout=30)
                if answer.returncode == 0:
                    return 'package', f'It belongs to an installed program: {said(answer)[:80] or tool[0]}'
                if answer.returncode != 1:
                    return 'unclear', f'{tool[0]} could not say whether a program owns it.'
    except FAULTS as error:
        return 'unclear', explain(error)


def owner(number):
    try:
        return pwd.getpwuid(number).pw_name
    except KeyError:
        return str(number)


def born(folder):
    """When the folder was made, in seconds since 1970."""
    try:
        made = int(run('stat', '-c', '%W', '--', str(ROOT/folder[1:])).stdout or 0)
        return made if made > 0 else int((ROOT/folder[1:]).stat().st_mtime)
    except (ValueError, *FAULTS):
        return None


def amount(folder):
    """What lies in the folder: count of files and folders, how many of them are folders, bytes, and whether it saw everything.

    It stays on this filesystem and gives up after three seconds."""
    count = folders = size = 0
    waiting, home, limit = [ROOT/folder[1:]], ROOT.stat().st_dev, time.monotonic() + 3
    while waiting:
        with contextlib.suppress(OSError), os.scandir(waiting.pop()) as entries:
            for entry in entries:
                if time.monotonic() > limit:
                    return dict(count=count, folders=folders, size=size, complete=False)
                info = entry.stat(follow_symlinks=False)
                count += 1
                if stat.S_ISDIR(info.st_mode):
                    folders += 1
                    if info.st_dev == home:
                        waiting.append(entry.path)
                else:
                    size += info.st_size
    return dict(count=count, folders=folders, size=size, complete=True)


def name_state(folder):
    """What Linux really holds under this name now, with the facts for a decision. It only reads, and always from the start.

    state
        used         a disk or something else is mounted there
        line         a line in /etc/fstab that this file did not write uses it
        files        no disk is there, but the folder has files. They are never removed
        unfinished   connecting or disconnecting stopped halfway. The action finish and the next start free the name
        left         a line of ours, or an empty folder, is left of a disk
        returns      free now. Auto-mount connects the disk there again when WSL really starts
        free         nothing of a disk is left, and a new disk can use the name
        refused      nothing of a disk is left, but a new disk cannot use the name. The message says why
    sure        our own line, list or Auto-mount names the folder. Without it, used is a disk that something else
                mounted, and left is an empty folder that a disk only probably left
    by          who made it, as far as Linux knows: tool, earlier (locked, but in no list) or unknown
    removable   the action free would remove something now. why says it in one word, message in a sentence"""
    require(folder.startswith('/'), 'path', 'Give the whole path in Linux, such as /data.')
    folder = os.path.normpath('/' + folder.lstrip('/'))
    place, book = ROOT/folder[1:], read_book()
    rule = next((rule for rule in rules(read_table()) if os.path.normpath(rule[3]) == folder), None)
    entry = next((item for item in book['disks'] if item['folder'] == folder), None)
    name = next((item for item in read_names() if item['folder'] == folder), None)
    ours, there = bool(rule and rule[4] or entry or name), os.path.lexists(place)
    row = covered(folder)
    shut = there and not row and locked(place)
    answer = dict(folder=folder, state='', sure=ours, by='tool' if ours else 'earlier' if shut else 'unknown', removable=False, why='', message='',
                  image=(rule and rule[4]) or (entry or name or {}).get('image'), path=(entry or {}).get('path') or None, locked=shut,
                  owner=owner(place.lstat().st_uid) if there and not row else None, born=born(folder) if there and not row else None,
                  files=[], count=0, folders=0, size=0, complete=True, line=None)
    if row:
        return dict(answer, state='used', why='used', image=answer['image'] or next((disk[3] for disk in devices() if disk[1] == row[0]), None),
                    message='A disk is connected there. Disconnect it first.')
    if rule and not rule[4]:
        return dict(answer, state='line', line=rule[0] + 1, sure=False, by='unknown', why='line',
                    message=f'Line {rule[0] + 1} of /etc/fstab uses it. This tool did not write that line.')
    if found := inside(folder):
        if place.is_symlink() or not place.is_dir():
            return dict(answer, state='files', files=found, count=1, why='other', message='Something else has this name. It is not a folder.')
        answer.update(amount(folder))
        return dict(answer, state='files', files=found[:5], why='files', message='It is not empty. Look at the files and move them first.')
    if rule or name:
        return dict(answer, state='left' if rule else 'unfinished', removable=True, why='ours', message='This tool made it for a disk that is not connected.')
    if entry:
        return dict(answer, state='returns', removable=True, why='returns', message='Auto-mount connects the disk there again when WSL starts.')
    reason = there and explained(folder)
    if there and not reason:
        return dict(answer, state='left', removable=True, why='locked' if shut else 'empty',
                    message='It is empty and locked, as this tool leaves a folder for a disk.' if shut else 'It is empty, and nothing in Linux explains it.')
    code, words = reason or ('gone', 'There is no such folder.')
    try:
        check_name(folder)
        check_folder(folder)  # The same checks as for a new disk. So the name can really be used again.
    except Refusal as error:
        return dict(answer, state='refused', why=code, message=words if there else error.message)
    return dict(answer, state='free', why=code, message=words)


def proof(folder):
    """The state of a name, also when it cannot be read. What was done before stays done."""
    try:
        return name_state(folder)
    except FAULTS as error:
        return dict(folder=folder, state='unknown', sure=False, by='unknown', removable=False, why='unclear', message=explain(error), image=None,
                    path=None, locked=False, owner=None, born=None, files=[], count=0, folders=0, size=0, complete=False, line=None)


def name_list(known=()):
    """Every name that a disk uses or reserves, and every empty folder that a disk probably left. It only reads.

    A person decides what goes. known are folders that the person added, and they are always in the answer."""
    places = {row[2]: row for view in views() if view.main for row in view.rows()}
    system = places['/'][0]
    found = [*(rule[3] for rule in rules(read_table()) if rule[4]), *(item['folder'] for item in read_book()['disks']),
             *(item['folder'] for item in read_names()), *known]
    for _, number, _, image, _ in devices():  # Disks that something else mounted. They can be taken over.
        found += [row[2] for row in places.values() if image and number != system and row[:2] == (number, '/')]
    # Other drives and network folders are left out by their name. Only looking at a dead one could wait for ever.
    level, left = [''], 20000  # Level by level, so that one huge folder does not hide the others.
    while level and left:
        below = []
        for folder in level[:left]:
            left -= 1
            try:
                with os.scandir(ROOT/folder[1:]) as entries:
                    inner = [(entry.name, entry.is_dir(follow_symlinks=False)) for entry in entries]
            except OSError:
                continue
            likely = folder.count('/') == 1 or folder.count('/') == 2 and folder.split('/')[1] in ('mnt', 'media', 'opt', 'srv')
            if folder and not inner and (likely or locked(ROOT/folder[1:])):
                found.append(folder)
            if folder.count('/') < 3:
                below += [f'{folder}/{name}' for name, is_folder in inner if is_folder and (folder or name not in RESERVED)]
        level = [folder for folder in below if folder not in places]
    asked = {os.path.normpath(folder) for folder in known}
    return dict(names=[item for item in map(proof, dict.fromkeys(map(os.path.normpath, found)))
                       if item['state'] not in ('free', 'refused', 'line') or item['folder'] in asked])


def free_name(folder):
    """Give a name back. Refuses while a disk is mounted there and for a line of someone else.
    It removes a folder only if it is empty at that moment, and only one that a disk reserved or that nothing explains."""
    before = name_state(folder)
    require(before['state'] != 'used', 'busy', f'A disk is connected at {folder}. Disconnect it first.')
    require(before['state'] != 'line', 'fstab', f'Line {before["line"]} of /etc/fstab uses {folder}. It was not written by this tool.')
    folder = before['folder']
    if not before['removable']:
        return before
    book, table = read_book(), read_table()
    rest = [item for item in book['disks'] if item['folder'] != folder]
    if rest != book['disks']:
        write_book(dict(book, disks=rest))
    reserved = before['state'] != 'returns' or before['locked']
    forget(table, [rule for rule in rules(table) if rule[4] and os.path.normpath(rule[3]) == folder], [folder] if reserved else [])
    tidy()
    return name_state(folder)


def witness(image):
    """Remember the marker disk that tells waking up from a real start. See boot."""
    require(attached(image), 'missing')
    book = read_book()
    if book['session']:
        book['session']['witness'] = image
        write_book(book)
    return dict(state='attached')


def format_disk(image, capacity, folder, uuid, uid, label=''):
    check_name(folder)
    label = label or folder.rsplit('/', 1)[1][:16]
    require(re.fullmatch('[A-Za-z0-9_][A-Za-z0-9_.-]{0,15}', label), 'path', 'Use a label of up to 16 letters, digits, dots, dashes or underscores.')
    disk = attached(image)
    require(disk, 'missing', 'The disk is not attached to WSL.')
    require(shutil.which('mkfs.ext4') and shutil.which('wipefs'), 'tools', 'Install e2fsprogs and util-linux in this distribution first.')
    device = check_device(disk, capacity)
    require(not mounted(disk[1]) and free(device), 'busy', 'The disk is already in use.')
    if probe(device).get('UUID') != uuid:  # Already formatted in an earlier attempt.
        found = run('wipefs', '--no-act', '--json', device)
        require(found.returncode == 0 and not json.loads(found.stdout or b'{"signatures": []}')['signatures'] and blank(device),
                'content', 'The disk already contains data. It was not formatted.')
        user = pwd.getpwuid(uid)
        # No force switch and no answer to a question from mkfs.
        result = run('mkfs.ext4', '-q', '-e', 'remount-ro', '-U', uuid, '-L', label,
                     '-E', f'root_owner={user.pw_uid}:{user.pw_gid}', device, timeout=1800)
        require(result.returncode == 0, 'format', 'Linux could not format the disk: ' + said(result))
    ext4(device, uuid)
    require(attached(image) == disk, 'identity', 'The disk changed while formatting it.')
    return dict(state='formatted', uuid=uuid)


def status(wanted, strict=True):
    """The managed disks and any other disk that was asked for. Without strict, a disk that cannot be read does not hide the others."""
    managed = {rule[4]: rule[3] for rule in rules(read_table()) if rule[4] not in (None, '-')}
    book, found = read_book(), []
    try:
        problems = json.loads((RUN/'wsl-disk-boot.json').read_text())
    except (FileNotFoundError, ValueError):
        problems = {}
    for image in dict.fromkeys([*managed, *(item['image'] for item in book['disks']), *wanted]):
        entry = listed(book, image) or {}
        item = dict(image=image, rule=managed.get(image) or entry.get('folder'), folders=[], uuid=None, label=None, filesystem=None,
                    state='detached', auto=bool(entry), path=entry.get('path'), problem=None, errors=0)
        try:
            disk = attached(image)
            if disk:
                data = probe('/dev/' + disk[0])
                item.update(state='attached', uuid=data.get('UUID'), label=data.get('LABEL'),
                            filesystem='partitions' if 'PTTYPE' in data else data.get('TYPE'))
                places = [row for view, row in mounted(disk[1]) if view.main]
                if places:
                    item.update(state='connected', folders=[row[2] for row in places])
                if item['filesystem'] == 'ext4':
                    item['errors'] = superblock('/dev/' + disk[0])['errors']
                    item['problem'] = damage(item['errors'], any(not row[4] for row in places))
            if item['state'] != 'connected':
                item['problem'] = problems.get(image) or item['problem']
        except (Refusal, OSError, subprocess.TimeoutExpired):
            if strict:
                raise
            item.update(state='unknown', problem='Linux cannot read this disk, or two attached disks have its ID.')
        found.append(item)
    return dict(disks=found, boot=boot_id())


def identifier(text):
    require(str(UUID(text)) == text and UUID(text).int, 'identity')
    return text


def lock(seconds):
    """One change at a time in this distribution. Returns whether this process may go on."""
    handle = os.open(RUN/'wsl-disk-manager.lock', os.O_WRONLY | os.O_APPEND | os.O_CREAT | os.O_NOFOLLOW, 0o600)
    for left in range(seconds * 4, -1, -1):
        try:
            fcntl.flock(handle, fcntl.LOCK_EX | fcntl.LOCK_NB)
            return True  # The file stays open, so Linux frees the lock when this process ends.
        except BlockingIOError:
            if left:
                time.sleep(0.25)
    return False


def main(action, *args):
    args = [os.fsencode(text).decode('utf-8') for text in args]
    # The step at the start of Linux may still run.
    ready = lock(10 if action in ('status', 'names', 'programs') else 60)
    if action == 'status':
        return status([identifier(image) for image in args])
    if action == 'programs':
        disk = attached(identifier(args[0]))
        return dict(programs=holders(disk[1], mounted(disk[1])) if disk else [])
    require(ready, 'locked', 'Another disk operation is running in this distribution.')
    if action == 'boot':
        return boot()
    if action == 'finish':
        finish()
        tidy()
    if action in ('names', 'finish'):
        return name_list(args)
    if action == 'free':
        return free_name(args[0])
    image = identifier(args[0])
    if action == 'witness':
        return witness(image)
    if action == 'auto':
        return auto_mount(image, args[1] == 'on', *args[2:3])
    capacity = int(args[1])
    if action == 'connect':
        return connect(image, capacity, args[2], args[3] if args[3] == '-' else identifier(args[3]), *args[4:6])
    if action == 'disconnect':
        return disconnect(image, capacity)
    require(action == 'format', 'identity')
    return format_disk(image, capacity, args[2], identifier(args[3]), int(args[4]), *args[5:6])


if __name__ == '__main__' and len(sys.argv) > 1 and sys.argv[1] in ('status', 'connect', 'disconnect', 'format', 'auto', 'witness', 'boot', 'names', 'finish', 'free', 'programs'):
    try:
        answer = {'result': main(*sys.argv[1:])}
    except Refusal as error:
        answer = {'error': error.code, 'message': error.message or 'Linux could not confirm which disk this is.', **error.facts}
    except subprocess.TimeoutExpired as error:
        answer = {'error': 'timeout', 'message': f'Linux did not finish {error.cmd[0]} in time.'}
    except (OSError, KeyError, ValueError, IndexError) as error:
        answer = {'error': 'linux', 'message': f'Linux reported a problem: {error}'[:300]}
    print(json.dumps(answer))
