using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TextCore;

namespace UstAchae.Justachae;

// What the devices write in the eyepiece: light added to its picture. The ENVG-B's display (top left the position and the
// range along the eyepiece's axis, top centre the heading on a compass tape, top right the time and the image source,
// bottom left the battery, bottom centre the mode), the F-PANO's compass ring and bars, and the ECOTI's mode, a moment
// in the middle of its circle when it is switched (as on the real one, in its maker's video).
// Letters from one of the game's own TextMeshPro fonts: its signed-distance atlas gives sharp glyphs at any size and the
// glow straight from the distance. Every glyph's measures are read once; one mesh is filled again each frame.
internal static class ThermalText
{
    private struct Letter { public float Advance, X, Y, W, H, U0, V0, U1, V1; }

    private const string Chars = "0123456789.:-° ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private static readonly Letter?[] Letters = new Letter?[256];
    private static Texture? _atlas;
    private static float _pointSize = 1f, _padding, _unslant;   // (an italic face drawn upright: each glyph's top shifted back by its slant)
    private static bool _tried, _ready, _said;

    private const int MostQuads = 512;
    private static Mesh? _mesh;
    private static readonly Vector3[] Pos = new Vector3[MostQuads * 4];
    private static readonly Vector2[] Uv = new Vector2[MostQuads * 4], Aux = new Vector2[MostQuads * 4];
    private static readonly Color32[] Tint = new Color32[MostQuads * 4];
    // the same as the game takes them, made once and written over (handing it ours makes four new ones each time: 65 KB a frame)
    private static Il2CppStructArray<Vector3>? _pos;
    private static Il2CppStructArray<Vector2>? _uv, _aux;
    private static Il2CppStructArray<Color32>? _tint;
    private static int _quads;
    // the display's own colour (alpha 0); the battery's cells green, as the device shows its charge
    private static readonly Color32 Own = new(0, 0, 0, 0), Charge = new(70, 255, 60, 255), GainColour = new(255, 214, 110, 255);
    private static Color32 _paint = Own;
    private static readonly char[] Buf = new char[48];

    private static readonly int FontId = Shader.PropertyToID("_EnvgHudFont"), SdfId = Shader.PropertyToID("_EnvgHudSdf"), CoreId = Shader.PropertyToID("_EnvgHudCore"), GlowId = Shader.PropertyToID("_EnvgHudGlow");
    private static readonly int LabelFontId = Shader.PropertyToID("_EcotiTextFont"), LabelSdfId = Shader.PropertyToID("_EcotiTextSdf"), LabelStyleId = Shader.PropertyToID("_EcotiTextStyle");
    private static readonly int HudId = Shader.PropertyToID("_FpanoHud"), HudBId = Shader.PropertyToID("_FpanoHudB"), BarId = Shader.PropertyToID("_FpanoGain"), BarKindId = Shader.PropertyToID("_FpanoBarKind");
    private const int EnvgPass = 35, LabelPass = 24, RingPass = 23, BarPass = 24;

    // ---- the font ----
    // Found, and its glyphs added, as a raid or the hideout loads (ThermalScene, at each scene's coming): on the first frame
    // the display was drawn it stopped a raid for 147 ms (measured 2026-12-26). While loading only the very font wanted is
    // taken; if it is not there yet the next scene tries again.
    internal static void PrepareEarly() => Prepare(true);

