using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Unity.exe -batchmode -quit -projectPath Unity -executeMethod DrawTest.Run : how much of its picture each pass fills
// when it is drawn by a Blit, and whether the heat comes back as it went in through Upscale's passes 4 and 6 (the way
// round DLSS). From the built bundle, as the game loads it.
public static class DrawTest
{
    const int N = 64;
    static readonly Color Before = new Color(-77f, -77f, -77f, -77f);

    static RenderTexture Rt() { var t = new RenderTexture(N, N, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point }; t.Create(); return t; }

    static Color[] Read(RenderTexture t)
    {
        var was = RenderTexture.active;
        RenderTexture.active = t;
        var r = new Texture2D(N, N, TextureFormat.RGBAFloat, false, true);
        r.ReadPixels(new Rect(0, 0, N, N), 0, 0);
        RenderTexture.active = was;
        var p = r.GetPixels();
        Object.DestroyImmediate(r);
        return p;
    }

    static void Draw(Texture from, RenderTexture to, Material m, int pass)
    {
        var cb = new CommandBuffer();
        cb.SetRenderTarget(to);
        cb.ClearRenderTarget(false, true, Before);
        cb.Blit(from, to, m, pass);
        Graphics.ExecuteCommandBuffer(cb);
        cb.Release();
    }

    public static void Run()
    {
        var bundle = AssetBundle.LoadFromFile(Path.GetFullPath("../_build/bundle/justachae.bundle"));
        var log = new StringBuilder();
        var source = new Texture2D(N, N, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point };
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float h = 0.10f + 0.10f * x / N + 0.05f * y / N;
                source.SetPixel(x, y, new Color(h, 0f, 0f, h));
            }
        source.Apply();
        RenderTexture to = Rt(), back = Rt();
        foreach (Shader shader in bundle.LoadAllAssets<Shader>())
        {
            var m = new Material(shader);
            var part = new StringBuilder();
            for (int pass = 0; pass < m.passCount; pass++)
            {
                Draw(source, to, m, pass);
                int filled = 0;
                foreach (Color c in Read(to))
                    if (c.r != Before.r || c.g != Before.g || c.b != Before.b || c.a != Before.a) filled++;
                if (filled != N * N) part.Append(' ').Append(pass).Append(':').Append(100 * filled / (N * N)).Append('%');
            }
            log.AppendLine("DRAWTEST " + shader.name + " " + m.passCount + " passes, not filling:" + part);
        }
        var up = new Material(bundle.LoadAsset<Shader>("Assets/Shaders/Upscale.shader"));
        up.SetVector("_EnvgUpRange", new Vector4(0.10f, 1f / 0.15f, 0f, 0f));
        up.SetVector("_EnvgUpEnds", new Vector4(-0.1f, 0.36f, 0f, 0f));
        up.SetTexture("_EnvgUpRaw", source);
        Draw(source, to, up, 4);
        foreach (int pass in new[] { 1, 6 })
        {
            Draw(to, back, up, pass);
            Color[] a = source.GetPixels(), b = Read(back);
            float worst = 0f; int right = 0;
            for (int i = 0; i < a.Length; i++)
            {
                float off = Mathf.Max(Mathf.Abs(a[i].r - b[i].r), Mathf.Abs(a[i].a - b[i].a));
                worst = Mathf.Max(worst, off);
                if (off < 0.001f) right++;
            }
            log.AppendLine("DRAWTEST there and back by pass " + pass + ": " + 100 * right / a.Length + "% of the points right, the worst off by " + worst);
        }
        Debug.Log(log.ToString());
        bundle.Unload(true);
    }
}
