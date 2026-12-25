using System;
using System.Collections.Generic;
using EFT;
using EFT.InventoryLogic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace UstAchae.Justachae;

// What the RAILINK's lights look like lit: the strobes flash together from one clock, 0.1 s in each 1.03 s, their domes lit
// from within (the infrared ones a star-shaped bloom, through night vision only); the front lights glow at the lamp while on.
// Drawn for each camera just before it culls, where the model stands by then. (FpanoStrobe.cs of 1.0.0.)
internal static class Lights
{
    private const float Period = 1.03f, Flash = 0.10f, Mouth = 0.006f;

    private struct Look { public bool Ir; public Color Colour; public float Size; public Vector4 Shape, Dir; }

    private static Look Make(bool ir, Color colour, float size, Vector4 shape, float forward = 0f, float least = 0f, float far = 0f, float pull = 0f) =>
        new() { Ir = ir, Colour = colour, Size = size, Shape = shape, Dir = new Vector4(forward, least, far, pull) };

    // Infrared dim, infrared bright, visible dim, visible bright.
    private static readonly Look[] Strobe =
    {
        Make(true, Color.white * 0.4f, 0.04f, new Vector4(0.15f, 0.35f, 0.5f, 0.015f)),
        Make(true, Color.white * 0.8f, 0.07f, new Vector4(0.15f, 0.40f, 0.7f, 0.015f)),
        Make(false, new Color(1f, 0.95f, 0.85f) * 2f, 0.014f, new Vector4(0.35f, 0.6f, 0f, 0f), 0f, 0.003f, 150f, 0.03f),
        Make(false, new Color(1f, 0.95f, 0.85f) * 4f, 0.018f, new Vector4(0.35f, 0.6f, 0f, 0f), 0f, 0.0038f, 300f, 0.03f),
    };
    private static readonly Color[] DomeLight = { Color.clear, Color.clear, new Color(1f, 0.93f, 0.8f) * 0.8f, new Color(1f, 0.93f, 0.8f) * 2f };
    // HL2-A: infrared low, high, white low, high.
    private static readonly Look[] Hl2a =
    {
        Make(true, Color.white * 0.3f, 0.012f, new Vector4(0.45f, 0.5f, 0f, 0f), 2f),
        Make(true, Color.white * 0.6f, 0.014f, new Vector4(0.45f, 0.5f, 0f, 0f), 2f),
        Make(false, new Color(1f, 0.97f, 0.9f) * 1.0f, 0.012f, new Vector4(0.5f, 0.5f, 0f, 0f), 2f),
        Make(false, new Color(1f, 0.97f, 0.9f) * 2.0f, 0.015f, new Vector4(0.5f, 0.5f, 0f, 0f), 2f),
    };
    // MPLS: red, white.
    private static readonly Look[] Mpls =
    {
        Make(false, new Color(1f, 0.06f, 0.03f) * 1.5f, 0.007f, new Vector4(0.5f, 0.5f, 0f, 0f), 1.5f),
        Make(false, new Color(1f, 0.97f, 0.92f) * 1.2f, 0.007f, new Vector4(0.5f, 0.5f, 0f, 0f), 1.5f),
    };

    private sealed class Lit
    {
        internal GameObject Model = null!;
        internal LightComponent? State;
        internal Look[] Looks = Hl2a;
        internal bool Flashes;
        internal Light[] Lamps = Array.Empty<Light>();
        internal Transform? Lens, Dome;
        internal Mesh? DomeMesh;
        internal int Mode = -1;      // as shown this frame; -1 dark
    }

    private static readonly List<Lit> All = new();
    private static MaterialPropertyBlock? _block, _domeBlock;
    private static Material? _glow, _dome;
    private static Mesh? _card;
    private static bool _any, _wasFlash;
    private static readonly int ColorId = Shader.PropertyToID("_Color"), SizeId = Shader.PropertyToID("_Size"), ShapeId = Shader.PropertyToID("_Shape"), DirId = Shader.PropertyToID("_Dir"), LensId = Shader.PropertyToID("_Lens");

    // The light's kind by its template: HL2-A ...41/42, MPLS ...51/52, the HEL-STAR strobe ...61/62.
    internal static char KindOf(Item? item)
    {
        string id = Il2.Kind(item);
        return id.Length == 24 && id.StartsWith("6a4f9a4000000000000000", StringComparison.Ordinal) && id[22] is '4' or '5' or '6' ? id[22] : ' ';
    }

