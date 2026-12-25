using UnityEngine;
using UnityEngine.Rendering;
using BepInEx.Unity.IL2CPP.Configuration;

namespace UstAchae.Justachae;

// The night-vision clip-ons' picture, put over the scope camera's finished one, and the tube's gain as on the real ones: the
// shooter turns it by a knob, and the tube's own supply holds the screen's mean brightness under a limit in strong light. The
// limit only ever takes gain away: in the dark the tube stays at its full gain. The supply is worked out on the graphics card
// (this Unity build has no way to read a texture back without waiting for it). One clip-on is looked through at a time.
internal static class ClipOnTube
{
    // The published range of the PVS-27's gain is 1,000 to 75,000: the knob's travel, in equal ratios.
    private const float KnobRange = 75f, FullTravel = 2.5f, Tap = 0.03f;
    private const float Fall = 0.08f, Rise = 0.45f;        // seconds: quick to protect, slower to come back
    private const float Period = 0.08f;                    // between readings
    private const int Size = 256;
    // Gen 3 photocathodes respond mostly to red and near infrared, which the scene's red and green stand in for.
    private const float Red = 0.45f, Green = 0.45f, Blue = 0.10f;

    private static readonly int PictureId = Shader.PropertyToID("_ClipOnPicture"), ParamsId = Shader.PropertyToID("_ClipOnTubeParams"), TintId = Shader.PropertyToID("_ClipOnTubeTint"),
        SpectralId = Shader.PropertyToID("_ClipOnTubeSpectral"), LastId = Shader.PropertyToID("_ClipOnLast"), BlurId = Shader.PropertyToID("_ClipOnBlur"), SupplyId = Shader.PropertyToID("_ClipOnSupply"), SupplyById = Shader.PropertyToID("_ClipOnSupplyBy"), ScreensId = Shader.PropertyToID("_ClipOnScreens"), RowsId = Shader.PropertyToID("_JustachaeClipScreens");
    private static readonly int SceneId = Shader.PropertyToID("_JustachaeClipScene"), TubeId = Shader.PropertyToID("_JustachaeClipTube"), AId = Shader.PropertyToID("_JustachaeClipA"), BId = Shader.PropertyToID("_JustachaeClipB"), NextId = Shader.PropertyToID("_JustachaeClipSupply");

    private static float _knob = 1f;
    private static float _usedAt = -10f, _weighedAt = -10f, _movedAt = -10f;
    private static RenderTexture? _light, _supply;

    internal static bool Ready => Effects.Of("Justachae/ClipOnTube") != null;
    internal static bool InUse => Time.unscaledTime - _usedAt < 0.1f;

    // from: the scope camera's picture; to: where its finished one goes (they may be the same). grain: how many of the
    // picture's pixels are one of the eye's.
    internal static void Draw(CommandBuffer cb, RenderTargetIdentifier from, RenderTargetIdentifier to, RenderTextureDescriptor size, ClipOnProfile profile, float power, float grainSize)
    {
        Material? material = Effects.Of("Justachae/ClipOnTube");
        if (material == null)
            return;
        size.depthBufferBits = 0;
        size.msaaSamples = 1;
        size.useMipMap = false;
        size.autoGenerateMips = false;
        cb.GetTemporaryRT(SceneId, size, FilterMode.Bilinear);
        cb.Blit(from, SceneId);
        cb.SetGlobalVector(SpectralId, new Vector4(Red, Green, Blue, 0f));
        float full = ClipOns.Gain * profile.Gain;
        Supply(cb, material, full);
        float over = profile.Over(power), blur = profile.BlurAt(power) * size.height / 1080f, share = Mathf.Pow(KnobRange, _knob - 1f);
        // (The knob's share of the gain; the shader takes the supply's off as well. The noise goes with its square root.) The
        // tube's grains are nearly as large as the clip-on's own blur, and much finer ones would be smoothed away by it.
        float gain = full * share / Mathf.Pow(over, 0.7f), noise = ClipOns.Noise * profile.Noise * Mathf.Pow(over, 1.2f) * Mathf.Sqrt(share);
        float grain = Mathf.Max(1.5f * profile.Grain * grainSize, 0.75f * blur);
        cb.SetGlobalVector(ParamsId, new Vector4(gain, noise, grain, Time.time % 3600f));
        cb.SetGlobalVector(TintId, new Vector4(profile.Phosphor.r, profile.Phosphor.g, profile.Phosphor.b, 1f));
        cb.SetGlobalVector(PictureId, new Vector4(1f / size.width, 1f / size.height, size.width, size.height));
        cb.SetGlobalFloat(LastId, blur <= 0.05f ? 1f : 0f);
        if (blur <= 0.05f)
            cb.Blit(SceneId, to, material, 0);
        else
        {
            cb.GetTemporaryRT(TubeId, size, FilterMode.Bilinear);
            cb.Blit(SceneId, TubeId, material, 0);
            int scale = blur > 16f ? 4 : blur > 6f ? 2 : 1;
            blur /= scale;
            size.width = Mathf.Max(1, size.width / scale);
            size.height = Mathf.Max(1, size.height / scale);
            cb.GetTemporaryRT(AId, size, FilterMode.Bilinear);
            cb.GetTemporaryRT(BId, size, FilterMode.Bilinear);
            cb.Blit(TubeId, AId);
            cb.SetGlobalVector(PictureId, new Vector4(1f / size.width, 1f / size.height, size.width, size.height));
            cb.SetGlobalVector(BlurId, new Vector4(blur, 0f, 0f, 0f));
            cb.Blit(AId, BId, material, 1);
            cb.SetGlobalVector(BlurId, new Vector4(blur * 0.6f, 0.39f, 0f, 0f));
            cb.SetGlobalFloat(LastId, 1f);
            cb.Blit(BId, to, material, 1);
            cb.ReleaseTemporaryRT(BId);
            cb.ReleaseTemporaryRT(AId);
            cb.ReleaseTemporaryRT(TubeId);
        }
        cb.ReleaseTemporaryRT(SceneId);
    }

