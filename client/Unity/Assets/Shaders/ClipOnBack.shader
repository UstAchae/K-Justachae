// A clip-on sight as the day scope behind it sees it. The scope takes in light over a disc (its entrance pupil), which for each
// line of sight falls somewhere on the plane of the clip-on's eyepiece: what of the disc falls on the eyepiece brings the
// clip-on's picture, the rest the back of its housing, far too near to be sharp. Also the way back through the game's own grading.
Shader "Justachae/ClipOnBack"
{
    Properties { _MainTex ("source", 2D) = "white" {} _Color ("tint", Color) = (1,1,1,1) }
    CGINCLUDE
    #include "UnityCG.cginc"
    #pragma target 3.5
    sampler2D _MainTex;
    ENDCG
    SubShader
    {
        // 0: the clip-on's body: its paint in even light, more from above
        Pass
        {
            Cull Back ZWrite On ZTest LEqual
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 _Color, _ClipOnBackUp, _ClipOnBackOut;
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 n : TEXCOORD1; };
            v2f vert(appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord.xy; o.n = UnityObjectToWorldNormal(v.normal); return o; }
            float4 frag(v2f i) : SV_Target
            {
                if (_Color.a < 0.5) return float4(0, 0, 0, 1);      // the eyepiece's glass: its picture is laid in after
                float3 n = normalize(i.n);
                if (dot(n, _ClipOnBackOut.xyz) < 0) n = -n;
                float up = dot(n, _ClipOnBackUp.xyz), edge = 1.0 - saturate(dot(n, _ClipOnBackOut.xyz));
                // What it sends back of the light: its colour's share and its surface's shine, 4 % seen straight on and more at a
                // slant: black paint is a grey of 5 %. (Up to dev.31 its colour's value alone: five times too dark.)
                float3 share = (pow(saturate(tex2D(_MainTex, i.uv).rgb * _Color.rgb), 2.2) + 0.04 + 0.08 * edge * edge) * (0.65 + 0.35 * up);
                // beside a scene's usual 20 %, on the screen's own scale, halved to fit
                return float4(0.5 * pow(share / 0.20, 1.0 / 2.2), 1);
            }
            ENDCG
        }
        // 1: over the scope's finished picture: that times the light let through, and the housing's own
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            Blend One SrcAlpha
            ColorMask RGB
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            sampler2D _ClipOnBackPicture, _ClipOnAround;
            float4 _ClipOnBackAt;     // metres on the eyepiece's plane, from its middle. xy: the middle of the view, zw: from there to the picture's edges
            float4 _ClipOnBackSize;   // x: the eyepiece's radius, y: the entrance pupil's, z: half of what the body's picture spans there
            static const float2 disc[16] = {
                float2(-0.613, 0.617), float2(0.170, -0.040), float2(-0.299, 0.791), float2(0.645, 0.493),
                float2(-0.651, 0.718), float2(0.421, 0.027), float2(-0.818, -0.200), float2(-0.360, -0.846),
                float2(0.234, 0.719), float2(0.098, -0.470), float2(0.488, -0.844), float2(0.833, -0.226),
                float2(-0.142, 0.155), float2(-0.474, 0.267), float2(0.909, 0.330), float2(-0.081, -0.927) };
            // the area two circles share, their middles d apart
            float overlap(float R, float r, float d)
            {
                float least = min(R, r);
                if (d <= abs(R - r)) return UNITY_PI * least * least;
                if (d >= R + r) return 0;
                float a = acos(clamp((d * d + r * r - R * R) / (2 * d * r), -1, 1)), b = acos(clamp((d * d + R * R - r * r) / (2 * d * R), -1, 1));
                return r * r * (a - 0.5 * sin(2 * a)) + R * R * (b - 0.5 * sin(2 * b));
            }
            float4 frag(v2f_img i) : SV_Target
            {
                float2 at = _ClipOnBackAt.xy + (i.uv * 2.0 - 1.0) * _ClipOnBackAt.zw;
                float R = _ClipOnBackSize.x, r = _ClipOnBackSize.y;
                float on = overlap(R, r, length(at)), all = UNITY_PI * r * r, most = UNITY_PI * min(R, r) * min(R, r);
                if (on >= all * 0.999) return float4(0, 0, 0, 1);
                // the mean over the scope's light: the body's picture is drawn from the middle of it
                float2 here = (i.uv * 2.0 - 1.0) * _ClipOnBackAt.zw;
                float4 sum = 0;
                float lod = max(log2(r / _ClipOnBackSize.z * 0.5 * 0.6 * 256.0), 0);
                [unroll] for (int k = 0; k < 16; k++)
                    sum += tex2Dlod(_ClipOnBackPicture, float4((here + disc[k] * r) / _ClipOnBackSize.z * 0.5 + 0.5, 0, lod));
                sum *= 1.0 / 16.0;
                // The light around, as the scene's surfaces show it (the gun and the scope, black, are a good part of the frame).
                // All before the grading, as the scene itself is: the scope's lens darkens it toward its rim and the grading
                // follows, as with whatever a scope shows.
                // Past the body the scene itself, far out of focus too: the frame's own colours farther out that way.
                float3 light = 1.4 * tex2Dlod(_ClipOnAround, float4(0.5, 0.5, 0, 8)).rgb;
                light = lerp(dot(light, float3(0.2126, 0.7152, 0.0722)).xxx, light, 0.5);
                float2 way = i.uv * 2.0 - 1.0;
                float3 beyond = lerp(light, tex2Dlod(_ClipOnAround, float4(0.5 + way * float2(0.42, 0.48), 0, 5.5)).rgb, 0.7 * smoothstep(0.2, 0.9, length(way)));
                float3 back = saturate(sum.rgb * 2.0 * light + (1.0 - sum.a) * beyond);
                // (that grading makes black of all under 0.05, and with the darker rim a housing in a dim room is there: an eye
                // used to the room would see it. Lifted up to 2.6 times where dim, hardly where bright; in the dark still dark.)
                float seen = dot(back, float3(0.2126, 0.7152, 0.0722)) / 0.15;
                back *= 1.0 + 1.6 / (1.0 + seen * seen);
                return float4(back, saturate(on / most));
            }
            ENDCG
        }
        // 2: a card of all the greys, from black to 4 (closer together the darker)
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img i) : SV_Target { return float4(4.0 * i.uv.xxx * i.uv.xxx, 1); }
            ENDCG
        }
        // 3: that card as the game's grading leaves it, turned round: what to give for a brightness wanted on the screen. Upper
        // half: for a brightness wanted over the grading's own black.
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float3 card(int k) { return tex2Dlod(_MainTex, float4((k + 0.5) / 256.0, 0.5, 0, 0)).rgb; }
            float4 frag(v2f_img i) : SV_Target
            {
                float3 before = card(0), wanted = (floor(i.uv.x * 256.0) / 255.0).xxx, found = -1;
                if (i.uv.y > 0.5) wanted = before + wanted * (1.0 - before);
                if (all(wanted <= before)) return float4(0, 0, 0, 1);
                found = wanted <= before ? 0 : found;
                [loop] for (int k = 1; k < 256; k++)
                {
                    float3 here = card(k);
                    found = (found < 0 && here >= wanted) ? (k - 1 + (wanted - before) / max(here - before, 1e-5) + 0.5) / 256.0 : found;
                    before = here;
                }
                found = found < 0 ? 1 : saturate(found);
                return float4(4.0 * found * found, 1);
            }
            ENDCG
        }
    }
}
