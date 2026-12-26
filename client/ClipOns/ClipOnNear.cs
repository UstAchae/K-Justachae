using System;
using System.Collections.Generic;
using EFT;
using EFT.Visual;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;

namespace UstAchae.Justachae;

// What a day scope sees of a clip-on besides its picture. The scope's camera is where the game has it. Three cases, by where
// the clip-on's eyepiece really is before it:
// - nothing of the eyepiece in its view (a clip-on on a stack of risers): the scope's view is the game's own, untouched.
// - nothing but the eyepiece: the camera's near plane goes past the clip-on, and its whole picture is the clip-on's.
// - some of it: the near plane goes past the clip-on as well, but the gun (the housing, risers, the rail) is drawn first,
//   by the game's own materials, for the game to light with the rest; only the eyepiece's glass is left open, and the
//   clip-on's picture laid into that. All else is the scope's picture as without a clip-on: its fog and its effects too.
// The clip-on's own picture never has the gun in it, nor the shooter's arms. Its objective stands at its front end and sees 5
// degrees to a side: a handguard 38 mm under its axis comes into that only half a metre on, far out of focus. Drawn from the
// scope's camera, behind it all, the gun did stand in the picture, cut open where the camera's near plane was.
internal static class ClipOnNear
{
    internal enum Sees { Nothing, Part, All }

    // (the scope's own lens shows nothing beyond this share of its picture's half height)
    private const float LensShows = 0.9f;
    private const float Lasting = 0.0005f;      // m: how far past the edge a case is kept, against a hand that shakes
    private const float NearParts = 0.01f;      // m: the parts are drawn from here (many a scope's camera starts at 0.05, past an eyepiece close before it)
    // Of the depth's range, for the parts drawn first. (With a hundredth of it, 2 mm between an eyepiece's glass and the black
    // piece behind it were less than the reckoning's own error, 0.2 m away: black spikes flashed over the glass.) They are all
    // put to the camera's near plane once drawn, so the scene has the whole range after them.
    private const float DepthShare = 0.9f;
    private const float RimShows = 0.975f;      // of the glass's radius: the lining is a little narrower than the glass
    private const float Overlaps = 1.003f;      // how much farther the parts are drawn than where the camera starts: no seam
    private const int Glass = 0, Marked = 1, Open = 4, Lit = 5, Inside = 6, Outside = 7, Black = 8, First = 9, MoreLight = 10, Rim = 11;
    private const int ArrangeFrames = 120;
    private const CameraEvent FogAt = CameraEvent.BeforeImageEffectsOpaque;

    private static readonly int MaskId = Shader.PropertyToID("_ClipOnMask"), RimId = Shader.PropertyToID("_ClipOnRim"), MaskAtId = Shader.PropertyToID("_ClipOnMaskAt"), AsideId = Shader.PropertyToID("_JustachaeClipAside");

    private static readonly CommandBuffer?[] Ours = new CommandBuffer?[4];   // the parts; the scene before the fog; the scene before the effects; the surfaces' colours
    private static readonly CameraEvent[] At = { CameraEvent.BeforeGBuffer, FogAt, CameraEvent.AfterForwardAlpha, CameraEvent.AfterGBuffer };
    private static Camera? _on;
    private static int _arrangeAt;
    private static RenderTexture? _mask, _clear, _raw, _colours;
    private static Mesh? _quad;
    private static Il2CppStructArray<RenderTargetIdentifier>? _gBuffer;

    internal static bool Partly { get; private set; }

    // ---- where the eyepiece is in the view ----
    private static ClipOn? _toldOf;
    private static Vector2 _told;
    private static Sees _toldSees;
    private static int _toldTimes;

