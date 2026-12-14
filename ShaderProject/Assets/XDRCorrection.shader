Shader "Hidden/XDR/Correction" {
 Properties { _MainTex ("Source", 2D) = "white" {} }
 SubShader { Cull Off ZWrite Off ZTest Always
 Pass { CGPROGRAM
 #pragma vertex vert_img
 #pragma fragment frag
 #pragma target 3.0
 #pragma only_renderers d3d11 metal
 #include "UnityCG.cginc"
 sampler2D _MainTex;
float _FlipY;
 float _Gain, _Strength, _Threshold, _Cap, _White, _Contrast, _Exponent, _Reference;
 float4 frag(v2f_img i) : SV_Target {
   float4 c=tex2D(_MainTex,float2(i.uv.x,lerp(i.uv.y,1.0-i.uv.y,_FlipY)));
   float3 rgb=max(c.rgb,0);
   float m=max(rgb.r,max(rgb.g,rgb.b));
   float l=dot(rgb,float3(.2126,.7152,.0722));
   float w=min(_White,_Cap);
   float baseY=w*pow(saturate(l/_Reference),_Contrast);
   float t=max(0,(l-_Reference)/max(.01,1-_Reference));
   float boost=pow(t,_Exponent)*(_Gain/2)*(_Strength/4);
   float y=baseY+(_Cap-w)*(1-exp(-boost));
   float scale=l>1e-6?min(y/l,_Cap/max(m,1e-6)):0;
   return float4(rgb*scale,c.a);
 }
 ENDCG
 } }
}
