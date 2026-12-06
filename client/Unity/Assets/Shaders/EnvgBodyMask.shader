// Where people are in the frame: their body and gear drawn again over the frame's own depth (equal depth passes), as
// a mask for body heat in the long-wave picture.
Shader "Justachae/ECOTI/BodyMask"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Pass
        {
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -1, -1
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float4 vert(float4 vertex : POSITION) : SV_POSITION
            {
                return UnityObjectToClipPos(vertex);
            }

            // how far this body has cooled toward the air (0 alive; a corpse cools after death): the mask holds its
            // warmth, 1 at a living body's surface temperature
            float _EnvgBodyCool;
            float4 frag() : SV_Target
            {
                return 1.0 - saturate(_EnvgBodyCool);
            }
            ENDCG
        }

        // 1: the gun in hand and the hands as the ECOTI's thermal lens sees them (0.1.58): drawn from the lens's place
        // (_EnvgLensVP, the crop of the eye's field), each point giving where the eye sees that same point (screen uv,
        // _EnvgEyeVP); its own depth buffer keeps the nearest
        Pass
        {
            ZWrite On
            ZTest LEqual
            Cull Off
            CGPROGRAM
            #pragma vertex vertLens
            #pragma fragment fragLens
            #include "UnityCG.cginc"
            float4x4 _EnvgLensVP, _EnvgEyeVP;
            struct lensV { float4 pos : SV_POSITION; float4 eye : TEXCOORD0; };
            lensV vertLens(float4 vertex : POSITION)
            {
                lensV o;
                float4 world = mul(unity_ObjectToWorld, float4(vertex.xyz, 1.0));
                o.pos = mul(_EnvgLensVP, world);
                o.eye = mul(_EnvgEyeVP, world);
                return o;
            }
            float4 fragLens(lensV i) : SV_Target
            {
                return float4(i.eye.xy / i.eye.w * 0.5 + 0.5, 1, 1);
            }
            ENDCG
        }
    }
}
