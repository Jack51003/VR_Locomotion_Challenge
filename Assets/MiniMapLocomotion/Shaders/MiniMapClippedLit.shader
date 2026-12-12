// Lit shader for the mini-map replica. Anything outside the board's map area (a box set every
// frame by MiniMapReplica through _MiniMapWorldToClip) is discarded, so the replica looks like it
// is "inside" the board instead of spilling over its edges. Built-in render pipeline.
Shader "MiniMap/ClippedLit"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _VertexColorStrength ("Vertex Color Strength", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 150

        CGPROGRAM
        // Lambert + no extra lights + no shadows: cheap enough for hundreds of replica pieces on Quest.
        #pragma surface surf Lambert noforwardadd noshadow nolightmap nodynlightmap nodirlightmap nometa
        #pragma target 3.0

        sampler2D _MainTex;
        fixed4 _Color;
        half _VertexColorStrength;
        float4x4 _MiniMapWorldToClip;

        struct Input
        {
            float2 uv_MainTex;
            float3 worldPos;
            float4 color : COLOR;
        };

        void surf (Input IN, inout SurfaceOutput o)
        {
            float3 p = mul(_MiniMapWorldToClip, float4(IN.worldPos, 1.0)).xyz;
            clip(1.0 - max(abs(p.x), max(abs(p.y), abs(p.z))));

            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            c.rgb *= lerp(fixed3(1,1,1), IN.color.rgb, _VertexColorStrength);
            o.Albedo = c.rgb;
            o.Alpha = 1;
        }
        ENDCG
    }
    Fallback Off
}
