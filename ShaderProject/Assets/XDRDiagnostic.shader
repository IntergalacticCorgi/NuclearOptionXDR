Shader "Hidden/XDR/Diagnostic" {
Properties { _MainTex ("Source", 2D) = "white" {} }
SubShader { Cull Off ZWrite Off ZTest Always Pass { CGPROGRAM
#pragma vertex vert_img
#pragma fragment frag
#pragma target 3.0
#pragma only_renderers d3d11 metal
#include "UnityCG.cginc"
sampler2D _MainTex;
float _FlipY;
float4 frag(v2f_img i):SV_Target { float4 c=tex2D(_MainTex,float2(i.uv.x,lerp(i.uv.y,1.0-i.uv.y,_FlipY))); return float4(c.rgb*2,c.a); }
ENDCG
} } }
