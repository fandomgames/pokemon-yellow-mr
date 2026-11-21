Shader "Custom/DepthOnly"
{
    // Invisible occluder: writes depth, no color. Tracked-hand meshes
    // using this hide virtual content behind the real hand (and are
    // hidden by content in front), giving true hand occlusion with
    // zero packages beyond the hand-tracking subsystem.
    //
    // Queue Geometry-10: a depth-only occluder only works if it draws
    // BEFORE the content it hides (ColorMask 0 can't erase color already
    // written). In plain Geometry it shared a queue with the diorama and
    // the per-object distance sort could draw the map first, swallowing
    // the hand. It also stamps stencil 1 so the deliberately on-top map
    // layers (character billboards, bubble ink: ZTest Always) skip the
    // hand's pixels too.
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry-10" }
        Pass
        {
            ColorMask 0
            ZWrite On
            ZTest LEqual
            Stencil
            {
                Ref 1
                Comp Always
                Pass Replace
            }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f
            {
                float4 pos : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }
            fixed4 frag(v2f i) : SV_Target { return 0; }
            ENDCG
        }
    }
}
