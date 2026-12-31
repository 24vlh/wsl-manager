#!/usr/bin/env python3
"""One turn in a free test VM: turn.py NUMBER, after pack.sh NUMBER. Results go to WORK/runs/NUMBER/.
First the pictures of the window as app/build.sh made it last, then the real engine when cli.zip of this run is there. "pictures" as a second word: only these. "screens=A,B" after it: only of these screens. "review" after it: only those of every screen by itself. "checks" after it: only the checks, without pictures. "taken" after it: without those that "review" takes, because a run of the same build has them already. "keep" after it: a stop leaves the VM on and reserved, so that the same words with "again" go on with what is there. "small" after it: on the small screen that a new VM has. "plant" after it: first a window of another program lies over the app on purpose, and the pictures have to notice it. "engine": without them. "short" after it: only what the last run did not prove. "stick": only the sticks. "fresh": only the first Linux on a Windows without WSL, by the command line. "first": the same through the real window, then every job. "parts=A,B" behind it: only these parts of the jobs. "points=PART:Name|Name" behind that: only these points of one part, by their names in drive.ps1. "again" behind it: a run that lost its connection goes on in the VM that it still has. "complete": everything once, that is a round. "steps=A,B" behind it: only these of its steps, in this order: first, review, trial, window, screens, engine. "trial" runs the newest points of drive.ps1 once on a small Linux. When one of them is wrong it stops and keeps the VM. Correct the script and go on with "again", which tries the new one. "complete again" goes on where such a turn was and repeats nothing.
Stops at the first reply that isn't right and says so. Never repeats a command. What it started, it ends."""
import hashlib, json, os, subprocess, sys, time, zipfile
from pathlib import Path
sys.dont_write_bytecode = True; sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from work import copy, project, work
here = Path(__file__).resolve().parent; files = work / 'files'
# The program that controls the VM. TESTING.md says what it has to be able to do.
cvm = os.environ.get('CVM') or sys.exit('Name the program that controls the VM: CVM=FILE')
system = 'engine'; number = sys.argv[1]
run = work / 'runs' / number
app = copy / 'app'; only = 'pictures' in sys.argv[2:]; SCREENS = next((word[8:] for word in sys.argv[2:] if word.startswith('screens=')), ''); PARTS = next((word[6:] for word in sys.argv[2:] if word.startswith('parts=')), ''); POINTS = next((word[7:] for word in sys.argv[2:] if word.startswith('points=')), ''); bare = 'engine' in sys.argv[2:] or 'fresh' in sys.argv[2:] or 'first' in sys.argv[2:]
if 'complete' in sys.argv[2:] and not (run / 'cli.zip').exists(): sys.exit('pack.sh NUMBER first')
if (run / 'result.zip').exists() or only and (run / 'pictures.zip').exists(): sys.exit('This run is done')
run.mkdir(parents=True, exist_ok=True)
SHORT = 'short' in sys.argv[2:] or 'stick' in sys.argv[2:]
FILES = ('cli.zip', 'prepare.ps1', 'begin.ps1', 'wait.ps1', 'work.ps1', 'stick.ps1', *(['short.txt'] if SHORT else []))
ALL = 'complete' in sys.argv[2:]; FIRST = 'first' in sys.argv[2:]; AGAIN = 'again' in sys.argv[2:]; FRESH = 'fresh' in sys.argv[2:] or FIRST or ALL
STEPS = next((word[6:].split(',') for word in sys.argv[2:] if word.startswith('steps=')), None)
BIG = [] if only or FRESH else sorted(files.glob('*.wsl')) + [files / 'wsl.msi']
if not only and not FRESH and (len(BIG) != 3 or not all(f.exists() for f in BIG)): sys.exit('The big files are missing: files/wsl.msi and fetch.py')
def noted(name, more=None):
    """What this run remembers when turn.py starts again: which files the VM has, and which steps have ended."""
    kept = run / name; now = json.loads(kept.read_text()) if kept.exists() else {}
    if more: now.update(more); kept.write_text(json.dumps(now, indent=1))
    return now
def push(name):
    # The VM takes a name only once in a run.
    if noted('sent.json').get(name) == digest(run / name): return
    reply, _ = call('push', '-FileName', name, quiet=True)
    if reply['result']['sha256'].lower() != digest(run / name): raise RuntimeError(name + ' arrived changed')
    noted('sent.json', {name: digest(run / name)})
