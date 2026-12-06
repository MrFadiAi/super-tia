"""Checks the TIA plugin's translation keys.

Without an argument: lists the keys the plugin uses that its English catalog does not define, and the catalog keys
that no other file of the plugin names. With `--prune`: removes those unused keys from the catalog.
"""
import pathlib
import re
import sys

root = pathlib.Path(__file__).resolve().parents[2] / "packages" / "gui-plugins" / "src" / "tia"
catalog = root / "i18n" / "en.ts"
text = catalog.read_text(encoding="utf-8")
defined = re.findall(r'^\s*"([a-zA-Z0-9_.]+)":', text, re.M)

others = ""
used = set()
dynamic = []
for path in sorted(root.glob("*.tsx")) + sorted(root.glob("*.ts")):
    if path == catalog:
        continue
    source = path.read_text(encoding="utf-8")
    others += source
    for call in re.finditer(r"ctx\.t\(", source):
        head = source[call.end() : call.end() + 300]
        first = re.match(r'\s*("(?:[^"\\]|\\.)*"|`[^`]*`)', head)
        if first:
            key = first.group(1)
            if key.startswith("`"):
                dynamic.append((path.name, key))
            else:
                used.add(key[1:-1])
        # A key chosen in the call: ctx.t(cond ? "a.b" : "c.d", ...), both with a dot as the plugin's keys have.
        for pair in re.findall(r'\?\s*"([a-z]+\.[A-Za-z0-9_.]+)"\s*:\s*"([a-z]+\.[A-Za-z0-9_.]+)"', head):
            used.update(pair)

print("defined:", len(defined), "used:", len(used))
missing = sorted(k for k in used if k not in defined)
print("MISSING (used but not defined):", missing if missing else "none")
print("DYNAMIC:", dynamic)

# Keys of a family that a template chooses (ctx.t(`portal.section.${name}`)) count as used.
families = [d[1:].split("${")[0] for _, d in dynamic]
unused = [k for k in defined if f'"{k}"' not in others and not any(k.startswith(f) for f in families)]
if "--prune" not in sys.argv:
    print("UNUSED (defined but never named elsewhere):", unused if unused else "none")
    sys.exit(0)

for key in unused:
    text, count = re.subn(r'^\s*"' + re.escape(key) + r'":.*\n', "", text, flags=re.M)
    assert count == 1, (key, count)
catalog.write_text(text, encoding="utf-8", newline="\n")
print("pruned:", len(unused), unused)
