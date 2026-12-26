using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

[assembly: InternalsVisibleTo("UstAchae.Justachae.Eyepieces")]

namespace UstAchae.Justachae;

// K-3PS-C's eyepieces, by an addon of this mod's own beside this DLL (client/Eyepieces), loaded only when K-3PS-C is there:
// neither mod needs the other, and K-3PS-C is not changed. On a frame the eyepieces show the device (Claim, asked before
// the thermal picture is worked out) the addon calls ThermalView.Picture with the tubes' picture, and it is shown in the right
// tube; nothing is drawn over the screen then. Without K-3PS-C, or with it switched off: over the screen.
internal static class EyepieceLink
{
    private const string Theirs = "JustachaeThirdPersonCamera";
    internal const string Ours = "UstAchae.Justachae.Eyepieces";

    internal delegate bool ClaimCall(ThermalDevice device, Camera camera, out Vector4 field, out float shown);
    internal static ClaimCall? Claimer;     // the addon's
    internal static Action? LetGo;          // what it holds, once no device is worn
    internal static Func<Quaternion, Vector3>? BareEye;     // from the camera to the bare eye aiming beside a goggle (none otherwise)
    private static int _claimedAt = -10, _askedAt = -1;

    internal static bool Bound => Claimer != null;
    internal static bool ClaimedNow => _claimedAt == Time.frameCount;

    // where the device's field is on the screen (xy its middle, z its radius in uv of the height, w the aspect), and how
    // far it is before the eye (1 all the way down, its own eyepiece not swung away)
    internal static Vector4 Field { get; private set; }
    internal static float Shown { get; private set; } = 1f;

    internal static float Gain { get; private set; } = 1f;          // the tubes' (1 full, 0 dark)
    internal static Transform? Fitted { get; private set; }         // the ECOTI's model as it hangs on the worn goggle

    internal static void Bind()
    {
        Assembly? theirs = null;
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            if (assembly.GetName().Name == Theirs)
                theirs = assembly;
        if (theirs == null)
        {
            Plugin.Log?.LogInfo("K-3PS-C is not here: the thermal picture goes over the screen.");
            return;
        }
        string why;
        try
        {
            Assembly addon = Assembly.LoadFrom(Path.Combine(Path.GetDirectoryName(typeof(EyepieceLink).Assembly.Location) ?? "", Ours + ".dll"));
            MethodInfo bind = addon.GetType(Ours + ".Addon", true)!.GetMethod("Bind", BindingFlags.NonPublic | BindingFlags.Static) ?? throw new MissingMethodException("Bind");
            var said = new object?[1];
            if (bind.Invoke(null, said) is true)
            {
                Plugin.Log?.LogInfo("The thermal picture goes into K-3PS-C's eyepieces.");
                return;
            }
            why = said[0] as string ?? "";
        }
        catch (Exception e)
        {
            why = e.ToString();
        }
        Claimer = null;
        Plugin.Log?.LogWarning($"This version of K-3PS-C is not one the thermal picture can be put into: it goes over the screen. ({why})");
    }

    // Once a frame, before the thermal picture is worked out: do the eyepieces show the device in it?
    internal static bool Claim(ThermalDevice device, Camera camera)
    {
        if (_askedAt == Time.frameCount)
            return ClaimedNow;
        _askedAt = Time.frameCount;
        if (Claimer == null || !Claimer(device, camera, out Vector4 field, out float shown))
            return false;
        _claimedAt = _askedAt;
        Field = field;
        Shown = shown;
        return true;
    }

    internal static void SetGain(ThermalDevice device, float gain)
    {
        if (device.HasGain)
            Gain = gain;
    }

    internal static void Fit(Transform? model) => Fitted = model;
}
