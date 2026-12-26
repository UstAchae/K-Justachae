using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Unity.exe -batchmode -quit -projectPath Unity -executeMethod NearTest.Run : ClipOnNear's steps on a deferred camera, in a lit
// scene with the real clip-on's shape: everything but the eyepiece has to come out as the same camera draws it by itself.
// Pictures into _build/near_*.png. The game must be closed.
public static class NearTest
{
    const int N = 512;
    const float Share = 0.9f, Own = 0.01f;

    public static void Run()
    {
        var log = new StringBuilder();
        AssetBundle shaders = AssetBundle.LoadFromFile(Path.GetFullPath("../_build/bundle/justachae.bundle"));
        UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
        var m = new Material(shaders.LoadAsset<Shader>("Assets/Shaders/ClipOnBack.shader"));
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = Color.black;
        RenderSettings.skybox = null;
        Material Paint(Color c, float smooth = 0.3f) { var p = new Material(Shader.Find("Standard")) { color = c }; p.SetFloat("_Glossiness", smooth); return p; }
        GameObject Box(Vector3 at, Vector3 size, Color c, PrimitiveType kind = PrimitiveType.Cube)
        {
            var g = GameObject.CreatePrimitive(kind);
            g.transform.position = at; g.transform.localScale = size; g.GetComponent<Renderer>().sharedMaterial = Paint(c);
            return g;
        }
        Box(new Vector3(0, -1.5f, 10), new Vector3(8, 0.1f, 20), new Color(0.6f, 0.6f, 0.4f));
        Box(new Vector3(-3, 0, 10), new Vector3(0.1f, 4, 20), new Color(0.2f, 0.5f, 0.35f));
        for (int i = 0; i < 6; i++) Box(new Vector3(-1.6f + i * 0.65f, -0.6f, 4 + i % 3 * 2), new Vector3(0.25f, 0.9f, 0.25f), new Color(1f, 0.6f, 0.1f), PrimitiveType.Capsule);
        var sun = new GameObject("sun").AddComponent<Light>(); sun.type = LightType.Directional; sun.transform.rotation = Quaternion.Euler(50, 30, 0); sun.intensity = 0.9f; sun.shadows = LightShadows.None;
        var lamp = new GameObject("lamp").AddComponent<Light>(); lamp.type = LightType.Point; lamp.transform.position = new Vector3(0.6f, 0.8f, 1.2f); lamp.range = 6; lamp.intensity = 1.2f; lamp.color = new Color(0.7f, 0.85f, 1f);
        // the gun: a rail, risers, the clip-on
        AssetBundle bundle = AssetBundle.LoadFromFile(Path.GetFullPath("../../build/Justachae/bundles/ustachae_clipons/utc.bundle"));
        GameObject root = Object.Instantiate(bundle.LoadAllAssets<GameObject>().First(g => g.transform.parent == null));
        Transform glassAt = root.GetComponentsInChildren<Transform>(true).First(t => t.name == "eyepiece_glass");
        Renderer glass = glassAt.GetComponent<Renderer>();
        Vector3 along = -glassAt.up;
        root.transform.rotation = Quaternion.FromToRotation(along, Vector3.forward) * root.transform.rotation;
        Material black = Paint(Color.black, 0f); black.SetFloat("_Metallic", 1f); black.shader = TwoSided();
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            bool body = r.enabled && !r.sharedMaterials.Any(x => x != null && x.shader.name.StartsWith("UstAchae/"));
            if (body || r.name.Contains("LOD0")) r.sharedMaterials = r.sharedMaterials.Select(_ => Paint(new Color(0.09f, 0.09f, 0.09f), 0.4f)).ToArray();
            else if (r != glass) { r.sharedMaterials = r.sharedMaterials.Select(_ => black).ToArray(); }
        }
        Shader.SetGlobalFloat("_ClipOnRim", 0.016539544f * 0.975f);
        var dirt = new Material(ShaderUtil.CreateShaderAsset("Shader \"Hidden/NearTestDirt\" { SubShader { Pass { Cull Off ZWrite Off ZTest Always CGPROGRAM\n#pragma vertex v\n#pragma fragment f\nfloat4 v(float4 p : POSITION) : SV_POSITION { return float4(p.xy, 0.5, 1); }\nvoid f(out float4 a : SV_Target0, out float4 b : SV_Target1, out float4 n : SV_Target2) { a = float4(1,1,1,1); b = float4(0.6,0.6,0.6,0.5); n = float4(0.5,0.9,0.2,1); }\nENDCG } } }", false));
        GameObject rail = Box(Vector3.zero, new Vector3(0.022f, 0.012f, 0.60f), new Color(0.12f, 0.12f, 0.13f));
        var eye = new GameObject("eye").AddComponent<Camera>();
        eye.renderingPath = RenderingPath.DeferredShading; eye.allowHDR = true; eye.allowMSAA = false; eye.clearFlags = CameraClearFlags.SolidColor; eye.backgroundColor = new Color(0.05f, 0.08f, 0.12f); eye.fieldOfView = 31.25f; eye.farClipPlane = 100; eye.enabled = false; eye.useOcclusionCulling = false;
        glass.sharedMaterial = Paint(Color.magenta);
        foreach (float low in new[] { 0f, 4.8f, 12f, 20f })
        {
            root.transform.position += -glassAt.position;                    // its eyepiece at the middle
            eye.transform.position = new Vector3(0.0006f, -low * 0.001f, -0.044f);
            rail.transform.position = new Vector3(0, -0.044f - 0.006f, 0.26f);
            GameObject riser = Box(new Vector3(0, -0.038f, 0.04f), new Vector3(0.03f, 0.013f, 0.08f), new Color(0.15f, 0.13f, 0.1f));
            Renderer[] gun = root.GetComponentsInChildren<Renderer>().Where(r => r.enabled && r != glass).Concat(new[] { rail.GetComponent<Renderer>(), riser.GetComponent<Renderer>() }).ToArray();
            RenderTexture Target() => new RenderTexture(N, N, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            // by itself, the glass magenta
            RenderTexture plain = Target(), ours = Target(), far = Target();
            eye.nearClipPlane = Own; glass.enabled = true; eye.targetTexture = plain; eye.Render();
            // the scene past the clip-on alone, without the gun; the rail reaches past the clip-on, and is to be in none of it
            foreach (Renderer r in gun) r.enabled = false;
            eye.nearClipPlane = 0.21f; glass.enabled = false; eye.targetTexture = far; eye.Render();
            foreach (Renderer r in gun) { r.enabled = true; r.shadowCastingMode = ShadowCastingMode.ShadowsOnly; }
            // as the mod does
            eye.targetTexture = ours;
            var mask = new RenderTexture(N, N, 0, RenderTextureFormat.R8, RenderTextureReadWrite.Linear); mask.Create();
            var quad = new Mesh { vertices = new[] { new Vector3(-1, -1, 0), new Vector3(-1, 1, 0), new Vector3(1, 1, 0), new Vector3(1, -1, 0) }, triangles = new[] { 0, 1, 2, 0, 2, 3 } };
            var cb = new CommandBuffer();
            var target = new RenderTargetIdentifier(BuiltinRenderTextureType.CameraTarget);
            var all = new RenderTargetIdentifier[] { BuiltinRenderTextureType.GBuffer0, BuiltinRenderTextureType.GBuffer1, BuiltinRenderTextureType.GBuffer2, BuiltinRenderTextureType.CameraTarget };
            Matrix4x4 view = eye.worldToCameraMatrix, own = eye.projectionMatrix, close = own;
            float n = Own, f = 0.61f * 1.003f, z = -(f + n) / (f - n), w = -2 * f * n / (f - n);
            close.m22 = Share * z + (Share - 1) * own.m32; close.m23 = Share * w;
            cb.SetRenderTarget(all, target);
            cb.SetViewProjectionMatrices(view, close);
            cb.DrawMesh(quad, Matrix4x4.identity, dirt, 0, 0);
            cb.DrawRenderer(glass, m, 0, 0);
            foreach (Renderer r in gun) for (int i = 0; i < r.sharedMaterials.Length; i++) if (r.sharedMaterials[i] == black) cb.DrawRenderer(r, m, i, 8); else cb.DrawRenderer(r, r.sharedMaterials[i], i, r.sharedMaterials[i].FindPass("DEFERRED"));
            cb.SetRenderTarget(mask, target);
            cb.ClearRenderTarget(false, true, Color.clear);
            cb.DrawRenderer(glass, m, 0, 1);
            cb.SetGlobalTexture("_ClipOnMask", mask); cb.SetGlobalTexture("_ClipOnMaskAt", mask);
            cb.SetRenderTarget(all, target);
            cb.DrawRenderer(glass, m, 0, 11);
            cb.DrawMesh(quad, Matrix4x4.identity, m, 0, 4);
            cb.DrawMesh(quad, Matrix4x4.identity, m, 0, 5);
            cb.DrawMesh(quad, Matrix4x4.identity, m, 0, 9);
            cb.SetViewProjectionMatrices(view, own);
            eye.AddCommandBuffer(CameraEvent.BeforeGBuffer, cb);
            eye.Render();
            eye.RemoveAllCommandBuffers();
            foreach (Renderer r in gun) r.shadowCastingMode = ShadowCastingMode.On;
            Color[] a = Read(plain), b = Read(ours), c = Read(far), k = Read(mask);
            // the picture laid in: blue where the eyepiece is, the scope's own elsewhere (pass 7), and pass 6 the other way
            RenderTexture laid = Target(), inside = Target();
            var l = new CommandBuffer();
            l.SetGlobalTexture("_ClipOnMask", mask);
            l.SetRenderTarget(laid); l.ClearRenderTarget(false, true, Color.blue); l.Blit(ours, laid, m, 7);
            l.SetRenderTarget(inside); l.ClearRenderTarget(false, true, Color.blue); l.Blit(ours, inside, m, 6);
            Graphics.ExecuteCommandBuffer(l);
            Color[] d = Read(laid), e = Read(inside);
            int rimN = 0, rimLit = 0, outN = 0, outOff = 0, inN = 0, inOff = 0, maskOff = 0, laidOff = 0; double sum = 0;
            for (int i = 0; i < a.Length; i++)
            {
                bool magenta = a[i].r > a[i].g * 3 + 0.005f && a[i].b > a[i].g * 3 + 0.005f, isIn = k[i].r > 0.5f;
                if (magenta && !isIn) { rimN++; if (Off(b[i], Color.black) > 0.02f) rimLit++; continue; }
                if (magenta != isIn) maskOff++;
                if (isIn) { inN++; if (Off(b[i], c[i]) > 0.02f) inOff++; if (Off(d[i], Color.blue) > 0.02f || Off(e[i], b[i]) > 0.02f) laidOff++; }
                else { outN++; float o = Off(a[i], b[i]); sum += o; if (o > 0.02f) outOff++; if (Off(d[i], b[i]) > 0.02f || Off(e[i], Color.blue) > 0.02f) laidOff++; }
            }
            log.AppendLine($"NEAR scope {low} mm low: eyepiece {inN} px, not the scene past it {inOff}; the rest {outN} px, unlike the plain picture {outOff}, mean off {sum / outN:F5}; mask against the glass {maskOff}; laid wrongly {laidOff}; rim {rimN} px, lit {rimLit}");
            Save(a, $"../_build/near_{low}_plain.png"); Save(b, $"../_build/near_{low}_ours.png"); Save(d, $"../_build/near_{low}_laid.png");
            Object.DestroyImmediate(riser);
        }
        Debug.Log(log.ToString());
    }

