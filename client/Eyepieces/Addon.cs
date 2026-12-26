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
//    since the 4.1.x line (_Fused). (Fusing.cs)
// Whatever of K-3PS-C is used is looked up first (Bind). A version that has it otherwise is left alone, and the thermal
// picture goes over the screen.
internal static partial class Addon
{
    private const string Whose = "K-3PS-C";
    private static readonly int GainId = Shader.PropertyToID("_TubeGain"), CompressId = Shader.PropertyToID("_TubeCompress");
    private static Material? _turnedDown;
    private static int _preparedWidth, _preparedHeight;
    private static int Lenses => _lensNodes.Length;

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
            EyepieceLink.Add(Claim, LetGo, static () => NewCameraSwitch.Enabled && !_broken);
            EyepieceLink.BareEye = TwoEyes.BareShift;
            EyepieceLink.NotOfBody = InTheAir;
            EyepieceLink.LensMade = NoWindow;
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

    // Its light in the air before a goggle's eyepieces hangs on the goggles, and is no part of anyone. Its sheets are two metres
    // wide until its own shader sets them by the lens: drawn with ours they stood as a box over an enemy whose night vision was on
    // (the user's picture, 2026-12-26).
    private static bool InTheAir(Renderer r)
    {
        Material? material = r.sharedMaterial;
        if (material == null || material.shader == null || material.shader.name != "Justachae/NVG/AirLight")
            return false;
        Il2.Once("Body heat: the light in the air before someone's eyepieces left out of the heat.");
        return true;
    }

    // It takes a see-through material named glass for a red dot's window, and leaves it out of the gun it draws from the bare eye;
    // a clip-on's are lenses with a picture of their own.
    private static void NoWindow(Material lens)
    {
        string name = lens.name;
        if (name.Contains("glass", StringComparison.OrdinalIgnoreCase))
            lens.name = name.Replace("glass", "lens", StringComparison.OrdinalIgnoreCase);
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
}
