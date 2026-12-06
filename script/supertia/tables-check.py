"""Checks the tables of the Super Tia docs: every row of a table has as many cells as its header.
An escaped pipe (\\|) inside a cell does not count.   python script/supertia/tables-check.py [files...]
"""
import pathlib
import re
import sys

root = pathlib.Path(__file__).resolve().parents[2]
files = sys.argv[1:] or [
    "README.md",
    "docs/supertia/PLAN.md",
    "docs/supertia/INSTALL.md",
    "docs/supertia/USER-GUIDE.md",
    "docs/supertia/TOOLS.md",
    "docs/supertia/TIA-TRUST.md",
    "docs/supertia/TESTING.md",
]
problems = 0
for name in files:
    want = None
    for number, line in enumerate((root / name).read_text(encoding="utf-8").splitlines(), 1):
        if not line.startswith("|"):
            want = None
            continue
        cells = len(re.findall(r"(?<!\\)\|", line))
        if re.fullmatch(r"\|(\s*:?-+:?\s*\|)+", line):
            if want is None:
                want = cells
            continue
        if want is not None and cells != want:
            problems += 1
            print(f"{name}:{number}: {cells - 1} cells, the table has {want - 1}: {line[:90]}")
print("tables: " + ("ok" if problems == 0 else f"{problems} problem(s)"))
sys.exit(1 if problems else 0)
