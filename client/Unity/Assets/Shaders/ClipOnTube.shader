// The night-vision clip-ons' picture (AN/PVS-27, AN/PVS-30): the image tube, and the blur of its limited resolution as a day
// scope enlarges it. The same tube as in Clip-on Sight for SPT 4.1.x: the scene weighted by the photocathode's response and
// amplified, then read noise and shot noise that grows with the square root of the signal, a coarser grain, a still gain
// pattern and one-pixel sparkles, strongest in the dark; finally the phosphor's colour.
Shader "Justachae/ClipOnTube"
{
    Properties { _MainTex ("source", 2D) = "white" {} }
    CGINCLUDE
    #include "UnityCG.cginc"
    sampler2D _MainTex;
    float4 _ClipOnPicture;   // the source's: 1 / width, 1 / height, width, height
    sampler2D _ClipOnSupply;    // one pixel. x: the share of the full gain the tube's supply allows, y: the one it is on its way to
    float4 _ClipOnTubeParams;   // x gain, y noise scale, z grain size in pixels, w time
    float4 _ClipOnTubeTint;     // phosphor colour, peak 1
    float4 _ClipOnTubeSpectral; // photocathode weights for the scene's r, g, b

    float hash12(float2 p) { float3 p3 = frac(p.xyx * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return frac((p3.x + p3.y) * p3.z); }
    float hash13(float3 p3) { p3 = frac(p3 * 0.1031); p3 += dot(p3, p3.zyx + 31.32); return frac((p3.x + p3.y) * p3.z); }
    // Roughly normal (sum of three uniforms), zero mean, unit variance.
    float gauss(float2 cell, float frame) {
        return (hash13(float3(cell, frame)) + hash13(float3(cell + 71.3, frame)) + hash13(float3(cell + 143.7, frame)) - 1.5) * 2.0;
    }
    float value(float2 p) {
        float2 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
        return lerp(lerp(hash12(i), hash12(i + float2(1, 0)), f.x), lerp(hash12(i + float2(0, 1)), hash12(i + 1), f.x), f.y);
    }

    // pixel: position in output pixels. Returns the phosphor colour for the scene colour at that pixel.
    float3 amplify(float3 scene, float2 pixel) {
        float3 w = max(_ClipOnTubeSpectral.rgb, 0); w /= max(dot(w, 1), 1e-4);
        float lum = dot(max(scene, 0), w);
        float share = tex2Dlod(_ClipOnSupply, float4(0.5, 0.5, 0, 0)).r;
        float tube = 1 - exp(-lum * _ClipOnTubeParams.x * share);           // amplified, soft-saturating screen brightness
        float frame = floor(_ClipOnTubeParams.w * 30.0);              // noise refreshes 30 times a second
        float grain = max(_ClipOnTubeParams.z, 0.5);
        float dark = 1 - 0.65 * tube;                                // noise shows most in the dark
        // The noise is the few photons' own, amplified with them: with the square root of the signal below, a share s of the
        // full gain leaves sqrt(s) of it, so a bright scene is clean and a dark one, at full gain, grainy.
        float k = _ClipOnTubeParams.y * sqrt(share);
        // Stationary gain variation of the tube.
        float fixedPattern = (value(pixel / 48 + 17.1) - 0.5) * 2 + (hash12(floor(pixel / 5) + 91.7) - 0.5) * 0.45;
        tube *= 1 + fixedPattern * 0.018 * k;
        // Read noise plus shot noise, and a coarser grain.
        float sigma = 0.03 + 0.065 * sqrt(max(tube, 0.001));
        float n = gauss(floor(pixel / grain), frame) * sigma + gauss(floor(pixel / (grain * 3)), floor(frame * 0.53) + 137) * 0.022;
        // Scintillation: now and then a single bright pixel in a 3x3 tile.
        float2 tile = floor(pixel / 3);
        float event = step(1 - 0.0015, hash13(float3(tile, frame)));
        float2 at = floor(float2(hash13(float3(tile + 17.3, frame)), hash13(float3(tile.yx + 43.7, frame))) * 3);
        float2 inTile = floor(pixel) - tile * 3;
        float spark = event * step(dot(abs(inTile - at), 1), 0.5) * 0.35 * (1.25 - saturate(tube));
        tube = max(tube + (n * k + spark * k) * dark, 0);
        return saturate(tube * _ClipOnTubeTint.rgb);
    }
    ENDCG
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        // 0: the tube
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img i) : SV_Target { return float4(amplify(tex2D(_MainTex, i.uv).rgb, i.uv * _ClipOnPicture.zw), 1); }
            ENDCG
        }
        // 1: a 16-tap disc whose radius grows evenly from zero; run twice, the second time turned
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 _ClipOnBlur;   // x: radius in source pixels, y: the disc's turn in radians
            static const float2 disc[16] = {
                float2(-0.613, 0.617), float2(0.170, -0.040), float2(-0.299, 0.791), float2(0.645, 0.493),
                float2(-0.651, 0.718), float2(0.421, 0.027), float2(-0.818, -0.200), float2(-0.360, -0.946),
                float2(0.234, 0.719), float2(0.098, -0.470), float2(0.488, -0.844), float2(0.833, -0.226),
                float2(-0.142, 0.155), float2(-0.474, 0.267), float2(0.909, 0.330), float2(-0.081, -0.927) };
            float4 frag(v2f_img i) : SV_Target
            {
                float c = cos(_ClipOnBlur.y), s = sin(_ClipOnBlur.y);
                float2 across = _ClipOnPicture.xy * _ClipOnBlur.x;
                float4 sum = tex2D(_MainTex, i.uv);
                float weight = 1;
                [unroll] for (int k = 0; k < 16; k++)
                {
                    float2 o = float2(disc[k].x * c - disc[k].y * s, disc[k].x * s + disc[k].y * c);
                    float w = exp(-2 * dot(o, o));
                    sum += tex2D(_MainTex, i.uv + o * across) * w;
                    weight += w;
                }
                return sum / weight;
            }
            ENDCG
        }
        // 2: the supply (one pixel). It holds the mean brightness of the screen under a limit: the brightness is what pass 0
        // makes of the light, saturation included, so a lamp in the field counts as one white spot and does not black out the
        // rest. It only ever takes gain away: in the dark the tube stays at its full gain.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            sampler2D _ClipOnLight;     // the scene, its fifth picture 16 x 16
            float4 _ClipOnSupplyBy;     // x: the full gain, y: 1 to weigh the light anew, z and w: how far it goes in this frame, down and up
            #define CELLS 16
            static float light[CELLS * CELLS];
            float screen(float gain)
            {
                float sum = 0;
                for (int i = 0; i < CELLS * CELLS; i++) sum += light[i] < 0 ? 0 : 1 - exp(-light[i] * gain);
                return sum;
            }
            float4 frag(v2f_img v) : SV_Target
            {
                float2 before = tex2Dlod(_MainTex, float4(0.5, 0.5, 0, 0)).rg;
                float wanted = before.y;
                if (_ClipOnSupplyBy.y > 0.5)
                {
                    float3 w = max(_ClipOnTubeSpectral.rgb, 0); w /= max(dot(w, 1), 1e-4);
                    float count = 0;
                    for (int i = 0; i < CELLS * CELLS; i++)
                    {
                        float2 at = (float2(i % CELLS, i / CELLS) + 0.5) / CELLS;
                        // (the round field only)
                        bool seen = dot(at - 0.5, at - 0.5) <= 0.25;
                        light[i] = seen ? min(dot(max(tex2Dlod(_ClipOnLight, float4(at, 0, 4)).rgb, 0), w), 1e4) : -1;
                        count += seen;
                    }
                    float most = 0.30 * count;
                    wanted = 1;
                    if (screen(_ClipOnSupplyBy.x) > most)
                    {
                        float lo = 0, hi = 1;
                        for (int k = 0; k < 12; k++)
                        {
                            wanted = (lo + hi) * 0.5;
                            if (screen(_ClipOnSupplyBy.x * wanted) > most) hi = wanted; else lo = wanted;
                        }
                    }
                    wanted = max(wanted, 0.002);
                }
                return float4(lerp(before.x, wanted, wanted < before.x ? _ClipOnSupplyBy.z : _ClipOnSupplyBy.w), wanted, 0, 1);
            }
            ENDCG
        }
    }
}
