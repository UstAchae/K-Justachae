using System;
using System.Collections.Generic;
using EFT;
using EFT.CameraControl;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using MaterialList = Il2CppSystem.Collections.Generic.List<UnityEngine.Material>;

namespace UstAchae.Justachae;

// The thermal picture sees through the glass of the red dots and holographic sights on the gun in the hands, and only
// through the glass: the housing hides what is behind it (the user's, 2026-12-19: "瞄具要改成只有玻璃里面能看到后面").
// That is the outline's; in the full heat (white hot, black hot) the glass blocks, as a magnified scope's lens does (the
// user's, 2026-12-20: "给我改成挡住"): DrawWindows.
// Aiming through a magnified scope in the outline, its lens shows the outlines of what is behind it, not magnified (the
// user's, 2026-12-20: "正常显示后面的轮廓，但是不放大轮廓"): then the sights are drawn late whole, and the plugin lays
// their housing back over the copies everywhere but in the lens. With them whatever of the gun stands ahead of that lens (a
// clip-on sight, its riser, a front sight): the scope hides it, and its rings and screws were drawn in the lens (the
// user's, 2026-12-21: "热轮廓模式画出了夹式瞄具内幕的线条，而且还是被白光瞄具挡住的前提下").
// Most windows are drawn after the opaque scene and are not in its copies at all. Some are drawn with it (the EOTech's
// back lens): those are drawn a step later, after the thermal picture has taken its copies.
// Nothing is drawn twice and the game's own picture is the same: the same material pass into the same buffers, at the end
// of the G-buffer step, before the game's decals, its reflections and its lights; shadows, motion and depth as ever.
// Each material is a copy of the game's with its G-buffer pass left out while the main camera draws (the game's own one
// may be on another player's gun as well); the game's own are put back when the goggles are off.
internal static class SightLayer
{
    private sealed class Part
    {
        public Renderer Renderer = null!;
        public Material?[] Game = null!;    // as the game had them
        public Material?[] Own = null!;     // ours (null: left as it is)
        public int[] Pass = null!;
        public bool[] Solid = null!;        // drawn with the opaque scene, by whichever pass: in the frame's depth
        public bool Late;
        public SphericalHarmonicsL2 Light;  // the light probes' where it stands
        public bool Scope;                  // a housing drawn late for a magnified scope's lens
        public bool Placed;                 // ours are on the renderer now
    }

    private static readonly List<Part> _parts = new List<Part>();
    // Every part made for the sights on the gun, those not in use as well: a sight's other mode, or the next aim, has its
    // copies ready. (Made anew each time, 24 of them, it was felt; and K-3PS-C, which draws the gun for the eye that aims,
    // was left with copies already thrown away.)
    private static readonly Dictionary<(IntPtr Renderer, bool Housing), Part> _kept = new Dictionary<(IntPtr, bool), Part>();
    private static readonly List<ScopePrefabCache> _keptOf = new List<ScopePrefabCache>();   // the sights they are of
    private static int _made, _told;
    private static MaterialList? _nowList;   // (made when first used: the game's own kind of list)
    private static MaterialList _now => _nowList ??= new MaterialList();
    private static readonly int[] ShA = { Shader.PropertyToID("unity_SHAr"), Shader.PropertyToID("unity_SHAg"), Shader.PropertyToID("unity_SHAb") };
    private static readonly int[] ShB = { Shader.PropertyToID("unity_SHBr"), Shader.PropertyToID("unity_SHBg"), Shader.PropertyToID("unity_SHBb") };
    private static readonly int ShC = Shader.PropertyToID("unity_SHC");

    internal static int Count => _parts.Count;

    // ---- which they are: the glass faces of the sights the game aims the gun in the hands through (its own list),
    // each sight's own model only. A magnified scope is left as it is: its lens shows its own picture. Collected when
    // the list changes ----
    private static void Note(string what) => Plugin.Log?.LogInfo(FusionTag.Long + ": " + what);
    private static readonly List<ScopePrefabCache> _sights = new List<ScopePrefabCache>(), _listed = new List<ScopePrefabCache>();
    private static readonly HashSet<IntPtr> _skip = new HashSet<IntPtr>();
    private static readonly HashSet<string> _noted = new HashSet<string>();
    // each sight's window: the mesh the game marks as its collimator's own (CollimatorSight), the one it draws black and
    // solid under its own thermal goggles; in the game's files as wide as the sight's window
    private static readonly List<Renderer> _windows = new List<Renderer>();
    private static readonly List<int> _windowFaces = new List<int>();
    private static readonly List<Mesh?> _windowMeshes = new List<Mesh?>();
    private static bool _again;
    private static int _tries, _steady;
    private static bool _whole;
    private static Renderer? _lens;
    private const float AheadWithin = 0.06f;   // m from the line of the lens, beyond its own radius

