"""Writes git_link.text for a mod whose code lies on GitHub, so that the rest can go into the Workshop.

    python3 git_link.py <folder of the mod> <you/repository> [branch, tag or commit] [folder in the repository]
"""
import hashlib, json, os, sys

if len(sys.argv) < 3: sys.exit(__doc__)
folder, repository = sys.argv[1:3]
ref = sys.argv[3] if len(sys.argv) > 3 else "main"
path = sys.argv[4] if len(sys.argv) > 4 else ""

files = []
for place, _, names in sorted(os.walk(folder)):
    for name in sorted(names):
        if not name.lower().endswith((".cs", ".dll")): continue
        full = os.path.join(place, name)
        data = open(full, "rb").read()
        files.append({"path": os.path.relpath(full, folder).replace(os.sep, "/"), "size": len(data), "sha256": hashlib.sha256(data).hexdigest()})
if not files: sys.exit("There is no code in " + folder)

version = json.load(open(os.path.join(folder, "mod.json"), encoding="utf-8-sig")).get("ModVersion", "1.0")
with open(os.path.join(folder, "git_link.text"), "w") as out:
    json.dump({"format": 1, "version": version, "repo": repository, "ref": ref, "path": path, "files": files}, out, indent=2)
print("git_link.text is ready. Push these files to GitHub as they are, and leave them out of the Workshop:")
for file in files: print("  " + file["path"])
