using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using EFT.CameraControl;
using RenderStackStructure.Core;
using UnityEngine;
using UnityEngine.Rendering;
using GameEffects = RenderStackStructure.Core.ImageEffects;

namespace UstAchae.Justachae;

// What a magnified scope behind a clip-on sees besides the clip-on's picture, worked out each frame from where the two really
// are on the gun: how much of the scope's light comes through the clip-on's eyepiece, across the view, and for the rest the
// clip-on itself, its model drawn from the scope's place, out of focus as anything that near is, and past it the world. A clip-on that sits too high
// or too low is darker, first toward one side, then altogether.
// (Being an afocal device its picture does not move with it: the point of aim stays.)
// And the game's grading turned round (Ungrade): a display's picture arrives on the screen as it was measured on the real one.
internal static class ClipOnBack
{
    private const float EyePupil = 0.0025f;                 // metres: half an eye's, in poor light
    private const float UsualObjective = 0.015f, LeastObjective = 0.010f, MostObjective = 0.028f;
    // At 1x the eye sees through the objective from behind it, so farther from what is before it; by the square of the power
    // the less.
    private const float EyeBehind = 0.045f;
    private const int BackSize = 256, Greys = 256;
    private const float GradedEvery = 0.5f;

    private static readonly int AtId = Shader.PropertyToID("_ClipOnBackAt"), SizeId = Shader.PropertyToID("_ClipOnBackSize"), PictureId = Shader.PropertyToID("_ClipOnBackPicture"), UpId = Shader.PropertyToID("_ClipOnBackUp"),
        OutId = Shader.PropertyToID("_ClipOnBackOut"), UngradeId = Shader.PropertyToID("_ClipOnUngrade"), MainTexId = Shader.PropertyToID("_MainTex"), ColorId = Shader.PropertyToID("_Color"), WorldId = Shader.PropertyToID("_ClipOnWorld");

    // ---- the clip-on's body, as the scope sees it ----
    private static RenderTexture? _back;
    private static ClipOn? _bodyOf;
    private static CommandBuffer? _draw;
    private static readonly List<(Renderer Of, int Part, Material Paint)> Body = new();

