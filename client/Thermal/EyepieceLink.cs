using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace UstAchae.Justachae;

// K-3PS-C's eyepieces (its EFTNewCamera.Interop.EyepieceFusion, version 2: SPT 5.0.0), found by name so that neither mod
// needs the other. Each device is registered once with what draws its picture; on a frame the eyepieces show the device
// (Claim, asked before the thermal picture is worked out) they call it with the tubes' picture, and lay what it makes into
// the right tube; nothing is drawn over the screen then. Without K-3PS-C, or with it switched off: over the screen.
internal static class EyepieceLink
{
    private const string TypeName = "EFTNewCamera.Interop.EyepieceFusion", AssemblyName = "JustachaeThirdPersonCamera";

    private delegate bool ClaimCall(string device, Camera camera, out Vector4 field, out float shown);
    private static ClaimCall? _claim;
    private static Action<string, float>? _setGain;
    private static Action<string, Transform?>? _fit;
    private static Transform? _fitted;
    private static ThermalDevice? _gainOf;
    private static float _gain = -1f;
    private static int _claimedAt = -10, _askedAt = -1;

    internal static bool Bound => _claim != null;
    internal static bool ClaimedNow => _claimedAt == Time.frameCount;
    internal static bool ClaimedRecently => Time.frameCount - _claimedAt <= 1;

    // where the device's field is on the screen (xy its middle, z its radius in uv of the height, w the aspect), and how
    // far it is before the eye (1 all the way down, its own eyepiece not swung away)
    internal static Vector4 Field { get; private set; }
    internal static float Shown { get; private set; } = 1f;

    internal static void Bind()
    {
        Type? type = null;
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            if (assembly.GetName().Name == AssemblyName)
                type = assembly.GetType(TypeName, false);
        if (type == null)
        {
            Plugin.Log?.LogInfo("No eyepieces of K-3PS-C's that take a thermal picture: it goes over the screen.");
            return;
        }
        try
        {
            if (type.GetField("Version")?.GetValue(null) is not 2)
            {
                Plugin.Log?.LogWarning("K-3PS-C's eyepieces speak another version: the thermal picture goes over the screen.");
                return;
            }
            T Call<T>(string name) where T : Delegate => (T)Delegate.CreateDelegate(typeof(T), type.GetMethod(name, BindingFlags.Public | BindingFlags.Static) ?? throw new MissingMethodException(TypeName, name));
            var register = Call<Action<string, float, Func<CommandBuffer, RenderTargetIdentifier, RenderTargetIdentifier, int, int, bool>, Action<CommandBuffer, RenderTargetIdentifier, int, int>>>("Register");
            _setGain = Call<Action<string, float>>("SetGain");
            _fit = Call<Action<string, Transform?>>("FitClipOn");
            var claim = Call<ClaimCall>("Claim");
            foreach (ThermalDevice device in ThermalDevice.All)
                register(device.Link, device.ClipOn ? device.FieldDegrees : 0f, ThermalView.Picture, ThermalView.Writing);
            _claim = claim;
            Plugin.Log?.LogInfo("The thermal picture goes into K-3PS-C's eyepieces.");
        }
        catch (Exception e)
        {
            _claim = null;
            _setGain = null;
            _fit = null;
            Plugin.Log?.LogError($"K-3PS-C's eyepieces could not be reached: the thermal picture goes over the screen. {e}");
        }
    }

    // Once a frame, before the thermal picture is worked out: do the eyepieces show the device in it?
    internal static bool Claim(ThermalDevice device, Camera camera)
    {
        if (_askedAt == Time.frameCount)
            return ClaimedNow;
        _askedAt = Time.frameCount;
        if (_claim == null || !_claim(device.Link, camera, out Vector4 field, out float shown))
            return false;
        _claimedAt = _askedAt;
        Field = field;
        Shown = shown;
        return true;
    }

    // the tubes' gain (1 full, 0 dark), told when it changes
    internal static void SetGain(ThermalDevice device, float gain)
    {
        if (_setGain == null || !device.HasGain || _gainOf == device && Mathf.Approximately(gain, _gain))
            return;
        _gainOf = device;
        _gain = gain;
        _setGain(device.Link, gain);
    }

    // the ECOTI's model as it hangs on the worn goggle (null: none), told when it changes
    internal static void Fit(Transform? model)
    {
        if (_fit == null || (model == null ? _fitted is null : Il2.Same(model, _fitted)))
            return;
        _fitted = model;
        _fit(ThermalDevice.Ecoti.Link, model);
        Plugin.Log?.LogInfo(model != null ? $"The eyepieces are told where the ECOTI hangs ({model.name})." : "The eyepieces are told the ECOTI is off.");
    }
}