    // ---- the supply ----
    private static void Supply(CommandBuffer cb, Material material, float full)
    {
        float now = Time.unscaledTime;
        bool fresh = now - _usedAt > 0.5f;
        _usedAt = now;
        if (_light == null)
        {
            _light = new RenderTexture(Size, Size, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = "Justachae clip-on light", useMipMap = true, autoGenerateMips = false, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave,
            };
            _light.Create();
        }
        if (_supply == null)
        {
            _supply = new RenderTexture(1, 1, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = "Justachae clip-on supply", filterMode = FilterMode.Point, hideFlags = HideFlags.DontSave };
            _supply.Create();
            fresh = true;
        }
        bool weigh = fresh || now - _weighedAt >= Period;
        if (weigh)
        {
            _weighedAt = now;
            cb.Blit(SceneId, _light);
            cb.GenerateMips((RenderTargetIdentifier)_light);
        }
        float time = Time.unscaledDeltaTime;
        cb.SetGlobalVector(SupplyById, new Vector4(full, weigh ? 1f : 0f, fresh ? 1f : 1f - Mathf.Exp(-time / Fall), fresh ? 1f : 1f - Mathf.Exp(-time / Rise)));
        if (weigh)
        {
            cb.GetTemporaryRT(RowsId, 64, 16, 0, FilterMode.Point, RenderTextureFormat.RHalf, RenderTextureReadWrite.Linear);
            cb.GetTemporaryRT(ScreensId, 64, 1, 0, FilterMode.Point, RenderTextureFormat.RHalf, RenderTextureReadWrite.Linear);
            cb.Blit(_light, RowsId, material, 2);
            cb.Blit(RowsId, ScreensId, material, 3);
        }
        cb.GetTemporaryRT(NextId, 1, 1, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        cb.Blit(_supply, NextId, material, 4);
        cb.CopyTexture(NextId, _supply);
        cb.ReleaseTemporaryRT(NextId);
        if (weigh)
        {
            cb.ReleaseTemporaryRT(ScreensId);
            cb.ReleaseTemporaryRT(RowsId);
        }
        cb.SetGlobalTexture(SupplyId, _supply);
    }

    // ---- the knob ----
    internal static void Keys(KeyboardShortcut more, KeyboardShortcut less)
    {
        bool up = KeyCheck.Held(more), down = KeyCheck.Held(less);
        if (up != down)
        {
            float step = KeyCheck.Down(more) || KeyCheck.Down(less) ? Tap : Time.unscaledDeltaTime / FullTravel;
            _knob = Mathf.Clamp01(_knob + (up ? step : -step));
            _movedAt = Time.unscaledTime;
        }
        else if (_movedAt > 0f && !up && !down)
        {
            _movedAt = -10f;
            Plugin.Log?.LogInfo($"Clip-on tube: the gain knob is at {_knob * 100f:F0} %.");
        }
    }
}
