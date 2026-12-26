using System;
using System.Collections.Generic;
using RenderStackStructure.Core;
using UnityEngine;
using UnityEngine.Rendering;
using GameEffects = RenderStackStructure.Core.ImageEffects;

namespace UstAchae.Justachae;

// The game's grading turned round: a display's picture arrives on the screen as it was measured on the real one.
internal static class ClipOnGrading
{
    private const int Greys = 256;
    private const float GradedEvery = 0.5f;
    private static readonly int UngradeId = Shader.PropertyToID("_ClipOnUngrade");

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
