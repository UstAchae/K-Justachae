using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

[assembly: InternalsVisibleTo("UstAchae.Justachae.Eyepieces")]
[assembly: InternalsVisibleTo("UstAchae.Justachae.Vanilla")]

namespace UstAchae.Justachae;

// Another mod's eyepieces, by an addon of this mod's own beside this DLL (a download of its own), loaded only when that mod is there: K-3PS-C
// (client/Eyepieces) and K-3PS-C's NVGs for Vanilla (client/EyepiecesVanilla). None needs the other, and neither of them is
// changed. With both there one has the eyepieces at a time (the second while the first's master switch is off). On a frame
// the eyepieces show the device (Claim, asked before the thermal picture is worked out) the addon calls ThermalView.Picture
// with the tubes' picture, and it is shown in the right tube; nothing is drawn over the screen then. Without either, or with
// them switched off: over the screen.
internal static class EyepieceLink
{
    private const string Entry = "UstAchae.Justachae.Eyepieces.Addon";
    private static readonly (string Theirs, string Ours, string Name, string Goggles)[] Known =
    {
        ("JustachaeThirdPersonCamera", "UstAchae.Justachae.Eyepieces", "K-3PS-C", "EFTNewCamera.NightVisionEyepieces"),
        ("KNvgsVanilla", "UstAchae.Justachae.Vanilla", "K-3PS-C's NVGs for Vanilla", "KNvgsVanilla.VanillaGoggles"),
    };

    internal delegate bool ClaimCall(ThermalDevice device, Camera camera, out Vector4 field, out float shown);
    private static ClaimCall[] _claimers = Array.Empty<ClaimCall>();     // the addons'
    private static Func<bool>[] _on = Array.Empty<Func<bool>>();         // whether each one's mod is switched on
    internal static Action? LetGo;          // what they hold, once no device is worn
    internal static Func<Quaternion, Vector3>? BareEye;     // from the camera to the bare eye aiming beside a goggle (none otherwise)
    internal static Func<Renderer, bool>? NotOfBody;         // hung on a person by that mod, and no part of them (none otherwise)
    internal static Action<Material>? LensMade;              // told of each lens of ours with a picture of its own
    private static int _claimedAt = -10, _askedAt = -1;

    // Eyepieces that may claim the device: a mod that is there and switched on.
    internal static bool Awaited
    {
        get
        {
            foreach (Func<bool> on in _on)
                if (on())
                    return true;
            return false;
        }
    }
    internal static bool ClaimedNow => _claimedAt == Time.frameCount;
    internal static bool Ours(string? assembly) => Array.Exists(Known, k => k.Ours == assembly);

    internal static void Add(ClaimCall claim, Action letGo, Func<bool> on)
    {
        Array.Resize(ref _on, _on.Length + 1);
        _on[^1] = on;
        Array.Resize(ref _claimers, _claimers.Length + 1);
        _claimers[^1] = claim;
        LetGo += letGo;
    }

    // where the device's field is on the screen (xy its middle, z its radius in uv of the height, w the aspect), and how
    // far it is before the eye (1 all the way down, its own eyepiece not swung away)
    internal static Vector4 Field { get; private set; }
    internal static float Shown { get; private set; } = 1f;

    internal static float Gain { get; private set; } = 1f;          // the tubes' (1 full, 0 dark)
    internal static Transform? Fitted { get; private set; }         // the ECOTI's model as it hangs on the worn goggle

    internal static void Bind()
    {
        bool any = false;
        foreach (var (theirs, ours, name, goggles) in Known)
            if (Array.Find(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == theirs) is { } mod)
            {
                any = true;
                Bind(ours, name, mod.GetType(goggles));
            }
        if (!any)
            Plugin.Log?.LogInfo("No mod with eyepieces is here: the thermal picture goes over the screen.");
    }

    // As the main menu comes up, once a start: which addon is missing, in the game's own notices.
    private static string _missing = "";
    internal static void SayMissing()
    {
        if (_missing.Length == 0)
            return;
        string text = _missing;
        _missing = "";
        EFT.Communications.NotificationManager.DisplayWarningNotification(text, EFT.Communications.ENotificationDurationType.Long);
        Plugin.Log?.LogInfo("The missing addon was said in the main menu.");
    }

    private static void Bind(string ours, string name, Type? goggles)
    {
        string why, file = Path.Combine(Path.GetDirectoryName(typeof(EyepieceLink).Assembly.Location) ?? "", ours + ".dll");
        if (!File.Exists(file))
        {
            // (A version of it from before this lets the picture go over the screen.)
            MethodInfo? dark = goggles?.GetProperty("FusionDark", BindingFlags.NonPublic | BindingFlags.Static)?.GetMethod;
            if (dark != null)
            {
                Array.Resize(ref _dark, _dark.Length + 1);
                _dark[^1] = dark.CreateDelegate<Func<bool>>();
            }
            Plugin.Log?.LogInfo($"{name} is here, but not Justachae's addon for it ({ours}.dll, a separate download): {(dark != null ? "the ENVG-B's and the F-PANO's eyepieces stay black" : "the thermal picture goes over the screen")}.");
            _missing += (_missing.Length > 0 ? "\n" : "") + "Justachae" + Lang.Colon + string.Format(Lang.T(dark != null
                ? "装了 {0}，但没装配套的 addon，ENVG-B 和 F-PANO 的目镜会是全黑的。请到 Justachae 的下载页下载这个 addon。"
                : "装了 {0}，但没装配套的 addon，热像会盖在整个屏幕上。请到 Justachae 的下载页下载这个 addon。"), name);
            return;
        }
        try
        {
            Assembly addon = Assembly.LoadFrom(file);
            MethodInfo bind = addon.GetType(Entry, true)!.GetMethod("Bind", BindingFlags.NonPublic | BindingFlags.Static) ?? throw new MissingMethodException("Bind");
            var said = new object?[1];
            if (bind.Invoke(null, said) is true)
            {
                Plugin.Log?.LogInfo($"The thermal picture goes into the eyepieces of {name}.");
                return;
            }
            why = said[0] as string ?? "";
        }
        catch (Exception e)
        {
            why = e.ToString();
        }
        Plugin.Log?.LogWarning($"This version of {name} is not one the thermal picture can be put into: it goes over the screen. ({why})");
    }

    // Once a frame, before the thermal picture is worked out: do the eyepieces show the device in it?
    internal static bool Claim(ThermalDevice device, Camera camera)
    {
        if (_askedAt == Time.frameCount)
            return ClaimedNow;
        _askedAt = Time.frameCount;
        foreach (ClaimCall claim in _claimers)
        {
            if (!claim(device, camera, out Vector4 field, out float shown))
                continue;
            _claimedAt = _askedAt;
            Field = field;
            Shown = shown;
            return true;
        }
        return false;
    }

    // The ENVG-B or the F-PANO worn with such a mod switched on and its addon missing: that mod shows the housing with black
    // lenses, and nothing goes over the screen (the user's, 2026-12-27).
    private static Func<bool>[] _dark = Array.Empty<Func<bool>>();
    internal static bool Dark(ThermalDevice device)
    {
        if (device.ClipOn)
            return false;
        foreach (Func<bool> one in _dark)
            if (one())
                return true;
        return false;
    }

    internal static void SetGain(ThermalDevice device, float gain)
    {
        if (device.HasGain)
            Gain = gain;
    }

    internal static void Fit(Transform? model) => Fitted = model;
}
