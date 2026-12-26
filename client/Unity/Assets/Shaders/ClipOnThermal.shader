// The Trijicon UTC XII's picture, made from the shapes the scope camera draws and the people's body heat: a 640 x 480 sensor over 6 x 4.5 degrees, then its display, spread by the gain control.
// The display's greys and tint are measured on a video of the unit behind a 3-27x day scope, white hot and black hot.
Shader "Justachae/ClipOnThermal"
{
    Properties { _MainTex ("source", 2D) = "black" {} }
    CGINCLUDE
    #include "UnityCG.cginc"
    sampler2D _MainTex;
    #define LEAST -3.0     // degrees over the air: colder is the sky
    #define MOST 3.5       // and warmer a person
    float4 _ClipOnSensor;   // y: the share kept of the frame before, zw: one sensor pixel
    float hash(float3 p) { p = frac(p * 0.1031); p += dot(p, p.zyx + 31.32); return frac((p.x + p.y) * p.z); }
    float gauss(float2 cell, float t) { return (hash(float3(cell, t)) + hash(float3(cell + 71.3, t)) + hash(float3(cell + 143.7, t)) - 1.5) * 2.0; }
    ENDCG
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        // 0: degrees above the air. The game's own method takes a surface's colour for its heat, so paint, print and
        // textures showed as in a grey photograph. A real one sees none of that: what stands in the same air is nearly
        // at one temperature. What little differs: a floor or the ground under the open sky is cooler and a ceiling
        // warmer, bare metal mirrors the cold, and patches a hand to a few metres wide differ a little. The people
        // are drawn by their parts' own warmth, bare skin 19 degrees over the air; what the game marks hot stays hot.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.0
            sampler2D _ClipOnBody, _ClipOnNormals, _ClipOnSpecular, _ClipOnScene;
            float _ClipOnPlain;     // 1: the scene is drawn as for the naked eye, where what is bright is lit, painted or a lamp:
                                    // only what comes over the solid scene (fire, a muzzle's flash) counts then
            sampler2D_float _CameraDepthTexture;
            float4x4 _ClipOnToWorld;
            float4 _ClipOnEye;
            float corner(float3 p) { p = frac(p * float3(0.1031, 0.1030, 0.0973)); p += dot(p, p.yxz + 33.33); return frac((p.x + p.y) * p.z); }
            float patches(float3 p)
            {
                float3 c = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float2 e = float2(0, 1);
                float4 near = lerp(float4(corner(c), corner(c + e.xyx), corner(c + e.xxy), corner(c + e.xyy)), float4(corner(c + e.yxx), corner(c + e.yyx), corner(c + e.yxy), corner(c + e.yyy)), f.x);
                float2 v = lerp(near.xz, near.yw, f.y);
                return lerp(v.x, v.y, f.z) * 2.0 - 1.0;
            }
            float4 frag(v2f_img i) : SV_Target
            {
                float depth = tex2Dlod(_CameraDepthTexture, float4(i.uv, 0, 0)).r;
                if (depth <= 0.0) return -20.0;   // the sky
                float4 at = mul(_ClipOnToWorld, float4(i.uv.x * 2.0 - 1.0, 1.0 - i.uv.y * 2.0, depth, 1.0));
                float3 world = at.xyz / at.w;
                float3 n = tex2Dlod(_ClipOnNormals, float4(i.uv, 0, 0)).rgb * 2.0 - 1.0;
                n = dot(n, n) > 0.1 ? normalize(n) : float3(0, 0, 0);
                float3 spec = tex2Dlod(_ClipOnSpecular, float4(i.uv, 0, 0)).rgb;
                float t = 1.0 - (n.y > 0.0 ? 0.8 : 0.5) * n.y + 0.15 * dot(n.xz, float2(0.6, 0.8));
                t -= 0.7 * smoothstep(0.25, 0.7, max(spec.r, max(spec.g, spec.b)));
                t += 0.30 * patches(world / 1.7) + 0.12 * patches(world / 0.45 + 17.0);
                // (its walls and things lie under 0.3)
                t += 25.0 * max(saturate(dot(max(tex2D(_MainTex, i.uv).rgb - (_ClipOnPlain > 0.5 ? tex2D(_ClipOnScene, i.uv).rgb : 0), 0), float3(0.2126, 0.7152, 0.0722))) - 0.4, 0.0);
                t = lerp(0.6, t, exp(-distance(world, _ClipOnEye.xyz) / 900.0));
                return lerp(t, 19.0, saturate(tex2D(_ClipOnBody, i.uv).r));
            }
            ENDCG
        }
        // 1: the sensor: each of its pixels takes in its own patch of the scene, a little spread by the lens, and
        // follows it with a lag
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            sampler2D _ClipOnBefore;
            float4 frag(v2f_img i) : SV_Target
            {
                float sum = 0, weight = 0;
                [unroll] for (int y = -2; y <= 2; y++)
                    [unroll] for (int x = -2; x <= 2; x++)
                    {
                        float2 at = float2(x, y) * 0.55;
                        float w = exp(-dot(at, at) * 0.8);
                        sum += w * tex2Dlod(_MainTex, float4(i.uv + at * _ClipOnSensor.zw, 0, 0)).r;
                        weight += w;
                    }
                return lerp(sum / weight, tex2D(_ClipOnBefore, i.uv).r, _ClipOnSensor.y);
            }
            ENDCG
        }
        // 2: the display, white hot or black hot
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            sampler2D _ClipOnGain;  // one pixel. x: the middle of what is seen, y: its span, both in degrees; z and w: those it is on its way to
            float4 _ClipOnLevel;    // z: time, w: noise in degrees
            float4 _ClipOnField;    // xy: the tangents of half the sensor's field, z: 1 black hot, w: 1 with the game's grading known
            float4 _ClipOnAcross, _ClipOnUpright, _ClipOnAlong;     // the device's right, up and axis, for (x, y, 1) with x and y from -1 to 1 over the picture
            sampler2D _ClipOnUngrade;
            float given(float v) { return v * 0.996 + 0.002; }
            float T(float2 uv) { return tex2Dlod(_MainTex, float4(uv, 0, 0)).r; }
            float4 frag(v2f_img i) : SV_Target
            {
                float2 level = tex2Dlod(_ClipOnGain, float4(0.5, 0.5, 0, 0)).rg;
                level.y = 1.0 / max(level.y, 1.2);
                float2 px = _ClipOnSensor.zw, cell = floor(i.uv / px);
                float here = T(i.uv);
                float around = (T(i.uv + px * float2(1.5, 0.5)) + T(i.uv + px * float2(-0.5, 1.5)) + T(i.uv + px * float2(-1.5, -0.5)) + T(i.uv + px * float2(0.5, -1.5))) * 0.25;
                float noise = gauss(cell, floor(_ClipOnLevel.z * 60.0)) + 0.25 * gauss(float2(cell.x, 7.0), 3.0)   /* and each column's own small error */;
                float s = 0.5 + (here + noise * _ClipOnLevel.w - level.x) * level.y;
                s += clamp((here - around) * level.y * 0.4, -0.15, 0.15);
                // the scene takes part of the display; what is hotter than all of it, the people, the rest of the way
                // (by degrees and evenly in their ratios: plates and helmet, 4 degrees over the air, stay apart from
                // clothes at 9 and a face at 19)
                float scene = clamp(s, -0.15, 1.0), hot = saturate(log(1.0 + max(s - 1.0, 0.0) / level.y) / log(19.0));
                float v = _ClipOnField.z > 0.5 ? 0.88 - 0.42 * scene - 0.45 * hot : 0.16 + 0.36 * scene + 0.34 * hot;
                float3 shown = saturate(v) * lerp(float3(0.89, 1.0, 0.98), float3(0.945, 1.0, 0.993), smoothstep(0.7, 0.9, v)), colour;
                // The game grades the whole frame for the screen after us, each level in its own way. What comes out as wanted
                // is given instead (ClipOnGrading), so the picture arrives as in the video.
                if (_ClipOnField.w > 0.5)
                    colour = float3(tex2Dlod(_ClipOnUngrade, float4(given(shown.r), 0.25, 0, 0)).r, tex2Dlod(_ClipOnUngrade, float4(given(shown.g), 0.25, 0, 0)).g, tex2Dlod(_ClipOnUngrade, float4(given(shown.b), 0.25, 0, 0)).b);
                else
                    colour = shown;
                // the sensor's edges, straight wherever it is looked into from
                float3 way = float3(i.uv * 2.0 - 1.0, 1.0);
                float2 from = abs(float2(dot(way, _ClipOnAcross.xyz), dot(way, _ClipOnUpright.xyz)) / max(dot(way, _ClipOnAlong.xyz), 1e-4));
                float2 off = (_ClipOnField.xy - from) / max(fwidth(from), 1e-6);
                return float4(colour * saturate(min(off.x, off.y) + 0.5), 1);
            }
            ENDCG
        }
        // 3: the light around, for its mean: a lamp or the sun counts as one bright spot
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img i) : SV_Target { return float4(clamp(tex2D(_MainTex, i.uv).rgb, 0.0, 4.0), 1); }
            ENDCG
        }
        // The gain control: the middle of the scene's temperatures and the span of nine tenths of them. People are left out: the
        // unit levels by its whole field, of which a day scope at high power shows a small part, and a man who fills that part
        // must not become the scene.
        // 4: 64 x 64: how many of a row's 64 points are in each step of temperature between the sky's and a person's
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            float4 _ClipOnMeter;   // xy: the sensor's share of the picture
            float4 frag(v2f_img i) : SV_Target
            {
                float bin = floor(i.uv.x * 64.0), n = 0;
                [loop] for (int k = 0; k < 64; k++)
                {
                    float t = tex2Dlod(_MainTex, float4(0.5 + (float2((k + 0.5) / 64.0, i.uv.y) - 0.5) * _ClipOnMeter.xy, 0, 0)).r;
                    n += floor((t - LEAST) / (MOST - LEAST) * 64.0) == bin;
                }
                return n;
            }
            ENDCG
        }
        // 5: 64 x 1: its rows together
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            float4 frag(v2f_img i) : SV_Target
            {
                float n = 0;
                [loop] for (int k = 0; k < 64; k++) n += tex2Dlod(_MainTex, float4(i.uv.x, (k + 0.5) / 64.0, 0, 0)).r;
                return n;
            }
            ENDCG
        }
        // 6: one pixel: the level, on its way to the one found
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            sampler2D _ClipOnCounts;
            float4 _ClipOnGainBy;   // x: 1 to level anew, y: how far it goes in this frame
            float count(int k) { return tex2Dlod(_ClipOnCounts, float4((k + 0.5) / 64.0, 0.5, 0, 0)).r; }
            float4 frag(v2f_img i) : SV_Target
            {
                float4 before = tex2Dlod(_MainTex, float4(0.5, 0.5, 0, 0));
                float2 wanted = float2(before.z, max(before.w, 1.2));
                if (_ClipOnGainBy.x > 0.5)
                {
                    float all = 0;
                    int k;
                    [loop] for (k = 0; k < 64; k++) all += count(k);
                    if (all >= 4096.0 / 25.0)
                    {
                        float3 share = float3(0.05, 0.5, 0.95) * all, at = 0;   // where these many are colder
                        float sum = 0;
                        [loop] for (k = 0; k < 64; k++)
                        {
                            float n = count(k);
                            at = (sum <= share && sum + n > share) ? k + (share - sum) / max(n, 1e-3) : at;
                            sum += n;
                        }
                        at = LEAST + at / 64.0 * (MOST - LEAST);
                        wanted = float2(at.y, clamp((at.z - at.x) * 1.15, 1.2, 3.0));
                    }
                }
                return float4(lerp(before.xy, wanted, _ClipOnGainBy.y), wanted);
            }
            ENDCG
        }
    }
}
