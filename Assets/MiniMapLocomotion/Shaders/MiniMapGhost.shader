// See-through "ghost" silhouette that shows where a movable course object should go.
// _UseClip = 1 for the copy on the mini-map (clipped to the board), 0 for the life-size one in the world.
Shader "MiniMap/Ghost"
{
    Properties
    {
        _Color ("Color", Color) = (0.2, 0.8, 1, 0.35)
        _RimPower ("Rim Power", Range(0.5, 8)) = 2.5
        _UseClip ("Clip To Mini-Map", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Back

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            fixed4 _Color;
            half _RimPower;
            float _UseClip;
            float4x4 _MiniMapWorldToClip;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                if (_UseClip > 0.5)
                {
                    float3 p = mul(_MiniMapWorldToClip, float4(i.worldPos, 1.0)).xyz;
                    clip(1.0 - max(abs(p.x), max(abs(p.y), abs(p.z))));
                }
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.worldPos);
                half rim = 1.0 - saturate(dot(normalize(i.worldNormal), viewDir));
                fixed4 c = _Color;
                c.a = saturate(_Color.a + pow(rim, _RimPower) * 0.6);
                return c;
            }
            ENDCG
        }
    }
    Fallback Off
}
