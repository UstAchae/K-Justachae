"""Re-point our item bundles from the 4.1.6 game's shared objects to the same ones of the 5.0.0 game.

Usage: python tools/repoint.py <in folder> <out folder> [old game] [new game]
A bundle built for 4.1.6 names the game's shaders, cubemaps, masks and light cookies by number, and the numbers changed.
Each is looked up by its bundle, type and name in both games; a material's that is not found exactly once stops the script. Nothing
is rebuilt: the models, textures and settings stay byte for byte what they were.
"""
import sys, os, glob, json
import UnityPy
GAMES = sys.argv[3:5] if len(sys.argv) > 4 else ['D:/games/SPT-4.1.6', 'D:/games/SPT-5.0.0']
WIN = '/EscapeFromTarkov_Data/StreamingAssets/Windows/'
RENAMED = {('EFT.CameraControl', 'ScopeThermalVisionData'): ''}   # scripts whose namespace is another in 5.0.0
_cache = {}


def files(env):
    return [f for f in env.file.files.values() if hasattr(f, 'objects')]


def name_of(o):
    if o.type.name == 'Shader':
        return o.read_typetree()['m_ParsedForm']['m_Name']
    return o.peek_name()


def index(game, key):
    """One game bundle: its CAB name, id -> (type, name), (type, name) -> ids."""
    if (game, key) not in _cache:
        sf = files(UnityPy.load(game + WIN + key))[0]
        cab = sf.name
        by_id = {i: (o.type.name, name_of(o)) for i, o in sf.objects.items()}
        by_name = {}
        for i, k in by_id.items(): by_name.setdefault(k, []).append(i)
        _cache[game, key] = cab, by_id, by_name
    return _cache[game, key]


def walk(node, fn):
    if isinstance(node, dict):
        if 'm_FileID' in node and 'm_PathID' in node:
            fn(node); return
        for v in node.values(): walk(v, fn)
    elif isinstance(node, (list, tuple)):
        for v in node: walk(v, fn)


def main():
    src, out = sys.argv[1:3]
    keys = json.load(open(os.path.join(os.path.dirname(os.path.abspath(src)), 'bundles.json'), encoding='utf-8-sig'))['manifest']
    log, gone = {}, set()
    for e in keys:
        for k in e['dependencyKeys']:
            if not os.path.exists(GAMES[1] + WIN + k): sys.exit(f'{e["key"]}: {k} is not in the new game')
        path = os.path.join(src, e['key'])
        env = UnityPy.load(path)
        old = {index(GAMES[0], k)[0].lower(): k for k in e['dependencyKeys']}
        for sf in files(env):
            for o in sf.objects.values():
                t = o.type.name
                if t in ('Mesh', 'Texture2D', 'Shader'): continue
                tree = o.read_typetree()
                changed = []
                if t == 'MonoScript':
                    k = (tree['m_Namespace'], tree['m_ClassName'])
                    if k in RENAMED: tree['m_Namespace'] = RENAMED[k]; changed.append(1)

                def fix(p):
                    if not p['m_FileID'] or not p['m_PathID']: return
                    cab = sf.externals[p['m_FileID'] - 1].path.split('/')[-1].lower()
                    key = old.get(cab)
                    if key is None: sys.exit(f'{e["key"]}: {cab} is none of its dependencies')
                    what = index(GAMES[0], key)[1].get(p['m_PathID'])
                    ids = index(GAMES[1], key)[2].get(what, [])
                    if not ids and t == 'MonoBehaviour':   # only the UTC XII's thermal data: what 5.0.0 no longer keeps apart
                        gone.add((key, what)); p['m_FileID'] = p['m_PathID'] = 0; changed.append(1); return
                    if len(ids) != 1: sys.exit(f'{e["key"]}: {key} {what} found {len(ids)} times in the new game')
                    log[key, what] = (p['m_PathID'], ids[0])
                    p['m_PathID'] = ids[0]; changed.append(1)
                walk(tree, fix)
                if changed: o.save_typetree(tree)
            for x in sf.externals:   # the bundles' inner names, should any have changed
                cab = x.path.split('/')[-1].lower()
                if cab in old:
                    new = index(GAMES[1], old[cab])[0]
                    x.path = f'archive:/{new}/{new}'
        dest = os.path.join(out, e['key']); os.makedirs(os.path.dirname(dest), exist_ok=True)
        with open(dest, 'wb') as f: f.write(env.file.save(packer='lz4'))
        print(e['key'], os.path.getsize(path), '->', os.path.getsize(dest))
    for k, w in sorted(gone, key=str): print(f'emptied (not in the new game): {k}: {w}')
    for (k, w), (a, b) in sorted(log.items(), key=str): print(f'{k}: {w[0]} {w[1]!r} {a} -> {b}')


if __name__ == '__main__':
    main()
