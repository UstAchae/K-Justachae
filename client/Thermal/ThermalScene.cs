using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using EFT.Interactive;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using V3 = System.Numerics.Vector3;

namespace UstAchae.Justachae;

// What the thermal picture must show differently from the eye's own frame it is made from (the user's, 2026-11-26: "我只要挡住
// 玻璃"): long-wave infrared does not pass window glass. (The paint on the walls was left out too until the user took that
// back, 2026-12-19: see the copies of the surfaces.)
// The scene is drawn once, by the main camera, with the glass see-through; only the thermal picture's copies of that frame
// are changed (nothing of the game's own picture): window glass (materials whose shader the T-7 shows solid, see
// SolidForThermal; the WindowsManager switches single-material windows off and draws them itself) is drawn by its mesh into a
// layer of its own, against the frame's depth, and laid over the copies as an even surface.
// Which renderers those are is found once per level scene as it loads (not while playing), and what stands still is merged
// into a few large meshes then: a frame only tests and draws those.
// (From fusion/ThermalScene.cs for the SPT 5.0.0 line. This game gives no mesh's buffers to a mod: the panes are read
// through the GPU, all of a scene's at once, MeshRead.shader. What runs over many points is worked out here in .NET's own
// numbers, for each of Unity's operations is a call into the game.)
internal static class ThermalScene
{
    private struct Box
    {
        internal V3 Min, Max;
        internal static Box Of(Bounds b)
        {
            Vector3 c = b.center, e = b.extents;
            return new Box { Min = new V3(c.x - e.x, c.y - e.y, c.z - e.z), Max = new V3(c.x + e.x, c.y + e.y, c.z + e.z) };
        }
        internal Box Wider(float by) => new() { Min = Min - new V3(by), Max = Max + new V3(by) };
        internal V3 Centre => (Min + Max) * 0.5f;
        internal bool Holds(V3 p, float slack) => p.X >= Min.X - slack && p.Y >= Min.Y - slack && p.Z >= Min.Z - slack && p.X <= Max.X + slack && p.Y <= Max.Y + slack && p.Z <= Max.Z + slack;
        internal float SquareTo(V3 p) => V3.DistanceSquared(p, V3.Clamp(p, Min, Max));
    }

    private sealed class Part
    {
        internal Renderer Renderer = null!;
        internal int Sub;
        internal Mesh Mesh = null!;
        internal WindowBreaker? Breaker;
        // a pane that does not move, its triangles read once as its scene loaded (in the world): drawn as part of its
        // block's one mesh, not on its own
        internal V3[]? Triangles;
        internal long Block;
        internal bool InBlock;
        internal bool Batched;
        internal Box Where;   // where the whole pane stood as its scene loaded
        internal Box Near;    // the same with room to move (a door's swing), for the ones drawn on their own
        internal bool Free;   // on a body of its own that physics moves: it can end up anywhere
        internal bool Broken; // broken, and its stuck pieces could not be merged: they are drawn one by one
        internal bool Gone => Renderer == null;
    }

    private static readonly List<Part> Glass = new();
    private static bool _hooked;

    // ---- the panes that do not move, merged ----
    // Drawn one by one, a town's windows cost the main thread 6.3 ms a frame on 4.1.6 (Ground Zero, 7696 panes known, 3379 in
    // the lens's view; measured in the user's raid 2026-11-28). The panes of a level stand still, so their triangles are read
    // once as each scene loads and merged into one mesh per block of the map (BlockSize a side); a frame then tests and draws
    // the blocks, a few dozen. A pane the game breaks leaves its block, which is made again with what is left in the frame.
    // What moves (a door's glass) or could not be read stays drawn on its own.
    private const float BlockSize = 32f;
    private sealed class Block
    {
        internal readonly List<Part> Parts = new();
        internal Mesh? Mesh;
        internal Box Box;
        internal bool Dirty;
    }
    private static readonly Dictionary<long, Block> _blocks = new();
    private static readonly List<Block> _blockList = new();
    private static readonly List<Part> _single = new();    // drawn on their own (moving, or not read)
    private static readonly List<Part> _broken = new();    // broken windows: their stuck pieces
    private static readonly Dictionary<IntPtr, Part> _byBreaker = new();
    private static bool _blocksDirty;
    private static float _buildAfter;
    private static int _merged, _notRead;

