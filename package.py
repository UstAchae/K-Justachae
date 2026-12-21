"""Build the K-Justachae release zip: the trader plus the item mods it sells.

Usage: python package.py <version> [game folder]
  version      e.g. 0.3.0-beta.1 (goes into the zip's name)
  game folder  the SPT install the client plugins are taken from (default: three folders up)

The trader comes from this repo (build it first: dotnet build trader -c Release; sh client/build.sh). The server parts of ENVG-B, F-PANO,
ECOTI and the clip-on sights come from their own repos beside this one (build them there first), whatever way they are
installed in the game; their client plugins are copied as installed in that game folder.
"""
import json
import os
import re
import subprocess
import sys
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
SERVER = "SPT_Runtime/user/mods"
CLIENT = "BepInEx/plugins"

# The item mods' client plugins, as installed; and their server parts: folder in the zip, then beside this repo the folder
# with db, bundles and bundles.json, and the built DLL.
CLIENTS = [f"{CLIENT}/{m}" for m in ("JustachaeENVGB", "JustachaeFPANO", "JustachaeECOTI", "UstAchae-ClipOnSight")]
REPOS = os.path.join(HERE, "..")
SERVERS = [
    ("UstAchae-ENVGB", "K-ENVG-B/server", "K-ENVG-B/server/src/bin/Release/UstAchae.Envgb.dll"),
    ("UstAchae-FPANO", "K-FPANO/server", "K-FPANO/server/src/bin/Release/UstAchae.Fpano.dll"),
    ("UstAchae-ECOTI", "K-ECOTI/server", "K-ECOTI/server/src/bin/Release/UstAchae.Ecoti.dll"),
    ("UstAchae-ClipOnSight", "EFTClipOnSight/clipons/package", "EFTClipOnSight/pvs22/ServerSource/bin/Release/all/UstAchae.ClipOnSight.dll"),
]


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


# A server part: its DLL, its db, and just the bundles its bundles.json names.
def add_server(z, name, src, dll):
    dest = f"{SERVER}/{name}"
    z.write(dll, f"{dest}/{os.path.basename(dll)}")
    # (the clip-ons' own list is in their mods.py; the bundles.json beside their files is an old one, without the risers)
    if name == "UstAchae-ClipOnSight":
        sys.path.insert(0, os.path.join(REPOS, "EFTClipOnSight"))
        import mods
        listed = mods.manifest("all", mods.MODS["all"]["shipped"])
    else:
        with open(os.path.join(src, "bundles.json"), encoding="utf-8-sig") as f:
            listed = json.load(f)
    z.writestr(f"{dest}/bundles.json", json.dumps(listed, indent=2))
    keys = [m["key"] for m in listed["manifest"]]
    # Every model of ours an item names must be among them.
    for root, _, files in os.walk(os.path.join(src, "db")):
        for file in files:
            with open(os.path.join(root, file), encoding="utf-8-sig") as f:
                lost = set(re.findall(r"ustachae_\w+/\w+\.bundle", f.read())) - set(keys)
            if lost:
                sys.exit(f"{name}: {file} uses bundles that are not listed: {', '.join(sorted(lost))}")
    for key in keys:
        z.write(os.path.join(src, "bundles", key), f"{dest}/bundles/{key}")
    return 2 + len(keys) + add_tree(z, os.path.join(src, "db"), f"{dest}/db")


def main():
    version = sys.argv[1]
    game = os.path.abspath(sys.argv[2] if len(sys.argv) > 2 else os.path.join(HERE, "..", ".."))
    trader = os.path.join(HERE, "trader")
    dll = os.path.join(trader, "bin", "Release", "UstAchae.Justachae.dll")
    f12 = os.path.join(HERE, "client", "bin", "UstAchae.Justachae.Client.dll")
    for need in [dll, f12] + [os.path.join(game, m) for m in CLIENTS] + [os.path.join(REPOS, p) for _, src, d in SERVERS for p in (src, d)]:
        if not os.path.exists(need):
            sys.exit(f"missing: {need}")
    os.makedirs(os.path.join(HERE, "dist"), exist_ok=True)
    out = os.path.join(HERE, "dist", f"K-Justachae-{version}.zip")
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
        t = f"{SERVER}/UstAchae-Justachae"
        z.write(dll, f"{t}/UstAchae.Justachae.dll")
        z.write(f12, f"{CLIENT}/UstAchae-Justachae/UstAchae.Justachae.Client.dll")
        for f in ("goods.json", "trader-base.json", "prices.json"):
            # (as committed: goods being tried out in the working copy are not for a release)
            z.writestr(f"{t}/db/{f}", subprocess.run(["git", "show", f"HEAD:trader/db/{f}"], cwd=HERE, check=True, capture_output=True).stdout)
        z.write(os.path.join(trader, "res", "avatar.jpg"), f"{t}/res/avatar.jpg")
        for name, src, d in SERVERS:
            print(f"{name}: {add_server(z, name, os.path.join(REPOS, src), os.path.join(REPOS, d))} files")
        for m in CLIENTS:
            print(f"{m}: {add_tree(z, os.path.join(game, m), m)} files")
        z.write(os.path.join(HERE, "README.md"), "K-Justachae/README.md")
    print(out)


if __name__ == "__main__":
    main()
