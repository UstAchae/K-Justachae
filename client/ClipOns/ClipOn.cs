using System;
using System.Collections.Generic;
using EFT.CameraControl;
using UnityEngine;

namespace UstAchae.Justachae;

// How each clip-on's picture differs, from the units' published figures: the PVS-27's F/1.0 catadioptric objective gathers
// about twice an AN/PVS-22's light and resolves 4.2-5.0 cy/mr; the PVS-30's 120 mm objective is built for 12-20x day scopes
// (finest grain) and current units mostly carry white-phosphor tubes.
internal sealed class ClipOnProfile
{
    internal readonly string Name;
    internal readonly float Gain, Noise, Grain;   // multipliers; Grain is the noise's grain size
    internal readonly Color Phosphor;             // the screen's colour, peak 1: P43 green or P45 white
    // Highest day-scope power the maker rates it for. Past it the day scope only enlarges the clip-on's own limits: its
    // resolution, the tube's grain and, through the shrinking exit pupil, its brightness.
    internal readonly float RatedPower;
    internal readonly float Resolution;           // limiting, in cycles per milliradian; 0 for the thermal, whose limit is its pixel grid
    internal readonly float Field;                // degrees: the eyepiece's field stop darkens everything beyond half of it from the axis

    private ClipOnProfile(string name, float gain, float noise, float grain, Color phosphor, float ratedPower, float resolution, float field)
    {
        Name = name; Gain = gain; Noise = noise; Grain = grain; Phosphor = phosphor; RatedPower = ratedPower; Resolution = resolution; Field = field;
    }

    private static readonly ClipOnProfile Pvs27 = new("AN/PVS-27", 1.4f, 0.6f, 0.75f, new Color(0.39f, 1.00f, 0.27f), 20f, 4.6f, 10f);
    private static readonly ClipOnProfile Pvs30 = new("AN/PVS-30", 1.15f, 0.75f, 0.6f, new Color(0.60f, 0.84f, 0.99f), 20f, 4.6f, 9f);
    private static readonly ClipOnProfile Utc = new("UTC XII", 1f, 1f, 1f, new Color(0.60f, 0.84f, 0.99f), 10f, 0f, 7.5f);

    internal static ClipOnProfile Of(string model) => model.StartsWith("ustachae_pvs27", StringComparison.Ordinal) ? Pvs27
        : model.StartsWith("ustachae_utc", StringComparison.Ordinal) ? Utc : Pvs30;

    // Magnification of the scope's camera: the game's scopes give power times field of view of 23 to 26.6 degrees.
    internal static float Power(float fieldOfView) => 25f / Mathf.Max(fieldOfView, 0.1f);

    // How far past its rating the day scope magnifies, 1 at or below it.
    internal float Over(float power) => Mathf.Max(1f, power / RatedPower);

    // The clip-on's own blur, half a cycle of its limiting resolution, as the day scope enlarges it: the scope's picture spans
    // 25 degrees / power upright, 2.48 pixels a milliradian at 1x on 1080 lines.
    internal float BlurAt(float power) => Resolution <= 0f ? 0f : Mathf.Min(1.24f / Resolution * power, 60f);
}

// One clip-on sight's model, wherever it is: what is looked up in it is looked up once.
internal sealed class ClipOn
{
    // (names in our own bundles)
    internal const string FrontMarker = "pvs22_front", RearMarker = "pvs22_rear", BodyNode = "an_pvs22_LOD0", GlassNode = "eyepiece_glass";
    private const string ThermalMarker = "clipon_thermal", OurShaders = "UstAchae/PVS22/";
    internal const float GlassMeshRadius = 0.016539544f;   // the glass mesh's; its node is scaled to the lens
    private const float AxisTolerance = 0.10f, MaxBehind = 0.6f;   // where a scope's node may sit and still count as behind it

    internal readonly Transform Root, Front, Rear;
    internal readonly Transform? Body, GlassAt;
    internal readonly Renderer? Glass;
    internal readonly Bounds BodyBounds;
    internal readonly ClipOnProfile Profile;
    internal readonly ScopeThermalVisionData? Heat;
    internal readonly GameObject Object;
    internal readonly float GlassRadius;
    internal readonly List<(Renderer Of, int At, Shader Own)> OwnShaders = new();
    internal readonly ClipOnFit.Rig? Rig;

    // the magnified scopes on its weapon, in use or not; looked for anew when a part goes on or off
    private OpticSight[]? _optics;
    private Transform? _weapon;

    // All there are. (The game keeps models in a pool and uses them again; the destroyed ones are let go of.)
    internal static readonly List<ClipOn> All = new();
    internal static int Changes;