def pack():
    """The newest build of the window, packed when the VM is there, so what was corrected while waiting is in it."""
    with zipfile.ZipFile(run / 'screens.zip', 'w', zipfile.ZIP_DEFLATED, compresslevel=5) as z:
        for f in sorted((app / 'out/publish').rglob('*')):
            if f.is_file(): z.write(f, f.relative_to(app / 'out/publish'))
    (run / 'pictures.ps1').write_bytes((project / 'app/vm/pictures.ps1').read_bytes())
    if SCREENS: (run / 'only.txt').write_text(SCREENS)
    say('window', digest(app / 'out/publish/WSL Manager.dll'))
def first(rest=True):
    """The real window on a Windows without WSL. It restarts Windows itself."""
    # Exactly the archive that a person gets, not the folder of the build with its test programs.
    subprocess.run(['bash', str(project / 'app/pack.sh'), str(run / 'got'), 'vm'], check=True); given = next((run / 'got').glob('*.zip'))
    say('program', digest(app / 'out/app/WSL Manager.exe'), 'archive', digest(given)); given.replace(run / 'app.zip')
    own = ('first.ps1', 'drive.ps1', 'broken.ps1', 'allow.ps1')
    for name in own: (run / name).write_bytes((here / name).read_bytes())
    # A name that no part has would leave everything out without a word.
    part, _, points = POINTS.partition(':'); points = [name for name in points.split('|') if name]; some = f'only-{part}.txt'
    if strange := [name for name in points if f"Part '{name}'" not in (here / 'drive.ps1').read_text()]: sys.exit(f'drive.ps1 has no such point: {", ".join(strange)}')
    if points: (run / some).write_text('\n'.join(points))
    # A version from before, when files/earlier.zip is there: its data has to go on working in the new one.
    earlier = files / 'earlier.zip'
    if earlier.exists(): (run / earlier.name).unlink(missing_ok=True); os.link(earlier, run / earlier.name)
    for name in ('app.zip', *(['earlier.zip'] if earlier.exists() else []), *own, *([some] if points else [])): push(name)
    (run / earlier.name).unlink(missing_ok=True)
    ready()
    # Windows can install its own updates at the same time, and then it needs several minutes to get ready.
    for _ in range(12):
        out, _ = script('exec', 'first.ps1', allow=(0, 3))
        if 'GOING ON' not in out: break
    (run / 'app.zip').unlink()
    if 'WINDOWS RESTARTS' not in out:
        if 'STOPPED BEFORE' in out: call('pull', '-FileName', 'result.zip')
        return False
    time.sleep(45); ready()
    if not rest: return True
    out = later()
    call('pull', '-FileName', 'result.zip'); say('result', digest(run / 'result.zip'))
    return 'FINISHED' in out
# What nobody has seen yet comes first and what already passed later. "start" brings back the state after the first Linux, so a block needs nothing from the one before. "last" needs the backups of "work", and "locked" ends on a locked PC.
ORDER = 'after start-0 start-1 newer start-2 three held message folder voice start-3 work others stops check last locked'.split()
def later(parts=None):
    """later.ps1 runs once in the VM, through all parts. Each call here only asks how far it is, so after a lost connection it is asked again and nothing is repeated."""
    drive = f"drive-{digest(here / 'drive.ps1')[:8]}.ps1"; put(drive, (here / 'drive.ps1').read_text())
    text = (here / 'later.ps1').read_text().replace('PARTS', ','.join(parts or (['after', *PARTS.split(',')] if PARTS else ORDER))).replace('DRIVE', drive)
    out = ''; name = f'later-{hashlib.sha256(text.encode()).hexdigest()[:6]}.ps1'; put(name, text)
    for _ in range(600):
        try: out, _ = script('desktop', name, allow=(0, 3))
        except RuntimeError:
            if status()['pending'] != 'exec': raise
            call('cancel', allow=(0, 1)); ready()
            if status()['pending']: raise
            continue
        for line in out.splitlines():
            if line.startswith('READY ') and not (run / (pack := line[6:].strip())).exists(): call('pull', '-FileName', pack, allow=(0, 1))
        if 'GOING ON' not in out: break
    return out
