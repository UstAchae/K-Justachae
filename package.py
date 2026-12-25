"""Build the Justachae release zip: ONE mod, one name, one version, one folder on each side.

Usage: python package.py <version> [game folder] [--server]
  --server     only the server part, into build/Justachae (the 5.0.0 port: the client plugins are not ported yet)
  version      e.g. 0.5.0 (the zip's name; the server mod's own version, in ../Justachae-Collection/ServerSource/Metadata.cs,
               and the F12 plugin's, in client/JustachaePlugin.cs, must say the same)
  game folder  the SPT install the item mods' client plugins are taken from (default: three folders up)

Server: SPT_Runtime/user/mods/Justachae, the trader and the item mods it sells joined into one server mod by
../Justachae-Collection/build_collection.py --release (one metadata, com.ustachae.justachae.client, the same GUID as the client plugin). The trader's data is
taken as committed; the item mods' server parts from their own repos beside this one (build them there first).
Client: BepInEx/plugins/Justachae, the F12 plugin (client/bin) and the item mods' client plugins as installed.
"""
import json
import os
import re
import shutil
import subprocess
import sys
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
SERVER = "SPT_Runtime/user/mods/Justachae"
CLIENT = "BepInEx/plugins/Justachae"
BUNDLES = os.path.join(HERE, "bundles")   # the models, re-pointed to the 5.0.0 game by tools/repoint.py (not in git)
COLLECTION = os.path.join(HERE, "collection")   # the server joining code, in this repository

# The item mods' client plugin folders, as installed (each plugin finds its effects bundle beside its own DLL, so they
# can share one folder: the bundle names differ).
CLIENTS = ["JustachaeENVGB", "JustachaeFPANO", "JustachaeECOTI", "UstAchae-ClipOnSight"]
# Their server parts: the folder name build_collection.py expects, then the folder with db and bundles.json, and the
# built DLL (tools/build_server.sh).
SERVERS = [
    ("UstAchae-ENVGB", "items/envgb/server", "items/envgb/server/src/bin/Release/UstAchae.Envgb.dll"),
    ("UstAchae-FPANO", "items/fpano/server", "items/fpano/server/src/bin/Release/UstAchae.Fpano.dll"),
    ("UstAchae-ECOTI", "items/ecoti/server", "items/ecoti/server/src/bin/Release/UstAchae.Ecoti.dll"),
    ("UstAchae-ClipOnSight", "items/cliponsight/clipons/package", "items/cliponsight/pvs22/ServerSource/bin/Release/all/UstAchae.ClipOnSight.dll"),
]
# Folders of the earlier releases (each mod on its own): to be deleted when updating, or SPT skips the joined mod.
OLD = ["SPT_Runtime/user/mods/" + m for m in ("UstAchae-Justachae", "UstAchae-ENVGB", "UstAchae-FPANO", "UstAchae-ECOTI", "UstAchae-ClipOnSight")] \
    + ["BepInEx/plugins/" + m for m in ["UstAchae-Justachae"] + CLIENTS]


# The AN/PVS-27 and UTCx models' author (CGTrader) allows them in mods as game bundles only ("as far as they dont share
# original files", 2026-11-26): nothing but the built bundles is ever taken in. Logs are never shipped.
def add_tree(z, src, dest):
    n = 0
    for root, _, files in os.walk(src):
        for f in sorted(files):
            if f.endswith(".log"):
                continue
            path = os.path.join(root, f)
            z.write(path, dest + "/" + os.path.relpath(path, src).replace(os.sep, "/"))
            n += 1
    return n


# A server part staged as its own mod folder: its DLL, its db, and just the bundles its bundles.json names.
def stage_server(stage, name, src, dll):
    dest = os.path.join(stage, name)
    os.makedirs(dest)
    shutil.copy2(dll, dest)
    # (the clip-ons' own list is in their mods.py; the bundles.json beside their files is an old one, without the risers)
    if name == "UstAchae-ClipOnSight":
        sys.path.insert(0, os.path.join(HERE, "items", "cliponsight"))
        import mods
        listed = mods.manifest("all", mods.MODS["all"]["shipped"])
    else:
        with open(os.path.join(src, "bundles.json"), encoding="utf-8-sig") as f:
            listed = json.load(f)
    with open(os.path.join(dest, "bundles.json"), "w", encoding="utf-8") as f:
        json.dump(listed, f, indent=2)
    keys = [m["key"] for m in listed["manifest"]]
    # Every model of ours an item names must be among them.
    for root, _, files in os.walk(os.path.join(src, "db")):
        for file in files:
            with open(os.path.join(root, file), encoding="utf-8-sig") as f:
                lost = set(re.findall(r"ustachae_\w+/\w+\.bundle", f.read())) - set(keys)
            if lost:
                sys.exit(f"{name}: {file} uses bundles that are not listed: {', '.join(sorted(lost))}")
    for key in keys:
        os.makedirs(os.path.dirname(os.path.join(dest, "bundles", key)), exist_ok=True)
        shutil.copy2(os.path.join(BUNDLES, key), os.path.join(dest, "bundles", key))
    shutil.copytree(os.path.join(src, "db"), os.path.join(dest, "db"))
    if name == "UstAchae-ClipOnSight":
        # which rail slots sit on top: measured once, kept beside the AN/PVS-22's files (its mods.py names it)
        shutil.copy2(mods.TOP_RAILS, os.path.join(dest, "db", "top_rails.json"))
    return len(keys)


