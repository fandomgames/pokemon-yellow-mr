Shader "Custom/BillboardOnTop"
{
    // Diorama figures: sprite art that always draws over the voxel
    // terrain, so characters behind counters or tall furniture read
    // instead of burying. Alpha-discarded silhouette, no depth read
    // or write. Used by character billboards only -- terrain, shadows
    // and text keep normal depth.
    // Skips pixels stamped by the hand occluder (stencil 1): figures
    // stay over terrain but never over Farrah's real hand.
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" }
        Pass
        {
            ZWrite Off
            ZTest Always
            Stencil
            {
                Ref 1
                Comp NotEqual
            }
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct v2f { float2 uv : TEXCOORD0; float4 pos : SV_POSITION; };
            sampler2D _MainTex;
            fixed4 _Color;
            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }
            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, i.uv) * _Color;
                if (c.a < 0.5)
                    discard;
                return c;
            }
            ENDCG
        }
    }
}
