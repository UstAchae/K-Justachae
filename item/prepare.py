# Item side of K-ECOTI: the Safran DSI AN/PAS-29B ECOTI (3DMA model, one mesh, one PBR set) into the Unity project's
# Source folder: the mesh in the item's root frame, its textures, and the prefab's node list (info.json).
#
# Frames. Blender (z up, the thermal lens looking along -y) -> Unity (y up, z forward): (x, y, z) -> (-x, z, -y), a
# mirror, so triangle winding is reversed. The item's ROOT is the clamp ring's frame: origin at the ring's centre,
# +z along its axis (the host's objective axis, forward), +y up (the body hangs below the ring). The host's slot node
# puts that frame on the host's objective (see SLOTS in server/db/items.json and the client).
#
# Measured on the model (Unity frame, metres): clamp ring inner radius 19.4 mm (the PVS-14's and PVS-31A's objectives
# are 19.5 mm), centred at (0, 0.0447) over z -0.0135..-0.0052; thermal lens centred at (0, 0.0035), its glass face at
# z 0.0432, about 7 mm radius.
#
# Run: blender -b --factory-startup --python item/export_parts.py -- <Safran_DSI_ANPAS_29B_ECOTI.blend> item/src/parts
#      python item/prepare.py
import json
from pathlib import Path
import numpy as np
from PIL import Image
from native_look import match_spec, stretch_albedo

ITEM = Path(__file__).resolve().parent
PARTS = ITEM / 'src' / 'parts'
TEX = Path(r'D:/games/models/ECOTI/extracted/NVG_ECOTI_v01/Textures/PBR_Safran_ECOTI_tx')
OUT = ITEM / 'Unity' / 'Assets' / 'Source' / 'blk'
PART = 'Safran_DSI_ANPAS_29B_ECOTI'
TEX_SIZE = 2048

RING_CENTRE = np.array([0.0, 0.0447, -0.00935])   # the clamp ring (its axis z), model frame
LENS = np.array([0.0, 0.0035, 0.0432])            # the thermal lens's glass, centre
ROOT, MESH, LENS_NODE = 'ecoti_pas29b', 'ecoti_pas29b_LOD0', 'ecoti_thermal_lens'


def to_unity(p): return np.stack([-p[:, 0], p[:, 2], -p[:, 1]], 1)


def weld(P, N, U):
    key = np.round(np.hstack([P * 1e5, N * 1e3, U * 1e5])).astype(np.int64)
    _, first, inverse = np.unique(key, axis=0, return_index=True, return_inverse=True)
    return P[first], N[first], U[first], inverse.ravel().astype(np.int32)


def write_mesh(path, P, N, U):
    P, N, U, tri = weld(P, N, U)
    with open(path, 'wb') as f:
        np.array([len(P), len(tri) // 3, 1], np.int32).tofile(f)
        P.astype(np.float32).tofile(f); N.astype(np.float32).tofile(f); U.astype(np.float32).tofile(f)
        np.array([len(tri)], np.int32).tofile(f); tri.tofile(f)
    print(f'{path.relative_to(ITEM)}: {len(P)} vertices, {len(tri) // 3} triangles')


def channel(path, size):
    return np.asarray(Image.open(path).convert('L').resize((size, size), Image.LANCZOS)).astype(np.float64) / 255


def textures():
    """albedo (alpha: reflection), spec and normal for the game's p0 shader, from the PBR set (as K-FPANO does)."""
    f = lambda k: TEX / f'ECOTI_{k}.png'
    size = TEX_SIZE
    base = np.asarray(Image.open(f('BaseColor')).convert('RGB').resize((size, size), Image.LANCZOS)).astype(np.float64) / 255
    ao, rough, metal = (channel(f(k), size) for k in ('AO', 'Roughness', 'Metalness'))
    gloss = 1 - rough
    albedo = base * (0.25 + 0.75 * ao[..., None])
    painted = base.max(-1) > 2 / 255
    albedo = stretch_albedo(albedo, painted)
    reflect = np.clip(0.04 + 0.30 * metal * gloss + 0.12 * gloss ** 2, 0, 0.5)
    spec = match_spec((0.15 + 0.85 * gloss ** 1.5 * (0.5 + 0.5 * metal)) * (0.4 + 0.6 * ao), painted)
    save = lambda name, rgb, alpha=1.0: Image.fromarray((np.clip(np.dstack([rgb, np.broadcast_to(alpha, rgb.shape[:2])]), 0, 1) * 255).astype(np.uint8), 'RGBA').save(OUT / f'{name}_body.png')
    save('albedo', albedo, reflect)
    save('spec', np.dstack([spec] * 3))
    normal = np.asarray(Image.open(f('OpenGL_Normal')).convert('RGB').resize((size, size), Image.LANCZOS)).astype(np.float64) / 255
    save('normal', normal)


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    d = np.load(PARTS / f'{PART}.npz')
    P = to_unity(d['pos'].astype(np.float64)) - RING_CENTRE
    N = to_unity(d['nor'].astype(np.float64))
    U = d['uv'].astype(np.float64)
    idx = np.arange(len(P)).reshape(-1, 3)[:, [0, 2, 1]].ravel()   # the mirror reverses the winding
    write_mesh(OUT / f'{MESH}.bin', P[idx], N[idx], U[idx])
    nodes = [{'name': MESH, 'parent': '', 'pos': [0, 0, 0], 'rot': [0, 0, 0, 1], 'mesh': MESH, 'mat': 'body'},
             # the thermal objective, for the client's lens camera: its glass face's centre, +z out of the lens (forward)
             {'name': LENS_NODE, 'parent': MESH, 'pos': (LENS - RING_CENTRE).tolist(), 'rot': [0, 0, 0, 1], 'mesh': '', 'mat': ''}]
    info = {'colour': 'blk', 'item': 'ecoti', 'root': ROOT, 'nodes': nodes,
            'ringRadius': 0.0194, 'lens': (LENS - RING_CENTRE).tolist()}
    (OUT / 'info_ecoti.json').write_text(json.dumps(info, indent=1))
    textures()
    print('ECOTI root frame: ring centre at origin; lens at', (LENS - RING_CENTRE).round(4), '; bounds', P.min(0).round(4), P.max(0).round(4))


if __name__ == '__main__':
    main()