def ready():
    """Somebody is signed in and the desktop is there. It is asked for with a script, because the program that controls the VM may need one of its own for that, see shown.ps1."""
    put('seen.ps1', (here / 'seen.ps1').read_text())
    for _ in range(60):
        try: reply, code = call('exec', '-FileName', 'seen.ps1', '-Sha256', digest(run / 'seen.ps1'), allow=(0, 1, 3), quiet=True)
        except RuntimeError: code = 1
        if code == 0: return
        if status()['pending']: call('cancel', allow=(0, 1))
        time.sleep(5)
    raise RuntimeError('The desktop of the VM is not there.')
def part(name, work):
    """One part of the complete test. When it ends early the next one goes on, and the end says which one was not complete."""
    if name in (past := noted('ended.json')): ended[name] = past[name]; return
    say('PART', name)
    try: good = work()
    except RuntimeError as error: say(name, error); good = False
    ended[name] = good is not False; noted('ended.json', {name: ended[name]}); say('PART', name, 'complete' if ended[name] else 'NOT COMPLETE')
ended = {}
def trial():
    """The newest points once, before hours go into the whole. A wrong one stops the turn and keeps the VM."""
    out = later(['after', 'start-0', 'trial'])
    left = run / f"part-trial-{digest(here / 'drive.ps1')[:8]}.zip"
    if not left.exists(): sys.exit('STILL MINE, the trial left nothing:\n' + out[-900:])
    with zipfile.ZipFile(left) as z: said = z.read('report.txt').decode('utf-8-sig')
    said = said[said.rindex('######## PART trial'):]; wrong = [line.strip() for line in said.splitlines() if ' WRONG ' in line]
    if wrong or 'FINISHED' not in out: sys.exit('STILL MINE, the trial went wrong:\n' + '\n'.join(wrong or [out[-900:]]))
    return True
def rest_of_window():
    out = later()
    call('pull', '-FileName', 'result.zip'); (run / 'result.zip').rename(run / 'window.zip'); say('window', digest(run / 'window.zip'))
    return 'FINISHED' in out
def engine():
    """The real engine by its command line: three systems, and two sticks."""
    # The window ended on a locked PC.
    call('restart'); ready()
    for name in ('between.ps1', 'begin.ps1', 'wait.ps1', 'work.ps1', 'stick.ps1'): (run / name).write_bytes((here / name).read_bytes())
    for name in ('cli.zip', 'between.ps1', 'begin.ps1', 'wait.ps1', 'work.ps1', 'stick.ps1'): push(name)
    for f in sorted(files.glob('*.wsl')):
        (run / f.name).unlink(missing_ok=True); os.link(f, run / f.name); push(f.name); (run / f.name).unlink()
    script('exec', 'between.ps1', allow=(0, 1)); time.sleep(20)
    script('desktop', 'begin.ps1', allow=(0, 3))
    for _ in range(16):
        out, _ = script('exec', 'wait.ps1', allow=(0, 3))
        if 'GOING ON' not in out: break
    call('pull', '-FileName', 'result.zip'); (run / 'result.zip').rename(run / 'engine.zip'); say('engine', digest(run / 'engine.zip'))
    return 'FINISHED' in out
def complete():
    """Everything once, in one turn: the window from the first Linux on, all screens, and the engine on three systems. It goes on after a failure and collects all of them."""
    def begins():
        if first(rest=False): return True
        # The first installation failed. The other jobs need WSL all the same, so it comes from its installer.
        if (run / 'result.zip').exists(): (run / 'result.zip').rename(run / 'begin.zip')
        msi = files / 'wsl.msi'; (run / 'prepare.ps1').write_bytes((here / 'prepare.ps1').read_bytes()); (run / 'stick.ps1').write_bytes((here / 'stick.ps1').read_bytes())
        for name in ('prepare.ps1', 'stick.ps1'): push(name)
        (run / msi.name).unlink(missing_ok=True); os.link(msi, run / msi.name); push(msi.name); (run / msi.name).unlink()
        script('exec', 'prepare.ps1', allow=(0, 1, 3)); call('restart'); ready()
        return False
    def screens():
        # The window ended on a locked PC.
        call('restart'); ready(); pictures()
    steps = {'first': ('first Linux', begins), 'review': ('pictures for the review', lambda: pictures(review=True)), 'trial': ('the newest points once', trial), 'window': ('all jobs of the window', rest_of_window), 'screens': ('all screens', screens), 'engine': ('engine on three systems', engine)}
    for name in STEPS or ('first', 'trial', 'window', 'screens', 'engine'): part(*steps[name])
    return all(ended.values())
