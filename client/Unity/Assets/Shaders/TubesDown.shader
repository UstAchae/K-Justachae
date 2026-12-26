// The tubes' picture turned down by the device's gain, over the screen and for the eyepieces of K-3PS-C's NVGs for
// Vanilla (K-3PS-C has a pass of its own for it): the light times _JustachaeTubeGain, given with the command buffer.
Shader "Justachae/TubesDown"
{
    SubShader
    {
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float _JustachaeTubeGain;
            float4 frag (v2f_img i) : SV_Target
            {
                float4 c = tex2D(_MainTex, i.uv);
                c.rgb *= _JustachaeTubeGain;
                return c;
            }
            ENDCG
        }
    }
}
