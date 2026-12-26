using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using EFTNewCamera;
using HarmonyLib;
using RenderStackStructure.Core;
using UnityEngine;
using UnityEngine.Rendering;
using static EFTNewCamera.NightVisionEyepieces;
using GameEffects = RenderStackStructure.Core.ImageEffects;

namespace UstAchae.Justachae.Eyepieces;

// The thermal picture in K-3PS-C's eyepieces, carried by this mod: K-3PS-C itself (3.0.0, as released) is not changed and
// knows nothing of it. Hooked into it as it runs:
//  - its eyepieces are laid out before the game records its image effects, when the thermal picture asks where they are
//    (Claim), and not a second time in its own turn (Clear, Prepare, in its Render);
//  - just before it gives the tubes' picture to its lenses (Into, in its Compose), that picture is turned down by the
//    device's gain, and the one with the thermal in it is given to its shader beside it: the shader has had the place for it
//    since the 4.1.x line (_Fused).
// Whatever of K-3PS-C is used is looked up first (Bind). A version that has it otherwise is left alone, and the thermal
// picture goes over the screen.
internal static class Addon
{
    private static readonly int FusedId = Shader.PropertyToID("_Fused"), TubeFusedId = Shader.PropertyToID("_TubeFused"), FusedRectId = Shader.PropertyToID("_FusedRect"), ShareId = Shader.PropertyToID("_FusedShare");
    private static readonly int TurnedDownId = Shader.PropertyToID("_JustachaeTubesDown"), HeatTempId = Shader.PropertyToID("_JustachaeHeatAlone");
    private static readonly int LessOtherId = Shader.PropertyToID("_Other"), GainId = Shader.PropertyToID("_TubeGain"), CompressId = Shader.PropertyToID("_TubeCompress");
    private const int LessPass = 21, MorePass = 22;     // (K-3PS-C's NvgDefocus.shader)
    private const float ClipOnTubeField = 40f;          // degrees: the field of the one tube a clip-on hangs before
    // Aiming with the other eye, how far over toward its own tube a clip-on's circle stands (the tangent of 6.7 degrees).
    private const float AimedOver = 0.117f;
    private const float FusedWide = 0.68f, FusedHigh = 0.52f;   // a goggle's thermal rectangle, of its tube's circle

    private static bool _off = true;
    private static ThermalDevice? _fusing;              // whose picture this frame's eyepieces take
    private static int _fusingFrame = -1, _preparedFrame = -1, _preparedWidth, _preparedHeight;
    private static Vector4 _fusedField, _fusedTubes;
    private static Material? _turnedDown;
    private static RenderTexture? _fused;               // the tubes' picture with the thermal in it
    private static bool _down;                          // TurnedDownId is held

    private static int _rightTube;                      // this frame's right eyepiece's first tube,
    private static Vector3 _leftEyeAt, _rightEyeAt;     // and where each eye is, from the camera

    // ---- hooked in, or not at all ----
    internal static bool Bind(out string why)
    {
        why = "";
        var harmony = new Harmony("com.ustachae.justachae.eyepieces");
        try
        {
            string? missing = Missing();
            if (missing != null)
            {
                why = missing;
                return false;
            }
            Type eyepieces = typeof(NightVisionEyepieces);
            MethodInfo Own(string name) => AccessTools.DeclaredMethod(eyepieces, name) ?? throw new MissingMethodException(eyepieces.FullName, name);
            harmony.Patch(Own(nameof(DrawLensMap)), prefix: new HarmonyMethod(typeof(Addon), nameof(NoteEye)));
            harmony.Patch(Own(nameof(Render)), transpiler: new HarmonyMethod(typeof(Addon), nameof(InRender)));
            harmony.Patch(Own(nameof(Compose)), prefix: new HarmonyMethod(typeof(Addon), nameof(BeforeCompose)), postfix: new HarmonyMethod(typeof(Addon), nameof(AfterCompose)), transpiler: new HarmonyMethod(typeof(Addon), nameof(InCompose)));
            EyepieceLink.Claimer = Claim;
            EyepieceLink.LetGo = LetGo;
            EyepieceLink.BareEye = TwoEyes.BareShift;
            _off = false;
            return true;
        }
        catch (Exception e)
        {
            harmony.UnpatchSelf();
            why = e.ToString();
            return false;
        }
    }

