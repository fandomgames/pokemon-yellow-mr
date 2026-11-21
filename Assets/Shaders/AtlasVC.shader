Shader "Custom/AtlasVC"
{
    // Diorama opaque: atlas texture times vertex color, with alpha
    // cutout and an optional arena clip rectangle (map-local space)
    // that hides scenery around a battle.
    Properties
    {
        _MainTex ("Atlas", 2D) = "white" {}
        _ArenaOn ("Arena Clip", Float) = 0
        _ArenaRect ("Arena Rect", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            ZWrite On
            ZTest LEqual
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };
            struct v2f
            {
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                float3 localPos : TEXCOORD1;
                float4 pos : SV_POSITION;
            };
            sampler2D _MainTex;
            float _ArenaOn;
            float4 _ArenaRect;
            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                o.localPos = v.vertex.xyz;
                return o;
            }
            fixed4 frag(v2f i) : SV_Target
            {
                if (_ArenaOn > 0.5 &&
                    i.localPos.x > _ArenaRect.x && i.localPos.x < _ArenaRect.z &&
                    i.localPos.z > _ArenaRect.y && i.localPos.z < _ArenaRect.w)
                    discard;
                fixed4 c = tex2D(_MainTex, i.uv) * i.color;
                if (c.a < 0.5)
                    discard;
                return c;
            }
            ENDCG
        }
    }
}
