"""Sammelt die Lizenzhinweise der Rust-Bibliotheken in Update.exe und Setup.exe von Velopack nach licenses/velopack-rust.txt.

Nur nach einem Wechsel der Velopack-Version nötig:
    git clone --depth 1 --branch <Version> https://github.com/velopack/velopack
    python tools/velopack-licenses.py velopack <Version>
"""
import json, pathlib, re, subprocess, sys

source, version = sys.argv[1:3]
target = "x86_64-pc-windows-msvc"
meta = json.loads(subprocess.run(["cargo", "metadata", "--format-version", "1", "--locked", "--filter-platform", target], cwd=source, check=True, capture_output=True, text=True).stdout)
tree = subprocess.run(["cargo", "tree", "-p", "velopack_bins", "--target", target, "-e", "normal", "--prefix", "none", "-f", "{p}", "--locked"],
                      cwd=source, check=True, capture_output=True, text=True).stdout
used = {tuple(line.split()[:2]) for line in tree.splitlines() if line.strip()}
packages = [p for p in meta["packages"] if (p["name"], "v" + p["version"]) in used and p["source"]]


def texts(package):
    folder = pathlib.Path(package["manifest_path"]).parent
    files = sorted(f for f in folder.iterdir() if f.is_file() and re.match(r"(licen[cs]e|copying|copyright|notice|unlicense)", f.name, re.I) and f.suffix not in (".rs", ".html"))
    # Bei freier Wahl gilt MIT, sonst alles, was beiliegt.
    if re.search(r"\bMIT\b", package["license"] or "") and " AND " not in package["license"]:
        files = [f for f in files if "mit" in f.name.lower()] or [f for f in files if not re.search("apache|unlicense|zlib|0bsd", f.name, re.I)] or files
    files = [f for f in files if "gpl" not in f.name.lower()]  # wählbar neben Apache-2.0, wir nehmen Apache-2.0
    files += [f for f in (folder / "zstd" / "LICENSE",) if f.exists()]  # mitgelieferter C-Code
    return [f.read_text("utf-8", "replace").replace("\r\n", "\n").strip() for f in files]


groups, bare = {}, []
for package in sorted(packages, key=lambda p: p["name"]):
    title = f'{package["name"]} {package["version"]} ({package["license"]})'
    found = texts(package)
    for text in found:
        groups.setdefault(text, []).append(title)
    if not found:
        bare.append(f'{title}, {", ".join(re.sub(r" *<.*?>", "", a) for a in package["authors"]) or "ohne Angabe von Autoren"}, {package["repository"] or package["homepage"] or ""}')

line = "-" * 80
out = [f"Velopack {version}: Rust-Bibliotheken in Update.exe und Setup.exe\n",
       "Erzeugt mit tools/velopack-licenses.py aus den Originaldateien der Pakete. Stehen mehrere Lizenzen zur Wahl, gilt MIT, sonst Apache-2.0.\n"]
for text, titles in groups.items():
    out.append(line + "\n" + "\n".join(titles) + "\n\n" + text + "\n")
if bare:
    out.append(line + "\nOhne eigene Lizenzdatei im Paket, es gilt der übliche Text der genannten Lizenz:\n\n" + "\n".join(bare) + "\n")
pathlib.Path(__file__).parent.parent.joinpath("licenses", "velopack-rust.txt").write_text("\n".join(out), "utf-8", newline="\n")
print(f"{len(packages)} Bibliotheken, {len(groups)} Texte, {len(bare)} ohne Datei")
print("\n".join(bare))
