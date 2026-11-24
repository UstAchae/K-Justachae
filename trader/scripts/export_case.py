"""Write the trader's goods (db/goods.json) from the THICC item case in an SPT profile.

Each top-level item in the case, with everything attached to it, becomes one offer.
Usage: python export_case.py <profile.json> <goods.json>
The profile is only read. Item IDs are replaced with stable IDs derived from the old ones,
so re-exporting the same case gives the same offers.
"""
import hashlib
import json
import sys

THICC_CASE = "5c0a840b86f7742ffa4f2482"
DROP_SLOTS = {"patron_in_weapon"}  # a chambered round is not sold with the gun
DROP_UPD = {"SpawnedInSession", "StackObjectsCount"}


def new_id(old):
    return hashlib.sha256(("justachae:" + old).encode()).hexdigest()[:24]


def main(profile_path, out_path):
    profile = json.load(open(profile_path, encoding="utf-8"))
    inv = profile["characters"]["pmc"]["Inventory"]
    items = inv["items"]
    children = {}
    for i in items:
        children.setdefault(i.get("parentId"), []).append(i)
    cases = [i for i in items if i["_tpl"] == THICC_CASE and i.get("parentId") == inv["stash"]]
    if len(cases) != 1:
        sys.exit(f"expected one THICC case in the stash, found {len(cases)}")

    offers = []
    tops = sorted(children.get(cases[0]["_id"], []),
                  key=lambda t: (t.get("location", {}).get("y", 0), t.get("location", {}).get("x", 0)))
    for top in tops:
        tree = []

        def walk(x, parent):
            if x.get("slotId") in DROP_SLOTS:
                return
            out = {"_id": new_id(x["_id"]), "_tpl": x["_tpl"]}
            if parent is not None:
                out["parentId"] = parent
                out["slotId"] = x["slotId"]
            upd = {k: v for k, v in (x.get("upd") or {}).items() if k not in DROP_UPD}
            if "Repairable" in upd:  # sold new
                upd["Repairable"] = {"Durability": upd["Repairable"]["MaxDurability"],
                                     "MaxDurability": upd["Repairable"]["MaxDurability"]}
            if upd:
                out["upd"] = upd
            tree.append(out)
            for c in children.get(x["_id"], []):
                walk(c, out["_id"])

        walk(top, None)
        offers.append({"items": tree})

    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump({"source": "THICC item case", "offers": offers}, f, indent=1)
        f.write("\n")
    print(f"{len(offers)} offers, {sum(len(o['items']) for o in offers)} items -> {out_path}")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
