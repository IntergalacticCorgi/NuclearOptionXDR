Shader "Hidden/XDR/Overlay14" {
 SubShader {
 Tags { "RenderPipeline"="UniversalPipeline" }
 Cull Off ZWrite Off ZTest Always
 HLSLINCLUDE
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
 TEXTURE2D_X(_OverlayUITexture);
 float _XDROverlayMode;
 float4 Probe(Varyings i):SV_Target {
  UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
  if (_XDROverlayMode < 2.5) return float4(1,0,1,1);
  float4 scene = SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,i.texcoord);
  if (_XDROverlayMode < 3.5) return scene;
  float4 ui = SAMPLE_TEXTURE2D_X(_OverlayUITexture,sampler_LinearClamp,i.texcoord);
  if (_XDROverlayMode < 4.5) return float4(ui.rgb,1);
  if (_XDROverlayMode < 5.5) return float4(ui.aaa,1);
  if (_XDROverlayMode < 6.5) return float4(scene.rgb*(1-saturate(ui.a))+ui.rgb,1);
  return float4(scene.rgb*2,1);
 }
 ENDHLSL
 Pass { Name "XDRProbe0"
 HLSLPROGRAM
 #pragma target 4.5
 #pragma only_renderers d3d11
 #pragma vertex Vert
 #pragma fragment Probe
 ENDHLSL
 }
 Pass { Name "XDRProbe1"
 HLSLPROGRAM
 #pragma target 4.5
 #pragma only_renderers d3d11
 #pragma vertex Vert
 #pragma fragment Probe
 ENDHLSL
 }
 Pass { Name "XDRProbe2"
 HLSLPROGRAM
 #pragma target 4.5
 #pragma only_renderers d3d11
 #pragma vertex Vert
 #pragma fragment Probe
 ENDHLSL
 }
 }
 Fallback Off
}
