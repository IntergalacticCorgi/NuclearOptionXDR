Shader "Hidden/XDR/DirectLut" {
 Properties { _BlitTexture ("Original LUT", 2D) = "white" {} }
 SubShader { Cull Off ZWrite Off ZTest Always
 Pass { HLSLPROGRAM
 #pragma vertex Vert
 #pragma fragment frag
 #pragma target 4.0
 #pragma only_renderers d3d11
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
 float _Size,_BaseScale,_Peak,_Threshold,_Transition,_Gain,_Mix,_Diagnostic,_MaxChannel;
 // Unity LogC LUT coordinate inverse (standard non-precise branch).
 float3 Decode(float3 v) { return max(0,(pow(10,(v-.386036)/.244161)-.047996)/5.555556); }
 float4 frag(Varyings i) : SV_Target {
   int2 p=int2(i.positionCS.xy);
   float3 base=max(0,LOAD_TEXTURE2D_X(_BlitTexture,p).rgb)*_BaseScale;
   float3 scene=Decode(float3(fmod(p.x,_Size),p.y,floor(p.x/_Size))/(_Size-1));
   float y=dot(scene,float3(.2126,.7152,.0722));
   if(_MaxChannel>0.5) y=max(scene.r,max(scene.g,scene.b));
   if(_Diagnostic>0.5 && _Diagnostic<1.5) {
     float3 band=y<.5?float3(.1,.1,.1):y<1?float3(0,.5,1):y<2?float3(0,1,0):y<4?float3(1,1,0):y<8?float3(1,0,0):float3(1,0,1);
     return float4(band*_BaseScale,1);
   }
   if(_Diagnostic>1.5 && y>_Threshold) return float4(_Peak,_Peak,_Peak,1);
   float m=max(base.r,max(base.g,base.b));
   float head=max(0,_Peak-m);
   float excess=max(0,y-_Threshold);
   float amount=head*(1-exp(-log(1+excess)*_Gain/3.0))*smoothstep(_Threshold,_Threshold+_Transition,y)*saturate(_Mix);
   // Preserve graded hue at onset; gently reduce saturation near peak.
   // Mode B and zero gain remain identical to the previous base path.
   if(m>1e-5 && amount>0) {
     float3 hue=base/m;
     float target=m+amount;
     float compression=smoothstep(.65,1.0,target/max(_Peak,1e-5))*saturate(amount/max(head,1e-5));
     hue=lerp(hue,float3(1,1,1),compression*.65);
     base=hue*target;
   }
   base*=min(1,_Peak/max(1e-5,max(base.r,max(base.g,base.b))));
   return float4(base,1);
 }
 ENDHLSL
 } }
}
