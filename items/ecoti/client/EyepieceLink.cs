using System;
using System.Reflection;
using UnityEngine;

namespace EcotiFusion;

// K-3PS-C's eyepieces (EyepieceFusion, its clip-on interface from 1.9.1), found by name so neither mod needs the other.
// The ECOTI is registered once as a clip-on ("ecoti", 30 degrees, our handler) and its model as it hangs on the goggle
// handed over whenever that changes (FitClipOn). On a frame the eyepieces claim for it (ClaimedClipOn "ecoti") they call
// the handler with the tube's picture, show what it lays into dest in the tube the ECOTI sits before, and give its
// circle as FieldInMainUv (xy centre, z radius in uv of the height, w aspect). No rectangle, no gain. With an older
// K-3PS-C (no RegisterClipOn) or none, the picture goes over the screen. Read once a frame through getters bound at
// load, so nothing allocates.
internal static class EyepieceLink
{
    private const string TypeName = "EFTNewCamera.Interop.EyepieceFusion";
    private const string AssemblyName = "JustachaeThirdPersonCamera";
    internal const string ClipOn = "ecoti";
    internal const float FieldDegrees = 30f;
    private static Func<int>? _claimedFrame;
    internal static bool Bound => _claimedFrame != null;   // (K-3PS-C's eyepieces there to claim the device)
    private static Func<string?>? _claimedClipOn;
    private static Func<Vector4>? _field;
    private static Func<float>? _deployed;
    // the tubes' own gain (K-3PS-C 1.9.30: a 1x1 texture, red 1 at full gain, less as the tubes turn themselves
    // down; optional: none before 1.9.30, taken as full gain)
    private static Func<Texture>? _tubeGain;
    internal static Texture? TubeGain => _tubeGain?.Invoke();
    private static MethodInfo? _fitClipOn;
    private static readonly object?[] _fitArgs = new object?[2];
    private static Transform? _fitted;
    private static bool _fittedSent;
    private static int _ours = -10;   // the last frame the eyepieces showed our clip-on
    private static bool _loggedClaim;

    // (the F-PANO's rectangle and gain have no part here: dest is the tube's whole picture, the tubes untouched)
    internal static bool TakesGain => false;
    internal static void SetGain(float gain) { }
    // the circle's share of the eyepieces' field: theirs is our circle already
    internal static float CircleShare => 1f;

    // the display's writing drawn by us after K-3PS-C has put the heat out of focus near (2.0.61; without it, with the picture)
    internal static bool WritesAfter { get; private set; }
    private static void BindWriting(Type type)
    {
        MethodInfo? overlay = type.GetMethod("RegisterOverlay", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(Action<RenderTexture>) }, null);
        if (overlay == null)
            return;
        overlay.Invoke(null, new object[] { ClipOn, new Action<RenderTexture>(EnvgFusion.WriteOver) });
        WritesAfter = true;
    }

    internal static void Bind()
    {
        try
        {
            Type? type = null;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                if (assembly.GetName().Name == AssemblyName)
                {
                    type = assembly.GetType(TypeName, false);
                    break;
                }
            if (type == null)
            {
                EnvgFusionPlugin.Log?.LogInfo("ECOTI: no K-3PS-C eyepieces (EyepieceFusion), the picture goes over the screen");
                return;
            }
            MethodInfo? register = type.GetMethod("RegisterClipOn", BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(string), typeof(float), typeof(Func<RenderTexture, RenderTexture, bool>) }, null);
            _fitClipOn = type.GetMethod("FitClipOn", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(Transform) }, null);
            if (register == null || _fitClipOn == null)
            {
                _fitClipOn = null;
                EnvgFusionPlugin.Log?.LogInfo("ECOTI: K-3PS-C has no clip-on interface (before 1.9.1): the picture goes over the screen");
                return;
            }
            _claimedFrame = Getter<int>(type, "ClaimedFrame");
            _claimedClipOn = Getter<string?>(type, "ClaimedClipOn");
            _field = Getter<Vector4>(type, "FieldInMainUv");
            _deployed = Getter<float>(type, "Deployed");
            _tubeGain = Getter<Texture>(type, "TubeGain");
            if (_claimedFrame == null || _claimedClipOn == null || _field == null || _deployed == null)
            {
                _claimedFrame = null;
                _fitClipOn = null;
                EnvgFusionPlugin.Log?.LogWarning("ECOTI: K-3PS-C's EyepieceFusion is missing a member: the picture goes over the screen");
                return;
            }
            BindWriting(type);
            register.Invoke(null, new object[] { ClipOn, FieldDegrees, new Func<RenderTexture, RenderTexture, bool>(EnvgFusion.FuseInto) });
            EnvgFusionPlugin.Log?.LogInfo("ECOTI: registered with K-3PS-C's eyepieces as the clip-on '" + ClipOn + "' (" + FieldDegrees + " degrees): the picture goes into the tube it sits before");
        }
        catch (Exception e)
        {
            _claimedFrame = null;
            _fitClipOn = null;
            EnvgFusionPlugin.Log?.LogWarning("ECOTI: binding K-3PS-C's EyepieceFusion failed, the picture goes over the screen: " + e.Message);
        }
    }

    // the ECOTI's model as it hangs on the worn goggle (null: none), handed over when it changes
    internal static void Fit(Transform? fitted)
    {
        if (_fitClipOn == null || (_fittedSent && fitted == _fitted))
            return;
        _fitted = fitted;
        _fittedSent = true;
        _fitArgs[0] = ClipOn;
        _fitArgs[1] = fitted;
        try { _fitClipOn.Invoke(null, _fitArgs); } catch (Exception) { _fitClipOn = null; }
        EnvgFusionPlugin.Log?.LogInfo("ECOTI: the eyepieces told the clip-on is " + (fitted != null ? fitted.name + " under " + (fitted.parent != null ? fitted.parent.name : "-") : "off"));
    }

    private static Func<T>? Getter<T>(Type type, string name)
    {
        MethodInfo? get = type.GetProperty(name, BindingFlags.Public | BindingFlags.Static)?.GetGetMethod();
        return get != null && get.ReturnType == typeof(T) ? (Func<T>)Delegate.CreateDelegate(typeof(Func<T>), get) : null;
    }

    // the last frame the eyepieces showed our clip-on
    private static int Claimed
    {
        get
        {
            if (_claimedFrame != null && _claimedClipOn != null && _claimedFrame() == Time.frameCount && _claimedClipOn() == ClipOn)
                _ours = Time.frameCount;
            return _ours;
        }
    }

    internal static bool ClaimedNow
    {
        get
        {
            bool now = Claimed == Time.frameCount;
            if (now && !_loggedClaim)
            {
                _loggedClaim = true;
                EnvgFusionPlugin.Log?.LogInfo("ECOTI: K-3PS-C's eyepieces claimed the clip-on, nothing drawn over the screen while they show it");
            }
            return now;
        }
    }

    internal static bool ClaimedRecently => Time.frameCount - Claimed <= 1;
    internal static Vector4 FieldInMainUv => _field != null ? _field() : new Vector4(0.5f, 0.5f, 0.5f, 16f / 9f);
    internal static float Deployed => _deployed != null ? _deployed() : 1f;
    internal static bool DrawIr(Mesh mesh, Matrix4x4 matrix, Material material, MaterialPropertyBlock block) => false;
}