    internal static Sees Look(ClipOn one, Transform eye, float field)
    {
        if (one.GlassAt == null || one.GlassRadius <= 0f)
            return Sees.All;
        Vector3 to = one.GlassAt.position - eye.position;
        float away = Mathf.Max(Vector3.Dot(to, eye.forward), 0f), view = away * Mathf.Tan(field * 0.5f * Mathf.Deg2Rad) * LensShows;
        var off = new Vector2(-Vector3.Dot(to, eye.right), -Vector3.Dot(to, eye.up));
        float apart = off.magnitude;
        Sees was = _toldOf == one ? _toldSees : Sees.Part;
        Sees sees = apart >= one.GlassRadius + view - (was == Sees.Nothing ? Lasting : 0f) ? Sees.Nothing
            : apart + view <= one.GlassRadius - (was == Sees.All ? 0f : Lasting) ? Sees.All : Sees.Part;
        if (_toldOf != one || _toldSees != sees || (off - _told).sqrMagnitude > 0.004f * 0.004f)
        {
            _toldOf = one;
            _told = off;
            _toldSees = sees;
            if (_toldTimes++ < 30)
                Plugin.Log?.LogInfo($"{one.Profile.Name}: the scope looks {off.x * 1000f:F1} mm to the right of its eyepiece's middle and {off.y * 1000f:F1} mm above, from {away * 1000f:F0} mm behind, and sees {view * 2000f:F0} mm there; the eyepiece is {one.GlassRadius * 2000f:F0} mm across: "
                + (sees == Sees.Nothing ? "nothing of it seen, the scope's view left to the game." : sees == Sees.All ? "nothing seen but it." : "part of it seen, beside the gun's own parts."));
        }
        return sees;
    }

    // ---- the gun's parts before the scope ----
    private sealed class Piece
    {
        internal Renderer Of = null!;
        internal GameObject Object = null!;
        internal int Layer;
        internal bool OfScope, Drawn;            // (a coarser level of detail is only kept out)
        internal ShadowCastingMode Casting;
        internal bool Hidden;
        internal Material[] Materials = Array.Empty<Material>();
        internal int[] Passes = Array.Empty<int>();
    }

    private static readonly List<Piece> Pieces = new();
    private static ClipOn? _piecesOf;
    private static int _piecesAt = -1;
    private static Transform? _sight;

    // The gun's opaque parts, found again when a part goes on or off.
    private static void Find(ClipOn one, Transform? sight)
    {
        _sight = sight;
        // (the day scope's own model, whose every part is made from a prefab)
        Transform? scope = sight;
        for (Transform? up = sight; up != null && !Il2.Same(up, one.Weapon); up = up.parent)
            if (up.name.EndsWith("(Clone)", StringComparison.Ordinal))
            {
                scope = up;
                break;
            }
        _piecesOf = one;
        _piecesAt = ClipOn.Changes;
        Pieces.Clear();
        _hands = HandsNow();
        foreach (Renderer renderer in one.Weapon.GetComponentsInChildren<Renderer>(true))
            Add(renderer, one, scope);
        if (_hands == IntPtr.Zero)
            return;
        PlayerBody body = LightKeys.MainPlayer!.PlayerBody;
        foreach (EBodyModelPart part in Arms)
        {
            if (!body.BodySkins.TryGetValue(part, out LoddedSkin skin) || skin == null)
                continue;
            var of = new Il2CppSystem.Collections.Generic.List<Renderer>();
            of.AddRange(skin.GetRenderers());
            for (int i = 0; i < of.Count; i++)
                if (of[i] != null)
                    Add(of[i], one, null);
        }
    }

    private static readonly EBodyModelPart[] Arms = { EBodyModelPart.Body, EBodyModelPart.Hands };
    private static IntPtr _hands;

    // The shooter's hands as they are now (other gloves or sleeves are another model).
    private static IntPtr HandsNow() =>
        LightKeys.MainPlayer?.PlayerBody is { } body && body != null && body.BodySkins.TryGetValue(EBodyModelPart.Hands, out LoddedSkin skin) && skin != null ? skin.Pointer : IntPtr.Zero;

    private static void Add(Renderer renderer, ClipOn one, Transform? scope)
    {
        if (Il2.Same(renderer, one.Glass) || (renderer.TryCast<MeshRenderer>() == null && renderer.TryCast<SkinnedMeshRenderer>() == null))
            return;
        Il2CppReferenceArray<Material> materials = renderer.sharedMaterials;
        var piece = new Piece { Of = renderer, Object = renderer.gameObject, Layer = 1 << renderer.gameObject.layer, OfScope = scope != null && renderer.transform.IsChildOf(scope), Drawn = Finest(renderer), Materials = new Material[materials.Length], Passes = new int[materials.Length] };
        bool any = false;
        for (int i = 0; i < materials.Length; i++)
        {
            piece.Materials[i] = materials[i];
            // (every pass of the game's shaders for the G-buffer is named so; what is see-through is left out)
            piece.Passes[i] = materials[i] != null && materials[i].renderQueue <= 2500 ? materials[i].FindPass("DEFERRED") : -1;
            any |= piece.Passes[i] >= 0;
        }
        if (any)
            Pieces.Add(piece);
    }