def pictures(review=False):
    """All screens. "review": it ends as soon as those for the review are there, and the next call goes on behind them."""
    if 'screens.zip' not in noted('sent.json'):
        pack()
        marks = [name + '.txt' for name in ('review', 'small', 'checks', 'taken', 'plant') if name in sys.argv[2:]]
        for name in marks: (run / name).write_text('yes')
        for name in (*marks, *(['only.txt'] if SCREENS else []), 'pictures.ps1', 'screens.zip'): push(name)
        (run / 'screens.zip').unlink()
    ready()
    # A script gets four minutes. This one does a part of the work at each call and says when more is left.
    # It writes down what is done. So after a lost connection it is called again, and only the part that was open runs once more.
    lost = 0
    for _ in range(120):
        out, _ = script('desktop', 'pictures.ps1', allow=(0, 1, 3))
        if 'guest_interrupted' in out and lost < 6:
            lost += 1; call('cancel', allow=(0, 1)); ready()
            if status()['pending']: raise RuntimeError('The lost call is still open.')
            continue
        if 'COVERED' in out and 'PLANTED' not in out:
            call('pull', '-FileName', 'covered.png', allow=(0, 1)); raise RuntimeError('A window of another program lies over the app. See covered.png.')
        for word, name in (('PLANTED', 'planted.png'), ('FIRST READY', 'first.zip'), ('LISTS READY', 'lists.zip')):
            if word in out: call('pull', '-FileName', name)
        # The script repeats its last lines, and the VM never writes over a file that was fetched already.
        if 'REVIEW READY' in out and not (run / 'review.zip').exists():
            call('pull', '-FileName', 'review.zip'); say('review', digest(run / 'review.zip'))
            if review: return
        if 'GOING ON' not in out: break
    call('pull', '-FileName', 'pictures.zip'); say('pictures', digest(run / 'pictures.zip'))
begun = time.monotonic(); log = (run / 'turn.log').open('a')
def say(*words):
    text = f'{time.monotonic() - begun:5.0f} s  ' + ' '.join(map(str, words)); print(text, flush=True); print(text, file=log, flush=True)
