using System;
using EFT;
using EFT.CameraControl;
using Il2CppInterop.Runtime;
using RenderStackStructure.Core;
using UnityEngine;
using UnityEngine.Rendering;
using GameEffects = RenderStackStructure.Core.ImageEffects;
using Object = UnityEngine.Object;

namespace UstAchae.Justachae;

// The worn device's thermal picture, made from the main camera's own frame. Everything is put into command buffers as the
// game records its image effects (Prepare), at the camera's pre-cull, its view final: copies of the G-buffer after it is
// drawn, of the depth, the people and the glass after the opaque scene, and the processing (EnvgChain) among the image
// effects, into another mod's eyepieces (EyepieceLink; Picture) or, without them, over the screen (Finish).
// What a buffer needs is set in the buffer itself: it runs later than it is written.
internal static class ThermalView
{
    private const float PixelsPerDegree = 24f, LineWidth = 1.5f;
    private const float CropMargin = 0.04f;   // uv of the screen's height, each side

    private static ThermalDevice _device = ThermalDevice.EnvgB;
    private static Material? _material;
    private static Camera? _on;                          // the camera our buffers are on
    private static CommandBuffer? _surfaces, _scene, _grass;
    private static bool _filled;                         // something is in them
    private static int _preparedAt = -1, _composedAt = -1, _saidParts;
    private static IntPtr _nightEffects, _otherEffects;  // the main camera's image effects that hold the night vision; others

    private static RenderTexture? _heatRaw, _picture, _normals, _depth, _albedo, _heat2x, _seams, _geoSource, _geoAcross, _geoNear, _geoFar, _historyB, _across, _blurred, _surround, _edges, _ridge,
        _motion, _normalsSoft, _foliage, _heatBase, _grassMask, _bodyMask, _edgeHistA, _edgeHistB, _albedoSoft, _presence, _density, _glow, _localSquare, _localMoments, _earlyZ, _tintA, _tintB;

    private static readonly EnvgChainInput Chain = new();
    private static readonly Action<CommandBuffer, RenderTexture, RenderTexture, Vector4, bool> Upscale = EnvgUpscaler.Draw;

    private static int Id(string name) => Shader.PropertyToID(name);
    private static readonly int MainTexId = Id("_MainTex"), JitterId = Id("_EnvgJitter"), FootprintId = Id("_EnvgFootprint"), CropId = Id("_EnvgCrop"), CropPrevId = Id("_EnvgCropPrev");
    private static readonly int CamToWorldId = Id("_EnvgRpCamToWorld"), PrevWorldToCamId = Id("_EnvgRpPrevWorldToCam"), RpTanId = Id("_EnvgRpTan"), RpOnId = Id("_EnvgRpOn"), RpMotionId = Id("_EnvgRpMotion"), RpBodyId = Id("_EnvgRpBody");
    private static readonly int FieldId = Id("_EnvgField"), FieldAtId = Id("_EnvgFieldAt"), FusionId = Id("_EnvgFusion"), TexelId = Id("_EnvgScreenTexel"), UnderId = Id("_EnvgScene"), WashoutId = Id("_EnvgWashout"), GlowId = Id("_EnvgGlow"), HeatViewId = Id("_EnvgHeatView");
    private static readonly int EdgeSideId = Id("_EcotiEdgeSide"), TintId = Id("_EcotiTint"), TintWasId = Id("_EcotiTintWas"), TintNowId = Id("_EcotiTintNow"), TintEaseId = Id("_EcotiTintEase");
    private static readonly int GlassLayerId = Id("_EnvgGlassLayer"), GlassDepthId = Id("_EnvgGlassDepth"), GlassZId = Id("_EnvgGlassZ"), GlassSoftId = Id("_EnvgGlassSoft"), GlassKindId = Id("_EnvgGlassKind");
    private static readonly int EarlyZId = Id("_ThermalEarlyZ"), FrameZId = Id("_ThermalFrameZ"), SceneZId = Id("_ThermalSceneZ"), SightsGoneId = Id("_ThermalSightsGone"), ScopeId = Id("_ThermalScope"), ScopeLayerId = Id("_ThermalScopeLayer");
    private static readonly int GrassScreenId = Id("_EnvgGrassScreen"), UnderTempId = Id("_JustachaeUnder"), OverTempId = Id("_JustachaeOver"), TubeGainId = Id("_JustachaeTubeGain");

    // ---- which device ----
    internal static void Use(ThermalDevice device)
    {
        FusionTag.Name = device.Name;
        FusionTag.Long = device.Long;
        FusionTag.PassHeatHistory = device.HeatHistory;
        FusionTag.PassFramesHeld = device.FramesHeld;
        FusionTag.PassDepthHalf = device.DepthHalf;
        FusionTag.PassDepthAcross = device.DepthAcross;
        FusionTag.PassDepthDown = device.DepthDown;
        _device = device;
        _material = Effects.Of(device.Shader);
        _cropW = _cropH = _rawCropW = _rawCropH = 0;
        _cropKept = _discKept = Vector4.zero;
        _crop = _cropPrev = new Vector4(0f, 0f, 1f, 1f);
        _unclaimedFor = 0f;
        _hasPrevCamera = false;
        EnvgChain.ResetHistory();
    }

    internal static void ModeChanged() => EnvgChain.ResetHistory();   // (no lines or history from before)

    // once a frame: nothing kept going for a device that is up, nothing held for one that is off
    private static float _offSince;
    private static bool _held;
    internal static void Update()
    {
        if (ThermalDevice.Worn == null)
        {
            if (_held && Time.unscaledTime - _offSince > 10f)
            {
                _held = false;
                Release();
            }
            else if (!_held)
                _offSince = Time.unscaledTime;
        }
        else
        {
            _held = true;
            _offSince = Time.unscaledTime;
        }
        if (_filled && !ThermalDevice.Down)
            Empty();
    }

    // said once for each device (what is in it changes from frame to frame, so not by its words)
    private static readonly System.Collections.Generic.HashSet<(ThermalDevice, int, bool)> SaidOf = new();
    private static bool Said(int what, bool claimed) => SaidOf.Add((_device, what, claimed));

    private static void Empty()
    {
        _filled = false;
        _surfaces?.Clear();
        _scene?.Clear();
        _grass?.Clear();
        SightLayer.Leave();
    }

    internal static void PostRender(Camera camera)
    {
        if (_filled && Il2.Same(camera, _on))
            SightLayer.End();
    }