    private static long BlockOf(V3 at) => (long)MathF.Floor(at.X / BlockSize) * 1000003L + (long)MathF.Floor(at.Z / BlockSize);

    // ---- reading: every pane's triangles of one scene, drawn into one texture and read back once ----
    private const int ReadWidth = 1024, ReadRows = 2048;
    private static readonly Dictionary<(IntPtr, int), V3[]?> _read = new();

    private static void ReadAll(List<Part> parts)
    {
        _read.Clear();
        if (Effects.Of("Justachae/MeshRead") is not { } material || material.passCount < 2)
            return;
        var batch = new List<(Mesh Mesh, int Sub, int First, int Count)>();
        int total = 0;
        foreach (Part part in parts)
        {
            (IntPtr, int) key = (part.Mesh.Pointer, part.Sub);
            if (_read.ContainsKey(key))
                continue;
            _read[key] = null;
            if (part.Mesh.GetTopology(part.Sub) != MeshTopology.Triangles)
                continue;
            int count = (int)part.Mesh.GetIndexCount(part.Sub) / 3 * 3;
            if (count == 0 || count > ReadWidth * ReadRows)
                continue;
            if (total + count > ReadWidth * ReadRows)
            {
                ReadBatch(material, batch, total);
                batch.Clear();
                total = 0;
            }
            batch.Add((part.Mesh, part.Sub, total, count));
            total += count;
        }
        if (batch.Count > 0)
            ReadBatch(material, batch, total);
    }

