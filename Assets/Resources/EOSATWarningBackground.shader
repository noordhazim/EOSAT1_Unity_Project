Shader "EOSAT/Warning/Background"
{
    Properties { _Tint ("Warning tint", Color) = (1,.12,.12,0) }
    SubShader
    {
        Tags { "Queue"="Transparent-499" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        ZTest LEqual
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            struct appdata { float4 vertex : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            fixed4 _Tint;
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                // Pin to the far depth so all opaque scene objects win the test.
                #if defined(UNITY_REVERSED_Z)
                    o.pos.z = 0;
                #else
                    o.pos.z = o.pos.w;
                #endif
                return o;
            }
            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                return _Tint;
            }
            ENDCG
        }
    }
    Fallback Off
}
