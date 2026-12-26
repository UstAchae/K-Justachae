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

    static RenderTexture One() { var t = new RenderTexture(1, 1, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point }; t.Create(); return t; }

    static Color Pixel(RenderTexture t)
    {
        var was = RenderTexture.active;
        RenderTexture.active = t;
        var r = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
        r.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
        RenderTexture.active = was;
        return r.GetPixel(0, 0);
    }

    static float Mean(RenderTexture t, out float least, out float most)
    {
        float sum = 0f; least = 1e9f; most = -1e9f;
        var all = Read(t);
        foreach (Color c in all) { sum += c.g; least = Mathf.Min(least, c.g); most = Mathf.Max(most, c.g); }
        return sum / all.Length;
    }

    // The tube: brighter with light and gain, noisy; its blur keeps the mean. The thermal: warm above cold in white hot, the
    // other way round in black hot, dark outside the sensor.
    static void ClipOns(AssetBundle bundle, StringBuilder log, Texture2D source, RenderTexture to, RenderTexture back)
    {
        var tube = new Material(bundle.LoadAsset<Shader>("Assets/Shaders/ClipOnTube.shader"));
        Shader.SetGlobalVector("_ClipOnPicture", new Vector4(1f / N, 1f / N, N, N));
        Shader.SetGlobalVector("_ClipOnTubeTint", new Vector4(0.39f, 1f, 0.27f, 1f));
        Shader.SetGlobalVector("_ClipOnTubeSpectral", new Vector4(0.45f, 0.45f, 0.10f, 0f));
        // the supply: from a dark, a middling and a bright scene; the share, and what the screen's mean comes to
        var light = new RenderTexture(256, 256, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { useMipMap = true, autoGenerateMips = false };
        light.Create();
        RenderTexture dot = One(), next = One();
        var rows = new RenderTexture(64, 16, 0, RenderTextureFormat.RHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
        var screens = new RenderTexture(64, 1, 0, RenderTextureFormat.RHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
        foreach (float bright in new[] { 0.001f, 0.05f, 2f })
        {
            var even = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
            even.SetPixel(0, 0, new Color(bright, bright, bright, 1f));
            even.Apply();
            Graphics.Blit(even, light);
            light.GenerateMips();
            Shader.SetGlobalVector("_ClipOnSupplyBy", new Vector4(30f, 1f, 1f, 1f));
            Graphics.Blit(light, rows, tube, 2);
            Graphics.Blit(rows, screens, tube, 3);
            Shader.SetGlobalTexture("_ClipOnScreens", screens);
            Graphics.Blit(dot, next, tube, 4);
            Color c = Pixel(next);
            log.AppendLine("DRAWTEST supply at light " + bright + ": share " + c.r + ", screen " + (1f - Mathf.Exp(-bright * 30f * c.r)));
        }
        Shader.SetGlobalVector("_ClipOnSupplyBy", new Vector4(30f, 0f, 0.5f, 0.5f));
        Graphics.Blit(next, dot, tube, 4);
        log.AppendLine("DRAWTEST supply without weighing keeps " + Pixel(dot).r);
        Shader.SetGlobalTexture("_ClipOnSupply", Texture2D.whiteTexture);
        float a, b;
        foreach (float gain in new[] { 0f, 5f, 30f })
        {
            Shader.SetGlobalVector("_ClipOnTubeParams", new Vector4(gain, 1f, 1.5f, 3.2f));
            Draw(source, to, tube, 0);
            float mean = Mean(to, out a, out b);
            log.AppendLine("DRAWTEST tube, gain " + gain + ": mean " + mean + " from " + a + " to " + b);
        }
        Shader.SetGlobalVector("_ClipOnBlur", new Vector4(4f, 0.39f, 0f, 0f));
        Draw(to, back, tube, 1);
        float soft = Mean(back, out a, out b);
        log.AppendLine("DRAWTEST tube blurred: mean " + soft + " from " + a + " to " + b);
        var heat = new Material(bundle.LoadAsset<Shader>("Assets/Shaders/ClipOnThermal.shader"));
        var degrees = new Texture2D(N, N, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point };
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
                degrees.SetPixel(x, y, new Color(x < N / 2 ? 0f : 2f, 0f, 0f, 0f));
        degrees.Apply();
        Shader.SetGlobalVector("_ClipOnSensor", new Vector4(0f, 0f, 1f / N, 1f / N));
        Shader.SetGlobalTexture("_ClipOnBefore", Texture2D.blackTexture);
        Draw(degrees, to, heat, 1);
        Color[] seen = Read(to);
        log.AppendLine("DRAWTEST sensor: cold " + seen[N * N / 2 + 8].r + " warm " + seen[N * N / 2 + N - 8].r);
        // the gain control: a ramp of 0 to 2 degrees with a tenth of people (19) in it
        var ramp = new Texture2D(N, N, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point };
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
                ramp.SetPixel(x, y, new Color(y < 6 ? 19f : 2f * (x + 0.5f) / N, 0f, 0f, 0f));
        ramp.Apply();
        var counts = new RenderTexture(N, 1, 0, RenderTextureFormat.RHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
        counts.Create();
        Shader.SetGlobalVector("_ClipOnMeter", new Vector4(1f, 1f, 0f, 0f));
        Draw(ramp, to, heat, 4);
        Graphics.Blit(to, counts, heat, 5);
        Shader.SetGlobalTexture("_ClipOnCounts", counts);
        Shader.SetGlobalVector("_ClipOnGainBy", new Vector4(1f, 1f, 0f, 0f));
        Graphics.Blit(dot, next, heat, 6);
        log.AppendLine("DRAWTEST gain control (middle 1.00, span 2.07 wanted): " + Pixel(next).r + ", " + Pixel(next).g);
        Shader.SetGlobalTexture("_ClipOnGain", next);
        Shader.SetGlobalTexture("_ClipOnAround", Texture2D.blackTexture);
        // (the picture 16 degrees high and wide, the sensor 6 by 4.5)
        float wide = Mathf.Tan(8f * Mathf.Deg2Rad);
        Shader.SetGlobalVector("_ClipOnAcross", new Vector4(wide, 0f, 0f, 0f));
        Shader.SetGlobalVector("_ClipOnUpright", new Vector4(0f, wide, 0f, 0f));
        Shader.SetGlobalVector("_ClipOnAlong", new Vector4(0f, 0f, 1f, 0f));
        for (int hot = 0; hot < 2; hot++)
        {
            Shader.SetGlobalVector("_ClipOnLevel", new Vector4(0f, 0f, 1f, 0f));
            Shader.SetGlobalVector("_ClipOnField", new Vector4(Mathf.Tan(3f * Mathf.Deg2Rad), Mathf.Tan(2.25f * Mathf.Deg2Rad), hot, 0f));
            Draw(degrees, to, heat, 2);
            seen = Read(to);
            int row = N * N / 2;
            log.AppendLine("DRAWTEST display, black hot " + hot + ": outside " + seen[row + 4].g + " cold " + seen[row + N / 2 - 8].g + " warm " + seen[row + N / 2 + 8].g + " blue " + seen[row + N / 2 + 8].b);
        }
    }

    // The housing's back: a box high on the device must be high in its picture, seen from behind; the light let through must fall
    // as the scope goes off the axis; and greys put through a grading's curve must come back.
    static void Back(AssetBundle bundle, StringBuilder log)
    {
        var m = new Material(bundle.LoadAsset<Shader>("Assets/Shaders/ClipOnBack.shader"));
        var back = new RenderTexture(128, 128, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { useMipMap = true, autoGenerateMips = false, filterMode = FilterMode.Trilinear };
        back.Create();
        const float spans = 0.064f;
        GameObject Box(Vector3 at, Vector3 size, Color c)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.transform.position = at;
            g.transform.localScale = size;
            g.GetComponent<Renderer>().sharedMaterial = new Material(m) { color = c };
            return g;
        }
        // seen along +Z: a grey housing 70 mm across, a red block above, a green one to the right
        var boxes = new[] { Box(Vector3.zero, new Vector3(0.07f, 0.07f, 0.02f), Color.gray), Box(new Vector3(0f, 0.045f, 0f), new Vector3(0.02f, 0.02f, 0.02f), Color.red), Box(new Vector3(0.045f, 0f, 0f), new Vector3(0.02f, 0.02f, 0.02f), Color.green) };
        var cb = new CommandBuffer();
        cb.SetRenderTarget(back);
        cb.ClearRenderTarget(true, true, Color.clear);
        cb.SetViewProjectionMatrices(Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.TRS(new Vector3(0f, 0f, -0.1f), Quaternion.identity, Vector3.one).inverse, Matrix4x4.Ortho(-spans, spans, -spans, spans, 0.01f, 0.5f));
        cb.SetGlobalVector("_ClipOnBackUp", Vector3.up);
        cb.SetGlobalVector("_ClipOnBackOut", Vector3.back);
        foreach (GameObject g in boxes) cb.DrawRenderer(g.GetComponent<Renderer>(), g.GetComponent<Renderer>().sharedMaterial, 0, 0);
        cb.GenerateMips(back);
        Graphics.ExecuteCommandBuffer(cb);
        cb.Release();
        foreach (GameObject g in boxes) Object.DestroyImmediate(g);
        // read as the pass reads it
        RenderTexture seen = Rt();
        Graphics.Blit(back, seen);
        Color[] p = Read(seen);
        Color At(float x, float y) => p[(int)((y / spans * 0.5f + 0.5f) * N) * N + (int)((x / spans * 0.5f + 0.5f) * N)];
        log.AppendLine("DRAWTEST back: above " + At(0f, 0.05f) + ", right " + At(0.05f, 0f) + ", below " + At(0f, -0.05f) + ", middle " + At(0f, 0f));

        var light = new RenderTexture(256, 256, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { useMipMap = true, autoGenerateMips = false };
        light.Create();
        var even = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
        even.SetPixel(0, 0, new Color(0.3f, 0.3f, 0.3f, 1f));
        even.Apply();
        Graphics.Blit(even, light);
        light.GenerateMips();
        Shader.SetGlobalTexture("_ClipOnAround", light);
        Shader.SetGlobalTexture("_ClipOnBackPicture", back);
        // the UTC's eyepiece (16.5 mm) before a 1-6x24, at 1x, 3x and 6x; the scope higher by so many mm
        foreach (float power in new[] { 1f, 3f, 6f })
            foreach (float high in new[] { 0f, 3f, 6f, 10f, 13f, 20f, 28f })
            {
                float away = 0.08f + 0.06f / (power * power), tan = Mathf.Tan(12.5f / power * Mathf.Deg2Rad);
                Shader.SetGlobalVector("_ClipOnBackAt", new Vector4(0f, high * 0.001f, away * tan, away * tan));
                Shader.SetGlobalVector("_ClipOnBackSize", new Vector4(0.0165f, Mathf.Min(0.0025f * power, 0.012f), spans, 0f));
                RenderTexture to = Rt();
                float[] tell = new float[6];
                for (int white = 0; white < 2; white++)
                {
                    var c = new CommandBuffer();
                    c.SetRenderTarget(to);
                    c.ClearRenderTarget(false, true, white == 1 ? Color.white : Color.clear);
                    c.Blit(Texture2D.blackTexture, to, m, 1);
                    Graphics.ExecuteCommandBuffer(c);
                    c.Release();
                    Color[] q = Read(to);
                    int k = 0;
                    foreach (int row in new[] { N / 8, N / 2, N - N / 8 }) { tell[k + 3 * white] = q[row * N + N / 2].g; k++; }
                }
                log.AppendLine($"DRAWTEST back {power}x, {high} mm high: housing low {tell[0]:F3} middle {tell[1]:F3} high {tell[2]:F3}; picture let through low {tell[3] - tell[0]:F2} middle {tell[4] - tell[1]:F2} high {tell[5] - tell[2]:F2}");
                if (high == 0f || high == 13f) Save(to, $"back_{power}x_{high}mm.png");
            }
        // a grading that darkens darks and lifts lights, given as the greys' card would leave it
        RenderTexture card = new RenderTexture(256, 4, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear), turned = new RenderTexture(256, 2, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        Graphics.Blit(Texture2D.blackTexture, card, m, 2);
        Color[] cards = Strip(card);
        float Curve(float v) => 0.02f + 0.98f * v * v / (v * v + 0.1f);
        var graded = new Texture2D(256, 1, TextureFormat.RGBAFloat, false, true);
        for (int k = 0; k < 256; k++) { float v = Curve(cards[k].g); graded.SetPixel(k, 0, new Color(v, v, v, 1f)); }
        graded.Apply();
        Graphics.Blit(graded, turned, m, 3);
        Color[] rows = Strip(turned);
        float worst = 0f, worstOver = 0f;
        for (int k = 0; k < 230; k++)
        {
            float want = k / 255f;
            if (want > 0.02f) worst = Mathf.Max(worst, Mathf.Abs(Curve(rows[k].g) - want));
            worstOver = Mathf.Max(worstOver, Mathf.Abs(Curve(rows[256 + k].g) - (0.02f + want * 0.98f)));
        }
        log.AppendLine($"DRAWTEST grading turned round: card {cards[0].g} to {cards[255].g}; off by at most {worst}, over its black {worstOver}");
    }

    static Color[] Strip(RenderTexture t)
    {
        var was = RenderTexture.active;
        RenderTexture.active = t;
        var r = new Texture2D(t.width, t.height, TextureFormat.RGBAFloat, false, true);
        r.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0);
        RenderTexture.active = was;
        return r.GetPixels();
    }

    static void Save(RenderTexture t, string name)
    {
        var r = new Texture2D(t.width, t.height, TextureFormat.RGBA32, false, true);
        Color[] p = Strip(t);
        for (int i = 0; i < p.Length; i++) p[i].a = 1f;
        r.SetPixels(p);
        File.WriteAllBytes("../_build/" + name, r.EncodeToPNG());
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
        ClipOns(bundle, log, source, to, back);
        Back(bundle, log);
        Debug.Log(log.ToString());
        bundle.Unload(true);
    }
}
