"""What our item bundles take from the game's own bundles: python list_refs.py <bundles folder> <4.1.6 game> <5.0.0 game> """
import sys, os, json, glob, collections, pickle
import UnityPy
src, old, new = sys.argv[1:4]
def ptrs(node, out):
    if isinstance(node, dict):
        if 'm_FileID' in node and 'm_PathID' in node:
            if node['m_FileID']: out.append((node['m_FileID'], node['m_PathID']))
        else:
            for v in node.values(): ptrs(v, out)
    elif isinstance(node, (list, tuple)):
        for v in node: ptrs(v, out)
use = collections.defaultdict(lambda: collections.defaultdict(set))
scripts = collections.defaultdict(set); unread = collections.Counter()
for p in glob.glob(src + '/**/*.bundle', recursive=True):
    n = os.path.basename(p); env = UnityPy.load(p)
    for sf in env.file.files.values():
        if not hasattr(sf, 'objects'): continue
        for o in sf.objects.values():
            if o.type.name == 'MonoScript':
                d = o.read_typetree(); scripts[(d['m_AssemblyName'], d['m_Namespace'], d['m_ClassName'])].add(n); continue
            if o.type.name in ('Mesh', 'Shader'): continue
            if o.type.name == 'Texture2D': continue
            try: t = o.read_typetree()
            except Exception as e: unread[(n, o.type.name, str(e)[:60])] += 1; continue
            r = []; ptrs(t, r)
            for f, i in r: use[sf.externals[f-1].path][i].add((n, o.type.name))
for c, m in use.items():
    print('\n', c, len(m))
    for i, w in m.items(): print('   ', i, sorted({t for _, t in w}), len({b for b, _ in w}), 'bundles')
print('\nscripts'); [print('  ', k, len(v), sorted(v)[:3]) for k, v in scripts.items()]
print(unread)
