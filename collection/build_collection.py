"""Assemble the Justachae Collection (one server mod) from my separate mods.

Each pack's DLL is the exact build from its own repository. PackRedirect removes its IModMetadata and
rewrites its path literals ("db", "res", ...) to "packs/<pack>/<literal>". Data goes to packs/<pack>/;
bundles go to the collection root (SPT only serves <mod>/bundles.json), where every pack already
looks for them. The repositories and their build/install scripts are not touched.

Usage: python build_collection.py [<sourceModsDir>] [--release <outDir>]
       sourceModsDir: default the installed SPT_Runtime/user/mods, or _removed_mods/<date>/server once the
       separate folders have been replaced by the collection.
       --release: the public Justachae mod (K-Justachae/package.py): the withdrawn AN/PVS-22 left out, written to
       <outDir>, no local README.
To update one pack: drop its newly built mod folder into the source dir and rerun.
"""
import json, shutil, subprocess, sys
from pathlib import Path

ROOT = Path(r"D:/games/SPT-4.1.6")
W = Path(__file__).resolve().parent
args = sys.argv[1:]
RELEASE = None
if "--release" in args:
    i = args.index("--release"); RELEASE = Path(args[i + 1]); del args[i:i + 2]
SRC = Path(args[0]) if args else ROOT / "SPT_Runtime/user/mods"
OUT = RELEASE or W / "package/Justachae-Collection"
TOOL = W / "PackRedirect/bin/out/PackRedirect.exe"
META = W / "ServerSource/bin/Release/UstAchae.Collection.dll"

# pack key -> (separate mod folder, dll, path literals the dll joins onto its mod folder)
PACKS = {
    "justachae": ("UstAchae-Justachae", "UstAchae.Justachae.dll", ["db", "res", "last-offers.txt"]),
    "cliponsight": ("UstAchae-ClipOnSight", "UstAchae.ClipOnSight.dll", ["db"]),
    "cliponsight-pvs22": ("UstAchae-ClipOnSight-PVS22", "UstAchae.ClipOnSight.PVS22.dll", ["db"]),
    "ecoti": ("UstAchae-ECOTI", "UstAchae.Ecoti.dll", ["db"]),
    "envgb": ("UstAchae-ENVGB", "UstAchae.Envgb.dll", ["db"]),
    "fpano": ("UstAchae-FPANO", "UstAchae.Fpano.dll", ["db"]),
}
if RELEASE:
    del PACKS["cliponsight-pvs22"]   # withdrawn (editorial licence): never released

if OUT.exists():
    shutil.rmtree(OUT)
OUT.mkdir(parents=True)
shutil.copy2(META, OUT / META.name)
if not RELEASE:
    shutil.copy2(W / "README.md", OUT / "README.md")

manifest, keys, report = [], {}, {}
for key, (folder, dll, literals) in PACKS.items():
    src = SRC / folder
    assert (src / dll).is_file(), f"missing {src / dll}"
    subprocess.run([str(TOOL), str(src / dll), str(OUT / dll), str(ROOT / "SPT_Runtime"), key, ",".join(literals), f"--quiet={META}"], check=True)
    for extra in src.glob("*.json"):
        if extra.name.endswith((".deps.json", ".runtimeconfig.json")):
            continue
        assert extra.name == "bundles.json", f"unexpected root file {extra}"
    pack = OUT / "packs" / key
    for sub in literals:
        if (src / sub).exists():
            if (src / sub).is_dir():
                shutil.copytree(src / sub, pack / sub)
            else:
                pack.mkdir(parents=True, exist_ok=True)
                shutil.copy2(src / sub, pack / sub)
    if (src / "README.md").exists():
        shutil.copy2(src / "README.md", pack / "README.md")
    n = 0
    if (src / "bundles.json").exists():
        for e in json.loads((src / "bundles.json").read_text(encoding="utf-8-sig"))["manifest"]:
            assert e["key"] not in keys, f"bundle key {e['key']} in both {keys.get(e['key'])} and {key}"
            keys[e["key"]] = key
            b = src / "bundles" / e["key"]
            assert b.is_file(), f"missing bundle {b}"
            (OUT / "bundles" / e["key"]).parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(b, OUT / "bundles" / e["key"])
            manifest.append(e)
            n += 1
    report[key] = {"from": str(src), "bundles": n}

(OUT / "bundles.json").write_text(json.dumps({"manifest": manifest}, indent=2), encoding="utf-8")
(OUT.parent / "build-report.json" if RELEASE else W / "build-report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
print(json.dumps(report, indent=2))
