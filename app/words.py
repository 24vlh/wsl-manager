"""Checks the words of the window before a build: the file can be read, every word that the code names is there, and both languages say the same."""
import re, glob, json, sys
from pathlib import Path
here = Path(__file__).parent
w = json.load(open(here / 'WslManager/Words/App.json', encoding='utf-8'), object_pairs_hook=lambda pairs: pairs)
names = [k for k, _ in w]; bad = [f'twice: {k}' for k in {k for k in names if names.count(k) > 1}]; w = {k: dict(v) for k, v in w}
code = ''.join(p.read_text(encoding='utf-8') for p in sorted((here / 'WslManager').glob('*.cs')))
bad += [f'no words: {k}' for k in sorted(set(re.findall(r'Lang\.(?:Say|Count)\("([a-z][\w.-]*[\w])"\s*[,)]', code))) if k not in w]
larger = code[code.index('Larger = new()'):]; larger = larger[:larger.index('};')]
for kind, steps in re.findall(r'\["([a-z-]+)"\] = \[(.*?)\](?:,\n|\n)', larger, re.S):
    for x in ['title', 'stop', 'stopped', 'failed', 'unfinished', 'done', 'not'] + ['step.' + y for y in re.findall(r'\("([a-z]+)", \[', steps)]:
        if f'work.{kind}.{x}' not in w: bad.append(f'no words: work.{kind}.{x}')
# How many forms a word with a number has: "1 file", "2 files" and in Romanian also "20 de fișiere".
forms = {'en': 2, 'ro': 3}
for k, v in w.items():
    if set(v) != set(forms): bad.append(f'{k}: only in {", ".join(v)}'); continue
    each = {code: words if isinstance(words, list) else [words] for code, words in v.items()}
    if len({isinstance(words, list) for words in v.values()}) > 1 or isinstance(v['en'], list) and any(len(each[code]) != count for code, count in forms.items()): bad.append(f'{k}: not every form for a number')
    if len({frozenset(re.findall(r'\{\d[^}]*\}', ' '.join(words))) for words in each.values()}) > 1: bad.append(f'{k}: not the same gaps')
    # The underlined letter that leads to a field.
    if len({words[-1].count('_') for words in each.values()}) > 1: bad.append(f'{k}: a key for only one language')
for line in bad: print(line)
print(len(w), 'words,', len(bad), 'wrong'); sys.exit(bool(bad))