    // ---- kept out of the scope camera's own scene, from its cull to the end of its picture ----
    private static bool _hidden, _saidHidden;

    internal static void Hide(ClipOn one, Transform? sight, Vector3 from, Vector3 along, float near)
    {
        ShowAgain();
        if (_piecesOf != one || _piecesAt != ClipOn.Changes || _hands != HandsNow() || (sight == null ? _sight != null : !Il2.Same(_sight, sight)))
            Find(one, sight);
        _hidden = true;
        _farthest = near;
        int count = 0;
        foreach (Piece piece in Pieces)
        {
            if (piece.Of == null)
            {
                _piecesAt = -1;
                continue;
            }
            if (!piece.Of.enabled || !piece.Object.activeInHierarchy)
                continue;
            Bounds bounds = piece.Of.bounds;
            Vector3 half = bounds.extents;
            float end = Vector3.Dot(bounds.center - from, along) + Mathf.Abs(half.x * along.x) + Mathf.Abs(half.y * along.y) + Mathf.Abs(half.z * along.z);
            if (end <= near)
                continue;   // (cut away as it is)
            _farthest = Mathf.Max(_farthest, end);
            piece.Casting = piece.Of.shadowCastingMode;
            if (piece.Casting == ShadowCastingMode.ShadowsOnly)
                continue;
            piece.Hidden = true;
            piece.Of.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            count++;
        }
        if (!_saidHidden && count > 0)
        {
            _saidHidden = true;
            Plugin.Log?.LogInfo($"{one.Profile.Name}: {count} part(s) of the gun and the arms, of {Pieces.Count} found, kept out of its picture; they reach {_farthest:F2} m ahead, the picture starts at {near:F2} m.");
        }
    }
    private static float _farthest;

    internal static void ShowAgain()
    {
        if (!_hidden)
            return;
        _hidden = false;
        foreach (Piece piece in Pieces)
        {
            if (!piece.Hidden)
                continue;
            piece.Hidden = false;
            if (piece.Of != null)
                piece.Of.shadowCastingMode = piece.Casting;
        }
    }

    // Not one of the coarser levels of detail alone.
    private static bool Finest(Renderer renderer)
    {
        LODGroup? group = renderer.GetComponentInParent<LODGroup>(true);
        if (group == null)
            return true;
        Il2CppReferenceArray<LOD> levels = group.GetLODs();
        for (int i = 0; i < levels.Length; i++)
            foreach (Renderer other in levels[i].renderers)
                if (Il2.Same(other, renderer))
                    return i == 0;
        return true;
    }