    // Its parts and their paint, taken once for each clip-on; the glass last, as black.
    private static void Take(ClipOn one, Material material)
    {
        foreach (var part in Body)
            UnityEngine.Object.Destroy(part.Paint);
        Body.Clear();
        _bodyOf = one;
        foreach (Renderer renderer in one.Root.GetComponentsInChildren<Renderer>(false))
        {
            bool glass = Il2.Same(renderer, one.Glass);
            if (!renderer.enabled && !glass)
                continue;
            var materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                if (materials[i] is not { } own || own == null || own.shader == null)
                    continue;
                if (!glass && (own.shader.name.StartsWith("UstAchae/", StringComparison.Ordinal) || !own.HasProperty(MainTexId)))
                    continue;
                var paint = new Material(material) { hideFlags = HideFlags.HideAndDontSave };
                if (!glass)
                    paint.SetTexture(MainTexId, own.GetTexture(MainTexId));
                Color colour = !glass && own.HasProperty(ColorId) ? own.GetColor(ColorId) : Color.white;
                colour.a = glass ? 0f : 1f;
                paint.SetColor(ColorId, colour);
                Body.Add((renderer, i, paint));
            }
        }
        Plugin.Log?.LogInfo($"{one.Profile.Name}: {Body.Count} part(s) of it drawn for the scope behind it.");
    }

    // From the scope's own eye: where it is, how it is turned, the tangent of half of what the picture shows.
    private static void DrawBody(Vector3 from, Transform eye, Vector3 up, float tan)
    {
        if (_back == null)
            _back = new RenderTexture(BackSize, BackSize, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { name = "Justachae clip-on's body", useMipMap = true, autoGenerateMips = false, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        CommandBuffer cb = _draw ??= new CommandBuffer { name = "Justachae clip-on's body" };
        cb.Clear();
        cb.SetRenderTarget(_back);
        cb.ClearRenderTarget(true, true, Color.clear);
        cb.SetViewProjectionMatrices(Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.TRS(from, eye.rotation, Vector3.one).inverse, Matrix4x4.Perspective(2f * Mathf.Atan(tan) * Mathf.Rad2Deg, 1f, 0.004f, 1f));
        cb.SetGlobalVector(UpId, up);
        cb.SetGlobalVector(OutId, -eye.forward);
        foreach (var part in Body)
            if (part.Of != null)
                cb.DrawRenderer(part.Of, part.Paint, part.Part, 0);
        cb.GenerateMips((RenderTargetIdentifier)_back);
        RenderTexture? active = RenderTexture.active;
        Graphics.ExecuteCommandBuffer(cb);
        RenderTexture.active = active;
    }

    // ---- where the scope is behind it ----
    private static Vector4 _at, _size;
    private static bool _set;
    private static IntPtr _scopeOf;
    private static float _objective = UsualObjective;
    private static ClipOn? _toldOf;
    private static Vector2 _told;

    // As the scope camera is about to cull, in its place and with its field.
    internal static void Place(ClipOn one, OpticSight sight, Transform eye, float field, float aspect)
    {
        Material? material = Effects.Of("Justachae/ClipOnBack");
        _set = false;
        if (material == null || one.GlassAt == null || one.GlassRadius <= 0f)
            return;
        if (sight.Pointer != _scopeOf)
        {
            _scopeOf = sight.Pointer;
            _objective = Objective(sight.transform);
        }
        Vector3 to = one.GlassAt.position - eye.position;
        float power = ClipOnProfile.Power(field), tan = Mathf.Tan(field * 0.5f * Mathf.Deg2Rad);
        float away = Mathf.Max(Vector3.Dot(to, eye.forward), 0f) + EyeBehind / Mathf.Max(power * power, 1f);
        var off = new Vector2(-Vector3.Dot(to, eye.right), -Vector3.Dot(to, eye.up));
        _at = new Vector4(off.x, off.y, away * tan * aspect, away * tan);
        _size = new Vector4(one.GlassRadius, Mathf.Min(EyePupil * Mathf.Max(power, 1f), _objective), 0f, 0f);
        // (the view all inside the eyepiece, as at higher powers: nothing else to see)
        float reach = off.magnitude + new Vector2(_at.z, _at.w).magnitude + _size.y;
        _set = reach > one.GlassRadius;
        if (_set)
        {
            if (_bodyOf != one)
                Take(one, material);
            // as much more than the view as the scope's light is wide
            float wide = tan * Mathf.Max(aspect, 1f) + _size.y / Mathf.Max(away, 0.001f);
            _size.z = wide * away;
            DrawBody(eye.position - eye.forward * (away - Mathf.Max(Vector3.Dot(to, eye.forward), 0f)), eye, one.Root.up, wide);
        }
        if (_toldOf != one || (off - _told).sqrMagnitude > 0.002f * 0.002f)
        {
            _toldOf = one;
            _told = off;
            Plugin.Log?.LogInfo($"{one.Profile.Name}: the scope looks into it {off.x * 1000f:F1} mm to the right of its middle and {off.y * 1000f:F1} mm above, from {Vector3.Dot(to, eye.forward) * 1000f:F0} mm behind; its eyepiece {one.GlassRadius * 2000f:F0} mm across, the scope's objective {_objective * 2000f:F0} mm, its light {_size.y * 2000f:F0} mm at {power:F1}x.");
        }
    }

    internal static void NotPlaced() => _set = false;

    // The objective's size as the scope's name gives it ("1_6x24", "4x32"); the usual one where it does not.
    private static float Objective(Transform at)
    {
        for (Transform? t = at; t != null; t = t.parent)
        {
            if (!t.name.StartsWith("scope_", StringComparison.Ordinal))
                continue;
            Match size = Regex.Match(t.name, @"\d[x×](\d\d)(?!\d)");
            return size.Success ? Mathf.Clamp(int.Parse(size.Groups[1].Value) * 0.0005f, LeastObjective, MostObjective) : UsualObjective;
        }
        return UsualObjective;
    }

    // The world as the scope's camera drew it, before the clip-on's picture takes its place: kept for what is seen past the body.
    private static RenderTexture? _world;

    internal static void Keep(CommandBuffer cb, RenderTargetIdentifier scene, int width, int height)
    {
        if (!_set || width <= 0 || height <= 0)
            return;
        if (_world != null && (_world.width != width || _world.height != height))
        {
            _world.Release();
            UnityEngine.Object.Destroy(_world);
            _world = null;
        }
        if (_world == null)
        {
            _world = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = "Justachae world past the clip-on", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            _world.Create();
        }
        cb.Blit(scene, _world);
    }

    // Over the scope camera's finished picture.
    internal static void Lay(CommandBuffer cb, RenderTargetIdentifier to, Texture? around)
    {
        Material? material = Effects.Of("Justachae/ClipOnBack");
        if (!_set || material == null || _back == null)
            return;
        cb.SetGlobalVector(AtId, _at);
        cb.SetGlobalVector(SizeId, _size);
        cb.SetGlobalTexture(PictureId, _back);
        cb.SetGlobalTexture(WorldId, _world != null ? _world : Texture2D.blackTexture);
        cb.SetGlobalTexture(ClipOnHeat.AroundId, around != null ? around : Texture2D.blackTexture);
        cb.Blit(Texture2D.blackTexture, to, material, 1);
    }

    // ---- the game's grading, turned round ----
    // (those of its effects that change a colour by itself; not the vignette, nor what makes greys of colours)
    private static readonly string[] Grading = { "Tonemapping", "ColorCorrectionCurves", "Vintage" };
    private static readonly List<IImageEffect> Effect = new();
    private static ImageEffectContext? _context;
    private static IntPtr _contextOf;
    private static RenderTexture? _card, _graded, _ungrade;
    private static float _gradedAt = -10f;
    private static bool _done;

    private static bool Known => _done && _ungrade != null && _ungrade.IsCreated();

    // The main camera's image effects just written: a card of greys put through its grading as well, now and then.
    internal static void Ungrade(GameEffects effects)
    {
        float now = Time.unscaledTime;
        if (now - _gradedAt < GradedEvery && Known)
            return;
        Material? material = Effects.Of("Justachae/ClipOnBack");
        if (material == null)
            return;
        _gradedAt = now;
        CommandBuffer cb = effects._commandBuffer;
        if (_context == null || _contextOf != effects.Pointer)
        {
            _context = new ImageEffectContext(effects._featureContext, cb, effects._injectionPoint);
            _contextOf = effects.Pointer;
            Effect.Clear();
            string found = "";
            var list = effects._imageEffects;
            for (int i = 0; i < list.Count; i++)
            {
                string name = list[i].Cast<Il2CppSystem.Object>().GetIl2CppType().Name;
                if (Array.IndexOf(Grading, name) < 0)
                    continue;
                Effect.Add(list[i]);
                found += " " + name + (list[i].IsEnabled ? "" : " (off)");
            }
            Plugin.Log?.LogInfo($"Clip-on sights: the frame is graded by{found}.");
        }
        _card = Strip(_card, "a card of greys", 4);
        _graded = Strip(_graded, "greys graded", 4);
        _ungrade = Strip(_ungrade, "grading turned round", 2);
        cb.Blit(Texture2D.blackTexture, _card, material, 2);
        RenderTexture from = _card, to = _graded;
        foreach (IImageEffect effect in Effect)
        {
            if (!effect.IsEnabled)
                continue;
            _context.Prepare(from, to);
            if (effect.Render(_context) == RenderResult.Execute)
                (from, to) = (to, from);
        }
        cb.Blit(from, _ungrade, material, 3);
        cb.SetGlobalTexture(UngradeId, _ungrade);
        cb.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
        _done = true;
    }

    internal static float KnownNow => Known ? 1f : 0f;
    internal static void Give(CommandBuffer cb)
    {
        if (_ungrade != null)
            cb.SetGlobalTexture(UngradeId, _ungrade);
    }

    private static RenderTexture Strip(RenderTexture? held, string name, int rows)
    {
        if (held != null)
            return held;
        var made = new RenderTexture(Greys, rows, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = "Justachae " + name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        made.Create();
        return made;
    }
}
