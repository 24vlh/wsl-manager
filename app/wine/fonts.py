"""Windows has Segoe UI and Consolas, Wine has neither, and WPF ends the program when a text box asks for one that is missing. So free fonts of about the same width take their names here."""
import sys
from pathlib import Path
from fontTools.ttLib import TTFont

names = {"LiberationSans": "Segoe UI", "LiberationMono": "Consolas"}
for file in Path("/usr/share/fonts").rglob("Liberation*.ttf"):
    family, style = file.stem.split("-")
    if family not in names: continue
    font, said = TTFont(file), {"Regular": "", "BoldItalic": " Bold Italic"}.get(style, " " + style)
    for record in font["name"].names:
        text = {1: names[family], 3: names[family] + said, 4: names[family] + said, 6: names[family].replace(" ", "") + "-" + style, 16: names[family]}.get(record.nameID)
        if text: record.string = text
    font.save(Path(sys.argv[1]) / f"{names[family].replace(' ', '')}-{style}.ttf")