def call(*args, allow=(0,), quiet=False):
    for _ in range(10):
        done = subprocess.run([cvm, *args], cwd=run, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
        try: reply = json.loads(done.stdout)
        except ValueError: reply = None
        if not reply or reply.get('code') != 'service_busy': break
        time.sleep(2)
    if not quiet or done.returncode not in allow: say(args[0], *(a for a in args[1:] if a.endswith(('.zip', '.ps1', '.sh', '.txt'))), 'exit', done.returncode, '' if done.returncode == 0 and reply else done.stdout.strip()[:900])
    if reply is None or done.returncode not in allow: raise RuntimeError('STOPPED at ' + args[0] + '. Look at `cvm status` first.')
    return reply, done.returncode
def status(): return call('status', quiet=True)[0]['result']
def digest(path): return hashlib.sha256(path.read_bytes()).hexdigest()
there = set()
def put(name, text):
    """A script of turn.py itself. Each name arrives once in a run, and after "again" it lies there from before."""
    if name in there: return
    (run / name).write_text(text); there.add(name)
    reply, code = call('push', '-FileName', name, allow=(0, 1), quiet=True)
    if code and reply.get('code') != 'guest_file_exists': raise RuntimeError(f'{name} did not arrive: {reply}')
def script(way, name, allow=(0,)):
    """"exec" has full rights and no desktop, "desktop" the normal rights and the desktop of the person who is signed in."""
    if way == 'desktop':
        # The name says which shown.ps1 it is, because a turn that goes on later can have a newer one.
        text = (here / 'shown.ps1').read_text().replace('NAME', name); way, name = 'exec', f'shown-{hashlib.sha256(text.encode()).hexdigest()[:6]}-{name}'
        put(name, text)
    reply, code = call(way, '-FileName', name, '-Sha256', digest(run / name), allow=allow)
    result = reply.get('result') or reply
    out = '\n'.join(str(v) for v in result.values() if isinstance(v, str)).strip(); say(name, 'said:\n' + out); return out, code
# CVM_VM names the VM. Others may wait for it too, so a place in the queue is kept until it is free.
if not os.environ.get('CVM_VM'): sys.exit('Name the VM: CVM_VM=NAME')
(run / 'vm.txt').write_text(os.environ.get('CVM_VM', 'try')); begun = time.monotonic(); say('VM', os.environ.get('CVM_VM'), system)
for turn in range(150):
    now = status()
    if AGAIN and now['mine'] and not now['pending']: break
    if now['mine']: sys.exit(f'A run of mine is still open: {now}')
    if call('acquire', allow=(0, 1))[1] == 0: break
    time.sleep(120)
if not status()['mine']: sys.exit('The VM is not free')
ok = False
try:
    if AGAIN and only: pictures(); raise RuntimeError('Only the pictures.')
    if AGAIN and ALL: ok = complete(); raise RuntimeError(' | '.join(f"{name}: {'complete' if good else 'NOT COMPLETE'}" for name, good in ended.items()))
    if AGAIN:
        # "again" behind "first" or "pictures": the run that lost its connection goes on in the VM that it still has.
        ok = 'FINISHED' in later(); call('pull', '-FileName', 'result.zip'); say('result', digest(run / 'result.zip')); raise RuntimeError('Only the first Linux.')
    call('restore', '-Discard'); call('start')
    if ALL: ok = complete(); raise RuntimeError(' | '.join(f"{name}: {'complete' if good else 'NOT COMPLETE'}" for name, good in ended.items()))
    if FIRST: ok = first(); raise RuntimeError('Only the first Linux.')
    if not bare: pictures()
    # The engine too, when its build is there by now.
    if only or not (run / 'cli.zip').exists(): raise RuntimeError('Only the pictures.')
    if FRESH:
        for name in ('fresh.ps1', 'after.ps1'): (run / name).write_bytes((here / name).read_bytes())
        for name in ('cli.zip', 'fresh.ps1', 'after.ps1'): push(name)
        for way, name in (('exec', 'fresh.ps1'), ('desktop', 'after.ps1')):
            if name == 'after.ps1': call('restart'); ready()
            for _ in range(9):
                out, _ = script(way, name, allow=(0, 3))
                if 'GOING ON' not in out: break
        call('pull', '-FileName', 'result.zip'); ok = 'FINISHED' in out; raise RuntimeError('Only the first Linux.')
    if SHORT: (run / 'short.txt').write_text('stick' if 'stick' in sys.argv[2:] else 'only what the last run did not prove')
    for name in FILES[1:]:
        if name != 'short.txt': (run / name).write_bytes((here / name).read_bytes())
    for name in FILES: push(name)
    for f in BIG:
        (run / f.name).unlink(missing_ok=True); os.link(f, run / f.name)
        push(f.name); (run / f.name).unlink()
    say('the big files are there')
    out, code = script('exec', 'prepare.ps1', allow=(0, 3))
    if code: raise RuntimeError('WSL is not installed')
    call('restart'); ready()
    script('desktop', 'begin.ps1', allow=(0, 3))
    for _ in range(9):
        out, _ = script('exec', 'wait.ps1', allow=(0, 3))
        if 'GOING ON' not in out: break
    call('pull', '-FileName', 'result.zip'); say('result', digest(run / 'result.zip'))
    ok = 'FINISHED' in out
except RuntimeError as error:
    say(error)
    if 'keep' in sys.argv[2:] and only and not str(error).startswith('Only '): sys.exit('STILL MINE, as asked. Look at the cause, then go on with "again".')
now = status()
if now['pending']: sys.exit(f'STILL MINE, something is open: {now}')
if now['state'] != 'Off': call('shutdown')
now = status()
if now['state'] != 'Off' or now['pending']: sys.exit(f'STILL MINE, not off: {now}')
call('release'); now = status()
say('DONE, VM', now['state'], 'reserved' if now['reserved'] else 'free', 'finished' if ok else 'NOT FINISHED')
