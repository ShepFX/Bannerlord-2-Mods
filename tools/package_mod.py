#!/usr/bin/env python3
"""Package one module folder for Nexus Mods: runtime files only (no src/, Media/, symbols or preview images).

usage: package_mod.py <ModFolder> <out-dir>
Writes <out-dir>/<Mod>-v<version>-Bannerlord-<game>.zip and, when GITHUB_OUTPUT is set, the outputs
zip, version, game, mod_id, file_id and changelog (the newest section of the mod's CHANGELOG, if it has one).
"""
import json, os, re, sys, zipfile

mod, out = sys.argv[1], sys.argv[2]
root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
os.chdir(root)
ids = json.load(open("nexus-mods.json"))
if mod not in ids or mod.startswith("_"):
    sys.exit(f"{mod} is not in nexus-mods.json")
sub = open(f"{mod}/SubModule.xml", encoding="utf-8-sig").read()
version = re.search(r'<Version value="v([\d.]+)"', sub).group(1)
game = re.search(r'<DependedModule Id="Native" DependentVersion="v([\d.]+)"', sub).group(1)

os.makedirs(out, exist_ok=True)
zpath = os.path.join(out, f"{mod}-v{version}-Bannerlord-{game}.zip")
n = 0
with zipfile.ZipFile(zpath, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
    for base, dirs, files in os.walk(mod):
        rel = os.path.relpath(base, mod).replace(os.sep, "/")
        if rel.split("/")[0] in ("src", "Media") or "obj" in rel.split("/"):
            dirs[:] = []
            continue
        dirs.sort()
        for f in sorted(files):
            if f.endswith((".pdb", ".user")) or (rel == "." and f.lower().endswith((".png", ".jpg"))):
                continue
            zf.write(os.path.join(base, f))
            n += 1
if not any(name.endswith(".dll") for name in zipfile.ZipFile(zpath).namelist()):
    sys.exit(f"{zpath} has no DLL - build and commit the mod first")
print(f"{zpath}: {n} files, {os.path.getsize(zpath) // 1024} KB")

# newest changelog section: everything before the second version heading
changelog = ""
for name in ("CHANGELOG.md", "CHANGELOG.txt"):
    p = f"{mod}/{name}"
    if os.path.isfile(p):
        lines = open(p, encoding="utf-8").read().splitlines()
        heads = [i for i, l in enumerate(lines) if re.match(r"^(#+\s*)?(Strategic Campaign AI - )?v\d+\.\d+", l)]
        if heads:
            end = heads[1] if len(heads) > 1 else len(lines)
            body = [l for l in lines[heads[0] + 1:end] if not re.match(r"^=+$", l)]
            changelog = "\n".join(body).strip()
        break
changelog = changelog or f"Updated for Bannerlord v{game}."

if os.environ.get("GITHUB_OUTPUT"):
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as o:
        o.write(f"zip={zpath}\nversion={version}\ngame={game}\n")
        o.write(f"mod_id={ids[mod]['mod_id']}\nfile_id={ids[mod]['file_id']}\n")
        o.write(f"changelog<<CHANGELOG_EOF\n{changelog}\nCHANGELOG_EOF\n")
else:
    print(f"version {version}, game {game}, mod {ids[mod]['mod_id']}, file {ids[mod]['file_id']}\n--- changelog ---\n{changelog}")
