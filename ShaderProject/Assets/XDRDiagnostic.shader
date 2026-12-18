Shader "Hidden/XDR/Diagnostic13" {
 SubShader { Pass { ZTest Always ZWrite Off Cull Off
 HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #pragma target 3.0
 #include "UnityCG.cginc"
 float4 vert(float4 p:POSITION):SV_POSITION { return UnityObjectToClipPos(p); }
 float4 frag():SV_Target { return float4(1,0,1,1); }
 ENDHLSL
 } } Fallback Off
}
