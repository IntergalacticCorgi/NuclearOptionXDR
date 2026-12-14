Shader "Hidden/XDR/UIComposite" {
 Properties { _XDRUITexture ("Resolved UI", 2D) = "black" {} }
 SubShader { Cull Off ZWrite Off ZTest Always
 CGINCLUDE
 #include "UnityCG.cginc"
 sampler2D _XDRUITexture;
 float _XDRUIFlip;
 float2 uvUI(float2 uv) { return float2(uv.x,lerp(uv.y,1-uv.y,_XDRUIFlip)); }
 float _XDRUIScale;
 float _XDRHUDCorrection, _XDRHUDBlend;
 #define V v2f_img
 float4 composite(V i):SV_Target { float4 u=tex2D(_XDRUITexture,uvUI(i.uv)); return float4(max(0,u.rgb)*_XDRUIScale,saturate(u.a)); }
 float4 rgb(V i):SV_Target { return float4(tex2D(_XDRUITexture,uvUI(i.uv)).rgb*_XDRUIScale,1); }
 float4 alpha(V i):SV_Target { return float4(tex2D(_XDRUITexture,uvUI(i.uv)).aaa*_XDRUIScale,1); }
 float4 hud(V i):SV_Target { float4 u=tex2D(_XDRUITexture,uvUI(i.uv)); float3 c=max(0,u.rgb); float a=saturate(u.a); float m=saturate(max(c.r,max(c.g,c.b))); float derived=(_XDRHUDBlend>3.5)?a*smoothstep(0.002,0.035,m):(_XDRHUDBlend>2.5)?min(a,saturate(m*2)):m; return float4(c*_XDRUIScale,lerp(a,derived,saturate(_XDRHUDCorrection))); }
 float4 additive(V i):SV_Target { return float4(max(0,tex2D(_XDRUITexture,uvUI(i.uv)).rgb)*_XDRUIScale,0); }
 ENDCG
 Pass { Blend One OneMinusSrcAlpha
 CGPROGRAM
 #pragma target 4.0
 #pragma only_renderers d3d11
 #pragma vertex vert_img
 #pragma fragment composite
 ENDCG
 }
 Pass { Blend Off
 CGPROGRAM
 #pragma target 4.0
 #pragma only_renderers d3d11
 #pragma vertex vert_img
 #pragma fragment rgb
 ENDCG
 }
 Pass { Blend Off
 CGPROGRAM
 #pragma target 4.0
 #pragma only_renderers d3d11
 #pragma vertex vert_img
 #pragma fragment alpha
 ENDCG
 }
 Pass { Blend SrcAlpha OneMinusSrcAlpha
 CGPROGRAM
 #pragma target 4.0
 #pragma only_renderers d3d11
 #pragma vertex vert_img
 #pragma fragment composite
 ENDCG
 }
 Pass { Blend One One
 CGPROGRAM
 #pragma target 4.0
 #pragma only_renderers d3d11
 #pragma vertex vert_img
 #pragma fragment additive
 ENDCG
 }
 Pass { Blend One OneMinusSrcAlpha
 CGPROGRAM
 #pragma target 4.0
 #pragma only_renderers d3d11
 #pragma vertex vert_img
 #pragma fragment hud
 ENDCG
 }
 }
}
