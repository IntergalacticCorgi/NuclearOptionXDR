Shader "Hidden/XDR/SceneHDR" {
 Properties { _MainTex ("Final", 2D) = "white" {} _SceneTex ("Scene", 2D) = "black" {} }
 SubShader { Cull Off ZWrite Off ZTest Always
 Pass { CGPROGRAM
 #pragma vertex vert_img
 #pragma fragment frag
 #pragma target 3.0
 #pragma only_renderers d3d11 metal
 #include "UnityCG.cginc"
 sampler2D _MainTex, _SceneTex;
 float _FlipY, _SceneFlip, _White, _Peak, _Exposure, _Mix, _Contrast, _Highlight, _Shadow, _Threshold, _Selective, _Transition, _BaseScale;
 float4 frag(v2f_img i) : SV_Target {
   float2 uv=float2(i.uv.x,lerp(i.uv.y,1-i.uv.y,_FlipY));
   float2 suv=float2(i.uv.x,lerp(i.uv.y,1-i.uv.y,_SceneFlip));
   float3 scene=max(tex2D(_SceneTex,suv).rgb,0)*_Exposure;
   float3 final=max(tex2D(_MainTex,uv).rgb,0);
   float y=dot(scene,float3(.2126,.7152,.0722));
   float span=max(.01,_Peak-_White);
   float t=max(.01,_Threshold);
   float baseY=y<=t?t*pow(max(0,y/t),_Contrast):y;
   float shadowWeight=1-smoothstep(0,t,baseY);
   baseY=lerp(baseY,t*pow(max(0,baseY/t),_Shadow),shadowWeight);
   float boost=(_Highlight-1)*max(0,y-t)*smoothstep(t,t+max(.05,_Transition),y);
   float z=baseY+boost;
   float mapped=z<=1?z*_White:_White+span*(1-exp(-(z-1)*_White/span));
   float3 native=scene*(mapped/max(y,1e-6));
   native*=min(1,_Peak/max(1e-6,max(native.r,max(native.g,native.b))));
   if (_Selective > .5) {
       final*= _BaseScale;
       float mask=smoothstep(t,t+max(.05,_Transition),y)*saturate(_Mix);
       float3 extra=max(native-final,0);
       float3 result=final+extra*mask;
       return float4(result*min(1,_Peak/max(1e-6,max(result.r,max(result.g,result.b)))),1);
   }
   return float4(lerp(final,native,_Mix),1);
 }
 ENDCG
 } }
}