    private static void ReadBatch(Material material, List<(Mesh Mesh, int Sub, int First, int Count)> batch, int total)
    {
        int height = (total + ReadWidth - 1) / ReadWidth;
        var target = new RenderTexture(ReadWidth, height, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
        target.Create();
        var command = new CommandBuffer { name = "Justachae window glass read" };
        command.SetRenderTarget(new RenderTargetIdentifier(target));
        command.ClearRenderTarget(false, true, Color.clear);
        command.SetGlobalFloat("_Width", ReadWidth);
        command.SetGlobalFloat("_Height", height);
        material.SetFloat("_Width", ReadWidth);
        material.SetFloat("_Height", height);
        int first = Shader.PropertyToID("_First");
        foreach (var one in batch)
        {
            command.SetGlobalFloat(first, one.First);
            command.DrawMesh(one.Mesh, Matrix4x4.identity, material, one.Sub, 1);
        }
        Graphics.ExecuteCommandBuffer(command);
        command.Release();
        RenderTexture? previous = RenderTexture.active;
        var copy = new Texture2D(ReadWidth, height, TextureFormat.RGBAFloat, false);
        RenderTexture.active = target;
        copy.ReadPixels(new Rect(0, 0, ReadWidth, height), 0, 0, false);
        Color[] pixels = copy.GetPixels();
        RenderTexture.active = previous;
        UnityEngine.Object.Destroy(copy);
        target.Release();
        UnityEngine.Object.Destroy(target);
        // (each pixel says itself which point it is: which way up the texture is does not matter)
        var points = new V3[total];
        var has = new bool[total];
        foreach (Color p in pixels)
        {
            int k = (int)(p.a + 0.5f) - 1;
            if (k < 0 || k >= total)
                continue;
            points[k] = new V3(p.r, p.g, p.b);
            has[k] = true;
        }
        foreach (var one in batch)
            if (Array.IndexOf(has, false, one.First, one.Count) < 0)
                _read[(one.Mesh.Pointer, one.Sub)] = points.AsSpan(one.First, one.Count).ToArray();
    }

    private static bool Still(Transform t) =>
        t.GetComponentInParent<WorldInteractiveObject>(true) == null && t.GetComponentInParent<Rigidbody>(true) == null
        && t.GetComponentInParent<Animator>(true) == null && t.GetComponentInParent<Animation>(true) == null;

    private static V3 Move(in Matrix4x4 m, V3 p) => new(
        m.m00 * p.X + m.m01 * p.Y + m.m02 * p.Z + m.m03, m.m10 * p.X + m.m11 * p.Y + m.m12 * p.Z + m.m13, m.m20 * p.X + m.m21 * p.Y + m.m22 * p.Z + m.m23);

    // one pane's triangles in the world, or null where they cannot be had or do not lie where its renderer does
    private static V3[]? TrianglesOf(Mesh mesh, int sub, Matrix4x4 toWorld, Box where)
    {
        if (!_read.TryGetValue((mesh.Pointer, sub), out V3[]? own) || own == null)
            return null;
        var triangles = new V3[own.Length];
        for (int i = 0; i < own.Length; i++)
        {
            V3 p = Move(toWorld, own[i]);
            if (!where.Holds(p, 0.1f))   // (read right: it lies where the renderer says it is, to 10 cm)
                return null;
            triangles[i] = p;
        }
        return triangles;
    }

    private static void IntoBlock(Part part)
    {
        part.Block = BlockOf(part.Where.Centre);
        if (!_blocks.TryGetValue(part.Block, out Block? block))
        {
            _blocks[part.Block] = block = new Block();
            _blockList.Add(block);
        }
        block.Parts.Add(part);
        block.Dirty = true;
        _blocksDirty = true;
    }

    private static readonly List<V3> _buildVertices = new(), _buildNormals = new();
    private static void Build(Block block)
    {
        block.Dirty = false;
        _buildVertices.Clear();
        _buildNormals.Clear();
        V3 min = new(float.MaxValue), max = new(float.MinValue);
        for (int k = block.Parts.Count - 1; k >= 0; k--)
        {
            Part part = block.Parts[k];
            if (part.Gone)
            {
                block.Parts.RemoveAt(k);
                continue;
            }
            if (part.Broken || part.Triangles == null)
                continue;
            V3[] t = part.Triangles;
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                V3 normal = V3.Cross(t[i + 1] - t[i], t[i + 2] - t[i]);
                float length = normal.Length();
                if (length < 1e-12f)
                    continue;
                normal /= length;
                for (int c = 0; c < 3; c++)
                {
                    V3 p = t[i + c];
                    _buildVertices.Add(p);
                    _buildNormals.Add(normal);
                    min = V3.Min(min, p);
                    max = V3.Max(max, p);
                }
            }
        }
        if (_buildVertices.Count == 0)
        {
            if (block.Mesh != null)
                UnityEngine.Object.Destroy(block.Mesh);
            block.Mesh = null;
            return;
        }
        if (block.Mesh == null)
            block.Mesh = new Mesh { name = "Justachae thermal window glass, merged", hideFlags = HideFlags.DontSave };
        else
            block.Mesh.Clear();
        block.Mesh.indexFormat = _buildVertices.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
        block.Mesh.vertices = Points(_buildVertices);
        block.Mesh.normals = Points(_buildNormals);
        var indices = new int[_buildVertices.Count];
        for (int i = 0; i < indices.Length; i++)
            indices[i] = i;
        block.Mesh.SetTriangles(new Il2CppStructArray<int>(indices), 0, true, 0);
        block.Box = new Box { Min = min, Max = max };
        block.Mesh.UploadMeshData(false);
    }

    private static Il2CppStructArray<Vector3> Points(List<V3> of) => new(MemoryMarshal.Cast<V3, Vector3>(CollectionsMarshal.AsSpan(of)).ToArray());

    // the blocks changed are made again: a moment after the last scene came in (while the level still loads), or at once
    // when one is needed for a frame
    private static void BuildDirty()
    {
        if (!_blocksDirty)
            return;
        _blocksDirty = false;
        int built = 0;
        foreach (Block block in _blockList)
        {
            if (!block.Dirty)
                continue;
            Build(block);
            built++;
        }
        // (said once for a level as it has loaded: more than a few blocks made at once; not at every window broken)
        if (built < 8)
            return;
        int live = 0, held = 0;
        foreach (Block block in _blockList)
        {
            if (block.Mesh == null)
                continue;
            live++;
            held += block.Parts.Count;
        }
        Plugin.Log?.LogInfo($"Thermal window glass: {held} still panes merged into {live} blocks of {BlockSize:F0} m, {_single.Count} drawn on their own (they can move, or are switched off; {_notRead} could not be read), {_broken.Count} broken ones by their pieces.");
    }

    // once a frame: the blocks made once no scene has come in for a second
    internal static void Tick()
    {
        if (_blocksDirty && Time.unscaledTime >= _buildAfter)
            BuildDirty();
    }

