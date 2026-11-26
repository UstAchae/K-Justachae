"""Build the K-Justachae release zip: the trader plus the item mods it sells.

Usage: python package.py <version> [game folder]
  version      e.g. 0.3.0-beta.1 (goes into the zip's name)
  game folder  the SPT install the item mods are taken from (default: three folders up)

The trader comes from this repo (build it first: dotnet build trader -c Release). ENVG-B, F-PANO, ECOTI and
the clip-on sights are copied as they are installed in that game folder (their own repos build them).
"""
import json
import os
import sys
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
SERVER = "SPT_Runtime/user/mods"
CLIENT = "BepInEx/plugins"

# (folder in the zip, folder in the game) for the item mods; each must be installed.
ITEM_MODS = [
    f"{SERVER}/UstAchae-ENVGB", f"{CLIENT}/JustachaeENVGB",
    f"{SERVER}/UstAchae-FPANO", f"{CLIENT}/JustachaeFPANO",
    f"{SERVER}/UstAchae-ECOTI", f"{CLIENT}/JustachaeECOTI",
    f"{SERVER}/UstAchae-ClipOnSight", f"{CLIENT}/UstAchae-ClipOnSight",
]


# Bundles never shipped (with their bundles.json entries). Empty since 2026-11-26: the CGTrader author of the AN/PVS-27
# and UTCx models allowed them in mods as game bundles ("as far as they dont share original files"), so K-ClipOnSight's
# built pvs27/utc bundles ship. Logs of the players' build scripts are never shipped.
PLAYER_BUILT: set[str] = set()
SKIP_SUFFIX = (".log",)
# The built bundles ship, so K-ClipOnSight's model-free templates and the scripts that fill them are left out.
SKIP_PREFIX = (f"{SERVER}/UstAchae-ClipOnSight/templates/", f"{SERVER}/UstAchae-ClipOnSight/build_")


def add_tree(z, src, dest):
    n = 0
    for root, _, files in os.walk(src):
        for f in sorted(files):
            path = os.path.join(root, f)
            name = dest + "/" + os.path.relpath(path, src).replace(os.sep, "/")
            if name in PLAYER_BUILT or f.endswith(SKIP_SUFFIX) or name.startswith(SKIP_PREFIX):
                continue
            if f == "bundles.json":
                manifest = json.load(open(path, encoding="utf-8"))
                keys = {b.split("/bundles/", 1)[1] for b in PLAYER_BUILT if b.startswith(dest + "/")}
                manifest["manifest"] = [m for m in manifest["manifest"] if m["key"] not in keys]
                z.writestr(name, json.dumps(manifest, indent=2))
            else:
                z.write(path, name)
            n += 1
    return n


def main():
    version = sys.argv[1]
    game = os.path.abspath(sys.argv[2] if len(sys.argv) > 2 else os.path.join(HERE, "..", ".."))
    trader = os.path.join(HERE, "trader")
    dll = os.path.join(trader, "bin", "Release", "UstAchae.Justachae.dll")
    for need in [dll] + [os.path.join(game, m) for m in ITEM_MODS]:
        if not os.path.exists(need):
            sys.exit(f"missing: {need}")
    os.makedirs(os.path.join(HERE, "dist"), exist_ok=True)
    out = os.path.join(HERE, "dist", f"K-Justachae-{version}.zip")
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
        t = f"{SERVER}/UstAchae-Justachae"
        z.write(dll, f"{t}/UstAchae.Justachae.dll")
        for f in ("goods.json", "trader-base.json", "prices.json"):
            z.write(os.path.join(trader, "db", f), f"{t}/db/{f}")
        z.write(os.path.join(trader, "res", "avatar.jpg"), f"{t}/res/avatar.jpg")
        for m in ITEM_MODS:
            print(f"{m}: {add_tree(z, os.path.join(game, m), m)} files")
        z.write(os.path.join(HERE, "README.md"), "K-Justachae/README.md")
    print(out)


if __name__ == "__main__":
    main()