    // Standard's surface drawn from both sides, as the lining's own shader is
    static Shader TwoSided()
    {
        Shader s = ShaderUtil.CreateShaderAsset("Shader \"Hidden/NearTestBlack\" { SubShader { Tags{\"RenderType\"=\"Opaque\"} Cull Off CGPROGRAM\n#pragma surface surf Lambert\nstruct Input { float2 uv_MainTex; }; void surf(Input i, inout SurfaceOutput o) { o.Albedo = 0; }\nENDCG } }", false);
        return s;
    }

    // The black pieces of the clip-on's insides against its glass: how much of it they cover wrongly, over many small moves,
    // from both distances the scopes seen so far stand at, as far from the world's middle as the hideout is.
    public static void Fight()
    {
        var log = new StringBuilder();
        AssetBundle shaders = AssetBundle.LoadFromFile(Path.GetFullPath("../_build/bundle/justachae.bundle"));
        UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
        var m = new Material(shaders.LoadAsset<Shader>("Assets/Shaders/ClipOnBack.shader"));
        AssetBundle bundle = AssetBundle.LoadFromFile(Path.GetFullPath("../../build/Justachae/bundles/ustachae_clipons/utc.bundle"));
        GameObject root = Object.Instantiate(bundle.LoadAllAssets<GameObject>().First(g => g.transform.parent == null));
        Renderer[] of = root.GetComponentsInChildren<Renderer>(true);
        Renderer glass = of.First(r => r.name == "eyepiece_glass"), stop = of.First(r => r.name == "eyepiece_backstop"), lining = of.First(r => r.name == "eyepiece_lining");
        root.transform.rotation = Quaternion.Euler(1.3f, 37f, 0.4f) * Quaternion.FromToRotation(-glass.transform.up, Vector3.forward) * root.transform.rotation;
        root.transform.position = new Vector3(31.3f, 1.4f, -47.7f);
        var eye = new GameObject("eye").AddComponent<Camera>();
        eye.enabled = false; eye.aspect = 1f;
        var mask = new RenderTexture(N, N, 24, RenderTextureFormat.R8, RenderTextureReadWrite.Linear); mask.Create();
        Shader.SetGlobalFloat("_ClipOnRim", 10f);
        foreach (float share in new[] { 0.01f, 0.9f })
            foreach (float away in new[] { 0.044f, 0.226f })
            {
                int bad = 0; long lost = 0, all = 0;
                for (int k = 0; k < 40; k++)
                {
                    long[] lit = new long[2];
                    for (int with = 0; with < 2; with++)
                    {
                        eye.fieldOfView = away < 0.1f ? 30f : 6.2f; eye.nearClipPlane = away + 0.16f; eye.farClipPlane = 1000f;
                        eye.transform.rotation = Quaternion.LookRotation(-glass.transform.up, Vector3.up) * Quaternion.Euler(k * 0.013f, k * 0.017f, 0f);
                        eye.transform.position = glass.transform.position + glass.transform.up * away + new Vector3(k * 0.00007f, 0.002f, 0f);
                        Matrix4x4 own = eye.projectionMatrix, close = own; float n = Own, f = 1.5f * 1.003f, z = -(f + n) / (f - n), w = -2 * f * n / (f - n);
                        close.m22 = share * z + (share - 1) * own.m32; close.m23 = share * w;
                        var cb = new CommandBuffer();
                        cb.SetRenderTarget(mask); cb.ClearRenderTarget(true, true, Color.clear);
                        cb.SetViewProjectionMatrices(eye.worldToCameraMatrix, close);
                        cb.DrawRenderer(glass, m, 0, 0);
                        if (with == 1) cb.DrawRenderer(stop, m, 0, 0);
                        cb.DrawRenderer(glass, m, 0, 1);
                        Graphics.ExecuteCommandBuffer(cb); cb.Release();
                        lit[with] = Read(mask).LongCount(c => c.r > 0.5f);
                    }
                    all += lit[0]; lost += lit[0] - lit[1]; if (lit[1] != lit[0]) bad++;
                }
                log.AppendLine($"FIGHT share {share}, {away * 1000} mm: {bad} of 40 frames with the glass covered by what is behind it, {lost} of {all} px");
            }
        Debug.Log(log.ToString());
    }

    static float Off(Color a, Color b) => Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Max(Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b)));

    static Color[] Read(RenderTexture t)
    {
        RenderTexture.active = t;
        var r = new Texture2D(t.width, t.height, TextureFormat.RGBAFloat, false, true);
        r.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0);
        return r.GetPixels();
    }

    static void Save(Color[] p, string file)
    {
        var t = new Texture2D(N, N, TextureFormat.RGBA32, false, true);
        t.SetPixels(p.Select(c => new Color(Mathf.Pow(Mathf.Max(c.r, 0), 0.6f), Mathf.Pow(Mathf.Max(c.g, 0), 0.6f), Mathf.Pow(Mathf.Max(c.b, 0), 0.6f), 1)).ToArray());
        File.WriteAllBytes(file, t.EncodeToPNG());
    }
}