    // A window the game has broken: what is still stuck in its frame, as the game's own CombineStuckPieces makes it (one mesh
    // in the window's own frame), in the world. Empty: nothing left in the frame. Null: could not be had (then the pieces are
    // drawn one by one).
    private static int _stuckFailed;
    private static V3[]? StuckTriangles(WindowBreaker breaker, Box where)
    {
        Mesh? mesh = null;
        try
        {
            Il2CppReferenceArray<WindowBreaker.Piece>? pieces = breaker._pieces;
            if (pieces == null)
                return null;
            bool any = false;
            foreach (WindowBreaker.Piece piece in pieces)
                if (piece != null && piece.Stuck)
                {
                    any = true;
                    break;
                }
            if (!any)
                return Array.Empty<V3>();
            mesh = WindowBreaker.CombineStuckPieces(pieces, breaker._add, breaker.AxisX, breaker.AxisY, breaker.AxisZ, breaker.ZSurfs);
            Matrix4x4 toWorld = (breaker.Renderer != null ? breaker.Renderer.transform : breaker.transform).localToWorldMatrix;
            Vector3[] vertices = mesh.vertices;
            int[] indices = mesh.triangles;
            var triangles = new V3[indices.Length / 3 * 3];
            for (int i = 0; i < triangles.Length; i++)
            {
                Vector3 v = vertices[indices[i]];
                V3 p = Move(toWorld, new V3(v.x, v.y, v.z));
                if (!where.Holds(p, 0.15f))
                {
                    if (_stuckFailed++ < 4)
                        Plugin.Log?.LogInfo($"Thermal window glass: the stuck pieces of {breaker.name}, merged, lie outside its pane ({p} against {where.Min}..{where.Max}): drawn one by one.");
                    return null;
                }
                triangles[i] = p;
            }
            return triangles;
        }
        catch (Exception e)
        {
            if (_stuckFailed++ < 4)
                Plugin.Log?.LogInfo($"Thermal window glass: the stuck pieces of {breaker.name} not merged ({e.GetType().Name}: {e.Message}): drawn one by one.");
            return null;
        }
        finally
        {
            if (mesh != null)
                UnityEngine.Object.Destroy(mesh);
        }
    }

    // the game changed a window's pieces (broken, a piece fallen): its block made again with what is left in the frame
    private static void AfterUpdateMesh(WindowBreaker __instance) => Il2.Safely("A broken window in the thermal picture", () =>
    {
        if (__instance == null || !_byBreaker.TryGetValue(__instance.Pointer, out Part? part) || part.Gone)
            return;
        if (part.InBlock && !part.Broken)
        {
            part.Triangles = StuckTriangles(__instance, part.Where);
            if (part.Triangles == null)
            {
                part.Broken = true;
                _broken.Add(part);
            }
            if (_blocks.TryGetValue(part.Block, out Block? block))
            {
                block.Dirty = true;
                _blocksDirty = true;
                _buildAfter = 0f;
            }
            return;
        }
        if (!part.Broken)
        {
            part.Broken = true;
            _broken.Add(part);
            _single.Remove(part);
        }
    });

    // a scene left: what is gone is dropped everywhere, its blocks made again from what is left
    private static void Forget()
    {
        Glass.RemoveAll(p => p.Gone);
        _single.RemoveAll(p => p.Gone);
        _broken.RemoveAll(p => p.Gone);
        _byBreaker.Clear();
        _merged = 0;
        foreach (Part part in Glass)
        {
            if (part.Breaker is { } breaker)
                _byBreaker[breaker.Pointer] = part;
            if (part.Triangles != null && !part.Broken)
                _merged++;
        }
        foreach (Block block in _blockList)
            foreach (Part part in block.Parts)
                if (part.Gone)
                {
                    block.Dirty = true;
                    _blocksDirty = true;
                    break;
                }
        _buildAfter = Time.unscaledTime + 1f;
    }

    // (held here: the game keeps no hold of its own on what a mod hands it)
    private static Action<Scene, LoadSceneMode>? _onLoaded;
    private static Action<Scene>? _onUnloaded;

