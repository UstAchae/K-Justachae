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
        Graphics.Blit(frame, around);
        around.GenerateMips();
        Texture rim = AssetBundle.LoadFromFile("D:/games/SPT-4.1.6/EscapeFromTarkov_Data/StreamingAssets/Windows/assets/systems/effects/opticsight/opticsightsmasks.bundle").LoadAllAssets<Texture2D>().First(t => t.name == "MaskWindow");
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
                    Picture(m, albedo, root, glassAt, along, radius, power, high * 0.001f, around, rim, $"../_build/housing_{key}_{power}x_{-high}.png");
                }
            Object.DestroyImmediate(root);
            bundle.Unload(true);
        }
        Debug.Log("HOUSING done");
    }

    static void Picture(Material m, Texture albedo, GameObject root, Transform glassAt, Vector3 along, float radius, float power, float high, Texture around, Texture rim, string file)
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
            if (!r.enabled && !glass) continue;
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
        for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) picture.SetPixel(x, y, Mathf.Abs(x - N / 2) < px && Mathf.Abs(y - N / 2) < py ? new Color(0.5f, 0.56f, 0.55f) : Color.black);
        picture.Apply();
        var to = new RenderTexture(N, N, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        cb.Blit(picture, to);
        cb.SetGlobalVector("_ClipOnBackAt", new Vector4(0f, high, away * tan, away * tan));
        cb.SetGlobalVector("_ClipOnBackSize", new Vector4(radius, pupil, wide * away, 0f));
        cb.SetGlobalTexture("_ClipOnBackPicture", back);
        cb.SetGlobalTexture("_ClipOnAround", around);
        cb.SetGlobalTexture("_ClipOnRim", rim);
        cb.Blit(Texture2D.blackTexture, to, m, 1);
        Graphics.ExecuteCommandBuffer(cb);
        cb.Release();
        // as the lens and the grading leave it: darker toward the rim, over a black of 9
        var small = new RenderTexture(N, N, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        Graphics.Blit(rim, small);
        Color[] dim = Read(small), p = Read(to);
        for (int i = 0; i < p.Length; i++)
        {
            float x = i % N - N / 2, y = i / N - N / 2, r = Mathf.Sqrt(x * x + y * y) / N;
            p[i] = r > 0.46f ? Color.black : p[i] * dim[i].a + new Color(0.04f, 0.035f, 0.027f);
            p[i].a = 1f;
        }
        var saved = new Texture2D(N, N, TextureFormat.RGBA32, false, true);
        saved.SetPixels(p);
        File.WriteAllBytes(file, saved.EncodeToPNG());
        back.Release();
    }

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