    // The first thing this file uses that the K-3PS-C loaded does not have as it was built against; null: all there.
    private static string? Missing()
    {
        Module own = typeof(Addon).Module;
        for (int token = 0x0A000001; ; token++)
        {
            try
            {
                own.ResolveMember(token);
            }
            catch (Exception e) when (e is MissingMemberException or TypeLoadException)
            {
                return e.Message;
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
            catch (ArgumentException)
            {
                // (one of a generic type: only in its own place can it be told)
            }
        }
    }

    // K-3PS-C's Render: what it does to lay the eyepieces out, done already this frame if the thermal picture asked for it.
    private static IEnumerable<CodeInstruction> InRender(IEnumerable<CodeInstruction> code)
    {
        MethodInfo clear = AccessTools.DeclaredMethod(typeof(NightVisionEyepieces), nameof(ClearBuffers)), prepare = AccessTools.DeclaredMethod(typeof(NightVisionEyepieces), nameof(PrepareEyes));
        int cleared = 0, prepared = 0;
        var changed = new List<CodeInstruction>();
        foreach (CodeInstruction one in code)
        {
            if (one.Calls(clear))
            {
                one.operand = AccessTools.DeclaredMethod(typeof(Addon), nameof(Clear));
                cleared++;
            }
            else if (one.Calls(prepare))
            {
                one.operand = AccessTools.DeclaredMethod(typeof(Addon), nameof(Prepare));
                prepared++;
            }
            changed.Add(one);
        }
        if (cleared != 2 || prepared != 1)
            throw new InvalidOperationException($"K-3PS-C's Render is not as it was ({cleared}, {prepared}).");
        return changed;
    }

    // K-3PS-C's Compose: SetGlobalTexture(_NightVision, picture) becomes SetGlobalTexture(_NightVision, Into(picture, ...)).
    private static IEnumerable<CodeInstruction> InCompose(IEnumerable<CodeInstruction> code)
    {
        FieldInfo night = AccessTools.DeclaredField(typeof(NightVisionEyepieces), nameof(NightVisionId));
        MethodInfo set = AccessTools.Method(typeof(CommandBuffer), nameof(CommandBuffer.SetGlobalTexture), new[] { typeof(int), typeof(RenderTargetIdentifier) });
        var changed = new List<CodeInstruction>(code);
        int found = 0;
        for (int i = 0; i + 2 < changed.Count; i++)
        {
            if (!changed[i].LoadsField(night) || !changed[i + 1].IsLdloc() || !changed[i + 2].Calls(set))
                continue;
            found++;
            changed.InsertRange(i + 2, new[]
            {
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldarg_1), new CodeInstruction(OpCodes.Ldarg_S, (byte)4),
                new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(Addon), nameof(Into))),
            });
            i += 6;
        }
        if (found != 1)
            throw new InvalidOperationException($"K-3PS-C's Compose is not as it was ({found}).");
        return changed;
    }

    // ---- the layout, once a frame ----
    private static readonly HashSet<(string, string)> Told = new();   // (said once for each device on each goggle)
    private static bool PreparedNow => _preparedFrame == Time.frameCount;

    private static void Clear()
    {
        if (!PreparedNow)
            ClearBuffers();
    }

    private static void Prepare(Camera camera)
    {
        if (PreparedNow && _preparedWidth == _outWidth && _preparedHeight == _outHeight)
            return;
        if (PreparedNow)
            ClearBuffers();   // (the frame is shown at another size than the last: once more)
        PrepareEyes(camera);
    }

    private static void NoteEye(int side, Vector3 shift)
    {
        if (side == 0)
            _leftEyeAt = shift;
        else
            _rightEyeAt = shift;
    }

    // Whether the eyepieces have this device this frame: then nothing of it goes over the screen. field: where on the screen
    // (uv) its picture's circle is, xy the middle, z the radius (of the height), w the aspect. shown: how much of the picture
    // is seen, 0 on the way down or up and with its eyepiece swung off the eye.
    private static bool Claim(ThermalDevice device, Camera camera, out Vector4 field, out float shown)
    {
        field = default;
        shown = 0f;
        if (_off && Time.unscaledTime >= _tryAgainAt)
            _off = false;
        if (_off || !NewCameraSwitch.Enabled || _broken || !FilterOff || !EFTNewCamera.Il2.Same(camera, NewCameraSwitch.GameCamera))
            return false;
        // (From here on the game's night vision is off the frame, and so is what would lie over it.)
        if (!_direct || _placedFrame != Time.frameCount || _body == null)
            return true;
        if (device.ClipOn ? EyepieceLink.Fitted == null : _device.Node != device.Link || !_device.Fusion)
            return true;
        try
        {
            if (!PreparedNow)
            {
                ClearBuffers();
                _filled = true;
                _drawnWidth = camera.pixelWidth;
                _drawnHeight = camera.pixelHeight;
                PrepareEyes(camera);
                _preparedFrame = Time.frameCount;
                _preparedWidth = _outWidth;
                _preparedHeight = _outHeight;
            }
            Vector3 right = SeenTurn(camera) * Vector3.right;
            _rightTube = Vector3.Dot(RestPlace(CentreLensA), right) <= Vector3.Dot(RestPlace(CentreLensB), right) ? CentreLensB : CentreLensA;
            int tube = device.ClipOn ? ClipOnTube(EyepieceLink.Fitted!) : FusedTube();
            if (tube < 0 || !FusedField(camera, device, tube, device.ClipOn))
                return true;
            _fusing = device;
            _fusingFrame = Time.frameCount;
            field = _fusedField;
            shown = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.85f, 1f, _split)) * (1f - PodGone(tube));
            // (The bare eye aiming and leading, nothing of the eyepieces is seen: nor is the thermal picture worked out.)
            if (_blend.PictureShare <= 0.004f)
                shown = 0f;
            if (Told.Add((device.Link, _device.Node)))
                Plugin.Log?.LogInfo($"Eyepieces: {device.Link} on {_device.Node}: tube {tube}, tubes {_fusedTubes}, its field {_fusedField}.");
            return true;
        }
        catch (Exception e)
        {
            _preparedFrame = -1;   // (K-3PS-C lays them out itself, as without us)
            Off(e);
            return false;
        }
    }

    // Let go of for a moment and tried again (the eyepieces as they are laid out anew); for good only if it goes on failing.
    private const float TryAgainSeconds = 0.25f, FailuresWithin = 60f;
    private const int MostFailures = 5;
    private static float _failedAt = float.NegativeInfinity, _tryAgainAt = float.PositiveInfinity;
    private static int _failures;

    private static void Off(Exception e)
    {
        _off = true;
        float now = Time.unscaledTime;
        _failures = now - _failedAt > FailuresWithin ? 1 : _failures + 1;
        _failedAt = now;
        _tryAgainAt = _failures < MostFailures ? now + TryAgainSeconds : float.PositiveInfinity;
        LetGo();
        Plugin.Log?.LogError($"K-3PS-C's eyepieces: the thermal picture could not be put into them, and goes over the screen {(_failures < MostFailures ? "for a moment" : "from now on")}: {e}");
    }

    private static void LetGo()
    {
        if (_fused == null)
            return;
        _fused.Release();
        UnityEngine.Object.Destroy(_fused);
        _fused = null;
    }

    // The tube the clip-on hangs before: the one nearest it across the goggle.
    private static int ClipOnTube(Transform model)
    {
        float across = _body!.InverseTransformPoint(model.position).x, nearest = float.MaxValue;
        int tube = -1, tubes = Mathf.Min(_device.Tubes.Length, Mathf.Min(_lensNodes.Length, 4));
        for (int i = 0; i < tubes; i++)
        {
            float off = Mathf.Abs(_device.Tubes[i].Centre.x - across);
            if (off >= nearest - 1e-5f)
                continue;
            nearest = off;
            tube = i;
        }
        for (int i = 0; i < 4; i++)
            _fusedTubes[i] = i < tubes && Mathf.Abs(_device.Tubes[i].Centre.x - across) <= nearest + 0.001f ? 1f : 0f;
        return tube;
    }

    // A goggle's own thermal goes into its right eyepiece, or the tube it names.
    private static int FusedTube()
    {
        for (int i = 0; i < 4; i++)
            _fusedTubes[i] = _device.FusionTubes != null
                ? (Array.IndexOf(_device.FusionTubes, i) >= 0 ? 1f : 0f)
                : i < _lensNodes.Length && (i < CentreLensB) == (_rightTube < CentreLensB) ? 1f : 0f;
        return _device.FusionTubes is { Length: > 0 } named ? named[0] : _rightTube;
    }

    // Where the picture's circle is this frame, in the main camera's uv.
    // What of a tube's picture its eye sees is where the eyepiece's glass and the tube's own field (its cone about its axis)
    // both are: far from the eye the glass is the narrower, near to it the field. A goggle's circle is the smaller of the
    // two, about the field's middle as far as that keeps it within the glass; a clip-on's is its field's share of what is
    // seen. With the two eyepieces one round picture both go to its middle. It is given as where in the picture that is: the
    // picture is shown moved by _fieldApart of the way from the axis to the glass's middle.
    private static bool FusedField(Camera camera, ThermalDevice device, int tube, bool clip)
    {
        Matrix4x4 toView = SeenView(camera), projection = SeenProjection(camera);
        float aspect = projection.m11 / projection.m00;
        // (from the camera's place, in uv of the screen's height: x stretched by the aspect)
        bool Seen(Vector3 to, out Vector2 uv)
        {
            Vector3 view = toView.MultiplyVector(to);
            Vector4 clipped = projection * new Vector4(view.x, view.y, view.z, 0f);
            uv = clipped.w > 1e-6f ? new Vector2((clipped.x / clipped.w * 0.5f + 0.5f) * aspect, clipped.y / clipped.w * 0.5f + 0.5f) : Vector2.zero;
            return clipped.w > 1e-6f;
        }
        bool left = (tube < CentreLensB) != (_rightTube < CentreLensB);
        if (_device.Monocular)
            left = !_goggleEyeRight;
        Vector3 eye = left ? _leftEyeAt : _rightEyeAt, glass = Glass(tube);
        Matrix4x4 place = _lensPlaces[tube];
        float rim = _lensFloors[tube].w * Scale;
        Vector3 lensRight = ((Vector3)place.GetColumn(0)).normalized * rim, lensUp = ((Vector3)place.GetColumn(1)).normalized * rim;
        if (!Seen(-RestForward(tube), out Vector2 cone) || !Seen(glass - eye, out Vector2 middle) || !Seen(glass + lensRight - eye, out Vector2 across) || !Seen(glass + lensUp - eye, out Vector2 up))
            return false;
        // The rim at a slant is an ellipse: the circle of the same area.
        Vector2 u = across - middle, v = up - middle;
        float glassRadius = Mathf.Sqrt(Mathf.Abs(u.x * v.y - u.y * v.x));
        float Radius(float degrees) => 0.5f * Mathf.Tan(degrees * 0.5f * Mathf.Deg2Rad) * projection.m11;
        float tubeField = clip ? Mathf.Clamp(_device.FieldDegrees, 1f, ClipOnTubeField) : _device.FieldDegrees;
        float field = Radius(tubeField), off = (cone - middle).magnitude;
        // The largest circles within what is seen of the field: in this eyepiece's own glass, and about the axis within both.
        float own = Mathf.Clamp(0.5f * (glassRadius + field - off), 0f, Mathf.Min(glassRadius, field));
        float both = off < glassRadius ? Mathf.Min(field, Mathf.Sqrt(glassRadius * glassRadius - off * off)) : 0f;
        float together = (both - own) / Mathf.Max(own, 1e-4f) / 0.3f + 0.5f, apart = 1f - _fieldApart;
        Vector2 centre;
        float radius;
        if (clip)
        {
            float most = Radius(device.FieldDegrees), share = Mathf.Clamp01(device.FieldDegrees / tubeField);
            Vector2 toAxis = off > 1e-5f ? (cone - middle) / off : Vector2.zero;
            Vector2 ownMiddle = middle + toAxis * (0.5f * (Mathf.Max(-glassRadius, off - field) + Mathf.Min(glassRadius, off + field)));
            float atAxis = _device.Monocular ? 0f : Mathf.SmoothStep(0f, 1f, together) * apart;
            radius = Mathf.Min(most, share * Mathf.Lerp(own, both, atAxis));
            centre = Vector2.Lerp(ownMiddle, cone, atAxis) - (middle - cone) * _fieldApart;
            // Aiming: about the axis with the aiming eye the clip-on's own; with the other, a set way over toward its own tube.
            float aimed = _device.Monocular ? 0f : CameraPosition.ViewAimed * apart * (1f - Mathf.Max(_sideGone[0], _sideGone[1]))
                * (1f - Mathf.Max(PodGone(CentreLensA), PodGone(Mathf.Min(CentreLensB, _lensNodes.Length - 1))));
            if (aimed > 0f)
            {
                float side = left ? -1f : 1f, otherEye = 0.5f * (1f - side * CameraPosition.AimSide);
                centre = Vector2.Lerp(centre, new Vector2(cone.x + side * otherEye * AimedOver * 0.5f * projection.m11, cone.y), aimed);
                radius = Mathf.Lerp(radius, Mathf.Min(most, share * Mathf.Min(glassRadius, field)), aimed);
            }
        }
        else
        {
            radius = Mathf.Min(glassRadius, field);
            centre = middle + Vector2.ClampMagnitude(Vector2.Lerp(cone, middle, _fieldApart) - middle, Mathf.Max(glassRadius - radius, 0f));
            if (_device.FusionTubes != null)
            {
                float one = Mathf.Max(together, (both / Mathf.Max(field, 1e-4f) - 0.8f) / 0.15f);
                centre = Vector2.Lerp(centre, cone, Mathf.SmoothStep(0f, 1f, one) * apart);
            }
            centre -= (middle - cone) * _fieldApart;
        }
        _fusedField = new Vector4(centre.x / aspect, centre.y, radius, aspect);
        return radius > 1e-3f;
    }

    // ---- the picture ----
    private static void BeforeCompose()
    {
        _down = false;
        Material? composite = _binocular;
        if (composite == null)
            return;
        composite.SetTexture(FusedId, Texture2D.blackTexture);
        composite.SetVector(TubeFusedId, Vector4.zero);
        composite.SetVector(FusedRectId, Vector4.zero);
    }

    private static void AfterCompose(GameEffects effects)
    {
        if (_down)
            effects._commandBuffer.ReleaseTemporaryRT(TurnedDownId);
        _down = false;
    }

    // The tubes' picture as K-3PS-C is about to give it to its lenses; what is returned is given in its place.
    private static RenderTargetIdentifier Into(RenderTargetIdentifier picture, GameEffects effects, FeatureContext context, RenderTextureDescriptor size)
    {
        if (_off)
            return picture;
        try
        {
            CommandBuffer buffer = effects._commandBuffer;
            picture = TurnDown(buffer, picture, size);
            Fuse(buffer, picture, size, context.Camera);
        }
        catch (Exception e)
        {
            BeforeComposeKeepingDown();
            Off(e);
        }
        return picture;
    }

    private static void BeforeComposeKeepingDown()
    {
        bool down = _down;
        BeforeCompose();
        _down = down;
    }

    // Turned down by the device's own gain.
    private static RenderTargetIdentifier TurnDown(CommandBuffer buffer, RenderTargetIdentifier picture, RenderTextureDescriptor size)
    {
        float gain = ThermalDevice.Worn is { HasGain: true } worn && worn.Link == _device.Node ? EyepieceLink.Gain : 1f;
        if (gain >= 0.999f || _tube == null)
            return picture;
        _turnedDown ??= new Material(_tube) { name = "Justachae tubes turned down", hideFlags = HideFlags.DontSave };
        _turnedDown.SetFloat(GainId, gain);
        _turnedDown.SetFloat(CompressId, 0f);
        RenderTargetIdentifier down = new RenderTargetIdentifier(TurnedDownId);
        buffer.GetTemporaryRT(TurnedDownId, size, FilterMode.Bilinear);
        _down = true;
        buffer.Blit(picture, down, _turnedDown, 0);
        return down;
    }

    // The thermal over the tubes' picture, for the tubes it goes into; the others keep the tubes' own.
    private static void Fuse(CommandBuffer buffer, RenderTargetIdentifier picture, RenderTextureDescriptor size, Camera camera)
    {
        if (_fusing == null || _fusingFrame != Time.frameCount)
            return;
        if (_fused == null || _fused.width != size.width || _fused.height != size.height || _fused.graphicsFormat != size.graphicsFormat)
        {
            LetGo();
            _fused = new RenderTexture(size) { name = "Justachae tubes with the thermal", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            _fused.Create();
        }
        RenderTargetIdentifier fused = new RenderTargetIdentifier(_fused);
        if (!ThermalView.Picture(buffer, picture, fused, size.width, size.height))
            return;
        HeatNear(buffer, picture, fused, size, camera);
        ThermalView.Writing(buffer, fused, size.width, size.height);
        Material composite = _binocular!;
        Vector4 field = _fusedField;
        composite.SetTexture(FusedId, _fused);
        composite.SetVector(TubeFusedId, _fusedTubes);
        composite.SetVector(FusedRectId, _fusing.ClipOn ? new Vector4(field.x, field.y, 1.06f * field.z / field.w, 1.06f * field.z)
            : new Vector4(field.x, field.y, FusedWide * field.z / field.w, FusedHigh * field.z));
        // Shown in whatever lens is looked through while the eyepieces are one round field; apart, in its own tubes alone.
        composite.SetFloat(ShareId, 1f - _fieldApart);
    }

    // The heat as its own lens gives it (K-3PS-C's setting for it): the tubes' picture under it has been through theirs, so only
    // what the heat added (or took) is blurred, and nothing twice.
    private static void HeatNear(CommandBuffer buffer, RenderTargetIdentifier tube, RenderTargetIdentifier fused, RenderTextureDescriptor size, Camera camera)
    {
        if (!ThermalNearOn || _defocus == null)
            return;
        RenderTargetIdentifier heat = new RenderTargetIdentifier(HeatTempId);
        RenderTextureDescriptor signed = size;
        signed.colorFormat = RenderTextureFormat.ARGBHalf;
        buffer.GetTemporaryRT(HeatTempId, signed, FilterMode.Bilinear);
        buffer.SetGlobalTexture(LessOtherId, tube);
        buffer.Blit(fused, heat, _defocus, LessPass);
        bool own = NearBlurOn;
        if (_gatheredNearFrame == Time.frameCount)
            _gatheredNearFrame--;   // (the tubes' blur has gathered this frame's nearness: gone on from)
        try
        {
            NearBlurOn = true;
            if (NearBlurred(buffer, heat, signed, camera, out RenderTargetIdentifier blurred, out Pic cover))
            {
                buffer.SetGlobalTexture(LessOtherId, tube);
                buffer.Blit(blurred, fused, _defocus, MorePass);
                NearDone(buffer, cover);
            }
        }
        finally
        {
            NearBlurOn = own;
        }
        buffer.ReleaseTemporaryRT(HeatTempId);
    }
}