    internal static void Hook(Harmony harmony)
    {
        if (_hooked)
            return;
        _hooked = true;
        _onLoaded = (scene, _) =>
        {
            Il2.Safely("The window glass of a scene", () => Collect(scene));
            Il2.Safely("The devices' font", ThermalText.PrepareEarly);
        };
        _onUnloaded = _ => Il2.Safely("The window glass of a scene left", Forget);
        SceneManager.sceneLoaded += _onLoaded;
        SceneManager.sceneUnloaded += _onUnloaded;
        GamePatches.Patch(harmony, AccessTools.DeclaredMethod(typeof(WindowBreaker), "UpdateMesh"), "WindowBreaker.UpdateMesh", postfix: new HarmonyMethod(typeof(ThermalScene), nameof(AfterUpdateMesh)));
    }

    // the see-through shaders the T-7 shows solid: under the game's thermal switch (_ThermalVisionOn) their pixel programs
    // force the alpha to 1 (read from the game's own compiled shaders, 2026-11-26): the window glass (also what the
    // WindowsManager draws instanced), the other reflective glass (black, opaque) and DepthZwrite (its own temperature,
    // opaque). Others only change their colour or do not react at all, so the T-7 sees through them, and so does the
    // thermal picture here.
    private static readonly HashSet<string> SolidForThermal = new()
    {
        "Global Fog/Transparent Reflective Specular",
        "p0/Transparent/Reflective/Specular",
        "Transparent/DepthZwrite",
    };
    private static readonly Dictionary<IntPtr, bool> _solid = new();
    private static readonly Il2CppSystem.Collections.Generic.List<Material> _materials = new();

    private static bool Solid(Material material)
    {
        Shader shader = material.shader;
        if (shader == null)
            return false;
        if (!_solid.TryGetValue(shader.Pointer, out bool solid))
            _solid[shader.Pointer] = solid = SolidForThermal.Contains(shader.name);
        return solid;
    }

