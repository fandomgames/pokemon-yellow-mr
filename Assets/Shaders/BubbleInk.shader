Shader "Custom/BubbleInk"
{
    // Floor-bubble glyphs: opaque ink, no depth test, no culling.
    // Reads from whichever side the billboard faces.
    // Skips pixels stamped by the hand occluder (stencil 1).
    Properties
    {
        _Color ("Tint", Color) = (0.08,0.08,0.12,1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry+10" }
        Pass
        {
            ZWrite On
            ZTest Always
            Stencil
            {
                Ref 1
                Comp NotEqual
            }
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct appdata { float4 vertex : POSITION; };
            struct v2f { float4 pos : SV_POSITION; };
            fixed4 _Color;
            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }
            fixed4 frag(v2f i) : SV_Target
            {
                return _Color;
            }
            ENDCG
        }
    }
}