    private static void Release()
    {
        Empty();
        SightLayer.Drop();
        if (_on != null)
        {
            if (_surfaces != null) _on.RemoveCommandBuffer(CameraEvent.AfterGBuffer, _surfaces);
            if (_grass != null) _on.RemoveCommandBuffer(CameraEvent.AfterGBuffer, _grass);
            if (_scene != null) _on.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, _scene);
        }
        _on = null;
        EnvgChain.Release();
        EnvgChain.ResetHistory();
        EnvgUpscaler.Release();
        EyepieceLink.LetGo?.Invoke();
        ThermalBodies.Forget();
        Free(ref _heatRaw); Free(ref _picture); Free(ref _normals); Free(ref _depth); Free(ref _albedo); Free(ref _heat2x); Free(ref _seams); Free(ref _geoSource); Free(ref _geoAcross); Free(ref _geoNear);
        Free(ref _geoFar); Free(ref _historyB); Free(ref _across); Free(ref _blurred); Free(ref _surround); Free(ref _edges); Free(ref _ridge); Free(ref _motion); Free(ref _normalsSoft); Free(ref _foliage);
        Free(ref _heatBase); Free(ref _grassMask); Free(ref _bodyMask); Free(ref _edgeHistA); Free(ref _edgeHistB); Free(ref _albedoSoft); Free(ref _presence); Free(ref _density); Free(ref _glow);
        Free(ref _localSquare); Free(ref _localMoments); Free(ref _earlyZ); Free(ref _tintA); Free(ref _tintB);
    }

    private static void Free(ref RenderTexture? texture)
    {
        if (texture == null)
            return;
        texture.Release();
        Object.Destroy(texture);
        texture = null;
    }

    private static RenderTexture Ensure(ref RenderTexture? texture, int width, int height, RenderTextureFormat format, string name)
    {
        if (texture != null && texture.width == width && texture.height == height && texture.format == format)
            return texture;
        Warmup.Making(width, height, Warmup.Bytes(format), name);   // (may put it off to the next frame: Warmup)
        Free(ref texture);
        texture = new RenderTexture(width, height, 0, format) { name = "Justachae " + name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        texture.Create();
        EnvgChain.Blank(texture);
        Warmup.Made();
        return texture;
    }

    // ---- each frame, before the game writes its image effects ----
    private static Camera? GameCamera => CameraManager.Exist ? CameraManager.Instance?.Camera : null;
    private static NightVisionController? NightVision => CameraManager.Exist ? CameraManager.Instance?.EffectsController?.TryCast<EmptyEffectController>()?._nightVisionController : null;

    internal static void Prepare(GameEffects effects)
    {
        if (!ThermalDevice.Down || effects.Pointer == _otherEffects)
            return;
        FeatureContext context = effects._featureContext;
        Camera camera = context.Camera;
        if (!Il2.Same(camera, GameCamera))
            return;
        if (effects.Pointer != _nightEffects)
        {
            if (!effects._effectsByType.ContainsKey(Il2CppType.Of<RenderStackStructure.ImageEffects.NightVisionStructure.NightVision>()))
            {
                _otherEffects = effects.Pointer;
                return;
            }
            _nightEffects = effects.Pointer;
        }
        bool claimed = EyepieceLink.Claim(_device, camera);
        if (_material == null || _device.Mode.Look == Look.None || ThermalDevice.Unpowered || claimed && EyepieceLink.Shown <= 0f || !claimed && NightVision is not { On: true })
        {
            if (_filled)
            {
                Empty();
                EnvgChain.ResetHistory();   // (it is of another moment once the picture is back)
                _hasPrevCamera = false;
                if (claimed && EyepieceLink.Shown <= 0f)
                    Il2.Once("Thermal: not worked out while nothing of the eyepieces is seen.");
            }
            return;
        }
        try
        {
            Warmup.Budgeted = true;
            if (Work(camera, context, effects._injectionPoint, claimed))
                _preparedAt = Time.frameCount;
        }
        catch (Warmup.NotYetException)
        {
            // (more to make next frame: the thermal picture not shown till then)
        }
        finally
        {
            Warmup.Budgeted = false;
        }
    }

    // ---- the part of the screen it is worked out for: the device's own rectangle or circle (and a margin for the blurs).
    // Its size fixed by the eyepiece's field, its corner on the sensor's pixel grid, so the history stays put (xy corner, zw size, uv) ----
    private static bool _raw;                // at the frame's own pixels, made finer by a DLSS or FSR of our own (EnvgUpscaler)
    private static float _outScale = 1f;     // the screen's pixels to one of the frame's
    private static int _sensorWidth, _sizedFor, _cropW, _cropH, _rawCropW, _rawCropH, _rawOf;
    private static Vector4 _crop = new(0f, 0f, 1f, 1f), _cropPrev = new(0f, 0f, 1f, 1f), _cropKept, _disc, _discKept;
    private static float _unclaimedFor, _wideM11;

    // the device's field on the screen (xy its middle, z the tube's radius in uv of the height, w the aspect), and the
    // thermal picture's half sizes in it, in uv
    private static Vector4 _field;
    private static Vector2 _half;

    private static void Place(Camera camera, bool claimed)
    {
        float aspect = camera.pixelWidth / (float)Mathf.Max(camera.pixelHeight, 1);
        if (claimed)
        {
            _field = EyepieceLink.Field;
            float radius = Mathf.Max(_field.z, 1e-3f), wide = Mathf.Max(_field.w, 1e-3f);
            // The real device's: 0.68 of the tube's circle wide and 0.52 of it high (measured on the maker's picture through
            // the eyepiece); the ECOTI's circle is the field given for it.
            _half = _device.ClipOn ? new Vector2(radius / wide, radius) : new Vector2(0.68f * radius / wide, 0.52f * radius);
            return;
        }
        // Over the screen: at its centre. The ECOTI's 30 degrees by the camera's widest field, the one it has when not
        // aiming: aiming narrows the camera's, not the tube's.
        float m11 = camera.projectionMatrix.m11;
        if (m11 > 0f && (_wideM11 <= 0f || m11 < _wideM11))
            _wideM11 = m11;
        float high = _device.ClipOn ? 0.5f * Mathf.Tan(15f * Mathf.Deg2Rad) * _wideM11 : 0.26f;
        _field = new Vector4(0.5f, 0.5f, 0.5f, aspect);
        _half = _device.ClipOn ? new Vector2(high / aspect, high) : new Vector2(0.34f / aspect, high);
    }

    private const float KeptSeconds = 1f;

    // Half sizes about the field's middle that stay inside the rectangle, its margin for the blurs left free.
    private static Vector2 Within(Vector2 half, Vector4 field, Vector4 crop)
    {
        float edge = CropMargin / Mathf.Max(field.w, 1e-3f);
        return new Vector2(Mathf.Clamp(Mathf.Min(field.x - crop.x, crop.x + crop.z - field.x) - edge, 0f, half.x),
            Mathf.Clamp(Mathf.Min(field.y - crop.y, crop.y + crop.w - field.y) - CropMargin, 0f, half.y));
    }

    private static Vector4 CropFor(int fullWidth, int fullHeight, bool claimed)
    {
        // The eyepieces do not claim the goggle on its way down or up: its last rectangle is kept, and the textures with it.
        // Once unclaimed for a second (the eyepieces off) it goes over to the screen's. Until then no more is shown than the
        // kept rectangle holds: the screen's is the larger, and past the edge its last pixels were drawn out into stripes
        // (up to 2.0.0-dev.46 for half a minute: the user, 2026-12-26).
        if (claimed)
            _unclaimedFor = 0f;
        else if (_cropKept.z > 0f && (_unclaimedFor += Time.unscaledDeltaTime) < KeptSeconds)
        {
            _half = Within(_half, _field, _cropKept);
            _disc = _discKept;
            return _cropKept;
        }
        else if (_cropKept.z > 0f)
        {
            _cropKept = Vector4.zero;
            _cropW = _cropH = 0;
        }
        float aspect = Mathf.Max(_field.w, 1e-3f);
        float halfW = _half.x + CropMargin / aspect, halfH = _half.y + CropMargin;
        int needW = Mathf.Min(fullWidth, Mathf.CeilToInt(2f * halfW * fullWidth)), needH = Mathf.Min(fullHeight, Mathf.CeilToInt(2f * halfH * fullHeight));
        // (its size only grows: a new one makes every texture anew, and the history starts over)
        if (needW > _cropW || _cropW > fullWidth)
            _cropW = Mathf.Min(fullWidth, needW + 8);
        if (needH > _cropH || _cropH > fullHeight)
            _cropH = Mathf.Min(fullHeight, needH + 8);
        if (_raw)
        {
            // (and by steps, where each new size makes a DLSS anew)
            if (_rawOf != fullWidth)
            {
                _rawOf = fullWidth;
                _rawCropW = _rawCropH = 0;
            }
            _cropW = _rawCropW = Mathf.Max(_rawCropW, Mathf.Min(fullWidth, (_cropW + 31) / 32 * 32));
            _cropH = _rawCropH = Mathf.Max(_rawCropH, Mathf.Min(fullHeight, (_cropH + 31) / 32 * 32));
        }
        int x = Mathf.Clamp(Mathf.RoundToInt(_field.x * fullWidth - 0.5f * _cropW), 0, fullWidth - _cropW);
        int y = Mathf.Clamp(Mathf.RoundToInt(_field.y * fullHeight - 0.5f * _cropH), 0, fullHeight - _cropH);
        var crop = new Vector4((float)x / fullWidth, (float)y / fullHeight, (float)_cropW / fullWidth, (float)_cropH / fullHeight);
        _disc = _device.ClipOn ? new Vector4((_field.x - crop.x) / crop.z, (_field.y - crop.y) / crop.w, halfW / crop.z, halfH / crop.w) : Vector4.zero;
        if (claimed)
        {
            _cropKept = crop;
            _discKept = _disc;
        }
        return crop;
    }

    private static bool _hasPrevCamera;
    private static Matrix4x4 _prevWorldToCam;
    private static Vector2 _prevTan;

    private static bool Work(Camera main, FeatureContext context, InjectionPoint point, bool claimed)
    {
        // With the eyepieces: nothing sized until they have the device all the way down, or everything is made at the
        // screen's size and straight after again at the rectangle's. At most 3 s, in case they do not show it.
        if (EyepieceLink.Awaited && _cropKept.z <= 0f && Warmup.SinceFlip < 3f && (!claimed || EyepieceLink.Shown < 0.99f))
        {
            Warmup.Waiting();
            return false;
        }
        Material material = _material!;
        int drawnWidth = main.pixelWidth, drawnHeight = Mathf.Max(main.pixelHeight, 1);
        float aspect = (float)drawnWidth / drawnHeight;
        RenderTextureDescriptor target = context.GetActiveTargetDescriptor(point);
        _raw = target.width > drawnWidth && EnvgUpscaler.Fits(context);
        _outScale = _raw ? (float)target.width / drawnWidth : 1f;
        // The sensor's pixels at the real device's angular resolution over the camera's field; kept at the widest view seen
        // (aiming narrows it over a few frames: a narrower view simply gets more pixels a degree).
        float across = 2f * Mathf.Atan(Mathf.Tan(main.fieldOfView * 0.5f * Mathf.Deg2Rad) * aspect) * Mathf.Rad2Deg;
        int sizedFor = drawnWidth * 7 + drawnHeight;
        if (sizedFor != _sizedFor)
        {
            _sizedFor = sizedFor;
            _sensorWidth = 0;
            _cropKept = Vector4.zero;
            _cropW = _cropH = 0;
        }
        _sensorWidth = Mathf.Max(_sensorWidth, Mathf.Clamp(Mathf.RoundToInt(PixelsPerDegree * across), 64, 4096));
        int fullWidth = _raw ? drawnWidth : _sensorWidth, fullHeight = _raw ? drawnHeight : Mathf.Max(16, Mathf.RoundToInt(_sensorWidth / aspect));
        Place(main, claimed);
        _cropPrev = _crop;
        _crop = CropFor(fullWidth, fullHeight, claimed);
        int width = Mathf.Max(16, Mathf.RoundToInt(_crop.z * fullWidth)), height = Mathf.Max(16, Mathf.RoundToInt(_crop.w * fullHeight));
        int outWidth = _raw ? Mathf.RoundToInt(width * _outScale) : width, outHeight = _raw ? Mathf.RoundToInt(height * _outScale) : height;
        Textures(width, height, outWidth, outHeight);
        if (Said(1, claimed))
            Plugin.Log?.LogInfo($"{_device.Long}: the thermal picture is worked out at {width}x{height}{(_raw ? $", made {outWidth}x{outHeight} by an upscaler of its own" : "")}, of a frame drawn at {drawnWidth}x{drawnHeight}, {(claimed ? "for the eyepieces" : "over the screen")}.");

        // the camera's own frame, the only one drawn
        Matrix4x4 drawn = main.projectionMatrix, unjittered = main.nonJitteredProjectionMatrix, worldToCam = main.worldToCameraMatrix;
        Matrix4x4 camToWorld = worldToCam.inverse;
        var tan = new Vector2(1f / unjittered.m00, 1f / unjittered.m11);
        // what the thermal picture's rectangle sees (the crop of the field as an off-centre projection)
        Vector4 c = _crop;
        Matrix4x4 seen = unjittered;
        seen.m00 = unjittered.m00 / c.z; seen.m02 = (unjittered.m02 + 2f * c.x + c.z - 1f) / c.z;
        seen.m11 = unjittered.m11 / c.w; seen.m12 = (unjittered.m12 + 2f * c.y + c.w - 1f) / c.w;
        ThermalScene.SetView(seen * worldToCam, main.transform.position);
        // the frame is drawn with a sub-pixel offset (temporal anti-aliasing): read back from where it is, so the copies
        // stay put; not for our own upscaler, which makes the finer picture from that offset
        var jitter = new Vector2(drawn.m02 - unjittered.m02, drawn.m12 - unjittered.m12) * -0.5f;
        if (_raw)
        {
            EnvgUpscaler.Jitter = new Vector2(jitter.x * drawnWidth, jitter.y * drawnHeight);
            EnvgUpscaler.Ratio = _outScale;
            EnvgFsr.Tan = new Vector2(tan.x * c.z, tan.y * c.w);
            jitter = Vector2.zero;
        }

        Attach(main);
        _filled = true;
        CommandBuffer cb = _surfaces!;
        cb.Clear();
        cb.SetGlobalVector(CropId, _crop);
        cb.SetGlobalVector(CropPrevId, _cropPrev);
        // the camera now and last frame: the still world's history is followed by them (the shader's previousUv)
        cb.SetGlobalMatrix(CamToWorldId, camToWorld);
        cb.SetGlobalMatrix(PrevWorldToCamId, _hasPrevCamera ? _prevWorldToCam : worldToCam);
        cb.SetGlobalVector(RpTanId, new Vector4(tan.x, tan.y, _hasPrevCamera ? _prevTan.x : tan.x, _hasPrevCamera ? _prevTan.y : tan.y));
        cb.SetGlobalVector(RpOnId, new Vector4(1f, 0f, 0f, 0f));
        cb.SetGlobalTexture(RpMotionId, _motion!);
        cb.SetGlobalTexture(RpBodyId, _bodyMask!);
        _prevWorldToCam = worldToCam;
        _prevTan = tan;
        _hasPrevCamera = true;

        Grass(main, material, jitter);
        Surfaces(cb, main, material, jitter);
        Scene(_scene!, main, material, jitter);
        if ((main.depthTextureMode & DepthTextureMode.MotionVectors) == 0)
            main.depthTextureMode |= DepthTextureMode.MotionVectors | DepthTextureMode.Depth;

        Input(camToWorld, tan, width, height, drawnWidth);
        EnvgChain.SetLook(material, Chain);
        if (_device.ClipOn)
        {
            // (the ECOTI's own: its tube's colour, a white core and a grey glow)
            material.SetColor(Id("_EnvgCore"), Color.white);
            material.SetColor(Id("_EnvgHalo"), new Color(0.55f, 0.55f, 0.55f));
        }
        Warmup.Rendered();
        return true;
    }

    private static void Textures(int width, int height, int outWidth, int outHeight)
    {
        const RenderTextureFormat Half = RenderTextureFormat.ARGBHalf, Full = RenderTextureFormat.ARGBFloat, One = RenderTextureFormat.RHalf, Plain = RenderTextureFormat.ARGB32;
        if (_raw)
            Ensure(ref _heatRaw, width, height, Half, "heat at the frame's pixels");
        Ensure(ref _picture, width, height, Half, "thermal");
        Ensure(ref _normals, width, height, Plain, "normals");
        Ensure(ref _depth, width, height, RenderTextureFormat.RGFloat, "depth");
        Ensure(ref _albedo, width, height, Plain, "albedo");
        Ensure(ref _heat2x, width, height, Half, "heat");
        Ensure(ref _seams, width, height, Half, "heat, seams filled");
        Ensure(ref _geoSource, width, height, Full, "geometry");
        Ensure(ref _geoAcross, width, height, Full, "geometry across");
        Ensure(ref _geoNear, width, height, Full, "geometry near");
        Ensure(ref _geoFar, width, height, Full, "geometry far");
        Ensure(ref _historyB, outWidth, outHeight, Half, "history");
        Ensure(ref _across, outWidth, outHeight, Half, "across");
        Ensure(ref _blurred, outWidth, outHeight, Half, "blurred");
        Ensure(ref _surround, outWidth, outHeight, Half, "surround");
        Ensure(ref _edges, outWidth, outHeight, One, "edges");
        Ensure(ref _ridge, outWidth, outHeight, Half, "line centres");
        Ensure(ref _motion, width, height, RenderTextureFormat.RGHalf, "motion");
        Ensure(ref _normalsSoft, width, height, Full, "normals, averaged");
        Ensure(ref _foliage, width, height, Half, "foliage");
        Ensure(ref _heatBase, width, height, Half, "heat base");
        Ensure(ref _grassMask, width, height, One, "grass mask");
        Ensure(ref _bodyMask, width, height, RenderTextureFormat.RGHalf, "body heat");
        if (_edgeHistA == null || _edgeHistA.width != outWidth || _edgeHistA.height != outHeight)
            EnvgChain.ResetHistory();
        Ensure(ref _edgeHistA, outWidth, outHeight, One, "edges, followed A");
        Ensure(ref _edgeHistB, outWidth, outHeight, One, "edges, followed B");
        Ensure(ref _albedoSoft, Mathf.Max(width / 2, 16), Mathf.Max(height / 2, 16), Half, "albedo, averaged, half size");
        Ensure(ref _presence, outWidth, outHeight, Half, "line presence");
        // (wide and smooth ones: half or a quarter of the size)
        Ensure(ref _density, Mathf.Max(outWidth / 2, 16), Mathf.Max(outHeight / 2, 16), Half, "line density, half size");
        Ensure(ref _glow, Mathf.Max(outWidth / 4, 16), Mathf.Max(outHeight / 4, 16), Half, "line glow, quarter size");
        Ensure(ref _localSquare, outWidth, outHeight, Full, "heat squared");
        Ensure(ref _localMoments, Mathf.Max(outWidth / 4, 16), Mathf.Max(outHeight / 4, 16), Full, "local moments, quarter size");
    }

    private static void Input(Matrix4x4 camToWorld, Vector2 tan, int width, int height, int drawnWidth)
    {
        EnvgChainInput t = Chain;
        t.Picture = _picture; t.Normals = _normals; t.Depth = _depth; t.Albedo = _albedo; t.Body = _bodyMask; t.HeatBase = _heatBase; t.GrassMask = _grassMask; t.Heat2x = _heat2x; t.Seams = _seams;
        t.GeoSource = _geoSource; t.GeoAcross = _geoAcross; t.GeoNear = _geoNear; t.GeoFar = _geoFar; t.NormalsSoft = _normalsSoft; t.Foliage = _foliage; t.HistoryB = _historyB; t.Blurred = _blurred;
        t.Surround = _surround; t.Across = _across; t.Edges = _edges; t.Presence = _presence; t.Density = _density; t.Glow = _glow; t.LocalSquare = _localSquare; t.LocalMoments = _localMoments; t.Ridge = _ridge;
        t.AlbedoSoft = _albedoSoft; t.Motion = _motion; t.EdgeHistA = _edgeHistA; t.EdgeHistB = _edgeHistB; t.HeatRaw = _heatRaw;
        t.MotionReady = true; t.Frame = Time.frameCount; t.Width = width; t.Height = height; t.Oversample = 1; t.Disc = _disc;
        t.CamToWorld = camToWorld; t.Tan = tan; t.DeltaTime = Time.unscaledDeltaTime;
        t.Upscale = _raw ? Upscale : null;
        t.Grain = PixelsPerDegree / 16f;
        t.GrainOut = 1f;
        if (_raw)
        {
            t.Grain *= (float)drawnWidth / Mathf.Max(_sensorWidth, 1);
            t.GrainOut = t.Grain * _outScale;
        }
        t.Lines = _device.Lines;
        t.NativeGrass = _device.Lines;   // (the grass from our model joins the game's method in the outline mode only)
        t.Patrol = _device.Mode.Look == Look.Patrol;
        t.NativeMethod = true;           // (the game's own method, the T-7's)
        t.Amount = _device.AmountSet?.Value ?? 1f;
        t.Brightness = _device.BrightnessSet?.Value ?? 1f;
        t.GrassGain = _device.GrassSet?.Value ?? 2f;
        t.LineMinDiff = (1f - _device.Contrast) * 8f;
        t.Softness = 0.4f; t.GlowAmount = 0.6f; t.BodyHeat = 1f; t.Air = 15f; t.Smoothing = 1f; t.HeatEdges = 1f; t.GeometryEdges = 0f; t.LocalContrast = 0.35f; t.ShapeNeedsHeat = 1f;
        t.Temporal = t.HeatTemporal = 0.8f; t.Declutter = 0f; t.MinSpread = 3f;
    }

    // ---- the copies ----
    private static void Attach(Camera main)
    {
        _surfaces ??= new CommandBuffer { name = "Justachae thermal surfaces" };
        _grass ??= new CommandBuffer { name = "Justachae thermal grass" };
        _scene ??= new CommandBuffer { name = "Justachae thermal scene" };
        if (_on != null)
        {
            // (these two put last among the camera's own at this point every frame: the game draws its far trees' stand-ins there too)
            _on.RemoveCommandBuffer(CameraEvent.AfterGBuffer, _grass);
            _on.RemoveCommandBuffer(CameraEvent.AfterGBuffer, _surfaces);
        }
        if (!Il2.Same(_on, main))
        {
            if (_on != null)
                _on.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, _scene);
            main.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, _scene);
            _on = main;
        }
        main.AddCommandBuffer(CameraEvent.AfterGBuffer, _grass);
        main.AddCommandBuffer(CameraEvent.AfterGBuffer, _surfaces);
    }

    // where the copies read the frame: through the crop, from this frame's sub-pixel offset, a sensor pixel's area each
    // (the frame's pixels one for one: each as it is)
    private static void Source(CommandBuffer cb, RenderTexture like, Vector2 jitter)
    {
        cb.SetGlobalVector(JitterId, new Vector4(jitter.x, jitter.y, 0f, 0f));
        cb.SetGlobalVector(FootprintId, _raw ? Vector4.zero : new Vector4(_crop.z / like.width, _crop.w / like.height, 0f, 0f));
    }

    private static Material? _solid;   // the glass and the sights
    private static int _glassPass = -1, _markPass, _earlyPass, _framePass, _gonePass, _scopeBodyPass, _scopeLensPass, _scopeDepthPass, _scopeOverPass;
    private static bool Solid()
    {
        Material? now = Effects.Of("Justachae/GlassSurface");
        if (now == null)
            return false;
        if (!Il2.Same(now, _solid))
        {
            _solid = now;
            _glassPass = now.FindPass("GLASS");
            _markPass = now.FindPass("SIGHT MARK");
            _earlyPass = now.FindPass("EARLY DEPTH");
            _framePass = now.FindPass("FRAME DEPTH");
            _gonePass = now.FindPass("SIGHT GONE");
            _scopeBodyPass = now.FindPass("SCOPE BODY");
            _scopeLensPass = now.FindPass("SCOPE LENS");
            _scopeDepthPass = now.FindPass("SCOPE DEPTH");
            _scopeOverPass = now.FindPass("SCOPE OVER");
        }
        return _glassPass >= 0;
    }

    private static int _sightsLate;         // parts of the sights on the gun drawn after the copies this frame (SightLayer)
    private static Renderer? _throughLens;  // the lens of the magnified scope aimed through, when the outline is seen in it, not magnified

    // the lens of the magnified scope the game aims through
    private static Renderer? AimedLens()
    {
        Renderer? lens = CameraManager.Instance?.OpticCameraManager?.TryCast<OpticCameraManagerRs>()?.CurrentOpticSight?.LensRenderer;
        return lens != null && lens.enabled && lens.gameObject.activeInHierarchy ? lens : null;
    }

    // the surfaces' colour and normals, right after the G-buffer is drawn, before the game paints its decals and lights it
    private static void Surfaces(CommandBuffer cb, Camera main, Material material, Vector2 jitter)
    {
        Source(cb, _normals!, jitter);
        cb.Blit(BuiltinRenderTextureType.GBuffer0, _albedo!, material, 25);
        cb.Blit(BuiltinRenderTextureType.GBuffer2, _normals!, material, 25);
        // the glass faces of the sights on the gun, now that the thermal picture has what is behind them
        _sightsLate = 0;
        _throughLens = null;
        if (Solid())
        {
            if (_device.Lines && !SightLayer.Broken)
                _throughLens = AimedLens();
            _sightsLate = SightLayer.Frame(ThermalDevice.Wearer, _throughLens);
            if (SightLayer.Broken)
                _throughLens = null;
        }
        if (_sightsLate > 0 || _throughLens != null)
        {
            ThermalBodies.Draw(cb, _bodyMask!, material);
            // (a texture of our own: a temporary one is gone when this buffer ends, and the next reads it)
            Ensure(ref _earlyZ, main.pixelWidth, main.pixelHeight, RenderTextureFormat.RFloat, "depth before the sights");
            cb.SetGlobalTexture(FrameZId, BuiltinRenderTextureType.CameraTarget, RenderTextureSubElement.Depth);
            cb.Blit(Texture2D.blackTexture, _earlyZ!, _solid, _earlyPass);
            SightLayer.Draw(cb, _solid!, _markPass);
            if (_throughLens != null)
                HousingsBack(cb, material, _throughLens);
        }
        cb.SetGlobalVector(JitterId, Vector4.zero);
    }

    private static void Over(CommandBuffer cb, Material material, RenderTexture onto, float kind, float level = 0f)
    {
        cb.SetGlobalVector(GlassKindId, new Vector4(kind, level, 0f, 0f));
        cb.Blit(GlassSoftId, onto, material, _device.GlassOver);
    }

    // aimed through a magnified scope in the outline: the copies were taken without the sights on the gun; their housings
    // laid back everywhere but in the lens, which keeps what is behind the scope, as large as beside it
    private static void HousingsBack(CommandBuffer cb, Material material, Renderer lens)
    {
        cb.GetTemporaryRT(ScopeId, -1, -1, 0, FilterMode.Point, RenderTextureFormat.RHalf);
        cb.SetRenderTarget(ScopeId, BuiltinRenderTextureType.CameraTarget);
        cb.ClearRenderTarget(false, true, Color.clear);
        SightLayer.DrawHousings(cb, _solid!, _scopeBodyPass);
        cb.SetRenderTarget(ScopeId);
        cb.SetGlobalTexture(FrameZId, BuiltinRenderTextureType.CameraTarget, RenderTextureSubElement.Depth);
        cb.DrawRenderer(lens, _solid, 0, _scopeLensPass);
        cb.SetGlobalTexture(ScopeId, ScopeId);
        cb.GetTemporaryRT(ScopeLayerId, -1, -1, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf);
        cb.GetTemporaryRT(GlassSoftId, _normals!.width, _normals.height, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf);
        cb.Blit(BuiltinRenderTextureType.GBuffer0, ScopeLayerId, _solid, _scopeOverPass);
        cb.Blit(ScopeLayerId, GlassSoftId, material, 25);
        Over(cb, material, _albedo!, 1f);
        cb.Blit(BuiltinRenderTextureType.GBuffer2, ScopeLayerId, _solid, _scopeOverPass);
        cb.Blit(ScopeLayerId, GlassSoftId, material, 25);
        Over(cb, material, _normals, 1f);
        Over(cb, material, _bodyMask!, 3f);
        Over(cb, material, _grassMask!, 3f);
        cb.ReleaseTemporaryRT(GlassSoftId);
        cb.ReleaseTemporaryRT(ScopeLayerId);
        cb.ReleaseTemporaryRT(ScopeId);
    }

    // the depth, the people and the glass once the opaque scene is done
    private static void Scene(CommandBuffer cb, Camera main, Material material, Vector2 jitter)
    {
        bool sights = _sightsLate > 0 || _throughLens != null;
        cb.Clear();
        cb.SetGlobalFloat(SightsGoneId, 0f);
        if (sights)
        {
            // the frame's depth, where the sights stand what it was before them
            cb.GetTemporaryRT(SceneZId, -1, -1, 0, FilterMode.Point, RenderTextureFormat.RFloat);
            cb.Blit(Texture2D.blackTexture, SceneZId, _solid, _framePass);
            cb.SetGlobalTexture(EarlyZId, _earlyZ!);
            SightLayer.DrawShape(cb, _solid!, _gonePass);
            if (_throughLens != null)
                cb.DrawRenderer(_throughLens, _solid, 0, _scopeDepthPass);
            cb.SetGlobalTexture(SceneZId, SceneZId);
            cb.SetGlobalFloat(SightsGoneId, 1f);
        }
        Source(cb, _normals!, jitter);
        cb.Blit(_normals!, _depth!, material, 12);
        if (!sights)
            ThermalBodies.Draw(cb, _bodyMask!, material);
        if (Solid())
            LayGlass(cb, material);
        cb.SetGlobalFloat(SightsGoneId, 0f);
        if (sights)
            cb.ReleaseTemporaryRT(SceneZId);
        cb.SetGlobalVector(JitterId, Vector4.zero);
    }

    // the window glass, and the lens of the magnified scope the game aims through, laid over the copies as an even surface of
    // their own (colour, normal, depth): long-wave infrared does not pass glass. A red dot's or holographic sight's window
    // blocks in the full heat only; in the outline it is left out.
    private static void LayGlass(CommandBuffer cb, Material material)
    {
        cb.GetTemporaryRT(GlassLayerId, -1, -1, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf);
        cb.GetTemporaryRT(GlassDepthId, -1, -1, 0, FilterMode.Bilinear, RenderTextureFormat.RGFloat);
        cb.GetTemporaryRT(GlassZId, -1, -1, 24, FilterMode.Point, RenderTextureFormat.Depth);
        cb.SetRenderTarget(_glassTargets ??= new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<RenderTargetIdentifier>(new RenderTargetIdentifier[] { GlassLayerId, GlassDepthId }), GlassZId);
        cb.ClearRenderTarget(true, true, Color.clear);
        int drawn = ThermalScene.DrawGlass(cb, _solid!, _glassPass);
        if (!_device.Lines)
            drawn += SightLayer.DrawWindows(cb, _solid!, _glassPass);
        Renderer? lens = _throughLens != null ? null : AimedLens();
        if (lens != null)
        {
            // (where the eye sees the lens, not through the sight's housing)
            cb.SetGlobalFloat(SightsGoneId, 0f);
            cb.DrawRenderer(lens, _solid, 0, _glassPass);
            drawn++;
        }
        if (drawn > 0)
        {
            cb.GetTemporaryRT(GlassSoftId, _normals!.width, _normals.height, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf);
            cb.Blit(GlassLayerId, GlassSoftId, material, 25);
            Over(cb, material, _albedo!, 0f, 0.4f);
            Over(cb, material, _normals, 1f);
            Over(cb, material, _bodyMask!, 3f);
            Over(cb, material, _grassMask!, 3f);
            cb.ReleaseTemporaryRT(GlassSoftId);
            cb.GetTemporaryRT(GlassSoftId, _normals.width, _normals.height, 0, FilterMode.Bilinear, RenderTextureFormat.RGFloat);
            cb.Blit(GlassDepthId, GlassSoftId, material, 25);
            Over(cb, material, _depth!, 2f);
            cb.ReleaseTemporaryRT(GlassSoftId);
            if (_saidParts++ == 0)
                Plugin.Log?.LogInfo($"{_device.Long}: {drawn} glass draw(s) in the thermal picture.");
        }
        cb.ReleaseTemporaryRT(GlassLayerId);
        cb.ReleaseTemporaryRT(GlassDepthId);
        cb.ReleaseTemporaryRT(GlassZId);
    }
    private static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<RenderTargetIdentifier>? _glassTargets;

    // ---- the grass's shape, for the outline: drawn once more after the G-buffer, against its depth, from the instances
    // GPUInstancer culled for the camera this frame ----
    // The passes of its shader to draw the shape with, in order; the first that leaves anything in the mask is kept.
    private static readonly string[] GrassPasses = { "FORWARD", "DEFERRED", "MotionVectors", "DepthPrePass" };
    private static int _grassPass, _grassTries, _grassLooks, _grassLookAt;
    private static bool _grassFound;
    private static RenderTexture? _grassSmall;
    private static Texture2D? _grassRead;

    private static void Grass(Camera main, Material material, Vector2 jitter)
    {
        CommandBuffer cb = _grass!;
        cb.Clear();
        int draws = 0;
        if (_device.Lines)
        {
            // (before it is drawn over: what the last frame's left)
            LookAtGrass(material);
            cb.GetTemporaryRT(GrassScreenId, -1, -1, 0, FilterMode.Point, RenderTextureFormat.RHalf);
            cb.SetRenderTarget(GrassScreenId, BuiltinRenderTextureType.CameraTarget);
            cb.ClearRenderTarget(false, true, new Color(-100f, -100f, -100f, -100f));
            var managers = GPUInstancer.GPUInstancerManager.activeManagerList;
            for (int i = 0, n = managers?.Count ?? 0; i < n; i++)
                if (managers![i] is { } manager && manager != null && Il2.Same(manager.cameraData?.mainCamera, main))
                    draws += GrassOf(cb, manager);
        }
        if (draws > 0)
        {
            cb.SetGlobalVector(CropId, _crop);
            Source(cb, _grassMask!, jitter);
            cb.Blit(GrassScreenId, _grassMask!, material, 32);
            cb.SetGlobalVector(JitterId, Vector4.zero);
        }
        else
        {
            // (an empty mask, never what its memory held before)
            cb.SetRenderTarget(_grassMask!);
            cb.ClearRenderTarget(false, true, Color.clear);
        }
        if (_device.Lines)
            cb.ReleaseTemporaryRT(GrassScreenId);
        _grassDraws = draws;
    }
    private static int _grassDraws;

    private static int GrassOf(CommandBuffer cb, GPUInstancer.GPUInstancerManager manager)
    {
        int draws = 0, mask = manager.layerMask;
        var list = manager.runtimeDataList;
        for (int d = 0, dn = list?.Count ?? 0; d < dn; d++)
        {
            GPUInstancer.GPUInstancerRuntimeData data = list![d];
            if (data == null || data.transformationMatrixVisibilityBuffer == null || data.bufferSize == 0 || data.instanceCount == 0 || data.instanceLODs == null || data.argsBuffer == null)
                continue;
            for (int l = 0, ln = data.instanceLODs.Count; l < ln; l++)
            {
                var renderers = data.instanceLODs[l]?.renderers;
                for (int r = 0, rn = renderers?.Count ?? 0; r < rn; r++)
                {
                    GPUInstancer.GPUInstancerRenderer one = renderers![r];
                    if (one?.materials == null || one.mesh == null || (mask & (1 << one.layer)) == 0)
                        continue;
                    int subs = one.mesh.subMeshCount;
                    for (int m = 0, mn = one.materials.Count; m < mn; m++)
                    {
                        Material blade = one.materials[m];
                        int pass = blade != null ? blade.FindPass(GrassPasses[_grassPass]) : -1;
                        if (pass < 0)
                            continue;
                        int sub = Mathf.Min(m, subs - 1);
                        cb.DrawMeshInstancedIndirect(one.mesh, sub, blade, pass, data.argsBuffer, (one.argsBufferOffset + 5 * sub) * 4, one.mpb);
                        draws++;
                    }
                }
            }
        }
        return draws;
    }

    // Whether the pass drew anything, read from the last frame's mask made small; a few times at most, once it is known never again.
    private static void LookAtGrass(Material material)
    {
        if (_grassFound || _grassLooks >= 12 || Time.frameCount < _grassLookAt || _grassMask == null || _preparedAt != Time.frameCount - 1)
            return;
        if (_grassDraws == 0)
        {
            // (no grass here, or none of its shaders has the pass)
            if (_grassPass < GrassPasses.Length - 1 && ++_grassTries >= 240)
            {
                _grassTries = 0;
                _grassPass = (_grassPass + 1) % GrassPasses.Length;
            }
            return;
        }
        _grassLookAt = Time.frameCount + 45;
        _grassLooks++;
        Il2.Safely("Looking at the grass", () => ReadGrass());
    }

    private static void ReadGrass()
    {
        _grassSmall ??= new RenderTexture(64, 36, 0, RenderTextureFormat.ARGBHalf) { name = "Justachae grass, small", hideFlags = HideFlags.DontSave };
        _grassRead ??= new Texture2D(64, 36, TextureFormat.RGBAHalf, false) { hideFlags = HideFlags.DontSave };
        RenderTexture was = RenderTexture.active;
        Graphics.Blit(_grassMask, _grassSmall);
        RenderTexture.active = _grassSmall;
        _grassRead.ReadPixels(new Rect(0f, 0f, 64f, 36f), 0, 0, false);
        RenderTexture.active = was;
        int covered = 0;
        for (int y = 0; y < 36; y += 2)
            for (int x = 0; x < 64; x += 2)
                if (_grassRead.GetPixel(x, y).r > 0.01f)
                    covered++;
        if (covered > 0)
        {
            _grassFound = true;
            Plugin.Log?.LogInfo($"{_device.Long}: the grass is seen with its {GrassPasses[_grassPass]} pass ({covered} of 576 points, {_grassDraws} draws).");
        }
        else if (_grassLooks % 3 == 0)
        {
            Plugin.Log?.LogInfo($"{_device.Long}: the grass's {GrassPasses[_grassPass]} pass left nothing ({_grassDraws} draws).");
            _grassPass = (_grassPass + 1) % GrassPasses.Length;
        }
    }

    // ---- the picture ----
    private static Mesh? _quad;
    private static MaterialPropertyBlock? _lines;
    private static Mesh Quad()
    {
        if (_quad != null)
            return _quad;
        // the screen's corners straight into clip space (the shader's vertScreen), upside down: a texture's first row is its top in Direct3D
        const float y = -1f;
        _quad = new Mesh { name = "Justachae thermal quad", hideFlags = HideFlags.HideAndDontSave };
        _quad.vertices = new[] { new Vector3(-1f, -y, 0f), new Vector3(-1f, y, 0f), new Vector3(1f, y, 0f), new Vector3(1f, -y, 0f) };
        _quad.uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
        _quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        return _quad;
    }

    private static bool Shown => _preparedAt == Time.frameCount && _material != null && Warmup.Ready;
    private static float _strength;

    // the thermal picture laid over the tube's: under holds the tube's, onto the same already
    private static void Compose(CommandBuffer cb, RenderTargetIdentifier under, RenderTargetIdentifier onto, int width, int height, float strength, bool eyepiece)
    {
        Material material = _material!;
        // the motion of people: the camera's own vectors, through the crop
        cb.SetGlobalVector(JitterId, Vector4.zero);
        cb.SetGlobalVector(FootprintId, Vector4.zero);
        cb.Blit(BuiltinRenderTextureType.MotionVectors, _motion!, material, 25);
        EnvgChain.Fill(cb, material, Chain);
        EnvgChain.Ran = Time.frameCount;

        ThermalMode mode = _device.Mode;
        bool lines = _device.Lines;
        cb.SetGlobalTexture(UnderId, under);
        cb.SetGlobalVector(WashoutId, new Vector4(1f, 0f, 0f, 0f));
        cb.SetGlobalTexture(GlowId, _glow!);
        cb.SetGlobalTexture(HeatViewId, _historyB!);
        cb.SetGlobalVector(FieldAtId, new Vector4(_field.x, _field.y, strength, 1f));
        cb.SetGlobalVector(TexelId, eyepiece ? new Vector4(1f / width / _crop.z, 1f / height / _crop.w, LineWidth, 0f) : new Vector4(1f / width, 1f / height, LineWidth, 0f));
        if (_device.ClipOn)
        {
            // How wide the circle's edge fades, as a share of its radius (the maker's video: the full picture's rim falls from
            // 90 to 10 percent over a twentieth of the radius, at 3:23; in patrol, at 3:12, no circle is to be seen).
            float rim = lines ? 0.25f : mode.Look == Look.Patrol ? 0.35f : 0.085f;
            cb.SetGlobalVector(FieldId, new Vector4(_half.x, _half.y, rim * _half.y, 2f));
            cb.SetGlobalVector(FusionId, new Vector4(mode.BlackHot ? -1f : 1f, 1f, mode.Look == Look.Patrol ? 1f : 0f, 0f));
            cb.SetGlobalVector(EdgeSideId, new Vector4(lines && mode.BlackHot ? -1f : 1f, 0f, 0f, 0f));
            Tint(cb, material);
        }
        else
        {
            cb.SetGlobalVector(FieldId, new Vector4(_half.x, _half.y, 4f / height, 1f));
            cb.SetGlobalVector(FusionId, new Vector4(mode.BlackHot ? -1f : 1f, 0.85f, 0f, 0f));
        }
        cb.SetRenderTarget(onto);
        cb.SetViewport(new Rect(0f, 0f, width, height));
        _lines ??= new MaterialPropertyBlock();
        _lines.SetTexture(MainTexId, _ridge!);
        cb.DrawMesh(Quad(), Matrix4x4.identity, material, 0, lines ? 3 : 21, _lines);
        _strength = strength;
        _composedAt = Time.frameCount;
    }

    // The tube's own colour, read off its picture round the circle (the shader's pass 43) and followed over a second and a
    // half; in the dark the last one seen is kept, at first the game's own colour for the goggle.
    private const float TintFollows = 1.5f;
    private static float _tintAt;
    private static void Tint(CommandBuffer cb, Material material)
    {
        Color c = NightVision?._color ?? Color.white;
        float top = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
        cb.SetGlobalVector(TintId, top > 0.05f ? new Vector4(c.r / top, c.g / top, c.b / top, 1f) : Vector4.one);
        Ensure(ref _tintA, 1, 1, RenderTextureFormat.ARGBHalf, "tube colour A");
        Ensure(ref _tintB, 1, 1, RenderTextureFormat.ARGBHalf, "tube colour B");
        (_tintA, _tintB) = (_tintB, _tintA);
        float since = Time.unscaledTime - _tintAt;
        _tintAt = Time.unscaledTime;
        cb.SetGlobalTexture(TintWasId, _tintA!);
        cb.SetGlobalVector(TintEaseId, new Vector4(since > 0.5f ? 1f : 1f - Mathf.Exp(-since / TintFollows), 0f, 0f, 0f));
        cb.Blit(Texture2D.whiteTexture, _tintB!, material, 43);
        cb.SetGlobalTexture(TintNowId, _tintB!);
    }

    // For the eyepieces: the tube's picture in, dest the same size, both in the main camera's screen uv.
    internal static bool Picture(CommandBuffer cb, RenderTargetIdentifier i2, RenderTargetIdentifier dest, int width, int height)
    {
        if (!Shown || !EyepieceLink.ClaimedNow)
            return false;
        cb.Blit(i2, dest);
        // (faded in as the device settles, and out as its own eyepiece swings up)
        Compose(cb, i2, dest, width, height, EyepieceLink.Shown * Warmup.Fade, true);
        if (Said(2, true))
            Plugin.Log?.LogInfo($"{_device.Long}: its picture goes into the eyepieces ({width}x{height}, field at {_field.x:F3},{_field.y:F3}, radius {_field.z:F3}).");
        return true;
    }

    // What the device writes, in the eyepieces once what is near has been put out of focus: it stays sharp over the gun.
    internal static void Writing(CommandBuffer cb, RenderTargetIdentifier dest, int width, int height)
    {
        if (_composedAt != Time.frameCount || _material == null || _on == null)
            return;
        cb.SetRenderTarget(dest);
        cb.SetViewport(new Rect(0f, 0f, width, height));
        if (_device.ClipOn)
            ThermalText.Label(cb, _material, width, height, new Vector2(_field.x, _field.y), _half.y, _device);
        else if (_device == ThermalDevice.FPano)
            ThermalText.Ring(cb, _material, Quad(), _on, width, height, _field, _half, _device, _strength);
        else if (_device.WritingSet?.Value != false)
            ThermalText.Display(cb, _material, _on, width, height, new Vector2(_field.x * width, _field.y * height), new Vector2(_half.x * width, _half.y * height), new Vector2(_field.x, _field.y), _device, _strength);
    }

    // ---- without the eyepieces: over the finished frame, at the end of the game's image effects ----
    internal static void Finish(GameEffects effects)
    {
        if (effects.Pointer != _nightEffects || EyepieceLink.ClaimedNow)
            return;
        // (the night vision turned down by the device's gain, also with no thermal picture over it)
        float gain = _device.HasGain && ThermalDevice.Down && !ThermalDevice.Unpowered && NightVision is { On: true } ? _device.Gain : 1f;
        Material? dim = gain < 0.999f ? Effects.Of("Justachae/TubesDown") : null;
        bool heat = Shown;
        if (!heat && dim == null)
            return;
        FeatureContext context = effects._featureContext;
        InjectionPoint point = effects._injectionPoint;
        RenderTextureDescriptor size = context.GetActiveTargetDescriptor(point);
        size.depthBufferBits = 0;
        size.msaaSamples = 1;
        CommandBuffer cb = effects._commandBuffer;
        RenderTargetIdentifier frame = effects.HasEnabledEffects ? context.GetCameraTarget(point) : context.GetCurrentActive(point);
        cb.GetTemporaryRT(UnderTempId, size, FilterMode.Bilinear);
        if (dim != null)
            cb.SetGlobalFloat(TubeGainId, gain);
        if (!heat)
        {
            cb.Blit(frame, UnderTempId);
            cb.Blit(UnderTempId, frame, dim, 0);
            cb.ReleaseTemporaryRT(UnderTempId);
            return;
        }
        cb.GetTemporaryRT(OverTempId, size, FilterMode.Bilinear);
        if (dim != null)
            cb.Blit(frame, UnderTempId, dim, 0);
        else
            cb.Blit(frame, UnderTempId);
        cb.Blit(UnderTempId, OverTempId);
        Compose(cb, UnderTempId, OverTempId, size.width, size.height, Warmup.Fade, false);
        Writing(cb, OverTempId, size.width, size.height);
        cb.Blit(OverTempId, frame);
        cb.ReleaseTemporaryRT(OverTempId);
        cb.ReleaseTemporaryRT(UnderTempId);
        if (Said(3, true))
            Plugin.Log?.LogInfo($"{_device.Long}: its picture goes over the screen ({size.width}x{size.height}).");
    }
}
