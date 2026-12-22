using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TextCore;

namespace EcotiFusion;

// The ECOTI's mode, shown a moment in the middle of its circle when it is switched (as on the real one, in its maker's
// video: "FULL THERM / BLACK HOT", "OUTLINE / WHITE HOT"), in the tube's own colour with a little glow, then gone. Text
// from one of the game's own TextMeshPro fonts (its signed-distance atlas), as the ENVG-B's symbology. One mesh, built
// from reused lists only while the label shows.
internal static class EcotiText
{
    private const float Shown = 1.6f, FadeOut = 0.4f;   // seconds the label stays, the last of them fading
    private static float _since = -10f;
    private static TMP_FontAsset? _font;
    private static bool _fontTried;
    private static Mesh? _mesh;
    private static readonly List<Vector3> _pos = new List<Vector3>(256);
    private static readonly List<Vector2> _uv = new List<Vector2>(256), _aux = new List<Vector2>(256);
    private static readonly List<int> _tris = new List<int>(384);
    private static readonly List<Color32> _tint = new List<Color32>(256);
    private static readonly Color32 _paint = new Color32(0, 0, 0, 0);
    private static float _unslant;
    private static readonly char[] _buf = new char[24];
    private static bool _logged;
    private static readonly int FontId = Shader.PropertyToID("_EcotiTextFont");
    private static readonly int SdfId = Shader.PropertyToID("_EcotiTextSdf");
    private static readonly int StyleId = Shader.PropertyToID("_EcotiTextStyle");
    internal const int Pass = 24;
    private const string Chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ ";

    internal static void ModeChanged() => _since = Time.unscaledTime;