    private ClipOn(Transform root, Transform front, Transform rear)
    {
        Root = root;
        Front = front;
        Rear = rear;
        Object = root.gameObject;
        Profile = ClipOnProfile.Of(root.name);
        Body = root.Find(BodyNode);
        Mesh? mesh = Body != null ? Body.GetComponent<MeshFilter>()?.sharedMesh : null;
        if (mesh != null)
            BodyBounds = mesh.bounds;
        GlassAt = root.Find(GlassNode);
        Glass = GlassAt != null ? GlassAt.GetComponent<Renderer>() : null;
        GlassRadius = GlassAt != null ? GlassMeshRadius * GlassAt.lossyScale.x : 0f;
        if (root.Find(ThermalMarker) != null)
            Heat = root.GetComponentInChildren<ScopeThermalVisionData>(true);
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            var materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
                if (materials[i] != null && materials[i].shader is { } shader && shader != null && shader.name.StartsWith(OurShaders, StringComparison.Ordinal))
                {
                    OwnShaders.Add((renderer, i, shader));
                    // (K-3PS-C takes a see-through material named glass for a red dot's window, and leaves it out of the gun
                    // it draws from the bare eye; these are lenses with a picture of their own)
                    if (materials[i].name.Contains("glass", StringComparison.OrdinalIgnoreCase))
                        materials[i].name = materials[i].name.Replace("glass", "lens", StringComparison.OrdinalIgnoreCase);
                }
        }
        Rig = ClipOnFit.RigOf(root);
    }

    // A part put in a slot: is it one of ours, or does it bring one along?
    internal static ClipOn? Seen(Transform model)
    {
        Transform front = model.Find(FrontMarker);
        if (front == null)
            return null;
        for (int i = All.Count - 1; i >= 0; i--)
        {
            if (All[i].Root == null)
                All.RemoveAt(i);
            else if (Il2.Same(All[i].Root, model))
                return All[i];
        }
        Transform rear = model.Find(RearMarker);
        if (rear == null)
            return null;
        var made = new ClipOn(model, front, rear);
        All.Add(made);
        Changes++;
        Il2.Once($"Clip-on sights: the {made.Profile.Name}'s model is found on a weapon.");
        return made;
    }

    internal bool Shown => Root != null && Object.activeInHierarchy;

    internal void Changed()
    {
        _optics = null;
        _weapon = null;
        Changes++;
    }

    internal Transform Weapon
    {
        get
        {
            if (_weapon == null)
                _weapon = Root.GetComponentInParent<WeaponPrefab>(true) is { } weapon && weapon != null ? weapon.transform : Root;
            return _weapon;
        }
    }

    // A magnified scope (red dots and holographic sights are none) on the same weapon, behind the clip-on's rear end and near
    // its axis. Judged in the clip-on's own frame, where +Z points to the muzzle.
    internal bool ScopeBehind()
    {
        _optics ??= (OpticSight[])Weapon.GetComponentsInChildren<OpticSight>(true);
        if (_optics.Length == 0)
            return false;
        Vector3 a = Root.InverseTransformPoint(Front.position), b = Root.InverseTransformPoint(Rear.position);
        float rear = Mathf.Min(a.z, b.z), high = (a.y + b.y) * 0.5f;
        foreach (OpticSight sight in _optics)
        {
            if (sight == null || !sight.gameObject.activeInHierarchy)
                continue;
            Vector3 p = Root.InverseTransformPoint(sight.transform.position);
            float behind = rear - p.z, up = p.y - high;
            if (behind > 0f && behind < MaxBehind && p.x * p.x + up * up < AxisTolerance * AxisTolerance)
                return true;
        }
        return false;
    }

    // How far off its axis (degrees) an eye that far from the glass still sees some of the field.
    internal float Reach(float distance) => Profile.Field * 0.5f + Mathf.Asin(Mathf.Clamp01(GlassRadius / Mathf.Max(distance, 0.001f))) * Mathf.Rad2Deg;

    // How far its farther end is along the line given.
    internal float FarEnd(Vector3 from, Vector3 along)
    {
        float far = Mathf.Max(Vector3.Dot(Front.position - from, along), Vector3.Dot(Rear.position - from, along));
        if (Body == null)
            return far;
        Vector3 c = BodyBounds.center, e = BodyBounds.extents;
        Matrix4x4 place = Body.localToWorldMatrix;
        // (the farthest corner: the middle, and each half size as far as it goes that way)
        Vector3 x = place.MultiplyVector(new Vector3(e.x, 0f, 0f)), y = place.MultiplyVector(new Vector3(0f, e.y, 0f)), z = place.MultiplyVector(new Vector3(0f, 0f, e.z));
        float body = Vector3.Dot(place.MultiplyPoint3x4(c) - from, along) + Mathf.Abs(Vector3.Dot(x, along)) + Mathf.Abs(Vector3.Dot(y, along)) + Mathf.Abs(Vector3.Dot(z, along));
        return Mathf.Max(far, body);
    }
}
