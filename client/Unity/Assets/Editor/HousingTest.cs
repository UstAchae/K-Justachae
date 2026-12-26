using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Unity.exe -batchmode -quit -projectPath Unity -executeMethod HousingTest.Run : the real clip-ons as a day scope behind them
// sees them, by ClipOnBack's passes and the client's own reckoning (ClipOnBack.cs, Place and DrawBody), into _build/housing_*.png.
// _build/around.png: a frame of the game's, for the light around. The game must be closed.
public static class HousingTest
{
    public static void Run()
    {
        AssetBundle shaders = AssetBundle.LoadFromFile(Path.GetFullPath("../_build/bundle/justachae.bundle"));
        var m = new Material(shaders.LoadAsset<Shader>("Assets/Shaders/ClipOnBack.shader"));
        var frame = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        frame.LoadImage(File.ReadAllBytes("../_build/around.png"));
        var around = new RenderTexture(256, 256, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { useMipMap = true, autoGenerateMips = false };
        around.Create();
        // (the frame as it is before the grading, where the client takes it)
        var before = new Texture2D(frame.width, frame.height, TextureFormat.RGBAFloat, false, true);
        before.SetPixels(frame.GetPixels().Select(c => new Color(Ungraded(c.r, 0), Ungraded(c.g, 1), Ungraded(c.b, 2), 1f)).ToArray());
        before.Apply();
        Graphics.Blit(before, around);
        around.GenerateMips();
        Texture rim = AssetBundle.LoadFromFile("D:/games/SPT-4.1.6/EscapeFromTarkov_Data/StreamingAssets/Windows/assets/systems/effects/opticsight/opticsightsmasks.bundle").LoadAllAssets<Texture2D>().First(t => t.name == "MaskWindow");
        // the world as the scope's camera has it: a part of the frame with no gun in it, 31 degrees high
        World = new Texture2D(688, 688, TextureFormat.RGBAFloat, false, true) { wrapMode = TextureWrapMode.Clamp };
        World.SetPixels(before.GetPixels(0, frame.height - 300 - 688, 688, 688));
        World.Apply();
        rim.wrapMode = TextureWrapMode.Clamp;
        foreach (string key in new[] { "utc", "pvs27", "pvs30" })
        {
            AssetBundle bundle = AssetBundle.LoadFromFile(Path.GetFullPath("../../build/Justachae/bundles/ustachae_clipons/" + key + ".bundle"));
            GameObject root = Object.Instantiate(bundle.LoadAllAssets<GameObject>().First(g => g.transform.parent == null));
            root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            // (the game's own shader is not here, nor then what its material holds: read from what was saved)
            Texture albedo = Albedo(root);
            Transform glassAt = root.GetComponentsInChildren<Transform>(true).First(t => t.name == "eyepiece_glass");
            Vector3 along = -glassAt.up;
            float radius = 0.01654f * glassAt.lossyScale.x;
            Debug.Log("HOUSING " + key + " glass at " + glassAt.position.ToString("F4") + " along " + along.ToString("F2") + " radius " + radius);
            foreach (float power in new[] { 0.8f, 3f, 6f })
                foreach (float high in new[] { 0f, -4.8f, -17.8f })
                {
                    Picture(m, albedo, root, glassAt, along, radius, power, high * 0.001f, around, rim, Vector2.zero, $"../_build/housing_{key}_{power}x_{-high}.png");
                    if (high == -4.8f) Picture(m, albedo, root, glassAt, along, radius, power, high * 0.001f, around, rim, new Vector2(0.2f, -0.13f), $"../_build/housing_{key}_{power}x_swayed.png");
                }
            // and where it is three times as light; and with no clip-on (its housing nothing)
            var lit = new RenderTexture(256, 256, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { useMipMap = true, autoGenerateMips = false };
            Texture2D dim = World;
            World = new Texture2D(688, 688, TextureFormat.RGBAFloat, false, true) { wrapMode = TextureWrapMode.Clamp };
            World.SetPixels(dim.GetPixels().Select(c => c * 3f).ToArray());
            World.Apply();
            var more = new Texture2D(before.width, before.height, TextureFormat.RGBAFloat, false, true);
            more.SetPixels(before.GetPixels().Select(c => c * 3f).ToArray());
            more.Apply();
            Graphics.Blit(more, lit);
            lit.GenerateMips();
            foreach (float high in new[] { -4.8f, -17.8f })
                Picture(m, albedo, root, glassAt, along, radius, 0.8f, high * 0.001f, lit, rim, Vector2.zero, $"../_build/housing_{key}_lit_{-high}.png");
            Picture(m, albedo, root, glassAt, along, radius, 0.8f, -0.0048f, lit, rim, new Vector2(0.2f, -0.13f), $"../_build/housing_{key}_lit_swayed.png");
            Bare = true;
            Picture(m, albedo, root, glassAt, along, radius, 0.8f, 1f, lit, rim, Vector2.zero, $"../_build/housing_{key}_lit_bare.png");
            World = dim;
            Picture(m, albedo, root, glassAt, along, radius, 0.8f, 1f, around, rim, Vector2.zero, $"../_build/housing_{key}_0.8x_bare.png");
            Bare = false;
            Object.DestroyImmediate(root);
            bundle.Unload(true);
        }
        Debug.Log("HOUSING done");
    }

    static void Picture(Material m, Texture albedo, GameObject root, Transform glassAt, Vector3 along, float radius, float power, float high, Texture around, Texture rim, Vector2 sway, string file)
    {
        const int N = 512;
        float field = 25f / power, tan = Mathf.Tan(field * 0.5f * Mathf.Deg2Rad), behind = 0.044f;
        float away = behind + 0.045f / Mathf.Max(power * power, 1f), pupil = Mathf.Min(0.0025f * Mathf.Max(power, 1f), 0.012f);
        float wide = tan + pupil / away;
        Vector3 from = glassAt.position - along * away + Vector3.up * high;
        var back = new RenderTexture(256, 256, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { useMipMap = true, autoGenerateMips = false, filterMode = FilterMode.Trilinear };
        back.Create();
        var cb = new CommandBuffer();
        cb.SetRenderTarget(back);
        cb.ClearRenderTarget(true, true, Color.clear);
        cb.SetViewProjectionMatrices(Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.TRS(from, Quaternion.LookRotation(along, Vector3.up), Vector3.one).inverse, Matrix4x4.Perspective(2f * Mathf.Atan(wide) * Mathf.Rad2Deg, 1f, 0.004f, 1f));
        cb.SetGlobalVector("_ClipOnBackUp", Vector3.up);
        cb.SetGlobalVector("_ClipOnBackOut", -along);
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(false))
        {
            bool glass = r.transform == glassAt;
            if (Bare || (!r.enabled && !glass)) continue;
            for (int i = 0; i < r.sharedMaterials.Length; i++)
            {
                Material own = r.sharedMaterials[i];
                if (own == null || (!glass && own.shader.name.StartsWith("UstAchae/"))) { Debug.Log("HOUSING left out " + r.name + " " + (own == null ? "-" : own.shader.name)); continue; }
                var paint = new Material(m);
                if (!glass) paint.SetTexture("_MainTex", albedo);
                Color c = glass ? Color.white : new Color(0.838f, 0.838f, 0.838f);
                c.a = glass ? 0f : 1f;
                paint.SetColor("_Color", c);
                cb.DrawRenderer(r, paint, i, 0);
            }
        }
        cb.GenerateMips(back);
        // the thermal's picture: 6 by 4.5 degrees
        var picture = new Texture2D(N, N, TextureFormat.RGBAFloat, false, true);
        float px = Mathf.Tan(3f * Mathf.Deg2Rad) / tan * N / 2, py = Mathf.Tan(2.25f * Mathf.Deg2Rad) / tan * N / 2;
        for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) picture.SetPixel(x, y, Mathf.Abs(x - N / 2) < px && Mathf.Abs(y - N / 2) < py ? new Color(Ungraded(0.6f, 0), Ungraded(0.67f, 1), Ungraded(0.66f, 2)) : Color.black);
        picture.Apply();
        var to = new RenderTexture(N, N, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        cb.Blit(picture, to);
        cb.SetGlobalVector("_ClipOnBackAt", new Vector4(0f, high, away * tan, away * tan));
        cb.SetGlobalVector("_ClipOnBackSize", new Vector4(radius, pupil, wide * away, 0f));
        cb.SetGlobalTexture("_ClipOnBackPicture", back);
        cb.SetGlobalTexture("_ClipOnAround", around);
        cb.SetGlobalTexture("_ClipOnWorld", World);
        cb.Blit(Texture2D.blackTexture, to, m, 1);
        Graphics.ExecuteCommandBuffer(cb);
        cb.Release();
        // as the lens and the grading leave it: the lens's window (0.85 of the picture's width, measured on the screenshots of
        // 2026-12-26) stays with the lens, which sways against the picture; then the hideout's own grading
        var small = new RenderTexture(N, N, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        Vector2 scale = Vector2.one / 0.85f;
        Graphics.Blit(rim, small, scale, (Vector2.one - scale) * 0.5f - Vector2.Scale(sway, scale));
        Color[] dim = Read(small), p = Read(to);
        for (int i = 0; i < p.Length; i++)
        {
            float d = dim[i].a;
            p[i] = new Color(Graded(p[i].r * d, 0), Graded(p[i].g * d, 1), Graded(p[i].b * d, 2), 1f);
        }
        var saved = new Texture2D(N, N, TextureFormat.RGBA32, false, true);
        saved.SetPixels(p);
        File.WriteAllBytes(file, saved.EncodeToPNG());
        back.Release();
    }

    // The hideout's grading as read in the game on 2026-12-26: greys given (4u^2 at u = (16i + 8.5) / 256) and what came.
    static readonly float[][] Curve = {
        new[] { .040f, .042f, .082f, .215f, .492f, .697f, .820f, .893f, .930f, .952f, .965f, .973f, .979f, .983f, .987f, .989f },
        new[] { .038f, .038f, .073f, .207f, .502f, .740f, .861f, .921f, .956f, .975f, .981f, .991f, .994f, .996f, .997f, .999f },
        new[] { .021f, .021f, .050f, .167f, .479f, .717f, .839f, .907f, .943f, .962f, .976f, .985f, .988f, .993f, .997f, .997f } };
    static float Graded(float v, int c)
    {
        float at = Mathf.Clamp((Mathf.Sqrt(Mathf.Max(v, 0f) / 4f) * 256f - 8.5f) / 16f, 0f, 14.999f);
        return Mathf.Lerp(Curve[c][(int)at], Curve[c][(int)at + 1], at - (int)at);
    }
    static float Ungraded(float seen, int c)
    {
        float low = 0f, high = 2f;
        for (int i = 0; i < 20; i++) { float mid = (low + high) * 0.5f; if (Graded(mid, c) < seen) low = mid; else high = mid; }
        return low;
    }

    static Texture2D World;
    static bool Bare;

    static Texture Albedo(GameObject root)
    {
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            foreach (Material own in r.sharedMaterials)
            {
                if (own == null) continue;
                SerializedProperty all = new SerializedObject(own).FindProperty("m_SavedProperties.m_TexEnvs");
                for (int i = 0; i < all.arraySize; i++)
                {
                    SerializedProperty one = all.GetArrayElementAtIndex(i);
                    if (one.FindPropertyRelative("first").stringValue == "_MainTex" && one.FindPropertyRelative("second.m_Texture").objectReferenceValue is Texture found)
                        return found;
                }
            }
        throw new System.Exception("no texture");
    }

    static Color[] Read(RenderTexture t)
    {
        RenderTexture.active = t;
        var r = new Texture2D(t.width, t.height, TextureFormat.RGBAFloat, false, true);
        r.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0);
        return r.GetPixels();
    }
}