def version_in(path, pattern):
    with open(path, encoding="utf-8-sig") as f:
        m = re.search(pattern, f.read())
    return m.group(1) if m else None


def main():
    server_only = "--server" in sys.argv
    if server_only: sys.argv.remove("--server")
    version = sys.argv[1]
    game = os.path.abspath(sys.argv[2] if len(sys.argv) > 2 else os.path.join(HERE, "..", ".."))
    trader = os.path.join(HERE, "trader")
    dll = os.path.join(trader, "bin", "Release", "UstAchae.Justachae.dll")
    f12 = os.path.join(HERE, "client", "bin", "UstAchae.Justachae.Client.dll")
    meta = os.path.join(COLLECTION, "ServerSource", "Metadata.cs")
    for path, pattern in ((meta, r'Version \{ get; init; \} = new\("([^"]+)"\)'), *([] if server_only else [(os.path.join(HERE, "client", "JustachaePlugin.cs"), r'Version = "([^"]+)"')])):
        if version_in(path, pattern) != version:
            sys.exit(f"{path} says {version_in(path, pattern)}, not {version}")
    for need in [dll] + ([] if server_only else [f12] + [os.path.join(game, CLIENT[:-len("Justachae")], m) for m in CLIENTS]) + [os.path.join(HERE, p) for _, src, d in SERVERS for p in (src, d)]:
        if not os.path.exists(need):
            sys.exit(f"missing: {need}")

    # The separate server folders, staged; then joined into one.
    work = os.path.join(HERE, "build")
    shutil.rmtree(work, ignore_errors=True)
    stage = os.path.join(work, "stage")
    t = os.path.join(stage, "UstAchae-Justachae")
    os.makedirs(os.path.join(t, "db"))
    shutil.copy2(dll, t)
    for f in ("goods.json", "trader-base.json", "prices.json"):
        # (as committed: goods being tried out in the working copy are not for a release)
        with open(os.path.join(t, "db", f), "wb") as out:
            out.write(subprocess.run(["git", "show", f"HEAD:trader/db/{f}"], cwd=HERE, check=True, capture_output=True).stdout)
    shutil.copytree(os.path.join(trader, "res"), os.path.join(t, "res"))
    for name, src, d in SERVERS:
        print(f"{name}: {stage_server(stage, name, os.path.join(HERE, src), os.path.join(HERE, d))} bundles")
    joined = os.path.join(work, "Justachae")
    subprocess.run([sys.executable, os.path.join(COLLECTION, "build_collection.py"), stage, "--release", joined], check=True)
    if any("6a5b0e0a" in open(os.path.join(r, f), encoding="utf-8", errors="ignore").read()
           for r, _, fs in os.walk(joined) for f in fs if f.endswith((".json", ".txt"))) or os.path.exists(os.path.join(joined, "packs", "cliponsight-pvs22")):
        sys.exit("the bow or the AN/PVS-22 got in")
    if server_only:
        print(joined)
        return

    os.makedirs(os.path.join(HERE, "dist"), exist_ok=True)
    out = os.path.join(HERE, "dist", f"Justachae-{version}.zip")
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
        print(f"{SERVER}: {add_tree(z, joined, SERVER)} files")
        z.write(f12, f"{CLIENT}/UstAchae.Justachae.Client.dll")
        names = set()
        for m in CLIENTS:
            src = os.path.join(game, CLIENT[:-len("Justachae")], m)
            for f in sorted(os.listdir(src)):
                if f.endswith(".log") or f in names:
                    sys.exit(f"{m}/{f}: a log, or a name two plugins share") if f in names else None
                    continue
                names.add(f)
                z.write(os.path.join(src, f), f"{CLIENT}/{f}")
        print(f"{CLIENT}: {len(names) + 1} files")
        z.write(os.path.join(HERE, "README.md"), "Justachae-README.md")
    print(out)


if __name__ == "__main__":
    main()