    private static bool IsSlot(Transform t) => t.name.StartsWith("mod_", StringComparison.OrdinalIgnoreCase) && !t.name.StartsWith("mod_aim", StringComparison.OrdinalIgnoreCase);
    private static bool Named(string name) => name.IndexOf("linza", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("lens", StringComparison.OrdinalIgnoreCase) >= 0;

    // at the start of the main camera's frame: how many of their parts are drawn late in it
    // (lens: of the magnified scope aimed through in the outline, then the housings as well)
    internal static int Frame(EFT.Player? player, Renderer? lens)
    {
        if (Broken)
            return 0;
        try
        {
            int late = Gather(player, lens);
            // (the light where each stands, asked for here: what cannot be done is known before anything is left out)
            foreach (Part part in _parts)
                if (part.Late)
                    part.Light = Light(part.Renderer);
            return late;
        }
        catch (Exception e)
        {
            Broken = true;
            Plugin.Log?.LogError("The sights on the gun could not be set apart from the frame; the thermal picture takes them as they stand: " + e);
            End();
            Drop();
            return 0;
        }
    }

    internal static bool Broken { get; private set; }

    private static SphericalHarmonicsL2 Light(Renderer r)
    {
        Vector3 stands = r.probeAnchor != null ? r.probeAnchor.position : r.bounds.center;
        LightProbes.GetInterpolatedProbe_Injected(ref stands, r.m_CachedPtr, out SphericalHarmonicsL2 sh);
        return sh;
    }

    private static int Gather(EFT.Player? player, Renderer? lens)
    {
        bool whole = lens != null;
        _listed.Clear();
        var aims = player?.ProceduralWeaponAnimation?.ScopeAimTransforms;
        if (aims != null)
            for (int a = 0; a < aims.Count; a++)
                if (aims[a]?.ScopePrefabCache is { } cache && cache != null && !_listed.Exists(k => Il2.Same(k, cache)))
                    _listed.Add(cache);
        bool same = _listed.Count == _sights.Count;
        for (int i = 0; same && i < _listed.Count; i++)
            same = Il2.Same(_listed[i], _sights[i]);
        if (whole != _whole || whole && !Il2.Same(lens, _lens))
        {
            _whole = whole;
            _lens = lens;
            same = false;
        }
        if (!same)
            _tries = 0;
        if (!same || (_again && _tries < 10))
        {
            // (a part whose materials something else keeps changing is left to the game after a few times)
            _tries++;
            bool others = _listed.Count != _keptOf.Count;
            for (int i = 0; !others && i < _listed.Count; i++)
                others = !Il2.Same(_listed[i], _keptOf[i]);
            _keptOf.Clear();
            _keptOf.AddRange(_listed);
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            _made = 0;
            _parts.Clear();
            _sights.Clear();
            _windows.Clear();
            _windowFaces.Clear();
            _windowMeshes.Clear();
            _sights.AddRange(_listed);
            foreach (ScopePrefabCache sight in _sights)
            {
                Collect(sight.transform);
                for (int i = 0; i < sight.ModesCount; i++)
                {
                    CollimatorSight? red = sight.GetScopeModeInfo(i).CollimatorSight;
                    Renderer? window = red == null ? null : red.Renderer != null ? red.Renderer : red.GetComponent<Renderer>();
                    if (window == null || _windows.Exists(k => Il2.Same(k, window)))
                        continue;
                    _windows.Add(window);
                    Mesh? mesh = window.GetComponent<MeshFilter>() is { } filter && filter != null ? filter.sharedMesh : null;
                    _windowMeshes.Add(mesh);
                    _windowFaces.Add(mesh != null ? mesh.subMeshCount : 0);
                    if (_noted.Add("window " + sight.name + i))
                        Note("the sight " + sight.name + ": its window " + window.name + (mesh != null ? " blocks the full thermal picture" : " has no mesh, the thermal picture sees through it"));
                }
            }
            if (lens != null)
                Ahead(lens, player?.ProceduralWeaponAnimation?.CurrentScope?.Bone);
            PutBack(others);
            if (_told < 20)
            {
                _told++;
                Note("the gun's sights gone through in " + System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds.ToString("0.0") + " ms: " + _parts.Count + " part(s), " + _made + " of them made anew");
            }
        }
        _again = !Begin(out int late);
        _steady = _again ? 0 : _steady + 1;
        if (_steady > 60)
            _tries = 0;   // (changed once at every aim is not changed all the time)
        return late;
    }

    // what of the gun is in the lens's view: ahead of it, by the line from where the game puts the eye through its middle.
    // Taken generously: what is not in the lens is laid back as the housings are.
    private static void Ahead(Renderer lens, Transform? eye)
    {
        WeaponPrefab? gun = lens.GetComponentInParent<WeaponPrefab>();
        if (gun == null || eye == null)
            return;
        Bounds glass = lens.bounds;
        Vector3 middle = glass.center, along = (middle - eye.position).normalized;
        if (along == Vector3.zero)
            return;
        float within = Mathf.Min(glass.extents.x, Mathf.Min(glass.extents.y, glass.extents.z)) + glass.extents.magnitude * 0.6f + AheadWithin;
        Lods(gun.transform);
        int taken = 0;
        foreach (Renderer r in gun.GetComponentsInChildren<Renderer>(false))
        {
            if (r.TryCast<MeshRenderer>() == null || Il2.Same(r, lens) || _skip.Contains(r.Pointer))
                continue;
            Bounds b = r.bounds;
            float far = Vector3.Dot(b.center - middle, along)
                + Mathf.Abs(along.x) * b.extents.x + Mathf.Abs(along.y) * b.extents.y + Mathf.Abs(along.z) * b.extents.z;
            if (far <= 0.005f)
                continue;
            Vector3 onLine = middle + along * Mathf.Max(0f, Vector3.Dot(b.center - middle, along));
            if ((b.ClosestPoint(onLine) - onLine).magnitude < within && Take(r, true))
                taken++;
        }
        _skip.Clear();
        if (_noted.Add("ahead " + gun.name + taken))
            Note("aimed through a magnified scope in the outline: " + taken + " part(s) of the gun ahead of its lens left out of the lens");
    }

    // the parts of the models' lesser levels of detail, into _skip
    private static void Lods(Transform root)
    {
        _skip.Clear();
        foreach (LODGroup g in root.GetComponentsInChildren<LODGroup>(true))
        {
            var lods = g.GetLODs();
            for (int l = 1; l < lods.Length; l++)
                foreach (Renderer r in lods[l].renderers)
                    if (r != null)
                        _skip.Add(r.Pointer);
            if (lods.Length > 0)
                foreach (Renderer r in lods[0].renderers)
                    if (r != null)
                        _skip.Remove(r.Pointer);
        }
    }

    private static void Collect(Transform sight)
    {
        Transform root = sight;
        for (int k = 0; k < 24 && root.parent != null && !IsSlot(root.parent); k++)
            root = root.parent;
        if (root.parent == null)
            return;   // (not on a gun)
        var optics = root.GetComponentsInChildren<OpticSight>(true);
        bool magnified = optics.Length > 0;
        if (magnified && !_whole)
            return;
        Lods(root);
        // (the lens itself shows the scope's own picture: the game's)
        foreach (OpticSight optic in optics)
            if (optic != null && optic.LensRenderer != null)
                _skip.Add(optic.LensRenderer.Pointer);
        int taken = 0, housings = 0;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r.TryCast<MeshRenderer>() == null || _skip.Contains(r.Pointer))
                continue;
            bool other = false;
            for (Transform? t = r.transform; t != null && !Il2.Same(t, root) && !other; t = t.parent)
                other = IsSlot(t);
            if (other)
                continue;
            if (!magnified && Take(r, false)) taken++;
            else if (_whole && Take(r, true)) housings++;
        }
        _skip.Clear();
        if (_whole)
        {
            if (_noted.Add("whole " + root.name))
                Note("the sight " + root.name + ": aimed through a magnified scope in the outline, " + housings + " part(s) put after the thermal copies and laid back around the lens");
        }
        else if (_noted.Add(root.name))
            Note("the sight " + root.name + ": the thermal picture sees through its glass only; " + taken + " glass part(s) drawn with the opaque scene, put after its copies");
    }

    internal static bool Take(Renderer r, bool housing)
    {
        foreach (Part known in _parts)
            if (Il2.Same(known.Renderer, r))
                return false;
        if (_kept.TryGetValue((r.Pointer, !housing), out Part? otherwise) && otherwise.Placed)
        {
            Put(otherwise, null);
            otherwise.Placed = false;
        }
        if (_kept.TryGetValue((r.Pointer, housing), out Part? kept))
        {
            if (Fits(kept))
            {
                if (!kept.Placed)
                    Place(kept);
                _parts.Add(kept);
                return true;
            }
            Drop(kept);
        }
        var shared = r.sharedMaterials;
        var game = new Material?[shared.Length];
        for (int i = 0; i < game.Length; i++)
            game[i] = shared[i];
        var part = new Part { Renderer = r, Game = game, Own = new Material?[game.Length], Pass = new int[game.Length], Solid = new bool[game.Length], Scope = housing };
        bool any = false;
        for (int i = 0; i < game.Length; i++)
        {
            Material? m = game[i];
            if (m == null || m.renderQueue > 2500 || !(housing || Named(r.name) || Named(m.name)))
                continue;
            part.Solid[i] = true;   // (a glass face; of a housing, every face)
            int pass = m.FindPass("DEFERRED");
            if (pass < 0 || !m.GetShaderPassEnabled("Deferred"))
                continue;
            part.Own[i] = new Material(m) { name = m.name, hideFlags = HideFlags.DontSave };
            part.Pass[i] = pass;
            any = true;
        }
        if (!any)
            return false;
        Put(part, part.Own);
        part.Placed = true;
        _kept[(r.Pointer, housing)] = part;
        _made++;
        _parts.Add(part);
        return true;
    }

    // the renderer has still what it had when the copies were made (or left), and they are all there
    private static bool Fits(Part part)
    {
        if (part.Renderer == null)
            return false;
        part.Renderer.GetSharedMaterials(_now);
        if (_now.Count != part.Game.Length)
            return false;
        for (int i = 0; i < part.Game.Length; i++)
        {
            Material? own = part.Own[i], should = part.Placed && own is not null ? own : part.Game[i];
            if (own is not null && own == null || (should is null ? _now[i] != null : !Il2.Same(_now[i], should)))
                return false;
        }
        return true;
    }

    // the kept copies on again, as the game's own are now
    private static void Place(Part part)
    {
        for (int i = 0; i < part.Own.Length; i++)
            if (part.Own[i] is { } own && part.Game[i] is { } game && game != null)
            {
                own.CopyPropertiesFromMaterial(game);
                own.SetShaderPassEnabled("Deferred", true);   // (whatever the last frame it was used in left)
            }
        Put(part, part.Own);
        part.Placed = true;
    }

    // what was gathered before and is not now has the game's materials again; with other sights on the gun its copies go
    private static readonly List<Part> _leaving = new List<Part>();
    private static void PutBack(bool others)
    {
        _leaving.Clear();
        foreach (Part part in _kept.Values)
            if (!_parts.Contains(part) && (part.Placed || others))
                _leaving.Add(part);
        foreach (Part part in _leaving)
        {
            if (others || part.Renderer == null)
            {
                Drop(part);
                continue;
            }
            Put(part, null);
            part.Placed = false;
        }
        _leaving.Clear();
    }

    // ours where there is one, the game's elsewhere
    private static void Put(Part part, Material?[]? own)
    {
        part.Renderer.GetSharedMaterials(_now);
        if (_now.Count != part.Game.Length)
            return;
        var set = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material>(part.Game.Length);
        for (int i = 0; i < set.Length; i++)
        {
            // (one the game has changed meanwhile stays)
            Material? from = own != null ? part.Game[i] : part.Own[i], to = own != null ? part.Own[i] : part.Game[i];
            set[i] = to != null && from != null && Il2.Same(_now[i], from) ? to : _now[i];
        }
        part.Renderer.sharedMaterials = set;
    }

    // no thermal picture for now: the game's own materials back, ours kept for the next one
    internal static void Leave()
    {
        _parts.Clear();
        PutBack(false);
        _sights.Clear();
        _windows.Clear();
        _windowFaces.Clear();
        _windowMeshes.Clear();
        _again = false;
    }

    internal static void Drop()
    {
        _keptOf.Clear();
        _leaving.Clear();
        _leaving.AddRange(_kept.Values);
        foreach (Part part in _leaving)
            Drop(part);
        _leaving.Clear();
        _parts.Clear();
        _sights.Clear();
        _windows.Clear();
        _windowFaces.Clear();
        _windowMeshes.Clear();
        _again = false;
    }

    private static void Drop(Part part)
    {
        if (part.Placed && part.Renderer != null)
            Put(part, null);
        part.Placed = false;
        _kept.Remove((part.Renderer!.Pointer, part.Scope));
        foreach (Material? m in part.Own)
            if (m != null)
                Object.Destroy(m);
    }

    // the main camera's frame begins (its culling done): which of them are in it. False: the game changed one's
    // materials or one is gone, they are to be collected again.
    internal static bool Begin(out int late)
    {
        bool whole = true;
        late = 0;
        for (int p = _parts.Count - 1; p >= 0; p--)
        {
            Part part = _parts[p];
            bool same = part.Renderer != null;
            if (same)
            {
                part.Renderer!.GetSharedMaterials(_now);
                same = _now.Count == part.Own.Length;
                for (int i = 0; same && i < _now.Count; i++)
                    same = part.Own[i] is null || Il2.Same(_now[i], part.Own[i]);
            }
            if (!same)
            {
                Drop(part);
                _parts.RemoveAt(p);
                whole = false;
                continue;
            }
            Renderer r = part.Renderer!;
            part.Late = r.enabled && !r.forceRenderingOff && r.gameObject.activeInHierarchy && r.isVisible;
            if (!part.Late)
                continue;
            late++;
            foreach (Material? m in part.Own)
                m?.SetShaderPassEnabled("Deferred", false);
        }
        return whole;
    }

    // the main camera is done: any other camera draws them as the game does
    internal static void End()
    {
        foreach (Part part in _parts)
            if (part.Late)
                foreach (Material? m in part.Own)
                    if (m != null)
                        m.SetShaderPassEnabled("Deferred", true);
    }

    // into the G-buffer, with what the engine gives a renderer there itself: the light probes' light where it stands,
    // and the mark in the stencil that the lights go by
    internal static void Draw(CommandBuffer cb, Material material, int markPass)
    {
        cb.SetRenderTarget(GBuffer, BuiltinRenderTextureType.CameraTarget);
        foreach (Part part in _parts)
        {
            if (!part.Late)
                continue;
            Renderer r = part.Renderer;
            SphericalHarmonicsL2 sh = part.Light;
            for (int c = 0; c < 3; c++)
            {
                cb.SetGlobalVector(ShA[c], new Vector4(sh[c, 3], sh[c, 1], sh[c, 2], sh[c, 0] - sh[c, 6]));
                cb.SetGlobalVector(ShB[c], new Vector4(sh[c, 4], sh[c, 5], sh[c, 6] * 3f, sh[c, 7]));
            }
            cb.SetGlobalVector(ShC, new Vector4(sh[0, 8], sh[1, 8], sh[2, 8], 1f));
            cb.EnableShaderKeyword("LIGHTPROBE_SH");
            for (int i = 0; i < part.Own.Length; i++)
                if (part.Own[i] != null)
                    cb.DrawRenderer(r, part.Own[i], i, part.Pass[i]);
            cb.DisableShaderKeyword("LIGHTPROBE_SH");
            for (int i = 0; i < part.Own.Length; i++)
                if (part.Own[i] != null)
                    cb.DrawRenderer(r, material, i, markPass);
        }
    }

    private static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<RenderTargetIdentifier>? _gbuffer;
    private static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<RenderTargetIdentifier> GBuffer => _gbuffer ??= new(new RenderTargetIdentifier[]
        { BuiltinRenderTextureType.GBuffer0, BuiltinRenderTextureType.GBuffer1, BuiltinRenderTextureType.GBuffer2, BuiltinRenderTextureType.CameraTarget });

    // the sights' glass as one solid surface, with the window glass: the window's own mesh (the game lays it on the frame
    // itself; its renderer is always off: SPT 5.0.0's game switches it off as the sight is made, CollimatorSight.Awake, so
    // it is drawn by its mesh and "enabled" is not asked), and the faces drawn late. How many were drawn
    internal static int DrawWindows(CommandBuffer cb, Material material, int pass)
    {
        int drawn = 0;
        for (int w = 0; w < _windows.Count; w++)
        {
            Renderer r = _windows[w];
            Mesh? mesh = _windowMeshes[w];
            if (r == null || mesh == null || !r.gameObject.activeInHierarchy)
                continue;
            for (int i = 0; i < _windowFaces[w]; i++)
                cb.DrawMesh(mesh, r.transform.localToWorldMatrix, material, i, pass);
            drawn++;
        }
        DrawShape(cb, material, pass);
        return drawn;
    }

    // their shape alone
    internal static void DrawShape(CommandBuffer cb, Material material, int pass)
    {
        foreach (Part part in _parts)
            if (part.Late && !part.Scope)
                for (int i = 0; i < part.Solid.Length; i++)
                    if (part.Solid[i])
                        cb.DrawRenderer(part.Renderer, material, i, pass);
    }

    // the housings drawn late, their shape
    internal static void DrawHousings(CommandBuffer cb, Material material, int pass)
    {
        foreach (Part part in _parts)
            if (part.Late && part.Scope)
                for (int i = 0; i < part.Own.Length; i++)
                    if (part.Own[i] != null)
                        cb.DrawRenderer(part.Renderer, material, i, pass);
    }
}