    private static void Collect(Scene scene)
    {
        if (!scene.IsValid() || !scene.isLoaded)
            return;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var found = new List<Part>();
        int seen = 0;
        _solid.Clear();
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r == null)
                    continue;
                seen++;
                r.GetSharedMaterials(_materials);
                for (int sub = 0, n = _materials.Count; sub < n; sub++)
                {
                    Material m = _materials[sub];
                    if (m == null || !Solid(m))
                        continue;
                    // (by its mesh: for the WindowsManager's windows the game has switched the renderer off)
                    Mesh? mesh = r.GetComponent<MeshFilter>() is { } filter && filter != null ? filter.sharedMesh : null;
                    bool batched = r.isPartOfStaticBatch;
                    int at = batched ? r.subMeshStartIndex + sub : sub;
                    if (mesh == null || at >= mesh.subMeshCount)
                        continue;
                    WindowBreaker? breaker = r.GetComponent<WindowBreaker>();
                    found.Add(new Part { Renderer = r, Sub = at, Mesh = mesh, Breaker = breaker != null ? breaker : null, Batched = batched });
                }
            }
        }
        _materials.Clear();
        if (found.Count == 0)
            return;
        ReadAll(found);
        foreach (Part part in found)
        {
            Renderer r = part.Renderer;
            Glass.Add(part);
            if (part.Breaker is { } own)
                _byBreaker[own.Pointer] = part;
            part.Where = Box.Of(r.bounds);
            part.Near = part.Where.Wider(2f);
            Rigidbody body = r.GetComponentInParent<Rigidbody>(true);
            part.Free = body != null && !body.isKinematic;
            // (what stands still: batched with the level, else nothing above it that the game moves: no door or lid
            // (WorldInteractiveObject), no body of its own (Rigidbody), nothing animated)
            bool still = r.gameObject.activeInHierarchy && (part.Batched || Still(r.transform));
            bool damaged = part.Breaker is { } breaker && breaker.IsDamaged;
            if (still)
                part.Triangles = damaged ? StuckTriangles(part.Breaker!, part.Where)   // (broken already as the level loaded: what is stuck in its frame)
                    : TrianglesOf(part.Mesh, part.Sub, part.Batched ? Matrix4x4.identity : r.localToWorldMatrix, part.Where);
            if (part.Triangles != null)
            {
                IntoBlock(part);
                part.InBlock = true;
                _merged++;
            }
            else if (damaged)
            {
                part.Broken = true;
                _broken.Add(part);
            }
            else
            {
                _single.Add(part);
                if (still)
                    _notRead++;
            }
        }
        _read.Clear();
        if (_blocksDirty)
            _buildAfter = Time.unscaledTime + 1f;
        Plugin.Log?.LogInfo($"Thermal scene {scene.name}: {found.Count} window glass part(s) of {seen} renderers, solid in the thermal picture ({Glass.Count} in all; {clock.Elapsed.TotalMilliseconds:F0} ms).");
    }

    // where the thermal picture looks this frame (its own rectangle of the screen): what is outside it is not drawn
    private static V3 _at;
    private static readonly System.Numerics.Vector4[] _planes = new System.Numerics.Vector4[6];

    internal static void SetView(Matrix4x4 m, Vector3 at)
    {
        _at = new V3(at.x, at.y, at.z);
        var x = new System.Numerics.Vector4(m.m00, m.m01, m.m02, m.m03);
        var y = new System.Numerics.Vector4(m.m10, m.m11, m.m12, m.m13);
        var z = new System.Numerics.Vector4(m.m20, m.m21, m.m22, m.m23);
        var w = new System.Numerics.Vector4(m.m30, m.m31, m.m32, m.m33);
        _planes[0] = w + x; _planes[1] = w - x; _planes[2] = w + y; _planes[3] = w - y; _planes[4] = w + z; _planes[5] = w - z;
    }

    private static bool Seen(in Box b)
    {
        if (b.SquareTo(_at) > GlassReach * GlassReach)
            return false;
        foreach (System.Numerics.Vector4 p in _planes)
            if (p.X * (p.X > 0f ? b.Max.X : b.Min.X) + p.Y * (p.Y > 0f ? b.Max.Y : b.Min.Y) + p.Z * (p.Z > 0f ? b.Max.Z : b.Min.Z) + p.W < 0f)
                return false;
        return true;
    }

    // the window glass in the thermal picture's view drawn with the given material's pass, into the targets bound; of a window
    // the game's WindowBreaker has broken, the pieces still stuck in the frame, not the whole pane
    private const float GlassReach = 400f;
    internal static int DrawGlass(CommandBuffer cb, Material material, int pass)
    {
        BuildDirty();
        int n = 0;
        // the still panes, by their blocks
        foreach (Block block in _blockList)
        {
            if (block.Mesh is null || !Seen(block.Box) || block.Mesh == null)
                continue;
            cb.DrawMesh(block.Mesh, Matrix4x4.identity, material, 0, pass);
            n++;
        }
        // what moves or could not be read, each on its own (first by where it stood as its scene loaded, with room for a door's
        // swing: no call into the engine for the many that are far or out of view)
        foreach (Part p in _single)
        {
            if (!p.Free && !Seen(p.Near))
                continue;
            Renderer r = p.Renderer;
            if (r == null || p.Mesh == null || !r.gameObject.activeInHierarchy || !Seen(Box.Of(r.bounds)))
                continue;
            cb.DrawMesh(p.Mesh, p.Batched ? Matrix4x4.identity : r.localToWorldMatrix, material, p.Sub, pass);
            n++;
        }
        foreach (Part p in _broken)
        {
            if (!p.Free && !Seen(p.Near) || p.Gone || p.Breaker is not { } breaker || breaker == null || !p.Renderer.gameObject.activeInHierarchy)
                continue;
            n += DrawPieces(cb, material, pass, breaker);
        }
        return n;
    }

    private static int DrawPieces(CommandBuffer cb, Material material, int pass, WindowBreaker breaker)
    {
        Il2CppReferenceArray<WindowBreaker.Piece>? pieces = breaker._pieces;
        if (pieces == null)
            return 0;
        int n = 0;
        foreach (WindowBreaker.Piece piece in pieces)
        {
            if (piece == null || !piece.Stuck || piece.Description is not { } described)
                continue;
            MeshFilter? filter = described.MeshFilter;
            GameObject? go = described.GameObject;
            if (filter == null || go == null || !go.activeInHierarchy || filter.sharedMesh == null)
                continue;
            cb.DrawMesh(filter.sharedMesh, filter.transform.localToWorldMatrix, material, 0, pass);
            n++;
        }
        return n;
    }
}