    // The font found and its glyphs added once the raid's world is made (its loading screen): done on the first
    // frame the display was drawn, the search over every loaded font and the glyphs rasterised into the dynamic ones
    // made that frame 112 ms (the first flip-down's trace, 2026-12-22 15:55).
    internal static void Prepare()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        bool ok = EnsureFont();
        EnvgFusionPlugin.Log?.LogInfo("ECOTI: the display's font " + (ok ? "ready" : "not found") + " in " + clock.Elapsed.TotalMilliseconds.ToString("F1") + " ms, as the raid loads");
    }

    private static bool EnsureFont()
    {
        if (_font != null)
            return true;
        if (_fontTried)
            return false;
        _fontTried = true;
        try
        {
            // the game's own fonts (loaded with its UI): one that has every glyph the symbology needs, a plain one first
            TMP_FontAsset? best = null;
            int bestScore = -1;
            foreach (TMP_FontAsset f in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
            {
                if (f == null || f.atlasTexture == null)
                    continue;
                if (f.atlasPopulationMode == AtlasPopulationMode.Dynamic)
                    f.TryAddCharacters(Chars, out string _);
                int have = 0;
                foreach (char c in Chars)
                    if (f.characterLookupTable.ContainsKey(c))
                        have++;
                string n = f.name.ToLowerInvariant();
                // never one the game marks as not for use, an upright face before an italic one, a regular weight
                if (n.Contains("don't use") || n.Contains("dont use") || n.Contains("do not use"))
                    continue;
                int score = have * 10 + (n.Contains("bender") ? 5 : 0) + (n.Contains("italic") || n.Contains("oblique") ? 0 : 4)
                    + (n.Contains("bold") || n.Contains("black") ? 0 : 2);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = f;
                }
            }
            _font = best;
            // an italic face (when the game has no upright one): about 12 degrees of slant taken back
            _unslant = _font != null && (_font.name.ToLowerInvariant().Contains("italic") || _font.name.ToLowerInvariant().Contains("oblique")) ? 0.21f : 0f;
            EnvgFusionPlugin.Log?.LogInfo(_font != null
                ? "ECOTI mode label font: " + _font.name + " (" + bestScore / 10 + " of " + Chars.Length + " glyphs, padding " + _font.atlasPadding + ", " + _font.atlasRenderMode + ", point size " + _font.faceInfo.pointSize + (_unslant > 0f ? ", italic drawn upright" : "") + ")"
                : "ECOTI mode label: no TextMeshPro font found, no symbology");
        }
        catch (System.Exception e)
        {
            EnvgFusionPlugin.Log?.LogWarning("ECOTI mode label font failed: " + e.Message);
        }
        return _font != null;
    }

    // the label for this frame, if it shows: the mode's two lines at the circle's centre (pixels), the text's em in pixels
    internal static void Draw(CommandBuffer cb, Material m, RenderTexture dest, Vector2 centreUv, float radiusUv, string mode)
    {
        float age = Time.unscaledTime - _since;
        if (age < 0f || age > Shown || !EnsureFont() || _font == null)
            return;
        float strength = age > Shown - FadeOut ? (Shown - age) / FadeOut : 1f;
        _mesh ??= new Mesh { name = "Justachae ECOTI mode label" };
        _mesh.MarkDynamic();
        _pos.Clear(); _uv.Clear(); _aux.Clear(); _tris.Clear(); _tint.Clear();
        float w = dest.width, h = dest.height;
        float ts = Mathf.Max(8f, 0.065f * radiusUv * h);   // (caps about 0.05 of the circle's radius, as in the maker's video)
        float cx = centreUv.x * w, cy = centreUv.y * h;
        string first = mode == EnvgFusionPlugin.ShowOutlineWhite || mode == EnvgFusionPlugin.ShowOutlineBlack ? "OUTLINE"
            : mode == EnvgFusionPlugin.ShowPatrolWhite || mode == EnvgFusionPlugin.ShowPatrolBlack ? "PATROL" : "FULL THERM";
        string second = EnvgFusionPlugin.IsBlackHot(mode) ? "BLACK HOT" : "WHITE HOT";
        int n = 0;
        foreach (char c in first) _buf[n++] = c;
        Text(_buf, n, cx, cy + 0.15f * ts, ts, 0.5f);
        n = 0;
        foreach (char c in second) _buf[n++] = c;
        Text(_buf, n, cx, cy - 1.05f * ts, ts, 0.5f);
        // into clip space (upside down where a texture's first row is its top)
        float flip = SystemInfo.graphicsUVStartsAtTop ? -1f : 1f;
        for (int i = 0; i < _pos.Count; i++)
        {
            Vector3 v = _pos[i];
            _pos[i] = new Vector3(v.x / w * 2f - 1f, flip * (v.y / h * 2f - 1f), v.z);
        }
        _mesh.Clear();
        _mesh.SetVertices(_pos);
        _mesh.SetUVs(0, _uv);
        _mesh.SetUVs(1, _aux);
        _mesh.SetColors(_tint);
        _mesh.SetTriangles(_tris, 0, false);
        _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 4f);
        m.SetTexture(FontId, _font.atlasTexture);
        m.SetVector(SdfId, new Vector4(2f * (_font.atlasPadding + 1f), 0f, 0f, 0f));
        // x: strength, y: the glow's width (pixels)
        m.SetVector(StyleId, new Vector4(strength, 0.2f * ts, 0f, 0f));
        cb.DrawMesh(_mesh, Matrix4x4.identity, m, 0, Pass);
        if (!_logged)
        {
            _logged = true;
            EnvgFusionPlugin.Log?.LogInfo("ECOTI mode label drawn (" + first + " / " + second + ", text " + ts.ToString("F0") + " px)");
        }
    }

    // a line of text: x is its left, right or centre edge by align 0, 1, 0.5; y its baseline (pixels)
    private static void Text(char[] s, int count, float x, float y, float size, float align)
    {
        TMP_FontAsset font = _font!;
        FaceInfo face = font.faceInfo;
        float scale = size / Mathf.Max(face.pointSize, 1f);
        float pad = font.atlasPadding;
        float aw = font.atlasWidth, ah = font.atlasHeight;
        float width = 0f;
        for (int i = 0; i < count; i++)
            if (font.characterLookupTable.TryGetValue(s[i], out TMP_Character ch) && ch.glyph != null)
                width += ch.glyph.metrics.horizontalAdvance * scale;
        float pen = x - width * align;
        for (int i = 0; i < count; i++)
        {
            if (!font.characterLookupTable.TryGetValue(s[i], out TMP_Character ch) || ch.glyph == null)
                continue;
            Glyph g = ch.glyph;
            GlyphMetrics gm = g.metrics;
            GlyphRect r = g.glyphRect;
            if (r.width > 0 && r.height > 0)
            {
                float x0 = pen + (gm.horizontalBearingX - pad) * scale;
                float y1 = y + (gm.horizontalBearingY + pad) * scale;
                float x1 = x0 + (r.width + 2f * pad) * scale;
                float y0 = y1 - (r.height + 2f * pad) * scale;
                float u0 = (r.x - pad) / aw, v0 = (r.y - pad) / ah, u1 = (r.x + r.width + pad) / aw, v1 = (r.y + r.height + pad) / ah;
                int b = _pos.Count;
                float s0 = (y0 - y) * _unslant, s1 = (y1 - y) * _unslant;
                _pos.Add(new Vector3(x0 - s0, y0, 0f)); _uv.Add(new Vector2(u0, v0)); _aux.Add(new Vector2(scale, 0f));
                _pos.Add(new Vector3(x0 - s1, y1, 0f)); _uv.Add(new Vector2(u0, v1)); _aux.Add(new Vector2(scale, 0f));
                _pos.Add(new Vector3(x1 - s1, y1, 0f)); _uv.Add(new Vector2(u1, v1)); _aux.Add(new Vector2(scale, 0f));
                _pos.Add(new Vector3(x1 - s0, y0, 0f)); _uv.Add(new Vector2(u1, v0)); _aux.Add(new Vector2(scale, 0f));
                _tint.Add(_paint); _tint.Add(_paint); _tint.Add(_paint); _tint.Add(_paint);
                _tris.Add(b); _tris.Add(b + 1); _tris.Add(b + 2); _tris.Add(b); _tris.Add(b + 2); _tris.Add(b + 3);
            }
            pen += gm.horizontalAdvance * scale;
        }
    }

}