    // ---- as the scope's camera is about to cull, its near plane past the clip-on ----
    // (after Hide)
    internal static void Draw(ClipOn one, Camera camera, Transform eye, float nearOwn)
    {
        Material? material = Effects.Of("Justachae/ClipOnBack");
        if (material == null || one.Glass == null)
        {
            Leave();
            return;
        }
        int width = camera.pixelWidth, height = camera.pixelHeight;
        Keep(ref _mask, width, height, RenderTextureFormat.R8, "Justachae clip-on's eyepiece in the scope");
        Keep(ref _clear, width, height, RenderTextureFormat.ARGBHalf, "Justachae scope's scene before the fog");
        Keep(ref _raw, width, height, RenderTextureFormat.ARGBHalf, "Justachae scope's scene before its effects");
        Keep(ref _colours, width, height, RenderTextureFormat.ARGB32, "Justachae scope's surfaces");
        if (_tube != (one.Heat == null))
        {
            _tube = one.Heat == null;
            _written = false;
        }
        Attach(camera, material);
        CommandBuffer cb = Ours[0]!;
        cb.Clear();
        var target = new RenderTargetIdentifier(BuiltinRenderTextureType.CameraTarget);
        _gBuffer ??= new Il2CppStructArray<RenderTargetIdentifier>(new[] { new RenderTargetIdentifier(BuiltinRenderTextureType.GBuffer0), new RenderTargetIdentifier(BuiltinRenderTextureType.GBuffer1), new RenderTargetIdentifier(BuiltinRenderTextureType.GBuffer2), target });
        Matrix4x4 view = camera.worldToCameraMatrix, seen = camera.projectionMatrix;
        cb.SetRenderTarget(_gBuffer, target);
        float start = Mathf.Min(NearParts, nearOwn), reach = Mathf.Max(_farthest, camera.nearClipPlane);
        cb.SetViewProjectionMatrices(view, Close(seen, start, reach * Overlaps));
        cb.DrawRenderer(one.Glass, material, 0, Glass);
        Vector3 from = eye.position, along = eye.forward;
        int drawn = 0, layers = camera.cullingMask;
        foreach (Piece piece in Pieces)
        {
            if (piece.Of == null)
            {
                _piecesAt = -1;
                continue;
            }
            if (!piece.Drawn || (layers & piece.Layer) == 0 || !piece.Of.enabled || !piece.Object.activeInHierarchy)
                continue;
            Bounds bounds = piece.Of.bounds;
            Vector3 half = bounds.extents;
            float middle = Vector3.Dot(bounds.center - from, along), size = Mathf.Abs(half.x * along.x) + Mathf.Abs(half.y * along.y) + Mathf.Abs(half.z * along.z);
            // (what the scope's camera stands in of the scope itself, it does not see without a clip-on either)
            if (middle - size > reach || middle + size < start || (piece.OfScope && middle - size < nearOwn))
                continue;
            for (int i = 0; i < piece.Materials.Length; i++)
            {
                if (piece.Passes[i] < 0)
                    continue;
                // (a material can be the game's to throw away)
                if (piece.Materials[i] == null)
                {
                    _piecesAt = -1;
                    continue;
                }
                cb.DrawRenderer(piece.Of, piece.Materials[i], i, piece.Passes[i]);
                drawn++;
            }
        }
        foreach (var own in one.OwnShaders)
            if (own.Of != null && !Il2.Same(own.Of, one.Glass) && own.Of.enabled)
                cb.DrawRenderer(own.Of, material, own.At, Black);
        cb.SetRenderTarget(new RenderTargetIdentifier(_mask), target);
        cb.ClearRenderTarget(false, true, Color.clear);
        cb.SetGlobalFloat(RimId, ClipOn.GlassMeshRadius * RimShows);
        cb.DrawRenderer(one.Glass, material, 0, Marked);
        cb.SetGlobalTexture(MaskId, _mask);
        cb.SetGlobalTexture(MaskAtId, _mask);
        cb.SetRenderTarget(_gBuffer, target);
        cb.DrawRenderer(one.Glass, material, 0, Rim);
        cb.DrawMesh(Quad, Matrix4x4.identity, material, 0, Open);
        cb.DrawMesh(Quad, Matrix4x4.identity, material, 0, Lit);
        cb.DrawMesh(Quad, Matrix4x4.identity, material, 0, First);
        cb.SetViewProjectionMatrices(view, seen);
        Partly = true;
        if (!_said)
        {
            _said = true;
            Plugin.Log?.LogInfo($"{one.Profile.Name}: {drawn} part(s) of the gun drawn before the scope, of {Pieces.Count} found, from {start:F3} to {reach:F2} m; the scope's own camera starts at {nearOwn:F3}.");
        }
    }
    private static bool _said;

    // The camera's projection for what is between the two distances, its depth in the nearest share of the camera's own.
    private static Matrix4x4 Close(Matrix4x4 own, float near, float far)
    {
        float z = -(far + near) / (far - near), w = -2f * far * near / (far - near);
        const float share = DepthShare;
        own.m20 = own.m21 = 0f;
        own.m22 = share * z + (share - 1f) * own.m32;
        own.m23 = share * w;
        return own;
    }

