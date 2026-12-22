# Justachae Collection 0.1.0 (local)

My six server mods as one server mod. This is a LOCAL install layout only; each mod stays in its own
repository and is built and released there exactly as before.

| Pack | Mod (repository) | Server DLL |
|---|---|---|
| justachae | Justachae (trader) — K-Justachae | UstAchae.Justachae.dll |
| cliponsight | Justachae's Clip-on Sight — K-ClipOnSight | UstAchae.ClipOnSight.dll |
| cliponsight-pvs22 | Clip-on Sight: AN/PVS-22 (local only) | UstAchae.ClipOnSight.PVS22.dll |
| ecoti | Justachae's ECOTI — K-ECOTI | UstAchae.Ecoti.dll |
| envgb | Justachae's ENVG-B — K-ENVG-B | UstAchae.Envgb.dll |
| fpano | Justachae's F-PANO — K-FPANO | UstAchae.Fpano.dll |

- `UstAchae.Collection.dll` holds the only mod metadata (`com.ustachae.justachae.client`, the same as the client plugin).
- Each pack DLL is the repository build with its metadata removed and its `db` / `res` paths pointed
  at `packs/<pack>/`. Nothing else in the DLL changes.
- All model bundles are at the collection root (`bundles/`, `bundles.json`), where every pack already
  looks for them. No bundle keys clash.
- Client plugins in `BepInEx/plugins` are unchanged.

## Updating one mod

Do not copy a single mod folder (e.g. `UstAchae-ENVGB`) into `user/mods` next to this collection:
the collection lists all six GUIDs as incompatible, so SPT would then skip the whole collection.
Instead put the new build's mod folder in the source folder and rebuild:

    python .codex-work/justachae-collection/build_collection.py <folder holding the six UstAchae-* mod folders>

then replace `user/mods/Justachae-Collection` with `.codex-work/justachae-collection/package/Justachae-Collection`
while the game and server are closed.
