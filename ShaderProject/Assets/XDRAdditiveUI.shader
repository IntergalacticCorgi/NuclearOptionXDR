Shader "Hidden/XDR/AdditiveUI" {
 Properties {
 [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
 _Color ("Tint", Color) = (1,1,1,1)
 _StencilComp ("Stencil Comparison", Float) = 8
 _Stencil ("Stencil ID", Float) = 0
 _StencilOp ("Stencil Operation", Float) = 0
 _StencilWriteMask ("Stencil Write Mask", Float) = 255
 _StencilReadMask ("Stencil Read Mask", Float) = 255
 _ColorMask ("Color Mask", Float) = 15
 [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Alpha Clip", Float) = 0
 _XDRTextureMode ("Texture mode", Float) = 0
 }
 SubShader {
 Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "CanUseSpriteAtlas"="True" }
 Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
 Cull Off Lighting Off ZWrite Off ZTest [unity_GUIZTestMode]
 Blend One One, Zero One
 ColorMask RGB
 Pass {
 CGPROGRAM
 #pragma target 4.0
 #pragma only_renderers d3d11
 #pragma vertex vert
 #pragma fragment frag
 #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
 #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
 #include "UnityCG.cginc"
 #include "UnityUI.cginc"
 struct app { float4 vertex:POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; };
 struct v2f { float4 pos:SV_POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; float4 local:TEXCOORD1; };
 sampler2D _MainTex; float4 _Color, _TextureSampleAdd, _ClipRect; float _XDRTextureMode;
 v2f vert(app v) { v2f o; o.local=v.vertex; o.pos=UnityObjectToClipPos(v.vertex); o.uv=v.uv; o.color=v.color*_Color; return o; }
 float4 frag(v2f i):SV_Target {
 float4 t=tex2D(_MainTex,i.uv)+_TextureSampleAdd;
 float a=saturate(t.a*i.color.a);
 #ifdef UNITY_UI_CLIP_RECT
 a*=UnityGet2DClipping(i.local.xy,_ClipRect);
 #endif
 #ifdef UNITY_UI_ALPHACLIP
 clip(a-0.001);
 #endif
 float3 rgb=(_XDRTextureMode>0.5?float3(1,1,1):max(0,t.rgb))*i.color.rgb*a;
 return float4(rgb,0);
 }
 ENDCG
 }
 }
}
