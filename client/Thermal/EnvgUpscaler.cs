using System;
using RenderStackStructure;
using RenderStackStructure.Core;
using RenderStackStructure.DLSS;
using RenderStackStructure.FSR2;
using RenderStackStructure.FSR3;
using UnityEngine;
using UnityEngine.Rendering;

namespace UstAchae.Justachae;

// The thermal picture's own instance of the game's DLSS (DlssRenderer, with the library the game ships): with it the
// thermal picture is as clear as the game's, over the thermal rectangle only. (The user's, 2026-12-20: "我希望热融合
// 也能这么清晰帧率又高".) Offline, the game's own library on a moving test picture at the game's sizes, against a picture
// drawn 64 times as fine: of the finest detail 94 percent kept standing still, 55 to 57 moving, where the history of the
// chain (its passes 22 and 24) kept 17 and 10 to 15. Used only while the game itself runs DLSS (its frame then carries the
// sub-pixel offsets this lives on); while it runs FSR 2 or 3, its programs for those (EnvgFsr); else the chain's own history.
internal static class EnvgUpscaler
{
    private static DlssRenderer? _dlss;
    private static RenderTexture? _colour, _out;    // what it is given and what it gives, in the picture's 0 to 1
    private static Material? _material;
    private static bool _failed, _noted, _notedFsr, _acquired;
    internal static Vector2 Jitter;             // the frame's sub-pixel offset, in its own pixels
    internal static float Ratio = 1.5f;         // the screen's pixels to one of the frame's
    private static readonly int RangeId = Shader.PropertyToID("_EnvgUpRange"), RawId = Shader.PropertyToID("_EnvgUpRaw"), SharpId = Shader.PropertyToID("_EnvgUpSharp");

    // On 4.1.6 the library had one set of sizes for making an upscaler, read when the render thread came to its first
    // use: ours asked for just beside the game's own, the game's was made at our sizes and its picture was black (the
    // hideout, 2026-12-20). So ours is still not made within a few frames of the game's.
    private const int Apart = 10;               // frames
    private static int _othersMade = -1000, _askedAt = -1;
    private static IntPtr _gamesOwn;

    // Where people were, last frame and this one (Upscale.shader, pass 3): the place someone has just left starts anew.
    private static readonly RenderTexture?[] _was = new RenderTexture?[2];
    private static int _wasNow;
    private static readonly int WasId = Shader.PropertyToID("_EnvgUpWas"), NowId = Shader.PropertyToID("_EnvgUpNow"), SizeId = Shader.PropertyToID("_EnvgUpSize");

    private static void Make(ref RenderTexture? t, int width, int height, RenderTextureFormat format, FilterMode filter, bool write, string name)
    {
        if (t != null && t.IsCreated() && t.width == width && t.height == height)
            return;
        Warmup.Making(width, height, Warmup.Bytes(format), name);
        Free(ref t);
        t = new RenderTexture(width, height, 0, format, RenderTextureReadWrite.Linear)
        {
            name = "Justachae " + name, filterMode = filter, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave, enableRandomWrite = write,
        };
        t.Create();
        Warmup.Made();
    }

    private static void Free(ref RenderTexture? t)
    {
        if (t != null)
        {
            t.Release();
            UnityEngine.Object.Destroy(t);
        }
        t = null;
    }

    private static void People(CommandBuffer cb, Material material, RenderTexture heat)
    {
        for (int i = 0; i < 2; i++)
            Make(ref _was[i], heat.width, heat.height, RenderTextureFormat.RGHalf, FilterMode.Point, false, "people were here");
        RenderTexture before = _was[_wasNow]!;
        _wasNow = 1 - _wasNow;
        RenderTexture now = _was[_wasNow]!;
        cb.SetGlobalVector(SizeId, new Vector4(1f / heat.width, 1f / heat.height, 0f, 0f));
        cb.SetGlobalTexture(WasId, before);
        cb.Blit(heat, now, material, 3);
        cb.SetGlobalTexture(NowId, now);
    }

    private static bool _fsr;
    private static IntPtr _programsOf;

    // what the game makes its own picture finer with, ours too
    internal static bool Fits(FeatureContext context)
    {
        _fsr = false;
        IUpscaler? upscaler = context._upscaler;
        if (upscaler == null || (_material ??= Effects.Of("Justachae/Upscale")) == null)
        {
            EnvgFsr.Release();
            return false;
        }
        if (upscaler.TryCast<DlssUpscaler>() is { } dlss)
        {
            EnvgFsr.Release();
            IntPtr own = dlss._renderer?.Pointer ?? IntPtr.Zero;
            if (own != _gamesOwn)
            {
                _gamesOwn = own;
                _othersMade = Time.frameCount;
            }
            return Ready;
        }
        bool three = false;
        IntPtr of = IntPtr.Zero;
        if (upscaler.TryCast<Fsr3Upscaler>()?._fsrWrapper is { } w3)
        {
            three = true;
            of = w3.Pointer;
            if (of != _programsOf)
                EnvgFsr.Give(true, w3._computeLuminancePyramidShader, w3._reconstructPreviousDepthShader, w3._depthClipShader, w3._lockShader, w3._accumulateShader);
            EnvgFsr.Samples = Mathf.Max(1, Mathf.RoundToInt(w3.jitterPhaseCount));
        }
        else if (upscaler.TryCast<Fsr2Upscaler>()?._fsrWrapper is { } w2)
        {
            of = w2.Pointer;
            if (of != _programsOf)
                EnvgFsr.Give(false, w2._computeLuminancePyramidShader, w2._reconstructPreviousDepthShader, w2._depthClipShader, w2._lockShader, w2._accumulateShader);
            EnvgFsr.Samples = Mathf.Max(1, Mathf.RoundToInt(w2.jitterPhaseCount));
        }
        else
        {
            EnvgFsr.Release();
            return false;
        }
        _programsOf = of;
        if (!EnvgFsr.Choose(three))
        {
            if (!_notedFsr)
            {
                _notedFsr = true;
                EnvgChain.Note?.Invoke("thermal picture without FSR (the game's programs were not found): its own history instead");
            }
            return false;
        }
        _fsr = true;
        return true;
    }

