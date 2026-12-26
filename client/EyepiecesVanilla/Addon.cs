using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using KNvgsVanilla;
using RenderStackStructure.Core;
using UnityEngine;
using UnityEngine.Rendering;
using static KNvgsVanilla.VanillaGoggles;

namespace UstAchae.Justachae.Eyepieces;

// The thermal picture in the eyepieces of K-3PS-C's NVGs for Vanilla, carried by this mod: that one (1.0.1, as released) is not
// changed and knows nothing of it. Hooked into it as it runs:
//  - the ENVG-B and the F-PANO, whose eyepieces it has the measures of but leaves to the game, are taken up (Ours, after its KnownOn);
//  - its goggles are placed before the game records its image effects, when the thermal picture asks where they are (Claim),
//    and not a second time in its own turn (Adjust, Placed, in its ImageEffectsPostfix);
//  - just before it gives the tubes' picture to its lenses (Into, in its Compose), as with K-3PS-C (../Eyepieces/Fusing.cs).
// A version that has any of it otherwise is left alone: the goggles are the game's own, the thermal picture over the screen.
internal static partial class Addon
{
    private const string Whose = "K-3PS-C's NVGs for Vanilla";
    private const int LookAgainFrames = 15;     // whether the ENVG-B's eyecups were put on or taken off
    private static readonly int GainId = Shader.PropertyToID("_JustachaeTubeGain");

    // What K-3PS-C has and this one does not: no eyepiece swings away on its own, no goggle is seen from outside, and the
    // view does not go over to the eye that aims.
    private const int Lenses = 4;
    private const bool _goggleEyeRight = true;
    private static readonly float[] _sideGone = new float[2];
    private static float _fieldApart;
    private static float PodGone(int tube) => 0f;
    private static Vector3 RestForward(int tube) => Forward(tube);
    private static Matrix4x4 SeenView(Camera camera) => ViewFrame;     // (its places are in the view's own frame)
    private static Matrix4x4 SeenProjection(Camera camera) => camera.nonJitteredProjectionMatrix;
    private static class CameraPosition
    {
        internal const float ViewAimed = 0f, AimSide = 1f;
    }

