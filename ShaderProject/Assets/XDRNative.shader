Shader "Hidden/XDR/NativeCurve" {
 Properties { _MainTex ("Source", 2D) = "white" {} }
 SubShader { Cull Off ZWrite Off ZTest Always
 Pass { CGPROGRAM
 #pragma vertex vert_img
 #pragma fragment frag
 #pragma target 3.0
 #pragma only_renderers d3d11 metal
 #include "UnityCG.cginc"
 sampler2D _MainTex;
 float _Reference, _Headroom;
 float4 frag(v2f_img i) : SV_Target {
 float4 c=tex2D(_MainTex,i.uv);
 float m=max(c.r,max(c.g,c.b));
 float x=max(0,m)/max(.01,_Reference);
 float h=max(.1,_Headroom-1);
 float y=x<=1?x:1+h*(1-exp(-(x-1)/h));
 return float4(c.rgb*(m>1e-6?y*_Reference/m:1),c.a);
 }
 ENDCG
 } }
}