    private static bool Ready
    {
        get
        {
            if (_failed)
                return false;
            if (_dlss != null && DlssLib.HasFeatureFailed(_dlss._handle))
                Fail("it failed as it ran");
            else if (_dlss == null && !Dlss.IsSupported())
                Fail("it does not run here");
            return !_failed;
        }
    }

    private static void Fail(string why)
    {
        _failed = true;
        Drop();
        EnvgChain.Note?.Invoke("thermal picture without DLSS (" + why + "): its own history instead");
    }

    private static void Drop()
    {
        if (_dlss != null)
        {
            // One asked for but never run (the thermal picture not yet shown): on 4.1.6 the library never made it, and
            // releasing it crashed the game (the user's raid of 2026-12-22 16:04). Forgotten instead of released.
            if (EnvgChain.Ran < _askedAt)
                _dlss._handle = -1;
            _dlss.Dispose();
        }
        _dlss = null;
    }

    // the mode that enlarges as nearly as we do
    private static Quality QualityFor(int width, int height)
    {
        Quality best = default;
        float off = float.MaxValue;
        foreach (Quality quality in Enum.GetValues<Quality>())
        {
            Vector2Int from = Dlss.GetRenderSize(new Vector2Int(width, height), quality);
            float away = from.x > 0 ? Mathf.Abs((float)width / from.x - Ratio) : float.MaxValue;
            if (away >= off)
                continue;
            off = away;
            best = quality;
        }
        return best;
    }

    // heat (r the heat, a its base) at the frame's pixels into result at the screen's
    internal static void Draw(CommandBuffer cb, RenderTexture heat, RenderTexture result, Vector4 range, bool anew)
    {
        if (_material == null)
            return;
        cb.SetGlobalTexture(RawId, heat);
        cb.SetGlobalVector(RangeId, new Vector4(range.x, range.y, anew ? 1f : 0f, 0f));
        if (_fsr)
        {
            People(cb, _material, heat);
            EnvgFsr.Draw(cb, _material, heat, result, Jitter, anew);
            if (!_notedFsr)
            {
                _notedFsr = true;
                EnvgChain.Note?.Invoke("thermal picture by the game's " + EnvgFsr.Name + " programs: " + heat.width + "x" + heat.height + " of the frame's own pixels to " + result.width + "x" + result.height
                    + " (offset " + Jitter.x.ToString("F3") + "," + Jitter.y.ToString("F3") + " of a pixel, " + EnvgFsr.Samples + " of them)");
            }
            return;
        }
        if (_dlss == null || _colour == null || _out == null || _colour.width != heat.width || _colour.height != heat.height || _out.width != result.width || _out.height != result.height)
        {
            if (_failed || Time.frameCount - _othersMade < Apart)
            {
                cb.Blit(heat, result);          // (the few frames until it may be made)
                return;
            }
            Drop();
            Make(ref _colour, heat.width, heat.height, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear, false, "DLSS picture");
            Make(ref _out, result.width, result.height, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear, true, "DLSS result");
            if (!_acquired)
            {
                Dlss.Acquire();
                _acquired = true;
            }
            Quality quality = QualityFor(result.width, result.height);
            _dlss = new DlssRenderer(_material, _colour, _out, quality);
            _askedAt = Time.frameCount;
            Warmup.Mark('D');
            if (_dlss._handle < 0)
            {
                Fail("the library made none");
                cb.Blit(heat, result);
                return;
            }
            if (!_noted)
            {
                _noted = true;
                EnvgChain.Note?.Invoke("thermal picture by a DLSS of its own: " + heat.width + "x" + heat.height + " of the frame's own pixels to " + result.width + "x" + result.height
                    + " (" + quality + ", offset " + Jitter.x.ToString("F3") + "," + Jitter.y.ToString("F3") + " of a pixel)");
            }
        }
        People(cb, _material, heat);
        cb.Blit(heat, _colour, _material, 4);
        _dlss.Execute(cb, Jitter);
        cb.SetGlobalFloat(SharpId, DlssPreset.On ? 1f : 0f);
        cb.Blit(_out, result, _material, 6);
    }

    internal static void Release()
    {
        EnvgFsr.Release();
        _fsr = false;
        _programsOf = IntPtr.Zero;
        Drop();
        if (_acquired)
            Dlss.Release();
        _acquired = false;
        Free(ref _colour);
        Free(ref _out);
        for (int i = 0; i < 2; i++)
            Free(ref _was[i]);
    }
}