    // ---- hooked in, or not at all ----
    internal static bool Bind(out string why)
    {
        why = "";
        var harmony = new Harmony("com.ustachae.justachae.eyepieces.vanilla");
        try
        {
            string? missing = Missing();
            if (missing != null)
            {
                why = missing;
                return false;
            }
            MethodInfo Own(string name) => AccessTools.DeclaredMethod(typeof(VanillaGoggles), name) ?? throw new MissingMethodException(typeof(VanillaGoggles).FullName, name);
            harmony.Patch(Own(nameof(DrawLensMap)), prefix: new HarmonyMethod(typeof(Addon), nameof(NoteEye)));
            harmony.Patch(Own(nameof(ImageEffectsPostfix)), transpiler: new HarmonyMethod(typeof(Addon), nameof(InPostfix)));
            harmony.Patch(Own(nameof(Compose)), prefix: new HarmonyMethod(typeof(Addon), nameof(BeforeCompose)), postfix: new HarmonyMethod(typeof(Addon), nameof(AfterCompose)), transpiler: new HarmonyMethod(typeof(Addon), nameof(InCompose)));
            harmony.Patch(Own(nameof(KnownOn)), postfix: new HarmonyMethod(typeof(Addon), nameof(Ours)));
            harmony.Patch(Own(nameof(LateUpdate)), prefix: new HarmonyMethod(typeof(Addon), nameof(LookAtCups)));
            EyepieceLink.Add(Claim, LetGo, static () => On);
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

    // Its ImageEffectsPostfix: the goggles placed already this frame, if the thermal picture asked for it.
    private static IEnumerable<CodeInstruction> InPostfix(IEnumerable<CodeInstruction> code)
    {
        MethodInfo adjust = AccessTools.DeclaredMethod(typeof(VanillaGoggles), nameof(AdjustMount)), place = AccessTools.DeclaredMethod(typeof(VanillaGoggles), nameof(PlaceGoggles));
        int adjusted = 0, placed = 0;
        var changed = new List<CodeInstruction>();
        foreach (CodeInstruction one in code)
        {
            if (one.Calls(adjust))
            {
                one.operand = AccessTools.DeclaredMethod(typeof(Addon), nameof(Adjust));
                adjusted++;
            }
            else if (one.Calls(place))
            {
                one.operand = AccessTools.DeclaredMethod(typeof(Addon), nameof(Placed));
                placed++;
            }
            changed.Add(one);
        }
        if (adjusted != 1 || placed != 1)
            throw new InvalidOperationException($"Its ImageEffectsPostfix is not as it was ({adjusted}, {placed}).");
        return changed;
    }

    // Its Compose: SetGlobalTexture(_NightVision, picture) becomes SetGlobalTexture(_NightVision, Laid(picture, ...)).
    private static IEnumerable<CodeInstruction> InCompose(IEnumerable<CodeInstruction> code)
    {
        FieldInfo night = AccessTools.DeclaredField(typeof(VanillaGoggles), nameof(NightVisionId));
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
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(Addon), nameof(Laid))),
            });
            i += 5;
        }
        if (found != 1)
            throw new InvalidOperationException($"Its Compose is not as it was ({found}).");
        return changed;
    }

    private static RenderTargetIdentifier Laid(RenderTargetIdentifier picture, RenderStackStructure.Core.ImageEffects effects, FeatureContext context)
    {
        RenderTextureDescriptor size = context.GetActiveTargetDescriptor(effects._injectionPoint);
        size.depthBufferBits = 0;
        size.msaaSamples = 1;
        return Into(picture, effects, context, size);
    }

    // ---- the goggles it leaves out ----
    private static void Ours(Component device, ref Device kind, ref Transform? __result)
    {
        if (__result != null)
            return;
        foreach (Transform node in device.GetComponentsInChildren<Transform>(true))
        {
            string name = node.name;
            foreach (Device known in Devices)
            {
                // (the ENVG-B has two entries, its eyecups on and off)
                if (!known.Fusion || name != known.Node || !node.gameObject.activeInHierarchy || known.CupNode.Length > 0 && HasCups(node, known) == known.CupOff)
                    continue;
                kind = known;
                __result = FrameOf(node, known, device.transform);
                return;
            }
        }
    }

    // Its eyecups put on or taken off: found anew, by the other entry (it looks again when the item is not the one it was found for).
    private static void LookAtCups()
    {
        if (_attachedFor == IntPtr.Zero || Time.frameCount % LookAgainFrames != 0 || !CupsChanged())
            return;
        _attachedFor = IntPtr.Zero;
        Plugin.Log?.LogInfo($"Eyepieces: {_device.Node}'s eyecups {(_device.CupOff ? "put on" : "taken off")}.");
    }

    // ---- the layout, once a frame ----
    private static readonly HashSet<(string, string)> Told = new();   // (said once for each device on each goggle)
    private static bool _placedNow;
    private static int _laidFrame = -1;
    private static bool PreparedNow => _preparedFrame == Time.frameCount;

    private static void Adjust()
    {
        if (!PreparedNow)
            AdjustMount();
    }

    private static bool Placed(Camera camera) => PreparedNow ? _placedNow : PlaceGoggles(camera);

    // (As K-3PS-C's: ../Eyepieces/Addon.cs.)
    private static bool Claim(ThermalDevice device, Camera camera, out Vector4 field, out float shown)
    {
        field = default;
        shown = 0f;
        if (_off && Time.unscaledTime >= _tryAgainAt)
            _off = false;
        if (_off || !On || !FilterOff || !KNvgsVanilla.Il2.Same(camera, GameCamera))
            return false;
        // (From here on the game's night vision is off the frame, and so is what would lie over it.)
        if (_body == null || !_ready || (device.ClipOn ? EyepieceLink.Fitted == null : _device.Node != device.Link || !_device.Fusion))
            return true;
        try
        {
            if (!PreparedNow)
            {
                AdjustMount();
                _placedNow = PlaceGoggles(camera);
                _preparedFrame = Time.frameCount;
            }
            // (The size the frame is shown at is known from its own first turn on.)
            if (!_placedNow || _outWidth <= 1 || !Active)
                return true;
            if (_laidFrame != _preparedFrame)
            {
                _laidFrame = _preparedFrame;
                PrepareEyes(camera);   // (nothing, while nothing of it moves)
                MeasureApart();
            }
            int tube = device.ClipOn ? ClipOnTube(EyepieceLink.Fitted!) : FusedTube();
            if (tube < 0 || !FusedField(camera, device, tube, device.ClipOn))
                return true;
            _fusing = device;
            _fusingFrame = Time.frameCount;
            field = _fusedField;
            shown = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.85f, 1f, _split));
            if (Told.Add((device.Link, _device.Node)))
                Plugin.Log?.LogInfo($"Eyepieces: {device.Link} on {_device.Node}: tube {tube}, tubes {_fusedTubes}, its field {_fusedField}, apart {_fieldApart:0.00}.");
            return true;
        }
        catch (Exception e)
        {
            _preparedFrame = -1;   // (it places them itself, as without us)
            Off(e);
            return false;
        }
    }

    // Which eyepiece is the right one, and how far the two stand apart on the screen instead of as one round field: as its own
    // PrepareEyes has it.
    private static void MeasureApart()
    {
        bool first = Place(CentreLensA).x <= Place(CentreLensB).x;
        int left = first ? CentreLensA : CentreLensB;
        _rightTube = first ? CentreLensB : CentreLensA;
        Vector3 toLeft = Glass(left) - _leftEyeAt, toRight = Glass(_rightTube) - _rightEyeAt;
        float scale = Scale;
        float together = Mathf.Atan2(_lensFloors[left].w * scale, Mathf.Max(toLeft.magnitude, 1e-4f)) + Mathf.Atan2(_lensFloors[_rightTube].w * scale, Mathf.Max(toRight.magnitude, 1e-4f));
        _fieldApart = together <= 1e-4f ? 0f : Mathf.SmoothStep(0f, 1f, (Vector3.Angle(toLeft, toRight) * Mathf.Deg2Rad / together - 0.8f) / 0.2f)
            * (1f - Mathf.SmoothStep(0f, 1f, (together * Mathf.Rad2Deg - ApartWidest) / ApartWidestFade));
    }

    // Turned down by the device's own gain.
    private static RenderTargetIdentifier TurnDown(CommandBuffer buffer, RenderTargetIdentifier picture, RenderTextureDescriptor size)
    {
        float gain = ThermalDevice.Worn is { HasGain: true } worn && worn.Link == _device.Node ? EyepieceLink.Gain : 1f;
        if (gain >= 0.999f || Effects.Of("Justachae/TubesDown") is not { } material)
            return picture;
        RenderTargetIdentifier down = new RenderTargetIdentifier(TurnedDownId);
        buffer.GetTemporaryRT(TurnedDownId, size, FilterMode.Bilinear);
        _down = true;
        buffer.SetGlobalFloat(GainId, gain);
        buffer.Blit(picture, down, material, 0);
        return down;
    }
}
