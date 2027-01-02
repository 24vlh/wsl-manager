"""Corrects one fault of Wine in its library for text, which ended a run once in some hundred starts with "page fault on execute access to 0": dwrite.py FILE

In create_fontface of dlls/dwrite/font.c Wine puts a new font into the list that all threads share, and only the line after that gives it the function get_font_object.
WPF draws in one thread and measures in another. When the second one takes the font from the list between these two lines, it calls address 0.
Here the function comes first and the list second. Wine 11.0 has the fault, and its newest source of 2 January 2027 still has it.
"""
import re
import sys
from pathlib import Path

CALL, KEEP, CACHED, TAKE, SET = rb'\xe8(.{4})', rb'\x49\x89\x34\x24', rb'\x48\x89\x46\x38', rb'\x48\x8d\x05(.{4})', rb'\x48\x89\x46\x50'
file = Path(sys.argv[1])
code = file.read_bytes()
found = list(re.finditer(CALL + KEEP + CACHED + TAKE + SET, code, re.S))
if len(found) != 1:
    # Another build of Wine has other code there. The checks run with it all the same, and app/wine.sh names this when one of them falls.
    sys.exit(print(f'This Wine has other code where a font is made ({len(found)} places), so dwrite.py changed nothing. Look whether it still needs that.'))
at, (call, take) = found[0].start(), [int.from_bytes(part, 'little', signed=True) for part in found[0].groups()]
# Both reach their goal from where they stand, so what moves gets the difference.
new = bytes.fromhex('488d05') + (take + 13).to_bytes(4, 'little', signed=True) + bytes.fromhex('48894650') + b'\xe8' + (call - 11).to_bytes(4, 'little', signed=True) + bytes.fromhex('49893424') + bytes.fromhex('48894638')
assert len(new) == len(found[0].group())
file.write_bytes(code[:at] + new + code[at + len(new):])
print('A font of Wine is whole before other threads see it.')