    internal static void Inserted(Item item, GameObject model)
    {
        char kind = KindOf(item);
        if (kind == ' ')
            return;
        Lit? lit = null;
        for (int i = All.Count - 1; i >= 0; i--)
        {
            if (All[i].Model == null)
                All.RemoveAt(i);
            else if (Il2.Same(All[i].Model, model))
                lit = All[i];
        }
        LightComponent? state = item.GetItemComponent<LightComponent>();
        if (lit != null)
        {
            lit.State = state;
            return;
        }
        Transform root = model.transform;
        lit = new Lit { Model = model, State = state, Looks = kind == '6' ? Strobe : kind == '5' ? Mpls : Hl2a, Flashes = kind == '6', Lens = Il2.Deep(root, kind == '6' ? "strobe_lens" : "lamp_lens") };
        if (lit.Flashes)
        {
            var lamps = new List<Light>();
            foreach (Light light in model.GetComponentsInChildren<Light>(true))
                if (light.name == "strobe_light")
                    lamps.Add(light);
            lit.Lamps = lamps.ToArray();
            lit.Dome = Il2.Deep(root, "strobe_dome");
            if (lit.Dome != null && lit.Dome.GetComponent<MeshFilter>() is { } filter && filter != null)
                lit.DomeMesh = filter.sharedMesh;
        }
        All.Add(lit);
    }

    // Once a frame: what each shows.
    internal static void Update()
    {
        _any = false;
        if (All.Count == 0)
            return;
        float time = Time.time;
        bool flash = time - Mathf.Floor(time / Period) * Period < Flash;
        for (int i = All.Count - 1; i >= 0; i--)
        {
            Lit lit = All[i];
            if (lit.Model == null)
            {
                All.RemoveAt(i);
                continue;
            }
            lit.Mode = -1;
            if (lit.Flashes && flash != _wasFlash)
                foreach (Light lamp in lit.Lamps)
                    if (lamp != null)
                        lamp.enabled = flash;
            if (lit.Flashes && !flash || lit.State is not { IsActive: true } state || !lit.Model.activeInHierarchy)
                continue;
            lit.Mode = Mathf.Clamp(state.SelectedMode, 0, lit.Looks.Length - 1);
            _any = true;
        }
        _wasFlash = flash;
    }

    internal static void PreCull(Camera camera)
    {
        if (!_any || camera.cameraType != CameraType.Game || !Ready())
            return;
        bool? night = null;
        foreach (Lit lit in All)
        {
            if (lit.Mode < 0 || lit.Model == null)
                continue;
            Look look = lit.Looks[lit.Mode];
            if (look.Ir && !(night ??= NightVisionOn()))
                continue;
            bool dome = lit.Dome != null && lit.DomeMesh != null;
            if (!dome && lit.Lens == null)
                continue;
            int layer = (dome ? lit.Dome! : lit.Lens!).gameObject.layer;
            Matrix4x4 at = dome ? MouthOf(lit) : lit.Lens!.localToWorldMatrix;
            if (dome && !look.Ir && _dome != null)
            {
                Vector3 diode = lit.Dome!.TransformPoint(lit.DomeMesh!.bounds.center);
                _domeBlock!.SetColor(ColorId, DomeLight[lit.Mode]);
                _domeBlock.SetVector(LensId, new Vector4(diode.x, diode.y, diode.z, 0.009f));
                for (int sub = 0; sub < lit.DomeMesh.subMeshCount; sub++)
                    Graphics.DrawMesh(lit.DomeMesh, lit.Dome.localToWorldMatrix, _dome, layer, camera, sub, _domeBlock, false, false, false);
            }
            _block!.SetColor(ColorId, look.Colour);
            _block.SetFloat(SizeId, look.Size);
            _block.SetVector(ShapeId, look.Shape);
            _block.SetVector(DirId, look.Dir);
            Graphics.DrawMesh(_card, at, _glow, layer, camera, 0, _block, false, false, false);
        }
    }

    // The middle of the clear dome, at the mouth of the channel it sits in, facing out of it (the dome's own +y).
    private static Matrix4x4 MouthOf(Lit lit)
    {
        Matrix4x4 m = lit.Dome!.localToWorldMatrix;
        Vector3 at = m.MultiplyPoint3x4(lit.DomeMesh!.bounds.center + Vector3.up * Mouth);
        Vector4 y = m.GetColumn(1);
        m.SetColumn(1, m.GetColumn(2));
        m.SetColumn(2, y);
        m.SetColumn(3, new Vector4(at.x, at.y, at.z, 1f));
        return m;
    }

    private static bool Ready()
    {
        if (_card != null && _glow != null)
            return true;
        _glow = Effects.Of("Justachae/FPANO/StrobeGlow");
        _dome = Effects.Of("Justachae/FPANO/DomeLit");
        if (_glow == null)
            return false;
        _block ??= new MaterialPropertyBlock();
        _domeBlock ??= new MaterialPropertyBlock();
        _card = new Mesh { name = "Justachae glow", hideFlags = HideFlags.HideAndDontSave };
        _card.vertices = new Il2CppStructArray<Vector3>(new[] { new Vector3(-1f, -1f, 0f), new Vector3(-1f, 1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(1f, -1f, 0f) });
        _card.triangles = new Il2CppStructArray<int>(new[] { 0, 1, 2, 0, 2, 3 });
        // (It is laid out toward the camera in the shader, larger with the distance.)
        _card.bounds = new Bounds(Vector3.zero, Vector3.one * 4f);
        return true;
    }

    private static bool NightVisionOn() =>
        LightKeys.MainPlayer is { } player && player.NightVisionObserver?.Component?.Togglable is { } toggle && toggle.On;
}