    internal static bool Prepare(bool early = false)
    {
        if (_ready && _atlas != null)
            return true;
        if (_tried && !_ready)
            return false;
        _tried = !early;
        _ready = false;
        TMP_FontAsset? best = null;
        int bestScore = -1;
        foreach (TMP_FontAsset font in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
        {
            if (font == null || font.atlasTexture == null)
                continue;
            // never one the game marks as not for use, an upright face before an italic one, a regular weight
            string name = font.name.ToLowerInvariant();
            if (name.Contains("don't use") || name.Contains("dont use") || name.Contains("do not use"))
                continue;
            if (font.atlasPopulationMode == AtlasPopulationMode.Dynamic)
                font.TryAddCharacters(Chars, out string _);
            int have = 0;
            foreach (char c in Chars)
                if (font.characterLookupTable.ContainsKey(c))
                    have++;
            int score = have * 10 + (name.Contains("bender") ? 5 : 0) + (Slanted(name) ? 0 : 4) + (name.Contains("bold") || name.Contains("black") ? 0 : 2);
            if (score <= bestScore)
                continue;
            bestScore = score;
            best = font;
        }
        if (early && bestScore < Chars.Length * 10 + 11)
            return false;
        _tried = true;
        if (best == null)
        {
            Plugin.Log?.LogWarning("No font of the game's for the devices' writing: they write nothing.");
            return false;
        }
        _atlas = best.atlasTexture;
        _padding = best.atlasPadding;
        _pointSize = Mathf.Max(best.faceInfo.pointSize, 1f);
        _unslant = Slanted(best.name.ToLowerInvariant()) ? 0.21f : 0f;   // (about 12 degrees)
        float wide = best.atlasWidth, high = best.atlasHeight;
        foreach (char c in Chars)
        {
            Letters[c] = null;
            if (!best.characterLookupTable.TryGetValue(c, out TMP_Character known) || known.glyph is not { } glyph)
                continue;
            GlyphMetrics m = glyph.metrics;
            GlyphRect r = glyph.glyphRect;
            Letters[c] = new Letter
            {
                Advance = m.horizontalAdvance, X = m.horizontalBearingX, Y = m.horizontalBearingY, W = r.width, H = r.height,
                U0 = (r.x - _padding) / wide, V0 = (r.y - _padding) / high, U1 = (r.x + r.width + _padding) / wide, V1 = (r.y + r.height + _padding) / high,
            };
        }
        _ready = true;
        Plugin.Log?.LogInfo($"The devices write with the game's {best.name} ({(early ? "readied while loading" : "found only as it was first wanted")}).");
        return true;
    }

    private static bool Slanted(string name) => name.Contains("italic") || name.Contains("oblique");

    // ---- the readings ----
    private static int _layerMask = -1, _rangeFrame = -1;
    private static float _range = -1f;

    // the range along the eyepiece's axis: the first solid surface (the bullets' own colliders and the terrain)
    private static float Range(Camera camera, Vector2 axis)
    {
        if (_rangeFrame == Time.frameCount)
            return _range;
        _rangeFrame = Time.frameCount;
        if (_layerMask == -1)
            _layerMask = LayerMask.GetMask("HighPolyCollider", "Terrain") is var mask && mask != 0 ? mask : Physics.DefaultRaycastLayers;
        Matrix4x4 lens = camera.nonJitteredProjectionMatrix;
        Transform eye = camera.transform;
        Vector3 along = eye.TransformDirection(new Vector3((axis.x * 2f - 1f) / lens.m00, (axis.y * 2f - 1f) / lens.m11, 1f)).normalized;
        _range = Physics.Raycast(eye.position + along * 0.3f, along, out RaycastHit hit, 3000f, _layerMask, QueryTriggerInteraction.Ignore) ? hit.distance + 0.3f : -1f;
        return _range;
    }

    // the time on the device: Zulu (the game's clock is Moscow time, UTC+3)
    private static DateTime Zulu()
    {
        GameDateTime? clock = Singleton<GameWorld>.Instance?.GameDateTime;
        return clock != null ? new DateTime(clock.Calculate().Ticks).AddHours(-3) : DateTime.UtcNow;
    }

    // ---- the ENVG-B's display: within the thermal rectangle (its middle and half sizes in pixels) ----
    internal static void Display(CommandBuffer cb, Material m, Camera camera, int width, int height, Vector2 centre, Vector2 half, Vector2 axis, ThermalDevice device, float strength)
    {
        if (strength <= 0f || !Prepare())
            return;
        _quads = 0;
        _paint = Own;
        float ts = Mathf.Max(10f, 0.052f * 2f * half.y);   // the text's em, in pixels
        float left = centre.x - half.x + 0.8f * ts, right = centre.x + half.x - 0.8f * ts;
        float top1 = centre.y + half.y - 1.25f * ts, top2 = top1 - 1.25f * ts;

        // top left: grid and range
        Vector3 p = camera.transform.position;
        int n = 0;
        Put("36V UF ", ref n);
        PutInt(Mod((int)Mathf.Floor((p.x + 50000f) / 10f), 10000), 4, ref n);
        Buf[n++] = ' ';
        PutInt(Mod((int)Mathf.Floor((p.z + 50000f) / 10f), 10000), 4, ref n);
        Text(n, left, top1, ts, 0f);
        float range = Range(camera, axis);
        n = 0;
        if (range > 0f)
        {
            int tenths = Mathf.RoundToInt(range * 10f);
            PutInt(tenths / 10, 1, ref n);
            Buf[n++] = '.';
            PutInt(tenths % 10, 1, ref n);
        }
        else
            Put("---.-", ref n);
        Put(" M", ref n);
        Text(n, left, top2, ts, 0f);

        // top right: time and the image source
        DateTime z = Zulu();
        n = 0;
        PutInt(z.Hour, 2, ref n); Buf[n++] = ':'; PutInt(z.Minute, 2, ref n); Buf[n++] = ':'; PutInt(z.Second, 2, ref n);
        Put(" Z", ref n);
        Text(n, right, top1, ts, 1f);
        n = 0;
        Put("FUSED", ref n);
        Text(n, right, top2, ts, 1f);

        // top centre: heading over the compass tape (north along the world's +z, as the game's compass)
        Vector3 f = camera.transform.forward;
        float heading = Mathf.Repeat(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, 360f);
        n = 0;
        PutInt(Mathf.RoundToInt(heading) % 360, 3, ref n);
        Text(n, centre.x, top1 + 0.15f * ts, ts, 0.5f);
        float tapeY = top2 + 0.1f * ts, tapeHalf = Mathf.Min(0.36f * half.x, 7f * ts), perDeg = tapeHalf / 30f;
        float line = Mathf.Max(1f, 0.07f * ts);
        Box(centre.x, tapeY + 0.55f * ts, 0.18f * ts, 0.18f * ts, 0.45f * ts);   // the pointer
        Box(centre.x, tapeY, tapeHalf, line * 0.5f, 0.35f * ts);                    // the base line
        for (int deg = Mathf.CeilToInt((heading - 30f) / 5f) * 5; deg <= heading + 30f; deg += 5)
        {
            float x = centre.x + (deg - heading) * perDeg;
            bool major = Mod(deg, 10) == 0;
            float tick = major ? 0.42f * ts : 0.22f * ts;
            Box(x, tapeY + tick * 0.5f, line * 0.5f, tick * 0.5f, 0.35f * ts);
            if (major && Mathf.Abs(deg - heading) < 27f)
            {
                n = 0;
                PutInt(Mod(deg, 360), 3, ref n);
                if (Letters['°'] != null)
                    Buf[n++] = '°';
                Text(n, x, tapeY - 1.0f * ts, 0.62f * ts, 0.5f);
            }
            if (Mod(deg, 90) == 0)
            {
                Buf[0] = "NESW"[Mod(deg, 360) / 90];
                Text(1, x, tapeY + 0.6f * ts, 0.62f * ts, 0.5f);
            }
        }

        // bottom centre: the mode
        float bottom = centre.y - half.y + 0.75f * ts;
        n = 0;
        Put(device.Mode.Written, ref n);
        Text(n, centre.x, bottom, ts, 0.5f);

        // Inside the rectangle along its left edge, while it changes and a moment after: the tubes' gain, a yellow bar as
        // the device shows it (an outline filled from the bottom); the outline's contrast the same way at the right edge.
        if (GainShown(device))
            Bar(device.Gain, centre.x - half.x + 0.9f * ts, "I2 GAIN", 0f, centre, half, ts, line);
        if (Time.unscaledTime < device.ContrastShownUntil)
            Bar(device.Contrast, centre.x + half.x - 0.9f * ts, "CONTRAST", 1f, centre, half, ts, line);

        // bottom left: the battery (full)
        float bx = left + 1.1f * ts, by = bottom + 0.35f * ts, bw = 1.1f * ts, bh = 0.45f * ts;
        Box(bx, by + bh, bw, line * 0.5f, 0.3f * ts);
        Box(bx, by - bh, bw, line * 0.5f, 0.3f * ts);
        Box(bx - bw, by, line * 0.5f, bh, 0.3f * ts);
        Box(bx + bw, by, line * 0.5f, bh, 0.3f * ts);
        Box(bx - bw - 0.12f * ts, by, 0.12f * ts, 0.2f * ts, 0.3f * ts);
        _paint = Charge;
        for (int k = 0; k < 4; k++)
            Box(bx - bw + (k + 0.5f) * (2f * bw / 4f), by, 0.18f * ts, bh - 0.16f * ts, 0.3f * ts);
        _paint = Own;

        m.SetTexture(FontId, _atlas);
        // atlas distance: alpha 0.5 on the outline, changing by 0.5 over the gradient scale (padding + 1) atlas texels
        m.SetVector(SdfId, new Vector4(2f * (_padding + 1f), 0f, 0f, 0f));
        // the overlay's cyan-white: a near-white core, a cyan glow a few pixels wide
        m.SetVector(CoreId, new Vector4(0.80f * strength, 1.00f * strength, 1.00f * strength, 0.22f * ts));
        m.SetVector(GlowId, new Vector4(0.10f * strength, 0.75f * strength, 1.00f * strength, 0.55f));
        Lay(cb, m, EnvgPass, width, height);
    }

    // (the gain turns the eyepieces' tubes down: over the screen it does nothing, and no bar says it does)
    private static bool GainShown(ThermalDevice device) => Time.unscaledTime < device.GainShownUntil && EyepieceLink.ClaimedNow;

    private static void Bar(float level, float x, string label, float align, Vector2 centre, Vector2 half, float ts, float line)
    {
        _paint = GainColour;
        float top = centre.y + 0.55f * half.y, bottom = centre.y - 0.45f * half.y;
        float wide = 0.32f * ts, mid = 0.5f * (top + bottom), tall = 0.5f * (top - bottom);
        Box(x, top, wide, line * 0.5f, 0.3f * ts);
        Box(x, bottom, wide, line * 0.5f, 0.3f * ts);
        Box(x - wide, mid, line * 0.5f, tall, 0.3f * ts);
        Box(x + wide, mid, line * 0.5f, tall, 0.3f * ts);
        float filled = 2f * (tall - 2f * line) * Mathf.Clamp01(level);
        if (filled > 0.5f)
            Box(x, bottom + 2f * line + 0.5f * filled, wide - 2f * line, 0.5f * filled, 0.25f * ts);
        int n = 0;
        Put(label, ref n);
        Text(n, align > 0.5f ? x + wide : x - wide, bottom - 1.2f * ts, 0.7f * ts, align);
        _paint = Own;
    }

    // ---- the ECOTI's mode, a moment after it is switched: two lines at the circle's middle ----
    private const float LabelFor = 1.6f, LabelFades = 0.4f;   // seconds, the last of them fading

    internal static void Label(CommandBuffer cb, Material m, int width, int height, Vector2 middle, float radius, ThermalDevice device)
    {
        float age = Time.unscaledTime - device.ModeChangedAt;
        if (age < 0f || age > LabelFor || !Prepare())
            return;
        _quads = 0;
        _paint = Own;
        float ts = Mathf.Max(8f, 0.065f * radius * height);   // (caps about 0.05 of the circle's radius, as in the maker's video)
        float x = middle.x * width, y = middle.y * height;
        int n = 0;
        Put(device.Mode.Written, ref n);
        Text(n, x, y + 0.15f * ts, ts, 0.5f);
        n = 0;
        Put(device.Mode.BlackHot ? "BLACK HOT" : "WHITE HOT", ref n);
        Text(n, x, y - 1.05f * ts, ts, 0.5f);
        m.SetTexture(LabelFontId, _atlas);
        m.SetVector(LabelSdfId, new Vector4(2f * (_padding + 1f), 0f, 0f, 0f));
        // x: strength, y: the glow's width (pixels)
        m.SetVector(LabelStyleId, new Vector4(age > LabelFor - LabelFades ? (LabelFor - age) / LabelFades : 1f, 0.2f * ts, 0f, 0f));
        Lay(cb, m, LabelPass, width, height);
    }

    // ---- the F-PANO's: a compass ring inside the thermal picture, top centre, its radius 0.064 of the tube's (as on the
    // maker's picture through the eyepiece), and the bars at the picture's sides ----
    internal static void Ring(CommandBuffer cb, Material m, Mesh quad, Camera camera, int width, int height, Vector4 at, Vector2 half, ThermalDevice device, float strength)
    {
        if (strength <= 0f || !Heading(camera, out float heading))
            return;
        float radius = Mathf.Max(at.z, 1e-3f), ring = 0.064f * radius;
        float above = Mathf.Max(half.y - ring - 0.035f * radius, 0f);
        cb.SetGlobalVector(HudId, new Vector4(at.x, at.y + above, ring, width / (float)Mathf.Max(height, 1)));
        cb.SetGlobalVector(HudBId, new Vector4(Mathf.RoundToInt(heading) % 360, 0f, strength, height));
        cb.DrawMesh(quad, Matrix4x4.identity, m, 0, RingPass);
        if (GainShown(device))
        {
            cb.SetGlobalVector(BarKindId, Vector4.zero);
            cb.SetGlobalVector(BarId, new Vector4(at.x - half.x, at.y, half.y, device.Gain));
            cb.DrawMesh(quad, Matrix4x4.identity, m, 0, BarPass);
        }
        if (Time.unscaledTime < device.ContrastShownUntil)
        {
            cb.SetGlobalVector(BarKindId, new Vector4(1f, 0f, 0f, 0f));
            cb.SetGlobalVector(BarId, new Vector4(at.x + half.x, at.y, half.y, device.Contrast));
            cb.DrawMesh(quad, Matrix4x4.identity, m, 0, BarPass);
        }
    }

    // the view's azimuth from the map's own north, 0 to 360, clockwise seen from above
    private static bool Heading(Camera camera, out float heading)
    {
        heading = 0f;
        LevelSettings? level = Singleton<LevelSettings>.Instance;
        if (level == null)
            return false;
        Transform t = camera.transform;
        Vector3 north = Vector3.ProjectOnPlane(level.NorthVector, Vector3.up), look = Vector3.ProjectOnPlane(t.forward, Vector3.up);
        // (looking straight down or up: the head's top shows the way it faces)
        if (look.sqrMagnitude < 0.01f)
            look = Vector3.ProjectOnPlane(t.forward.y < 0f ? t.up : -t.up, Vector3.up);
        if (look.sqrMagnitude < 1e-6f || north.sqrMagnitude < 1e-6f)
            return false;
        heading = Mathf.Repeat(Vector3.SignedAngle(north, look, Vector3.up), 360f);
        return true;
    }

    // ---- the mesh ----
    private static void Lay(CommandBuffer cb, Material m, int pass, int width, int height)
    {
        if (_quads == 0)
            return;
        if (_mesh == null)
        {
            _mesh = new Mesh { name = "Justachae device writing", hideFlags = HideFlags.HideAndDontSave };
            _mesh.MarkDynamic();
            var corners = new int[MostQuads * 6];
            for (int q = 0; q < MostQuads; q++)
            {
                int v = q * 4, i = q * 6;
                corners[i] = v; corners[i + 1] = v + 1; corners[i + 2] = v + 2;
                corners[i + 3] = v; corners[i + 4] = v + 2; corners[i + 5] = v + 3;
            }
            _mesh.vertices = Pos;
            _mesh.triangles = corners;
        }
        // into clip space (upside down: a texture's first row is its top in Direct3D); the quads left over drawn as nothing
        const float flip = -1f;
        int used = _quads * 4;
        for (int i = 0; i < used; i++)
        {
            Vector3 v = Pos[i];
            Pos[i] = new Vector3(v.x / width * 2f - 1f, flip * (v.y / height * 2f - 1f), v.z);
        }
        Array.Clear(Pos, used, Pos.Length - used);
        Pos.CopyTo((_pos ??= new Il2CppStructArray<Vector3>(Pos.Length)).AsSpan());
        Uv.CopyTo((_uv ??= new Il2CppStructArray<Vector2>(Uv.Length)).AsSpan());
        Aux.CopyTo((_aux ??= new Il2CppStructArray<Vector2>(Aux.Length)).AsSpan());
        Tint.CopyTo((_tint ??= new Il2CppStructArray<Color32>(Tint.Length)).AsSpan());
        _mesh.vertices = _pos;
        _mesh.uv = _uv;
        _mesh.uv2 = _aux;
        _mesh.colors32 = _tint;
        _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 4f);
        cb.DrawMesh(_mesh, Matrix4x4.identity, m, 0, pass);
        if (!_said)
        {
            _said = true;
            Plugin.Log?.LogInfo($"The device's writing is drawn ({_quads} quads).");
        }
    }

