Shader "Custom/DepthOnly"
{
    // Invisible occluder: writes depth, no color. Tracked-hand meshes
    // using this hide virtual content behind the real hand (and are
    // hidden by content in front), giving true hand occlusion with
    // zero packages beyond the hand-tracking subsystem.
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            ColorMask 0
            ZWrite On
            ZTest LEqual
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct appdata { float4 vertex : POSITION; };
            struct v2f { float4 pos : SV_POSITION; };
            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }
            fixed4 frag(v2f i) : SV_Target { return 0; }
            ENDCG
        }
    }
}
