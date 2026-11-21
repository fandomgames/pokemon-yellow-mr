Shader "Custom/VoxelVC"
{
    // Voxel figures (desk Pikachu, battle Pokemon): vertex color times a
    // soft fixed key light, so faces read as 3D while palette colors stay
    // saturated. Standard ignores vertex colors entirely, which rendered
    // these meshes plain white and blown out under the scene light.
    // Fixed world-space key (high, slightly toward the viewer's side) so
    // the look doesn't depend on the scene's directional light.
    Properties
    {
        _Ambient ("Ambient (shadow floor)", Range(0, 1)) = 0.55
        _Color ("Tint (hit flash pushes >1)", Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            ZWrite On
            ZTest LEqual
            Cull Back
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                fixed4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f
            {
                float4 pos : SV_POSITION;
                fixed4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            float _Ambient;
            fixed4 _Color;
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                float3 n = normalize(UnityObjectToWorldNormal(v.normal));
                float3 key = normalize(float3(0.35, 1.0, -0.45));
                float shade = _Ambient + (1.0 - _Ambient) * saturate(dot(n, key));
                float3 c = v.color.rgb;
            #ifndef UNITY_COLORSPACE_GAMMA
                // Linear project: vertex colors are authored sRGB and are
                // NOT converted by Unity (textures are). Unconverted they
                // render washed-out pale.
                c = GammaToLinearSpace(c);
            #endif
                o.color = fixed4(c * shade * _Color.rgb, 1);
                return o;
            }
            fixed4 frag(v2f i) : SV_Target
            {
                return i.color;
            }
            ENDCG
        }
    }
}
