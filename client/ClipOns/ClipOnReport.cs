using UnityEngine;

namespace UstAchae.Justachae;

// Aimed with a clip-on on the gun and no scope looked through, and its eyepiece still without a picture after a second: what
// each step had, said in the log a few times at most. (Only of the gun in the hands: one on the back is not aimed through.) Nothing is made while the picture is there.
internal static class ClipOnReport
{
    private const int Most = 4;
    private static int _said;
    private static float _missing;

    internal static void Update(bool scope)
    {
        if (_said >= Most)
            return;
        if (scope || ClipOns.Drawn || LightKeys.MainPlayer?.ProceduralWeaponAnimation is not { IsAiming: true })
        {
            _missing = 0f;
            return;
        }
        float before = _missing;
        _missing += Time.unscaledDeltaTime;
        if (before >= 1f || _missing < 1f || !ClipOns.HasEye)
            return;
        GameObject? held = LightKeys.MainPlayer?.HandsController?.ControllerGameObject;
        if (held == null)
            return;
        Transform hands = held.transform;
        Vector3 eye = ClipOns.Eye;
        string each = "";
        bool near = false;
        foreach (ClipOn one in ClipOn.All)
        {
            if (one.Root == null || !one.Root.IsChildOf(hands))
                continue;
            if (one.GlassAt == null || one.Glass == null)
            {
                each += $" [{one.Profile.Name}: no glass]";
                continue;
            }
            Vector3 to = one.GlassAt.position - eye;
            near |= one.Shown && to.magnitude < 1.5f;
            each += $" [{one.Profile.Name}: shown {one.Shown}, {to.magnitude:F2} m away, {Vector3.Angle(to, -one.GlassAt.up):F1} degrees off its axis of {one.Reach(to.magnitude):F1}, a scope behind {one.ScopeBehind()}, "
                + $"its shader {(one.Heat != null ? ClipOnHeat.Ready : ClipOnTube.Ready)}]";
        }
        if (!near)
            return;
        _said++;
        Plugin.Log?.LogWarning($"Clip-on sights: aimed for a second and no picture in the eyepiece:{each}; {ClipOns.State}.");
    }
}