    private static void Quad(float x0, float y0, float x1, float y1, float s0, float s1, float z, Vector2 uv0, Vector2 uv1, Vector2 aux)
    {
        if (_quads >= MostQuads)
            return;
        int b = _quads++ * 4;
        Pos[b] = new Vector3(x0 - s0, y0, z); Uv[b] = uv0;
        Pos[b + 1] = new Vector3(x0 - s1, y1, z); Uv[b + 1] = new Vector2(uv0.x, uv1.y);
        Pos[b + 2] = new Vector3(x1 - s1, y1, z); Uv[b + 2] = uv1;
        Pos[b + 3] = new Vector3(x1 - s0, y0, z); Uv[b + 3] = new Vector2(uv1.x, uv0.y);
        for (int i = 0; i < 4; i++)
        {
            Aux[b + i] = aux;
            Tint[b + i] = _paint;
        }
    }

    // a line of text: x is its left, right or centre edge by align 0, 1, 0.5; y its baseline (pixels)
    private static void Text(int count, float x, float y, float size, float align)
    {
        float scale = size / _pointSize, width = 0f;
        for (int i = 0; i < count; i++)
            width += (Letters[Buf[i] & 255]?.Advance ?? 0f) * scale;
        float pen = x - width * align;
        for (int i = 0; i < count; i++)
        {
            if (Letters[Buf[i] & 255] is not { } g)
                continue;
            if (g.W > 0f && g.H > 0f)
            {
                float x0 = pen + (g.X - _padding) * scale, y1 = y + (g.Y + _padding) * scale;
                float x1 = x0 + (g.W + 2f * _padding) * scale, y0 = y1 - (g.H + 2f * _padding) * scale;
                Quad(x0, y0, x1, y1, (y0 - y) * _unslant, (y1 - y) * _unslant, 0f, new Vector2(g.U0, g.V0), new Vector2(g.U1, g.V1), new Vector2(scale, 0f));
            }
            pen += g.Advance * scale;
        }
    }

    // a solid bar (centre, half sizes in pixels) with room around it for its glow
    private static void Box(float cx, float cy, float hx, float hy, float glow)
    {
        float ex = hx + glow, ey = hy + glow;
        Quad(cx - ex, cy - ey, cx + ex, cy + ey, 0f, 0f, 1f + glow, new Vector2(-ex, -ey), new Vector2(ex, ey), new Vector2(hx, hy));
    }

    private static int Mod(int a, int m) => ((a % m) + m) % m;

    private static void Put(string s, ref int n)
    {
        foreach (char c in s)
            if (n < Buf.Length)
                Buf[n++] = c;
    }

    // a number with at least so many digits (leading zeros)
    private static void PutInt(int v, int digits, ref int n)
    {
        int len = 1;
        for (int t = v; t >= 10; t /= 10)
            len++;
        len = Mathf.Max(len, digits);
        for (int k = len - 1; k >= 0; k--)
        {
            if (n + k < Buf.Length)
                Buf[n + k] = (char)('0' + v % 10);
            v /= 10;
        }
        n = Mathf.Min(n + len, Buf.Length);
    }
}
