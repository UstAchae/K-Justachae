// What stands before a day scope with a clip-on on the gun: the marking of the clip-on's eyepiece, which its picture is laid
// into, all else staying the game's own (ClipOnNear). Also the way back through the game's grading (ClipOnGrading).
Shader "Justachae/ClipOnBack"
{
    Properties { _MainTex ("source", 2D) = "white" {} }
    CGINCLUDE
    #include "UnityCG.cginc"
    #pragma target 3.5
    sampler2D _MainTex, _ClipOnMask;
    // (a quad over all the screen, as far off as can be)
    float4 far(float4 v : POSITION) : SV_POSITION { return float4(v.xy, UNITY_NEAR_CLIP_VALUE == 1.0 ? 0.0 : 1.0, 1); }
    float4 none() : SV_Target { return 0; }
    ENDCG
    SubShader
    {
        // 0: the eyepiece's glass, its depth alone: what is behind it is not drawn
        Pass
        {
            Cull Off ZWrite On ZTest LEqual ColorMask 0
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment none
            float4 vert(float4 v : POSITION) : SV_POSITION { return UnityObjectToClipPos(v); }
            ENDCG
        }
        // 1: where of it is seen past the parts before it; its outermost rim, which stands out past the lining, stays black
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float _ClipOnRim;
            struct seen { float4 at : SV_POSITION; float3 of : TEXCOORD0; };
            seen vert(float4 v : POSITION) { seen o; o.at = UnityObjectToClipPos(v); o.of = v.xyz; return o; }
            float4 frag(seen i) : SV_Target { return length(i.of) <= _ClipOnRim ? 1 : 0; }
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
        // 4: there the depth as if nothing had been drawn: the scene comes to stand in it
        Pass
        {
            Cull Off ZWrite On ZTest Always ColorMask 0
            CGPROGRAM
            #pragma vertex far
            #pragma fragment frag
            #pragma target 4.5
            Texture2D<float4> _ClipOnMaskAt;
            float frag(float4 at : SV_POSITION) : SV_Depth
            {
                clip(_ClipOnMaskAt.Load(int3(at.xy, 0)).r - 0.5);
            #if UNITY_REVERSED_Z
                return 0;
            #else
                return 1;
            #endif
            }
            ENDCG
        }
        // 5: the parts drawn marked as what the game lights (K-3PS-C's goggles are marked so as well)
        Pass
        {
            Cull Off ZWrite Off ZTest Greater ColorMask 0
            Stencil { Ref 193 Comp Always Pass Replace }
            CGPROGRAM
            #pragma vertex far
            #pragma fragment none
            ENDCG
        }
        // 6: a picture where the eyepiece is; 7: where it is not
        Pass
        {
            Cull Off ZWrite Off ZTest Always ColorMask RGB
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img i) : SV_Target { return float4(tex2D(_MainTex, i.uv).rgb, saturate(tex2D(_ClipOnMask, i.uv).r)); }
            ENDCG
        }
        Pass
        {
            Cull Off ZWrite Off ZTest Always ColorMask RGB
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img i) : SV_Target { return float4(tex2D(_MainTex, i.uv).rgb, 1.0 - saturate(tex2D(_ClipOnMask, i.uv).r)); }
            ENDCG
        }
        // 8: the eyepiece's black lining, whose own shader is not for the G-buffer
        Pass
        {
            Cull Off ZWrite On ZTest LEqual
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 vert(float4 v : POSITION) : SV_POSITION { return UnityObjectToClipPos(v); }
            void frag(out float4 a : SV_Target0, out float4 b : SV_Target1, out float4 n : SV_Target2, out float4 e : SV_Target3)
            {
                a = float4(0, 0, 0, 1); b = 0; n = float4(0.5, 0.5, 1, 1); e = float4(0, 0, 0, 1);
            }
            ENDCG
        }
        // 9: what is marked so, all at the camera's near plane: nothing of the scene comes before it
        Pass
        {
            Cull Off ZWrite On ZTest Always ColorMask 0
            Stencil { Ref 193 Comp Equal }
            CGPROGRAM
            #pragma vertex far
            #pragma fragment frag
            #pragma target 4.5
            float frag(float4 at : SV_POSITION) : SV_Depth
            {
            #if UNITY_REVERSED_Z
                return 1;
            #else
                return 0;
            #endif
            }
            ENDCG
        }
        // 10: the flat light the game's ambient step has more of with a night vision on (Hidden/WriteScreenAmbient: 0.10 for
        // 0.05 of the surface's own colour, squared), by the colours kept: for a tube's picture alone, not the whole scope's
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            Blend One One
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img i) : SV_Target { float l = dot(tex2D(_MainTex, i.uv).rgb, float3(0.22, 0.707, 0.071)); return float4((0.05 * l * l).xxx, 0); }
            ENDCG
        }
        // 11: the glass's rim, left out of 1: black (what the G-buffer held before is anything)
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float _ClipOnRim;
            struct seen { float4 at : SV_POSITION; float3 of : TEXCOORD0; };
            seen vert(float4 v : POSITION) { seen o; o.at = UnityObjectToClipPos(v); o.of = v.xyz; return o; }
            void frag(seen i, out float4 a : SV_Target0, out float4 b : SV_Target1, out float4 n : SV_Target2, out float4 e : SV_Target3)
            {
                clip(length(i.of) - _ClipOnRim);
                a = float4(0, 0, 0, 1); b = 0; n = float4(0.5, 0.5, 1, 1); e = float4(0, 0, 0, 1);
            }
            ENDCG
        }
    }
}
