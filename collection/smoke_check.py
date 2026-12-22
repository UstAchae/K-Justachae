"""Compare what the isolated server (16971) serves with the Justachae Collection against the separate mods' data."""
import json, re, ssl, urllib.request, zlib
from pathlib import Path

W = Path(__file__).resolve().parent
PKG = W / "package/Justachae-Collection"
LOG = W.parent / "merge-smoke/smoke-out.log"
LIVE = Path(r"D:/games/SPT-4.1.6/SPT_Runtime/user/logs/spt/spt20261204.log")


def request(route):
    req = urllib.request.Request("https://127.0.0.1:16971" + route, data=b"{}",
                                 headers={"Content-Type": "application/json", "responsecompressed": "0", "requestcompressed": "0"})
    with urllib.request.urlopen(req, context=ssl._create_unverified_context(), timeout=120) as r:
        raw = r.read()
    try:
        return json.loads(raw)
    except Exception:
        return json.loads(zlib.decompress(raw))


def unwrap(x):
    return x.get("data", x) if isinstance(x, dict) else x


items = unwrap(request("/client/items"))
bundles = {b["Bundle"]["key"]: b["ModPath"] for b in unwrap(request("/singleplayer/bundles"))}

# Every 24-hex id that a pack's db defines as a new item ("_id"/"id" keys at item level) must be served.
ids = set()
for f in (PKG / "packs").rglob("*.json"):
    text = f.read_text(encoding="utf-8-sig")
    for m in re.finditer(r'"(?:_id|newId|id)"\s*:\s*"([0-9a-f]{24})"', text):
        ids.add(m.group(1))
served = {i for i in ids if i in items}
man = [e["key"] for e in json.loads((PKG / "bundles.json").read_text(encoding="utf-8"))["manifest"]]
missing_b = [k for k in man if k not in bundles]
wrong_path = sorted({bundles[k] for k in man if k in bundles and "Justachae-Collection" not in bundles[k]})


def mod_lines(text):
    out = set()
    for line in text.splitlines():
        if re.search(r"(PVS-22|PVS-27|PVS-30|UTC XII) .*loaded|ECOTI loaded|ENVG-B loaded|F-PANO loaded|Justachae loaded|Justachae: ", line):
            out.add(re.sub(r"^\[[^]]*\]\[[^]]*\]\[[^]]*\] ", "", line).strip())
    return out


before = mod_lines(LIVE.read_text(encoding="utf-8", errors="replace"))
after = mod_lines(LOG.read_text(encoding="utf-8", errors="replace"))
print(json.dumps({
    "idsInPackData": len(ids), "servedAsItems": len(served),
    "bundles": len(man), "missingBundles": missing_b, "bundleModPathsNotCollection": wrong_path,
    "loadLinesLive": len(before), "loadLinesCollection": len(after),
    "onlyLive": sorted(before - after), "onlyCollection": sorted(after - before),
}, indent=2, ensure_ascii=False))