    private static Mesh Quad
    {
        get
        {
            if (_quad == null)
            {
                _quad = new Mesh { name = "Justachae whole screen", hideFlags = HideFlags.HideAndDontSave };
                _quad.vertices = new Il2CppStructArray<Vector3>(new[] { new Vector3(-1f, -1f, 0f), new Vector3(-1f, 1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(1f, -1f, 0f) });
                _quad.triangles = new Il2CppStructArray<int>(new[] { 0, 1, 2, 0, 2, 3 });
                _quad.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
            }
            return _quad;
        }
    }

    private static void Keep(ref RenderTexture? texture, int width, int height, RenderTextureFormat format, string name)
    {
        if (texture != null && texture.width == width && texture.height == height)
            return;
        Free(ref texture);
        texture = new RenderTexture(width, height, 0, format, RenderTextureReadWrite.Linear) { name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        texture.Create();
        _arrangeAt = 0;
        _written = false;
    }

    private static void Free(ref RenderTexture? texture)
    {
        if (texture == null)
            return;
        texture.Release();
        UnityEngine.Object.Destroy(texture);
        texture = null;
    }

    // ---- the steps on the camera ----
    private static bool _written, _tube;

    private static void Attach(Camera camera, Material material)
    {
        if (Ours[0] == null)
        {
            Ours[0] = new CommandBuffer { name = "Justachae parts before the scope" };
            Ours[1] = new CommandBuffer { name = "Justachae scope's scene before the fog" };
            Ours[2] = new CommandBuffer { name = "Justachae scope's scene before its effects" };
            Ours[3] = new CommandBuffer { name = "Justachae scope's surfaces" };
        }
        if (!_written)
        {
            _written = true;
            var target = new RenderTargetIdentifier(BuiltinRenderTextureType.CameraTarget);
            for (int i = 1; i < 3; i++)
            {
                Ours[i]!.Clear();
                Ours[i]!.Blit(target, i == 1 ? _clear : _raw);
                if (i == 1 && _tube)
                    Ours[i]!.Blit(_colours, _clear, material, MoreLight);
                Ours[i]!.SetRenderTarget(target);
            }
            Ours[3]!.Clear();
            if (_tube)
                Ours[3]!.Blit(BuiltinRenderTextureType.GBuffer0, _colours);
        }
        if (!Il2.Same(_on, camera))
        {
            Leave();
            for (int i = 0; i < Ours.Length; i++)
                camera.AddCommandBuffer(At[i], Ours[i]);
            _on = camera;
            _arrangeAt = 0;
        }
        if (Time.frameCount >= _arrangeAt)
        {
            _arrangeAt = Time.frameCount + ArrangeFrames;
            BeforeFog(camera);
        }
    }

    // The copy of the scene right before the game's fog, among the steps of the same moment.
    private static void BeforeFog(Camera camera)
    {
        Il2CppReferenceArray<CommandBuffer> all = camera.GetCommandBuffers(FogAt);
        string mine = Ours[1]!.name;
        int own = -1, fog = -1;
        for (int i = 0; i < all.Length; i++)
        {
            string name = all[i].name;
            if (name == mine)
                own = i;
            else if (fog < 0 && name.Contains("Fog", StringComparison.OrdinalIgnoreCase))
                fog = i;
        }
        if (fog < 0)
            Il2.Once("Clip-on sights: the scope's camera has no step for the fog.");
        if (fog < 0 || own == fog - 1)
            return;
        camera.RemoveCommandBuffers(FogAt);
        for (int i = 0; i < all.Length; i++)
        {
            if (i == fog)
                camera.AddCommandBuffer(FogAt, Ours[1]);
            if (i != own)
                camera.AddCommandBuffer(FogAt, all[i]);
        }
    }

    // The fog just written: where the eyepiece is, the scene without it (a tube would brighten the veil with the rest).
    internal static void FogWritten(CommandBuffer cb)
    {
        Material? material = Effects.Of("Justachae/ClipOnBack");
        if (!Partly || material == null || _clear == null)
            return;
        cb.Blit(_clear, BuiltinRenderTextureType.CameraTarget, material, Inside);
        cb.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
    }

    // A thermal's heat, read from the scope's plain scene: with the game's own thermal on, its shaders would draw all the
    // scope sees darker and redder.
    internal static void Heat(Camera camera)
    {
        CommandBuffer cb = Ours[2]!;
        cb.Clear();
        ClipOnHeat.Write(cb, camera, _clear);
    }

    internal static void Leave()
    {
        Partly = false;
        if (_on is not null && _on != null)
            for (int i = 0; i < Ours.Length; i++)
                if (Ours[i] != null)
                    _on.RemoveCommandBuffer(At[i], Ours[i]);
        _on = null;
    }

    // ---- the scope's finished picture ----
    internal static RenderTexture? Raw => _raw;

    // Its own put aside, the clip-on's drawn in its place, and its own back over all but the eyepiece.
    internal static void Aside(CommandBuffer cb, RenderTargetIdentifier frame, RenderTextureDescriptor size)
    {
        size.depthBufferBits = 0;
        size.msaaSamples = 1;
        size.useMipMap = false;
        size.autoGenerateMips = false;
        cb.GetTemporaryRT(AsideId, size, FilterMode.Point);
        cb.Blit(frame, AsideId);
    }

    internal static void Back(CommandBuffer cb, RenderTargetIdentifier frame)
    {
        cb.SetGlobalTexture(MaskId, _mask);
        cb.Blit(AsideId, frame, Effects.Of("Justachae/ClipOnBack"), Outside);
        cb.ReleaseTemporaryRT(AsideId);
    }
}
