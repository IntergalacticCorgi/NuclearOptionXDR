using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering.Universal;
using UnityEngine.Experimental.Rendering;

[BepInPlugin("local.nuclearoption.xdr", "Nuclear Option XDR", "1.0.3")]
public class XDR : BaseUnityPlugin {
    private bool testing, forceTone, probeRunning;
    private bool resumeMissionHDR, missionExportPending;
    private int materialExportFrame;
    private bool InMission => SceneManager.GetActiveScene().name == "GameWorld";
    private void MissionSceneChanged(Scene oldScene, Scene newScene) {
        if(newScene.name != "GameWorld") {
            resumeMissionHDR |= (testing && persistent) || menuSuspended;
            missionExportPending=false; referencePending=false; uiCapture=false;
            if(testing || menuSuspended || HDROutputSettings.main.active) Recover();
            lastGameplayCamera=-100f;
            Logger.LogInfo("XDR MISSION SDR scene="+newScene.name+" resume="+resumeMissionHDR);
        }
    }
    private void QueueMaterialExport(string source) {
        Logger.LogInfo("XDR UI material export requested via "+source);
        SetCalibrationGUI(false);
        missionExportPending=true; materialExportFrame=Time.frameCount+2;
    }
    private float deadline, nextReport;
    private ConfigEntry<KeyCode> testKey, toneKey, probeKey, recoveryKey, patternKey;
    private bool pattern, autoSample;
    private float sampleAt;
    private Texture2D patternTexture;
    private ConfigEntry<KeyCode> repairKey;
    private bool repair = false;
    private RenderTexture scene;
    private RTHandle sceneHandle;
    private int capturedFrame = -1;
    private CapturePass capture;
    private int stage;
    private bool modern = false, disablePost;
    private ConfigEntry<KeyCode> persistentKey;
    private ConfigEntry<float> testSeconds;
    private bool persistent;
    private ConfigEntry<bool> autoMenuSDR;
    private ConfigEntry<float> contrast, highlightExponent, diffuseReference;
    private bool resumeSceneHDR;
    private bool menuSuspended, resumeCorrection, resumeDiagnostic, resumeNative;
    private float resumeAfter;
    private bool MenuBlocked => Time.timeScale <= 0.001f || !GameplayReady;
    private void SuspendMenu() {
        if(!testing || !persistent) { Recover(); return; }
        resumeSceneHDR=sceneHDR; resumeCorrection=correction; resumeDiagnostic=diagnostic; resumeNative=nativeCurve;
        Recover(); menuSuspended=true; resumeAfter=Time.realtimeSinceStartup+0.5f;
        Logger.LogInfo("XDR MENU suspended to SDR");
    }
    private void ResumeMenu() {
        if(recoveryLatch || MenuBlocked || Time.realtimeSinceStartup<resumeAfter || HDROutputSettings.main.active || restoreTonePending || !HDROutputSettings.main.available) return;
        menuSuspended=false; savedTone=HDROutputSettings.main.automaticHDRTonemapping;
        persistent=true; testing=true; sceneHDR=resumeSceneHDR; correction=resumeCorrection; diagnostic=resumeDiagnostic; nativeCurve=resumeNative;
        HDROutputSettings.main.RequestHDRModeChange(true);
        Logger.LogInfo("XDR MENU restored HDR correction="+correction);
    }
    private float lastGameplayCamera = -100f;
    private bool savedTone, restoreTonePending;
    private ConfigEntry<float> exposure, paperWhite, peak, saturation;
    private ConfigEntry<bool> calibrate;
    private ConfigEntry<KeyCode> brighter, darker, calibrationKey;
    private Harmony harmony;
    private ConfigEntry<KeyCode> outputKey;
    private ConfigEntry<int> outputMode;
    private float nextOutputReport;
    private ConfigEntry<KeyCode> correctionKey;
    private ConfigEntry<float> outputGain, highlightStrength, highlightThreshold;
    private bool correction, nativeCurve;
    private Material nativeMaterial;
    private RenderTexture nativeCopy;
    private NativePass nativePass;
    private ConfigEntry<KeyCode> nativeKey;
    private ConfigEntry<float> nativeReference;
    private int nativeFrame=-1;
    private bool ShaderChord() { return (Input.GetKey(KeyCode.LeftControl)||Input.GetKey(KeyCode.RightControl)) && (Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift)); }
    private AssetBundle LoadShaderBundle() {
        var path=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(XDR).Assembly.Location),"xdrshader");
        var bytes=System.IO.File.ReadAllBytes(path);
        Logger.LogInfo("XDR BUNDLE path="+path+" size="+bytes.Length+" header="+BitConverter.ToString(bytes,0,Math.Min(32,bytes.Length)));
        var bundle=AssetBundle.LoadFromFile(path);
        if(bundle==null) { Logger.LogWarning("XDR BUNDLE file load rejected; trying memory"); bundle=AssetBundle.LoadFromMemory(bytes); }
        if(bundle==null) throw new Exception("AssetBundle rejected by runtime via file and memory");
        Logger.LogInfo("XDR BUNDLE loaded: "+string.Join(",",bundle.GetAllAssetNames()));
        return bundle;
    }
    private void ToggleNative() {
        if(nativeCurve) { nativeCurve=false; Logger.LogInfo("XDR NATIVE disabled"); return; }
        if(!testing || !HDROutputSettings.main.active) return;
        try {
            if(correctionBundle==null) correctionBundle=LoadShaderBundle();
            if(correctionBundle==null) throw new Exception("shader bundle missing");
            if(nativeMaterial==null) { var sh=correctionBundle.LoadAsset<Shader>("Assets/XDRNative.shader"); if(sh==null || !sh.isSupported) throw new Exception("native shader unsupported"); nativeMaterial=new Material(sh); }
            correction=false; diagnostic=false; repair=false; pattern=false; nativeCurve=true; nativeFrame=-1; Logger.LogInfo("XDR NATIVE enabled");
        } catch(Exception e) { nativeCurve=false; Logger.LogWarning("XDR NATIVE "+e); }
    }
    private sealed class NativePass : ScriptableRenderPass {
        private readonly XDR o;
        public NativePass(XDR owner) { o=owner; renderPassEvent=RenderPassEvent.BeforeRenderingPostProcessing; ConfigureInput(ScriptableRenderPassInput.Color); }
        public override void Execute(ScriptableRenderContext context, ref RenderingData data) {
            if((o.autoMenuSDR.Value && o.MenuBlocked) || !o.nativeCurve || !o.testing || !HDROutputSettings.main.active || data.cameraData.camera.name!="postProcessingRenderer" || o.nativeFrame==Time.frameCount) return;
            CommandBuffer cmd=null;
            try {
                var source=data.cameraData.renderer.cameraColorTargetHandle;
                if(source==null || source.rt==null) throw new Exception("no intermediate color target");
                var d=source.rt.descriptor; d.graphicsFormat=GraphicsFormat.R16G16B16A16_SFloat; d.depthBufferBits=0; d.msaaSamples=1; d.bindMS=false; d.useMipMap=false; d.autoGenerateMips=false; d.enableRandomWrite=false;
                if(o.nativeCopy==null || o.nativeCopy.width!=d.width || o.nativeCopy.height!=d.height) { if(o.nativeCopy!=null) { o.nativeCopy.Release(); UnityEngine.Object.Destroy(o.nativeCopy); } o.nativeCopy=new RenderTexture(d); if(!o.nativeCopy.Create()) throw new Exception("allocation failed"); }
                o.nativeMaterial.SetFloat("_Reference",Mathf.Clamp(o.nativeReference.Value,.1f,4f));
                o.nativeMaterial.SetFloat("_Headroom",Mathf.Clamp(o.peak.Value/o.paperWhite.Value,1.1f,20f));
                cmd=CommandBufferPool.Get("XDR native pre-post experiment");
                cmd.Blit(source.nameID,new RenderTargetIdentifier(o.nativeCopy),o.nativeMaterial,0);
                cmd.Blit(new RenderTargetIdentifier(o.nativeCopy),source.nameID);
                context.ExecuteCommandBuffer(cmd);
                o.nativeFrame=Time.frameCount;
                if(Time.realtimeSinceStartup>=o.nextCaptureReport) { o.nextCaptureReport=Time.realtimeSinceStartup+3f; o.Logger.LogInfo("XDR NATIVE executed camera="+data.cameraData.camera.name+" format="+source.rt.graphicsFormat); }
            } catch(Exception e) { o.nativeCurve=false; o.Logger.LogWarning("XDR NATIVE failed "+e); } finally { if(cmd!=null) CommandBufferPool.Release(cmd); }
        }
    }
    private Material correctionMaterial;
    private AssetBundle correctionBundle;
    private RenderTexture finalCopy;
    private void ToggleCorrection() {
        if(diagnostic) { diagnostic=false; correction=false; }
        if(correction) { correction=false; Logger.LogInfo("XDR FINAL disabled"); return; }
        if(!testing || !HDROutputSettings.main.active || repair) return;
        try {
            if(correctionMaterial==null) {
                var path=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(XDR).Assembly.Location),"xdrshader");
                if(!System.IO.File.Exists(path)) { Logger.LogWarning("XDR FINAL optional shader bundle missing; see README"); return; }
                if(correctionBundle==null) correctionBundle=LoadShaderBundle();
                if(correctionBundle==null) throw new Exception("bundle load failed");
                var shader=correctionBundle.LoadAsset<Shader>("Assets/XDRCorrection.shader");
                if(shader==null || !shader.isSupported) throw new Exception("shader unavailable or unsupported");
                correctionMaterial=new Material(shader);
            }
            nativeCurve=false; correction=true; Logger.LogInfo("XDR FINAL enabled");
        } catch(Exception e) { correction=false; Logger.LogWarning("XDR FINAL "+e); }
    }
    private bool diagnostic;
    private ConfigEntry<bool> flipFinal;
    private ConfigEntry<KeyCode> flipKey, gainUp, gainDown, diagnosticKey;
    private Material diagnosticMaterial;
    private void ToggleDiagnostic() {
        if(diagnostic && correction) { correction=false; diagnostic=false; Logger.LogInfo("XDR DIAGNOSTIC disabled"); return; }
        if(!testing || !HDROutputSettings.main.active) return;
        try {
            if(correctionBundle==null) correctionBundle=LoadShaderBundle();
            if(diagnosticMaterial==null) { var sh=correctionBundle.LoadAsset<Shader>("Assets/XDRDiagnostic.shader"); if(sh==null || !sh.isSupported) throw new Exception("diagnostic shader unsupported"); diagnosticMaterial=new Material(sh); }
            nativeCurve=false; repair=false; pattern=false; diagnostic=true; correction=true; Logger.LogInfo("XDR DIAGNOSTIC enabled");
        } catch(Exception e) { diagnostic=false; correction=false; Logger.LogWarning("XDR DIAGNOSTIC "+e); }
    }
    private void CorrectFinal() {
        if(finalCopy==null || finalCopy.width!=Screen.width || finalCopy.height!=Screen.height) {
            if(finalCopy!=null) { finalCopy.Release(); Destroy(finalCopy); }
            finalCopy=new RenderTexture(Screen.width,Screen.height,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
            if(!finalCopy.Create()) throw new Exception("final target allocation failed");
        }
        ScreenCapture.CaptureScreenshotIntoRenderTexture(finalCopy);
        (diagnostic?diagnosticMaterial:correctionMaterial).SetFloat("_FlipY",flipFinal.Value?1f:0f);
        if(!diagnostic) correctionMaterial.SetFloat("_Gain",Mathf.Clamp(outputGain.Value,0.5f,8f));
        if(!diagnostic) correctionMaterial.SetFloat("_Strength",Mathf.Clamp(highlightStrength.Value,0f,16f));
        if(!diagnostic) correctionMaterial.SetFloat("_Threshold",Mathf.Clamp(highlightThreshold.Value,.4f,.95f));
        if(!diagnostic) {
            correctionMaterial.SetFloat("_Cap",Mathf.Clamp(peak.Value/80f,1f,20f));
            correctionMaterial.SetFloat("_White",Mathf.Clamp(paperWhite.Value/80f,.5f,5f));
            correctionMaterial.SetFloat("_Contrast",Mathf.Clamp(contrast.Value,.8f,2f));
            correctionMaterial.SetFloat("_Exponent",Mathf.Clamp(highlightExponent.Value,1f,4f));
            correctionMaterial.SetFloat("_Reference",Mathf.Clamp(diffuseReference.Value,.2f,.9f));
        }
        var old=RenderTexture.active; bool srgb=GL.sRGBWrite;
        try { GL.sRGBWrite=false; Graphics.Blit(finalCopy,(RenderTexture)null,diagnostic?diagnosticMaterial:correctionMaterial,0); }
        finally { GL.sRGBWrite=srgb; RenderTexture.active=old; }
    }

    // UI repair is independent of LUT generation. No full-screen image copy.
    private ConfigEntry<int> uiRepair;
    private int uiDrawFrame=-1;
    private readonly System.Collections.Generic.Dictionary<string,float> nextUIReports = new System.Collections.Generic.Dictionary<string,float>();
    private bool uiFailed;
    private bool UIActive => testing && HDROutputSettings.main.active && !pattern && !repair;
    private void InitUIHooks() {
        foreach(var t in typeof(UniversalRenderPipelineAsset).Assembly.GetTypes()) {
            if(t.Name!="FinalBlitPass" && t.Name!="DrawScreenSpaceUIPass") continue;
            foreach(var m in t.GetMethods(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly)) {
                var ps=m.GetParameters();
                if(m.Name!="Execute" || ps.Length!=2 || ps[0].ParameterType!=typeof(ScriptableRenderContext) || ps[1].ParameterType!=typeof(RenderingData).MakeByRefType()) continue;
                try { harmony.Patch(m,postfix:new HarmonyMethod(typeof(XDR).GetMethod(nameof(UIExecuted),BindingFlags.Static|BindingFlags.NonPublic))); Logger.LogInfo("XDR UI hook="+t.Name+" "+m); }
                catch(Exception e) { Logger.LogWarning("XDR UI hook failed "+e); }
            }
        }
    }
    private static void UIExecuted(object __instance, ScriptableRenderContext __0, ref RenderingData __1) {
        var o=instance;
        if(o==null || !o.UIActive) return;
        var camera=__1.cameraData.camera;
        if(camera==null || camera.targetTexture!=null) return;
        string name=__instance.GetType().Name;
        if(!o.nextUIReports.TryGetValue(name,out float next) || Time.realtimeSinceStartup>=next) {
            o.nextUIReports[name]=Time.realtimeSinceStartup+2f;
            LoggerUI(o,__instance,camera,__1.cameraData.resolveFinalTarget);
        }
        // UI texture is produced before the final post-processing pass.
        if(name=="DrawScreenSpaceUIPass" && __1.cameraData.resolveFinalTarget && camera.name=="postProcessingRenderer") { o.ResolveUI(__0); }
    }
    private static void LoggerUI(XDR o,object pass,Camera camera,bool final) {
        string details="";
        foreach(var f in pass.GetType().GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)) {
            if(f.Name.IndexOf("ui",StringComparison.OrdinalIgnoreCase)<0 && f.Name.IndexOf("offscreen",StringComparison.OrdinalIgnoreCase)<0) continue;
            try { var v=f.GetValue(pass); details+=" "+f.Name+"="+(v==null?"null":v.ToString()); } catch { }
        }
        // Release: recurring diagnostic omitted.
    }
    private void DrawDirectUI(ScriptableRenderContext context,Camera camera,string stageName) {
        if(uiFailed || uiDrawFrame==Time.frameCount || camera==null || camera.targetTexture!=null) return;
        CommandBuffer cmd=null;
        try {
            cmd=CommandBufferPool.Get("XDR direct UI overlay");
            cmd.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            cmd.SetViewport(camera.pixelRect);
            context.ExecuteCommandBuffer(cmd);
            context.DrawUIOverlay(camera);
            uiDrawFrame=Time.frameCount;
            if(Time.realtimeSinceStartup>=nextUIDrawReport) { nextUIDrawReport=Time.realtimeSinceStartup+3f; Logger.LogInfo("XDR UI direct draw stage="+stageName+" camera="+camera.name); }
        } catch(Exception e) { uiFailed=true; Logger.LogWarning("XDR UI direct draw failed "+e); }
        finally { if(cmd!=null) CommandBufferPool.Release(cmd); }
    }
    private float nextUIDrawReport;
    private ConfigEntry<KeyCode> shaderKey, inspectKey;
    private int shaderMode;
    private readonly System.Collections.Generic.Dictionary<Material,string[]> savedKeywords = new System.Collections.Generic.Dictionary<Material,string[]>();
    private readonly System.Collections.Generic.HashSet<string> seenShaders = new System.Collections.Generic.HashSet<string>();
    private static readonly string[] HdrKeywords = {"HDR_ENCODING", "HDR_COLORSPACE_CONVERSION", "HDR_COLORSPACE_CONVERSION_AND_ENCODING", "HDR_INPUT"};
    private bool Relevant(Material m) {
        if(m==null || m.shader==null) return false;
        string n=m.shader.name.ToLowerInvariant();
        return n.Contains("uberpost") || n.Contains("finalpost") || n.Contains("finalblit") || n.Contains("lutbuilder") || n.Contains("blit");
    }
    private void Describe(Material m) {
        if(!Relevant(m)) return;
        string declared=string.Join(",",Array.ConvertAll(m.shader.keywordSpace.keywords,k=>k.name));
        Logger.LogInfo("XDR MATERIAL name="+m.name+" shader="+m.shader.name+" supported="+m.shader.isSupported+" active="+string.Join(",",m.shaderKeywords)+" declared="+declared);
    }
    private void InspectShaders() {
        foreach(var m in Resources.FindObjectsOfTypeAll<Material>()) if(Relevant(m)) Describe(m);
        foreach(var c in Camera.allCameras) Logger.LogInfo("XDR CAMERA name="+c.name+" depth="+c.depth+" target="+(c.targetTexture==null?"screen":c.targetTexture.name));
    }
    private void RestoreKeywords() {
        foreach(var pair in savedKeywords) if(pair.Key!=null) pair.Key.shaderKeywords=pair.Value;
        savedKeywords.Clear();
    }
    private void InitShaderHooks() {
        int count=0;
        foreach(var t in typeof(VolumeManager).Assembly.GetTypes()) {
            if(t.Name!="HDROutputUtils") continue;
            foreach(var m in t.GetMethods(BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic)) {
                if(m.Name!="ConfigureHDROutput" || !Array.Exists(m.GetParameters(),p=>p.ParameterType==typeof(Material))) continue;
                try { harmony.Patch(m,postfix:new HarmonyMethod(typeof(XDR).GetMethod(nameof(ShaderConfigured),BindingFlags.Static|BindingFlags.NonPublic))); count++; Logger.LogInfo("XDR SHADER hook="+m); }
                catch(Exception e) { Logger.LogWarning("XDR SHADER hook failed "+e.Message); }
            }
        }
        Logger.LogInfo("XDR SHADER hooks="+count);
    }
    private static void ShaderConfigured(object[] __args) {
        var self=instance;
        if(self==null || !self.testing || !HDROutputSettings.main.active || !self.GameplayReady) return;
        try {
            foreach(var a in __args) if(a is Material m && self.Relevant(m)) {
                string signature=m.shader.name+":"+string.Join(",",m.shaderKeywords);
                if(self.seenShaders.Add(signature)) self.Describe(m);
                // Keep the live ACES LUT on its SDR variant, without changing final output keywords.
                if(self.originalACES.Value && self.sdrLut.Value && !self.bypassTone && !self.repair && !self.correction && !self.nativeCurve && m.shader.name.ToLowerInvariant().Contains("lutbuilderhdr")) {
                    foreach(var k in HdrKeywords) if(m.shader.keywordSpace.FindKeyword(k).isValid) m.DisableKeyword(k);
                    if(self.seenShaders.Add("SDR LUT:"+signature)) self.Logger.LogInfo("XDR SDR LUT requested keywords="+string.Join(",",m.shaderKeywords));
                    continue;
                }
                if(false && self.uiRepair.Value==1 && m.shader.name.ToLowerInvariant().Contains("finalblit") && m.shader.keywordSpace.FindKeyword("HDR_ENCODING").isValid) {
                    if(!self.savedKeywords.ContainsKey(m)) self.savedKeywords.Add(m,m.shaderKeywords);
                    m.EnableKeyword("HDR_ENCODING");
                    if(self.seenShaders.Add("UI encoding:"+signature)) self.Logger.LogInfo("XDR UI final blit encoding enabled "+m.name);
                    continue;
                }
                if(self.shaderMode==0 || self.repair || self.correction) continue;
                // Only touch final output materials, never LUT builders or intermediate blits.
                string n=m.shader.name.ToLowerInvariant();
                if(!n.Contains("finalpost") && !n.Contains("finalblit") && !n.Contains("uberpost")) continue;
                string keyword=self.shaderMode==1?HdrKeywords[0]:HdrKeywords[2];
                if(!m.shader.keywordSpace.FindKeyword(keyword).isValid) continue;
                if(!self.savedKeywords.ContainsKey(m)) self.savedKeywords.Add(m,m.shaderKeywords);
                foreach(var k in HdrKeywords) if(k!= "HDR_INPUT" && m.shader.keywordSpace.FindKeyword(k).isValid) m.DisableKeyword(k);
                m.EnableKeyword(keyword);
                if(self.seenShaders.Add("forced:"+signature+keyword)) self.Logger.LogInfo("XDR SHADER forced="+keyword+" material="+m.name);
            }
        } catch(Exception e) { self.shaderMode=0; self.RestoreKeywords(); self.Logger.LogWarning("XDR SHADER failed "+e); }
    }
    private static readonly float[] Levels = {0.1125f,0.3125f,1.125f,3.125f,6.25f,10f,12.5f,20f};
    private void InitOutputHooks() {
        int count=0;
        foreach(var type in typeof(UniversalRenderPipelineAsset).Assembly.GetTypes()) {
            foreach(var method in type.GetMethods(BindingFlags.Static|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly)) {
                if(method.Name != "GetHDROutputLuminanceParameters" || method.ContainsGenericParameters) continue;
                try {
                    if(method.ReturnType==typeof(Vector4)) {
                        harmony.Patch(method,postfix:new HarmonyMethod(typeof(XDR).GetMethod(nameof(OutputVector),BindingFlags.Static|BindingFlags.NonPublic))); count++;
                    } else if(method.ReturnType==typeof(void) && method.GetParameters().Length==4 && method.GetParameters()[3].ParameterType==typeof(Vector4).MakeByRefType()) {
                        harmony.Patch(method,postfix:new HarmonyMethod(typeof(XDR).GetMethod(nameof(OutputRef),BindingFlags.Static|BindingFlags.NonPublic))); count++;
                    }
                    Logger.LogInfo("XDR OUTPUT signature="+type.FullName+" "+method);
                } catch(Exception e) { Logger.LogWarning("XDR OUTPUT hook failed "+e.Message); }
            }
        }
        Logger.LogInfo("XDR OUTPUT hooks="+count);
    }
    private static void OutputVector(ref Vector4 __result) { if(instance!=null) __result=instance.AdjustOutput(__result); }
    private static void OutputRef(ref Vector4 __3) { if(instance!=null) __3=instance.AdjustOutput(__3); }
    private Vector4 AdjustOutput(Vector4 v) {
        if(!testing || !HDROutputSettings.main.active || repair || !GameplayReady) return v;
        var old=v;
        // Only modify the expected (min,max,paper white, reciprocal paper white) layout.
        bool layout=v.x>=0 && v.x<10 && v.y>=100 && v.z>=40 && v.z<=500 && Mathf.Abs(v.z*v.w-1f)<0.02f;
        if((layout || (v == Vector4.zero && outputMode.Value==3)) && outputMode.Value!=0) {
            float white=outputMode.Value!=2?Mathf.Clamp(paperWhite.Value,80f,500f):80f;
            if(!layout) v.x=0.005f;
            v.y=Mathf.Clamp(peak.Value,400f,1600f); v.z=white; v.w=1f/white;
        }
        if(Time.realtimeSinceStartup>=nextOutputReport) {
            nextOutputReport=Time.realtimeSinceStartup+2f;
            // Release: recurring diagnostic omitted.
        }
        return v;
    }

    private ConfigEntry<KeyCode> gradingKey;
    private ConfigEntry<int> gradingMode;
    private UniversalRenderPipelineAsset changedAsset;
    private ColorGradingMode savedGrading;
    private void RestoreGrading() {
        if(changedAsset != null) changedAsset.colorGradingMode = savedGrading;
        changedAsset = null;
    }
    private void ApplyGrading() {
        var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if(!testing || !calibrate.Value || gradingMode.Value == 0 || asset == null) { RestoreGrading(); return; }
        if(changedAsset != asset) { RestoreGrading(); changedAsset=asset; savedGrading=asset.colorGradingMode; }
        asset.colorGradingMode=ColorGradingMode.HighDynamicRange;
    }
    private void CycleGrading() {
        gradingMode.Value=(Mathf.Clamp(gradingMode.Value,0,3)+1)%4;
        ApplyGrading();
        Logger.LogInfo("XDR GRADING mode="+gradingMode.Value);
        autoSample=true; sampleAt=Time.realtimeSinceStartup+1f;
    }
    private static XDR instance;
    private Camera currentCamera;
    private float nextCalibrationReport;
    private int patchedUpdates;
    private bool applying;
    private readonly System.Collections.Generic.List<Action> restoreStack = new System.Collections.Generic.List<Action>();
    private readonly System.Collections.Generic.HashSet<VolumeComponent> touched = new System.Collections.Generic.HashSet<VolumeComponent>();
    private void RestoreStack() {
        foreach(var restore in restoreStack) restore();
        restoreStack.Clear(); touched.Clear();
    }
    private void SaveParameter<T>(VolumeParameter<T> parameter) {
        T value=parameter.value; bool state=parameter.overrideState;
        restoreStack.Add(()=>{parameter.value=value; parameter.overrideState=state;});
    }
    private void InitCalibration() {
        instance=this;
        harmony=new Harmony("local.nuclearoption.xdr.calibration");
        foreach(var method in typeof(VolumeManager).GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance)) {
            if(method.Name!="Update" || method.ReturnType!=typeof(void) || !Array.Exists(method.GetParameters(), p=>p.ParameterType==typeof(VolumeStack))) continue;
            try {
                harmony.Patch(method, postfix:new HarmonyMethod(typeof(XDR).GetMethod(nameof(VolumeUpdated),BindingFlags.Static|BindingFlags.NonPublic)));
                patchedUpdates++;
                Logger.LogInfo("XDR PATCH "+method);
            } catch(Exception e) { Logger.LogWarning("XDR PATCH failed "+e); }
        }
        Logger.LogInfo("XDR CONFIG exposure="+exposure.Value+" paperWhite="+paperWhite.Value+" peak="+peak.Value+" saturation="+saturation.Value+" enabled="+calibrate.Value+" hooks="+patchedUpdates);
    }
    private static void VolumeUpdated(VolumeManager __instance, object[] __args) {
        var self=instance;
        if(self==null || self.applying || !self.testing || !self.calibrate.Value || self.repair || !HDROutputSettings.main.active) return;
        var cam=self.currentCamera;
        if(cam==null || cam.cameraType!=CameraType.Game || cam.targetTexture!=null || !self.GameplayReady) return;
        try {
            self.applying=true;
            VolumeStack stack=null;
            foreach(var arg in __args) if(arg is VolumeStack candidate) { stack=candidate; break; }
            if(stack==null) stack=__instance.stack;
            if(stack==null) return;
            var color=stack.GetComponent<ColorAdjustments>();
            var tone=stack.GetComponent<Tonemapping>();
            float before=color!=null?color.postExposure.value:0f;
            if(color!=null && (!self.preserveExposure.Value || self.correction || self.diagnostic || self.nativeCurve)) {
                if(self.touched.Add(color)) {
                    bool active=color.active; self.restoreStack.Add(()=>color.active=active);
                    self.SaveParameter(color.postExposure); self.SaveParameter(color.saturation);
                }
                color.active=true;
                color.postExposure.Override(Mathf.Clamp(self.exposure.Value,-2f,2f));
                color.saturation.Override(Mathf.Clamp(self.saturation.Value,-100f,100f));
            }
            if(tone!=null) {
                if(self.touched.Add(tone)) {
                    self.SaveParameter(tone.mode);
                    self.SaveParameter(tone.detectPaperWhite); self.SaveParameter(tone.paperWhite);
                    self.SaveParameter(tone.detectBrightnessLimits); self.SaveParameter(tone.maxNits);
                }
                if(self.bypassTone) tone.mode.Override(TonemappingMode.None);
                else if(self.originalACES.Value) tone.mode.Override(TonemappingMode.ACES);
                else if(self.gradingMode.Value==2) tone.mode.Override(TonemappingMode.Neutral);
                else if(self.gradingMode.Value==3) tone.mode.Override(TonemappingMode.ACES);
                tone.detectPaperWhite.Override(false);
                tone.paperWhite.Override(Mathf.Clamp(self.paperWhite.Value,80f,500f));
                tone.detectBrightnessLimits.Override(false);
                tone.maxNits.Override(Mathf.Clamp(self.peak.Value,400f,1600f));
            }
            if(Time.realtimeSinceStartup>=self.nextCalibrationReport) {
                self.nextCalibrationReport=Time.realtimeSinceStartup+2f;
                // Release: recurring diagnostic omitted.
            }
        } catch(Exception e) { self.Logger.LogWarning("XDR EFFECTIVE failed: "+e); }
        finally { self.applying=false; }
    }
    private void EndCamera(ScriptableRenderContext context, Camera camera) {
        if(UIActive && camera!=null && camera.targetTexture==null && camera.name=="postProcessingRenderer") FinishUI(context,camera);
        if(currentCamera==camera) { RestoreStack(); currentCamera=null; }
    }
    private int uiTextureFrame=-1;
    private Material uiComposite;
    private ConfigEntry<float> uiScale, hudScale, hudCorrection;
    private ConfigEntry<int> hudBlend;
    private ConfigEntry<bool> hudAuto, hudIgnoreCursor, hudMixed;
    private int menuCameraFrame=-1;
    private bool HudCorrectionActive => hudAuto.Value && !MenuBlocked && !disablePost && !calibrationGUI && (hudIgnoreCursor.Value || !Cursor.visible) && menuCameraFrame!=Time.frameCount;
    private RenderTexture resolvedUI;
    private bool uiCapture;
    private Texture2D uiChecker;
    private ConfigEntry<bool> uiFlip, uiStraight;
    private ConfigEntry<bool> materialAlphaRepair;
    private ConfigEntry<int> materialTextureMode;
    private Type graphicType;
    private Shader additiveUIShader;
    private bool materialRepairActive, materialRepairFailed;
    private int lastMaterialMode=-1;
    private readonly System.Collections.Generic.Dictionary<Material,Material> additiveMaterials = new System.Collections.Generic.Dictionary<Material,Material>();
    private void InitMaterialRepair() {
        foreach(var asm in AppDomain.CurrentDomain.GetAssemblies()) {
            graphicType=asm.GetType("UnityEngine.UI.Graphic",false); if(graphicType!=null) break;
        }
        if(graphicType==null) { Logger.LogWarning("XDR material repair: Graphic unavailable"); return; }
        var getter=graphicType.GetProperty("materialForRendering").GetGetMethod();
        harmony.Patch(getter,postfix:new HarmonyMethod(typeof(XDR).GetMethod(nameof(RepairGraphicMaterial),BindingFlags.Static|BindingFlags.NonPublic)));
        Logger.LogInfo("XDR material repair hook="+getter);
    }
    private static bool IsOverlayGraphic(Behaviour g) {
        if(g==null || !g.gameObject.scene.IsValid()) return false;
        bool overlay=false;
        for(var p=g.transform;p!=null;p=p.parent) {
            if(p.name=="HUDCanvas" || p.name=="GameplayUICanvas") overlay=true;
            if(p.name=="SceneEssentials") return overlay;
        }
        return false;
    }
    private static void RepairGraphicMaterial(object __instance, ref Material __result) {
        var o=instance;
        if(o==null || !o.materialRepairActive || __result==null || __result.shader==null || __result.shader.name!="Unlit/AdditiveTextShader" || !IsOverlayGraphic(__instance as Behaviour)) return;
        try {
            var original=__result;
            if(!o.additiveMaterials.TryGetValue(original,out var replacement) || replacement==null) {
                replacement=new Material(o.additiveUIShader); replacement.name="XDR alpha-safe "+original.name;
                replacement.hideFlags=HideFlags.HideAndDontSave;
                o.additiveMaterials[original]=replacement;
                o.Logger.LogInfo("XDR material repaired "+original.name+" shader="+original.shader.name);
            }
            replacement.CopyPropertiesFromMaterial(original);
            replacement.SetFloat("_XDRTextureMode",o.materialTextureMode.Value);
            __result=replacement;
        } catch(Exception e) { o.materialRepairFailed=true; o.Logger.LogWarning("XDR material repair failed "+e); }
    }
    private void RefreshMaterialRepair(bool forceOff=false) {
        bool desired=!forceOff && graphicType!=null && materialAlphaRepair.Value && !materialRepairFailed && UIActive && uiRepair.Value==2 && InMission;
        if(desired && additiveUIShader==null) {
            try {
                if(correctionBundle==null) correctionBundle=LoadShaderBundle();
                additiveUIShader=correctionBundle.LoadAsset<Shader>("Assets/XDRAdditiveUI.shader");
                if(additiveUIShader==null || !additiveUIShader.isSupported) throw new Exception("alpha-safe shader unavailable");
            } catch(Exception e) { materialRepairFailed=true; desired=false; Logger.LogWarning("XDR material repair unavailable "+e); }
        }
        if(desired==materialRepairActive && (!desired || lastMaterialMode==materialTextureMode.Value)) return;
        materialRepairActive=desired; lastMaterialMode=materialTextureMode.Value;
        Logger.LogInfo("XDR material repair active="+desired+" textureMode="+lastMaterialMode);
        if(graphicType==null) return;
        var dirty=graphicType.GetMethod("SetMaterialDirty",Type.EmptyTypes);
        foreach(var obj in Resources.FindObjectsOfTypeAll(graphicType)) {
            var g=obj as Behaviour;
            if(IsOverlayGraphic(g)) try { dirty?.Invoke(g,null); } catch(Exception e) { Logger.LogWarning("XDR material dirty failed "+e.Message); }
        }
    }
    private void DumpUIMaterials() {
        Logger.LogInfo("XDR UI material export started");
        try {
            Type graphic=null;
            foreach(var asm in AppDomain.CurrentDomain.GetAssemblies()) {
                graphic=asm.GetType("UnityEngine.UI.Graphic",false); if(graphic!=null) break;
            }
            if(graphic==null) { Logger.LogWarning("XDR UI Graphic type unavailable"); return; }
            var flags=BindingFlags.Public|BindingFlags.Instance;
            var material=graphic.GetProperty("materialForRendering",flags);
            var texture=graphic.GetProperty("mainTexture",flags);
            var dir=System.IO.Path.Combine(Paths.BepInExRootPath,"XDRUIReference");
            System.IO.Directory.CreateDirectory(dir);
            var path=System.IO.Path.Combine(dir,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-materials.txt");
            using(var w=new System.IO.StreamWriter(path)) {
                w.WriteLine("HDR="+HDROutputSettings.main.active+" cursor="+Cursor.visible+" paused="+MenuBlocked+" postDisabled="+disablePost+" correction="+HudCorrectionActive);
                foreach(var obj in Resources.FindObjectsOfTypeAll(graphic)) {
                    var g=obj as Behaviour; if(g==null || !g.isActiveAndEnabled || !g.gameObject.scene.IsValid()) continue;
                    try {
                        var m=material?.GetValue(g,null) as Material;
                        var t=texture?.GetValue(g,null) as Texture;
                        string hierarchy=g.name; for(var parent=g.transform.parent;parent!=null;parent=parent.parent) hierarchy=parent.name+"/"+hierarchy;
                        w.Write(hierarchy+" type="+g.GetType().Name+" texture="+(t==null?"null":t.name)+" material="+(m==null?"null":m.name)+" shader="+(m==null||m.shader==null?"null":m.shader.name));
                        if(m!=null) foreach(var prop in new[]{"_SrcBlend","_DstBlend","_SrcBlendAlpha","_DstBlendAlpha","_ColorMask"}) if(m.HasProperty(prop)) w.Write(" "+prop+"="+m.GetFloat(prop));
                        w.WriteLine();
                    } catch(Exception e) { w.WriteLine("Graphic inspection failed: "+e.Message); }
                }
            }
            Logger.LogInfo("XDR UI materials exported "+path);
        } catch(Exception e) { Logger.LogWarning("XDR UI material dump failed "+e); }
    }
    private void ResolveUI(ScriptableRenderContext context) {
        if(!uiCapture && (uiRepair.Value<2 || uiRepair.Value==5 || uiRepair.Value==7)) return;
        var source=Shader.GetGlobalTexture("_OverlayUITexture") as RenderTexture;
        if(source==null) return;
        CommandBuffer cmd=null;
        try {
            if(resolvedUI==null || resolvedUI.width!=source.width || resolvedUI.height!=source.height) {
                if(resolvedUI!=null) { resolvedUI.Release(); Destroy(resolvedUI); }
                var desc=source.descriptor; desc.msaaSamples=1; desc.bindMS=false; desc.depthBufferBits=0;
                resolvedUI=new RenderTexture(desc); resolvedUI.name="XDR resolved UI";
                if(!resolvedUI.Create()) throw new Exception("UI resolve allocation failed");
            }
            cmd=CommandBufferPool.Get("XDR UI resolve");
            if(source.antiAliasing>1 && source.bindTextureMS) cmd.ResolveAntiAliasedSurface(source,resolvedUI);
            else cmd.Blit(source,resolvedUI);
            context.ExecuteCommandBuffer(cmd); uiTextureFrame=Time.frameCount;
        } catch(Exception e) { uiFailed=true; Logger.LogWarning("XDR UI resolve failed "+e); }
        finally { if(cmd!=null) CommandBufferPool.Release(cmd); }
    }
    private void FinishUI(ScriptableRenderContext context, Camera camera) {
        if(uiRepair.Value==1) DrawDirectUI(context,camera,"FinalCamera");
    }
    private void PresentUIAtEnd() {
        if(!UIActive || uiFailed || uiRepair.Value<2) return;
        var old=RenderTexture.active; bool srgb=GL.sRGBWrite;
        try {
            RenderTexture.active=null; GL.sRGBWrite=false;
            if(uiRepair.Value==5) { GL.Clear(false,true,new Color(1,0,1,1)); return; }
            if(uiRepair.Value!=7 && (resolvedUI==null || uiTextureFrame!=Time.frameCount)) return;
            if(uiComposite==null) {
                if(correctionBundle==null) correctionBundle=LoadShaderBundle();
                var sh=correctionBundle.LoadAsset<Shader>("Assets/XDRUIComposite.shader");
                if(sh==null || !sh.isSupported) throw new Exception("UI shader unavailable");
                uiComposite=new Material(sh);
            }
            bool hud=HudCorrectionActive && uiRepair.Value==2;
            int blend=materialRepairActive?0:hud?Mathf.Clamp(hudBlend.Value,0,3):((hudAuto.Value && hudMixed.Value && uiRepair.Value==2 && !calibrationGUI)?4:0);
            uiComposite.SetFloat("_XDRUIScale",hud?hudScale.Value:uiScale.Value);
            uiComposite.SetFloat("_XDRHUDCorrection",hudCorrection.Value);
            uiComposite.SetFloat("_XDRHUDBlend",blend);
            uiComposite.SetFloat("_XDRUIFlip",uiFlip.Value?1f:0f);
            int mode=uiRepair.Value;
            if(mode==7 && uiChecker==null) {
                uiChecker=new Texture2D(8,8,TextureFormat.RGBA32,false,true);
                uiChecker.filterMode=FilterMode.Point;
                var colors=new Color[64];
                for(int y=0;y<8;y++) for(int x=0;x<8;x++) colors[y*8+x]=((x+y)%2==0)?Color.cyan:Color.red;
                uiChecker.SetPixels(colors); uiChecker.Apply(false);
            }
            if(mode==6) Graphics.Blit(resolvedUI,(RenderTexture)null);
            else {
                Texture input=mode==7?(Texture)uiChecker:resolvedUI;
                uiComposite.SetTexture("_XDRUITexture",input);
                int pass=mode==2?(blend==1?4:blend>=2?5:(!materialRepairActive && uiStraight.Value)?3:0):mode==4?2:1;
                // Draw explicitly to the active backbuffer, without Blit source binding.
                GL.PushMatrix();
                try {
                    GL.LoadOrtho();
                    if(!uiComposite.SetPass(pass)) throw new Exception("UI shader pass unavailable");
                    GL.Begin(GL.QUADS);
                    GL.TexCoord2(0,0); GL.Vertex3(0,0,0);
                    GL.TexCoord2(1,0); GL.Vertex3(1,0,0);
                    GL.TexCoord2(1,1); GL.Vertex3(1,1,0);
                    GL.TexCoord2(0,1); GL.Vertex3(0,1,0);
                    GL.End();
                } finally { GL.PopMatrix(); }
            }
            if(uiCapture && resolvedUI!=null && uiTextureFrame==Time.frameCount) {
                uiCapture=false;
                var dir=System.IO.Path.Combine(Paths.BepInExRootPath,"XDRUIReference"); System.IO.Directory.CreateDirectory(dir);
                var tex=new Texture2D(resolvedUI.width,resolvedUI.height,TextureFormat.RGBA32,false,true);
                try {
                    RenderTexture.active=resolvedUI; tex.ReadPixels(new Rect(0,0,tex.width,tex.height),0,0,false);
                    var pixels=tex.GetPixels32(); int nonzero=0, alpha=0; byte maxAlpha=0;
                    string path=System.IO.Path.Combine(dir,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".rgba8");
                    using(var w=new System.IO.BinaryWriter(System.IO.File.Create(path))) {
                        w.Write(tex.width); w.Write(tex.height);
                        foreach(var c in pixels) { w.Write(c.r); w.Write(c.g); w.Write(c.b); w.Write(c.a); if(c.r!=0||c.g!=0||c.b!=0) nonzero++; if(c.a!=0) alpha++; if(c.a>maxAlpha) maxAlpha=c.a; }
                    }
                    Logger.LogInfo("XDR UI capture "+path+" rgbNonzero="+nonzero+" alphaNonzero="+alpha+" maxAlpha="+maxAlpha);
                } finally { Destroy(tex); }
            }
        } catch(Exception e) { uiFailed=true; Logger.LogWarning("XDR UI end frame failed "+e); }
        finally { GL.sRGBWrite=srgb; RenderTexture.active=old; }
    }
    private bool GameplayReady => Time.realtimeSinceStartup - lastGameplayCamera < 0.75f;
    private float nextCaptureReport;
    private ConfigEntry<KeyCode> stageKey, copyKey, postKey;
    private readonly System.Collections.Generic.Dictionary<UniversalAdditionalCameraData,bool> savedPost = new System.Collections.Generic.Dictionary<UniversalAdditionalCameraData,bool>();
    private void RestorePost() {
        foreach(var pair in savedPost) if(pair.Key != null) pair.Key.renderPostProcessing = pair.Value;
        savedPost.Clear();
    }
    private void SampleScene() {
        if(scene == null || capturedFrame != Time.frameCount) { Logger.LogInfo("XDR INTERMEDIATE unavailable this frame"); return; }
        var old = RenderTexture.active; Texture2D tex = null;
        try {
            RenderTexture.active = scene;
            int w = Math.Min(256,scene.width), h = Math.Min(256,scene.height);
            tex = new Texture2D(w,h,TextureFormat.RGBAHalf,false,true);
            tex.ReadPixels(new Rect((scene.width-w)/2,(scene.height-h)/2,w,h),0,0,false);
            int valid=0, nonblack=0; float max=0; double sum=0;
            foreach(var c in tex.GetPixels()) { float v=Math.Max(c.r,Math.Max(c.g,c.b)); if(float.IsNaN(v)||float.IsInfinity(v)) continue; valid++; if(v>0.001f) nonblack++; max=Math.Max(max,v); sum+=v; }
            Logger.LogInfo("XDR INTERMEDIATE active="+HDROutputSettings.main.active+" stage="+stage+" modern="+modern+" postDisabled="+disablePost+" valid="+valid+" nonblack="+nonblack+" maxRGB="+max+" mean="+(valid>0?sum/valid:0));
        } finally { RenderTexture.active=old; if(tex!=null) Destroy(tex); }
    }
    private sealed class CapturePass : ScriptableRenderPass {
        private readonly XDR owner;
        public CapturePass(XDR owner) { this.owner = owner; renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing; ConfigureInput(ScriptableRenderPassInput.Color); }
        public override void Execute(ScriptableRenderContext context, ref RenderingData data) {
            if (!owner.repair || (!owner.testing && !owner.autoSample && !owner.probeRunning)) return;
            var camera = data.cameraData.camera;
            if (camera == null || camera.cameraType != CameraType.Game || camera.name != "Main Camera" || camera.targetTexture != null || data.cameraData.renderType != CameraRenderType.Base) return;
            CommandBuffer cmd = null;
            try {
                var source = data.cameraData.renderer.cameraColorTargetHandle;
                if (source == null || source.rt == null) { owner.Logger.LogWarning("XDR CAPTURE: no intermediate texture"); return; }
                var desc = data.cameraData.cameraTargetDescriptor;
                desc.graphicsFormat = GraphicsFormat.R16G16B16A16_SFloat;
                desc.depthBufferBits = 0; desc.msaaSamples = 1; desc.bindMS = false;
                desc.useMipMap = false; desc.autoGenerateMips = false; desc.enableRandomWrite = false;
                if (owner.scene == null || owner.scene.width != desc.width || owner.scene.height != desc.height) {
                    if (owner.sceneHandle != null) { owner.sceneHandle.Release(); owner.sceneHandle=null; }
                    if (owner.scene != null) { owner.scene.Release(); UnityEngine.Object.Destroy(owner.scene); }
                    owner.scene = new RenderTexture(desc); owner.scene.name = "XDR Scene Capture"; owner.scene.Create(); owner.sceneHandle=RTHandles.Alloc(owner.scene);
                }
                cmd = CommandBufferPool.Get("XDR pre-post capture");
                if(owner.modern) {
                    // Use URP's RTHandle-aware blitter; destination is persistent.
                    Blitter.BlitCameraTexture(cmd, source, owner.sceneHandle);
                } else cmd.Blit(source.nameID, new RenderTargetIdentifier(owner.scene));
                context.ExecuteCommandBuffer(cmd);
                owner.capturedFrame = Time.frameCount;
                if (Time.realtimeSinceStartup >= owner.nextCaptureReport) { owner.nextCaptureReport = Time.realtimeSinceStartup + 3f; owner.Logger.LogInfo("XDR CAPTURE stage="+owner.stage+" camera=" + camera.name + " source=" + source.rt.graphicsFormat + " size=" + desc.width + "x" + desc.height); }
            } catch(Exception e) { owner.Logger.LogWarning("XDR CAPTURE failed: " + e); owner.repair = false; }
            finally { if(cmd != null) CommandBufferPool.Release(cmd); }
        }
    }
    // Read-only, one-shot probes of the actual URP targets. Never write back.
    private bool sceneHDR;
    private ConfigEntry<bool> directLut;
    private ConfigEntry<int> directMode;
    private Material directMaterial;
    private RenderTexture directTexture;
    private RTHandle directHandle;
    private bool directFailed;
    private ConfigEntry<int> directDiagnostic;
    private ConfigEntry<bool> directMaxChannel;
    private float nextDirectReport;
    private sealed class LutSwap { public FieldInfo field; public RTHandle original; }
    private LutSwap ApplyDirectLut(object pass, ScriptableRenderContext context, ref RenderingData data) {
        if(!directLut.Value || directMode.Value==0 || directFailed || !testing || !HDROutputSettings.main.active || (autoMenuSDR.Value && MenuBlocked) || pattern || repair || correction || nativeCurve || diagnostic || sceneHDR || bypassTone) return null;
        var camera=data.cameraData.camera;
        if(camera==null || camera.name!="postProcessingRenderer" || camera.targetTexture!=null) return null;
        CommandBuffer cmd=null;
        try {
            var field=pass.GetType().GetField("m_InternalLut",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
            var original=field==null?null:field.GetValue(pass) as RTHandle;
            if(original==null || original.rt==null) throw new Exception("Internal LUT unavailable");
            int w=original.rt.width,h=original.rt.height;
            if(h<16 || w!=h*h) throw new Exception("Unexpected LUT layout "+w+"x"+h);
            if(directMaterial==null) {
                if(correctionBundle==null) correctionBundle=LoadShaderBundle();
                var sh=correctionBundle.LoadAsset<Shader>("Assets/XDRDirectLut.shader");
                if(sh==null || !sh.isSupported) throw new Exception("Direct LUT shader unavailable; rebuild bundle");
                directMaterial=new Material(sh);
            }
            if(directTexture==null || directTexture.width!=w || directTexture.height!=h) {
                ReleaseDirectLut();
                directTexture=new RenderTexture(w,h,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
                directTexture.name="XDR Direct LUT"; directTexture.filterMode=FilterMode.Bilinear; directTexture.wrapMode=TextureWrapMode.Clamp;
                if(!directTexture.Create()) throw new Exception("Direct LUT allocation failed");
                directHandle=RTHandles.Alloc(directTexture);
            }
            directMaterial.SetFloat("_Size",h);
            directMaterial.SetFloat("_BaseScale",EffectiveBaseScale);
            directMaterial.SetFloat("_Peak",Mathf.Clamp(peak.Value,400,1600)/80f);
            directMaterial.SetFloat("_Threshold",Mathf.Clamp(sceneThreshold.Value,.05f,8f));
            directMaterial.SetFloat("_Transition",Mathf.Clamp(highlightTransition.Value,.05f,2f));
            directMaterial.SetFloat("_Gain",directMode.Value==2?Mathf.Clamp(sceneHighlight.Value,0,8):0);
            directMaterial.SetFloat("_Mix",Mathf.Clamp01(sceneMix.Value));
            directMaterial.SetFloat("_Diagnostic",directMode.Value==2?directDiagnostic.Value:0);
            directMaterial.SetFloat("_MaxChannel",directMaxChannel.Value?1:0);
            cmd=CommandBufferPool.Get("XDR direct LUT");
            cmd.Blit(original.nameID,new RenderTargetIdentifier(directTexture),directMaterial,0);
            context.ExecuteCommandBuffer(cmd);
            var state=new LutSwap { field=field, original=original };
            if(referenceFrame==Time.frameCount && referenceDir!=null) {
                try {
                    ExportReferenceTexture(context,directHandle,"modified_lut",w,h);
                    System.IO.File.AppendAllText(System.IO.Path.Combine(referenceDir,"settings.txt"),"\nDirect mode="+directMode.Value+" scale="+EffectiveBaseScale+" gain="+sceneHighlight.Value+" threshold="+sceneThreshold.Value+" mix="+sceneMix.Value+" diagnostic="+directDiagnostic.Value+" maxChannel="+directMaxChannel.Value+"\n");
                } catch(Exception e) { Logger.LogWarning("XDR modified LUT export failed "+e); }
            }
            field.SetValue(pass,directHandle);
            if(Time.realtimeSinceStartup>=nextDirectReport) { nextDirectReport=Time.realtimeSinceStartup+3;  }
            return state;
        } catch(Exception e) { directFailed=true; Logger.LogWarning("XDR DIRECT LUT disabled: "+e); return null; }
        finally { if(cmd!=null) CommandBufferPool.Release(cmd); }
    }
    private void ReleaseDirectLut() {
        if(directHandle!=null) { directHandle.Release(); directHandle=null; }
        if(directTexture!=null) { directTexture.Release(); Destroy(directTexture); directTexture=null; }
    }
    private static Exception DirectFinally(object __instance, LutSwap __state, Exception __exception) {
        if(__state!=null) __state.field.SetValue(__instance,__state.original);
        return __exception;
    }

    private bool calibrationGUI;
    private CursorLockMode savedCursorLock;
    private bool savedCursorVisible;
    private ConfigEntry<bool> selectiveHDR, originalACES, sdrLut;
    private ConfigEntry<float> highlightTransition, baseScale, sdrReferenceWhite;
    private ConfigEntry<bool> autoBaseScale;
    private bool recoveryLatch;
    private float EffectiveBaseScale => autoBaseScale.Value ? Mathf.Clamp(sdrReferenceWhite.Value,80f,500f)/80f*Mathf.Clamp(baseScale.Value,.25f,2f) : Mathf.Clamp(baseScale.Value,.25f,10f);
    private ConfigEntry<KeyCode> guiKey;
    private Rect guiRect = new Rect(30, 30, 460, 680);
    private Vector2 guiScroll;
    private void SetCalibrationGUI(bool open) {
        if(open==calibrationGUI) return;
        calibrationGUI=open;
        if(open) { savedCursorLock=Cursor.lockState; savedCursorVisible=Cursor.visible; Cursor.lockState=CursorLockMode.None; Cursor.visible=true; }
        else { Cursor.lockState=savedCursorLock; Cursor.visible=savedCursorVisible; Config.Save(); }
    }
    private void CalibrationSlider(string label, ConfigEntry<float> entry, float min, float max, float step) {
        GUILayout.Label(label+": "+entry.Value.ToString("0.00"));
        float old=Mathf.Clamp(entry.Value,min,max);
        float next=GUILayout.HorizontalSlider(old,min,max);
        if(Mathf.Abs(next-old)>0.00001f) entry.Value=Mathf.Clamp(Mathf.Round(next/step)*step,min,max);
    }
    private void OnGUI() {
        if(!calibrationGUI) return;
        guiRect=GUI.Window(913404,guiRect,DrawCalibrationGUI,"Nuclear Option XDR 1.0.3");
    }
    private void SelectUI(int mode) { RestoreKeywords(); seenShaders.Clear(); uiRepair.Value=mode; uiFailed=false; uiDrawFrame=-1; Logger.LogInfo("XDR UI selected="+mode); }
    private void DrawCalibrationGUI(int id) {
        guiScroll=GUILayout.BeginScrollView(guiScroll);
        GUILayout.Label("Display calibration");
        CalibrationSlider("SDR reference white (nits)",sdrReferenceWhite,80,500,5);
        CalibrationSlider("Base fine trim",baseScale,.25f,2f,.05f);
        CalibrationSlider("Peak brightness (nits)",peak,400,1600,50);
        GUILayout.Label("Native highlights");
        CalibrationSlider("Highlight gain",sceneHighlight,0,8,.05f);
        CalibrationSlider("Highlight threshold",sceneThreshold,.05f,8,.05f);
        CalibrationSlider("Highlight transition",highlightTransition,.05f,2,.05f);
        GUILayout.Label("Interface brightness");
        CalibrationSlider("HUD brightness",hudScale,.25f,8,.05f);
        CalibrationSlider("Menu brightness",uiScale,.25f,8,.05f);
        if(GUILayout.Button("Reset calibration")) { baseScale.Value=.8f; sdrReferenceWhite.Value=500; paperWhite.Value=500; peak.Value=1600; sceneHighlight.Value=1; sceneThreshold.Value=.7f; highlightTransition.Value=1; hudScale.Value=5; uiScale.Value=5; }
        if(GUILayout.Button("Save and close")) { Config.Save(); SetCalibrationGUI(false); }
        GUILayout.EndScrollView();
        GUI.DragWindow(new Rect(0,0,10000,22));
    }

    private Material sceneHDRMaterial;
    private RenderTexture sceneHDRSource;
    private int sceneHDRFrame=-1;
    private ConfigEntry<KeyCode> sceneHDRKey, sceneFlipKey;
    private ConfigEntry<bool> sceneFlip;
    private ConfigEntry<float> sceneMix, sceneExposure, sceneContrast, sceneHighlight, sceneShadow, sceneThreshold;
    private void ToggleSceneHDR() {
        if(directLut.Value) { if(!testing || !HDROutputSettings.main.active) return; directMode.Value=directMode.Value==2?1:2; directFailed=false; Logger.LogInfo("XDR DIRECT mode="+directMode.Value); return; }
        if(sceneHDR) { sceneHDR=false; Logger.LogInfo("XDR SCENE HDR disabled"); return; }
        if(!testing || !HDROutputSettings.main.active) return;
        try {
            if(correctionBundle==null) correctionBundle=LoadShaderBundle();
            if(sceneHDRMaterial==null) {
                var shader=correctionBundle.LoadAsset<Shader>("Assets/XDRSceneHDR.shader");
                if(shader==null || !shader.isSupported) throw new Exception("scene HDR shader unavailable");
                sceneHDRMaterial=new Material(shader);
            }
            correction=diagnostic=nativeCurve=repair=pattern=bypassTone=false;
            sceneHDRFrame=-1; sceneHDR=true; Logger.LogInfo("XDR SCENE HDR enabled");
        } catch(Exception e) { sceneHDR=false; Logger.LogWarning("XDR SCENE HDR "+e); }
    }
    private void CaptureSceneHDR(object pass, ScriptableRenderContext context, ref RenderingData data) {
        if(!sceneHDR || !testing || !HDROutputSettings.main.active || MenuBlocked || sceneHDRFrame==Time.frameCount) return;
        var camera=data.cameraData.camera;
        if(camera==null || camera.name!="postProcessingRenderer" || camera.targetTexture!=null) return;
        CommandBuffer cmd=null;
        try {
            var field=pass.GetType().GetField("m_Source",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
            var handle=field==null?null:field.GetValue(pass) as RTHandle;
            if(handle==null || handle.rt==null) throw new Exception("missing scene source");
            var d=handle.rt.descriptor; d.graphicsFormat=GraphicsFormat.R16G16B16A16_SFloat; d.depthBufferBits=0; d.msaaSamples=1; d.bindMS=false; d.useMipMap=false; d.autoGenerateMips=false; d.enableRandomWrite=false;
            if(sceneHDRSource==null || sceneHDRSource.width!=d.width || sceneHDRSource.height!=d.height) {
                if(sceneHDRSource!=null) { sceneHDRSource.Release(); Destroy(sceneHDRSource); }
                sceneHDRSource=new RenderTexture(d); if(!sceneHDRSource.Create()) throw new Exception("scene allocation failed");
            }
            cmd=CommandBufferPool.Get("XDR scene HDR capture");
            // Same blit path as the successful diagnostic; Unity resolves non-bindMS targets when sampled.
            cmd.Blit(handle.nameID,new RenderTargetIdentifier(sceneHDRSource));
            context.ExecuteCommandBuffer(cmd); sceneHDRFrame=Time.frameCount;
            if(Time.realtimeSinceStartup>=nextCaptureReport) { nextCaptureReport=Time.realtimeSinceStartup+3f; Logger.LogInfo("XDR SCENE HDR captured frame="+sceneHDRFrame+" source="+handle.rt.name); }
        } catch(Exception e) { sceneHDR=false; Logger.LogWarning("XDR SCENE HDR capture failed "+e); }
        finally { if(cmd!=null) CommandBufferPool.Release(cmd); }
    }
    private void PresentSceneHDR() {
        if(sceneHDRFrame!=Time.frameCount || sceneHDRSource==null) return;
        if(finalCopy==null || finalCopy.width!=Screen.width || finalCopy.height!=Screen.height) {
            if(finalCopy!=null) { finalCopy.Release(); Destroy(finalCopy); }
            finalCopy=new RenderTexture(Screen.width,Screen.height,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
            if(!finalCopy.Create()) throw new Exception("final allocation failed");
        }
        ScreenCapture.CaptureScreenshotIntoRenderTexture(finalCopy);
        sceneHDRMaterial.SetTexture("_SceneTex",sceneHDRSource);
        sceneHDRMaterial.SetFloat("_FlipY",flipFinal.Value?1:0);
        sceneHDRMaterial.SetFloat("_SceneFlip",sceneFlip.Value?1:0);
        sceneHDRMaterial.SetFloat("_White",Mathf.Clamp(paperWhite.Value,80,500)/80f);
        sceneHDRMaterial.SetFloat("_Peak",Mathf.Clamp(peak.Value,400,1600)/80f);
        sceneHDRMaterial.SetFloat("_Exposure",Mathf.Pow(2,Mathf.Clamp(sceneExposure.Value,-3,3)));
        sceneHDRMaterial.SetFloat("_Mix",Mathf.Clamp01(sceneMix.Value));
        sceneHDRMaterial.SetFloat("_Contrast",Mathf.Clamp(sceneContrast.Value,.5f,2f));
        sceneHDRMaterial.SetFloat("_Highlight",Mathf.Clamp(sceneHighlight.Value,1f,12f));
        sceneHDRMaterial.SetFloat("_Shadow",Mathf.Clamp(sceneShadow.Value,.5f,2f));
        sceneHDRMaterial.SetFloat("_Threshold",Mathf.Clamp(sceneThreshold.Value,.2f,4f));
        sceneHDRMaterial.SetFloat("_Transition",Mathf.Clamp(highlightTransition.Value,.05f,2f));
        sceneHDRMaterial.SetFloat("_BaseScale",EffectiveBaseScale);
        sceneHDRMaterial.SetFloat("_Selective",selectiveHDR.Value?1:0);
        var old=RenderTexture.active; bool srgb=GL.sRGBWrite;
        try { GL.sRGBWrite=false; Graphics.Blit(finalCopy,(RenderTexture)null,sceneHDRMaterial,0); }
        finally { GL.sRGBWrite=srgb; RenderTexture.active=old; }
    }
    private bool nativeProbe, bypassTone;
    private ConfigEntry<bool> preserveExposure;
    private ConfigEntry<KeyCode> bypassKey;
    private float researchDeadline;
    private int researchSamples;

    private bool referencePending;
    private float referenceDeadline;
    private int referenceFrame=-1;
    private string referenceDir;
    private void ArmReference() {
        referencePending=true; referenceDeadline=Time.realtimeSinceStartup+8f;
        Logger.LogInfo("XDR REFERENCE armed; current display HDR="+HDROutputSettings.main.active);
    }
    private static string RefValue(object v) {
        if(v==null) return "null";
        if(v is UnityEngine.Object u) return u.name+" ("+u.GetType().Name+")";
        if(v is float f) return f.ToString("R",System.Globalization.CultureInfo.InvariantCulture);
        return v.ToString();
    }
    private void CaptureReference(object pass, ScriptableRenderContext context, ref RenderingData data) {
        if(!referencePending || data.cameraData.camera==null || data.cameraData.camera.name!="postProcessingRenderer" || data.cameraData.camera.targetTexture!=null) return;
        referencePending=false;
        try {
            referenceDir=System.IO.Path.Combine(Paths.BepInExRootPath,"XDRReference",DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+(HDROutputSettings.main.active?"-HDR":"-SDR"));
            System.IO.Directory.CreateDirectory(referenceDir);
            var lines=new System.Collections.Generic.List<string>();
            lines.Add("frame="+Time.frameCount+" HDR="+HDROutputSettings.main.active+" testing="+testing+" colorSpace="+QualitySettings.activeColorSpace);
            var asset=GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if(asset!=null) lines.Add("grading="+asset.colorGradingMode+" LUT size="+asset.colorGradingLutSize);
            var stack=VolumeManager.instance.stack;
            foreach(var type in typeof(ColorAdjustments).Assembly.GetTypes()) {
                if(type.IsAbstract || !typeof(VolumeComponent).IsAssignableFrom(type)) continue;
                var component=stack.GetComponent(type); if(component==null) continue;
                lines.Add(type.Name+" active="+component.active);
                foreach(var field in type.GetFields(BindingFlags.Public|BindingFlags.Instance)) {
                    if(!(field.GetValue(component) is VolumeParameter parameter)) continue;
                    var prop=parameter.GetType().GetProperty("value"); if(prop==null) continue;
                    object value=prop.GetValue(parameter,null);
                    lines.Add("  "+field.Name+"="+RefValue(value)+" override="+parameter.overrideState);
                    if(value!=null && value.GetType().Name=="TextureCurve") {
                        var eval=value.GetType().GetMethod("Evaluate",new[]{typeof(float)});
                        if(eval!=null) for(int i=0;i<=128;i++) lines.Add("    curve "+i+"="+RefValue(eval.Invoke(value,new object[]{i/128f})));
                    }
                }
            }
            foreach(var m in Resources.FindObjectsOfTypeAll<Material>()) if(Relevant(m)) lines.Add("material="+m.name+" shader="+m.shader.name+" keywords="+string.Join(",",m.shaderKeywords));
            System.IO.File.WriteAllLines(System.IO.Path.Combine(referenceDir,"settings.txt"),lines);
            foreach(string name in new[]{"m_InternalLut","m_Source"}) {
                var field=pass.GetType().GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
                var handle=field==null?null:field.GetValue(pass) as RTHandle;
                if(handle==null || handle.rt==null) { Logger.LogWarning("XDR REFERENCE missing "+name); continue; }
                try { ExportReferenceTexture(context,handle,name,name=="m_InternalLut"?handle.rt.width:256,name=="m_InternalLut"?handle.rt.height:256); }
                catch(Exception e) { Logger.LogWarning("XDR REFERENCE texture "+name+" "+e); }
            }
            referenceFrame=Time.frameCount;
            Logger.LogInfo("XDR REFERENCE saved settings/source: "+referenceDir);
        } catch(Exception e) { Logger.LogWarning("XDR REFERENCE failed "+e); }
    }
    private void ExportReferenceTexture(ScriptableRenderContext context,RTHandle handle,string name,int w,int h) {
        var temp=RenderTexture.GetTemporary(w,h,0,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);
        var cmd=CommandBufferPool.Get("XDR reference capture"); var old=RenderTexture.active; Texture2D tex=null;
        try {
            cmd.Blit(handle.nameID,new RenderTargetIdentifier(temp)); context.ExecuteCommandBuffer(cmd); context.Submit();
            RenderTexture.active=temp; tex=new Texture2D(w,h,TextureFormat.RGBAFloat,false,true); tex.ReadPixels(new Rect(0,0,w,h),0,0,false);
            WriteReferencePixels(name,tex);
        } finally { RenderTexture.active=old; if(tex!=null) Destroy(tex); CommandBufferPool.Release(cmd); RenderTexture.ReleaseTemporary(temp); }
    }
    private void WriteReferencePixels(string name,Texture2D tex) {
        using(var writer=new System.IO.BinaryWriter(System.IO.File.Create(System.IO.Path.Combine(referenceDir,name+".rgba32f")))) {
            writer.Write(tex.width); writer.Write(tex.height);
            foreach(var c in tex.GetPixels()) { writer.Write(c.r); writer.Write(c.g); writer.Write(c.b); writer.Write(c.a); }
        }
    }
    private void CaptureReferenceOutput() {
        referenceFrame=-1; var old=RenderTexture.active; Texture2D tex=null;
        try {
            RenderTexture.active=null; tex=new Texture2D(Screen.width,Screen.height,TextureFormat.RGBAFloat,false,true);
            tex.ReadPixels(new Rect(0,0,Screen.width,Screen.height),0,0,false); WriteReferencePixels("processed",tex);
            Logger.LogInfo("XDR REFERENCE completed "+referenceDir);
        } catch(Exception e) { Logger.LogWarning("XDR REFERENCE output failed "+e); }
        finally { RenderTexture.active=old; if(tex!=null) Destroy(tex); }
    }

    private void InitResearchHooks() {
        var type=typeof(UniversalRenderPipelineAsset).Assembly.GetType("UnityEngine.Rendering.Universal.PostProcessPass");
        if(type==null) { Logger.LogWarning("XDR RESEARCH PostProcessPass type missing"); return; }
        foreach(var m in type.GetMethods(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly)) {
            if(m.Name!="Execute") continue;
            var ps=m.GetParameters();
            if(ps.Length!=2 || ps[0].ParameterType!=typeof(ScriptableRenderContext) || ps[1].ParameterType!=typeof(RenderingData).MakeByRefType()) continue;
            try { harmony.Patch(m,prefix:new HarmonyMethod(typeof(XDR).GetMethod(nameof(ResearchBefore),BindingFlags.Static|BindingFlags.NonPublic)),postfix:new HarmonyMethod(typeof(XDR).GetMethod(nameof(ResearchAfter),BindingFlags.Static|BindingFlags.NonPublic)),finalizer:new HarmonyMethod(typeof(XDR).GetMethod(nameof(DirectFinally),BindingFlags.Static|BindingFlags.NonPublic))); Logger.LogInfo("XDR RESEARCH hook="+m); }
            catch(Exception e) { Logger.LogWarning("XDR RESEARCH hook failed "+e); }
        }
    }
    private static void ResearchBefore(object __instance, ScriptableRenderContext __0, ref RenderingData __1, out LutSwap __state) { __state=null; if(instance!=null) __state=instance.ApplyDirectLut(__instance,__0,ref __1); }
    private static void ResearchAfter(object __instance, ScriptableRenderContext __0, ref RenderingData __1) {  }
    private static void ResearchHook(object pass, ScriptableRenderContext context, ref RenderingData data,string label,string field) {
        var o=instance;
        if(o==null || !o.nativeProbe || !o.testing || !HDROutputSettings.main.active) return;
        try {
            var camera=data.cameraData.camera;
            o.Logger.LogInfo("XDR RESEARCH hook hit stage="+label+" camera="+camera.name+" target="+(camera.targetTexture!=null));
            if(camera.cameraType!=CameraType.Game || camera.targetTexture!=null) return;
            var f=pass.GetType().GetField(field,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
            var handle=f==null?null:f.GetValue(pass) as RTHandle;
            if(handle==null || handle.rt==null) { o.Logger.LogInfo("XDR RESEARCH "+label+" "+field+" unavailable; trying renderer target"); handle=data.cameraData.renderer.cameraColorTargetHandle; label+="_RENDERER_FALLBACK"; }
            new ResearchPass(o,RenderPassEvent.BeforeRenderingPostProcessing,label).Read(context,ref data,handle);
        } catch(Exception e) { o.Logger.LogWarning("XDR RESEARCH hook "+e); }
    }
    private int nativeProbeFrame=-1;
    private ConfigEntry<KeyCode> nativeProbeKey;
    private sealed class ResearchPass : ScriptableRenderPass {
        private readonly XDR o;
        private readonly string label;
        public ResearchPass(XDR owner, RenderPassEvent evt, string name) {
            o=owner; label=name; renderPassEvent=evt;
        }
        public override void Execute(ScriptableRenderContext context, ref RenderingData data) {
            if(!o.nativeProbe || !o.testing || !HDROutputSettings.main.active || o.MenuBlocked) return;
            Read(context,ref data,data.cameraData.renderer.cameraColorTargetHandle);
        }
        public void Read(ScriptableRenderContext context, ref RenderingData data, RTHandle source) {
            var camera=data.cameraData.camera;
            CommandBuffer cmd=null;
            RenderTexture temp=null;
            Texture2D pixels=null;
            var previous=RenderTexture.active;
            try {
                if(source==null || source.rt==null) { o.Logger.LogInfo("XDR RESEARCH "+label+" camera="+camera.name+" no texture"); return; }
                var d=source.rt.descriptor;
                o.Logger.LogInfo("XDR RESEARCH "+label+" camera="+camera.name+" type="+data.cameraData.renderType+" source="+source.rt.name+" format="+d.graphicsFormat+" size="+d.width+"x"+d.height+" msaa="+d.msaaSamples);
                temp=RenderTexture.GetTemporary(256,256,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
                cmd=CommandBufferPool.Get("XDR research read only");
                cmd.Blit(source.nameID,new RenderTargetIdentifier(temp));
                context.ExecuteCommandBuffer(cmd);
                context.Submit();
                RenderTexture.active=temp;
                pixels=new Texture2D(256,256,TextureFormat.RGBAHalf,false,true);
                pixels.ReadPixels(new Rect(0,0,256,256),0,0,false);
                var values=new System.Collections.Generic.List<float>(65536);
                float max=0; int above=0; double sum=0;
                foreach(var c in pixels.GetPixels()) {
                    float v=Math.Max(c.r,Math.Max(c.g,c.b));
                    if(float.IsNaN(v)||float.IsInfinity(v)) continue;
                    max=Math.Max(max,v); if(v>1) above++;
                    values.Add(v); sum+=v;
                }
                values.Sort(); int n=values.Count;
                if(n>0) o.researchSamples++;
                if(n>0) o.Logger.LogInfo("XDR RESEARCH SAMPLE frame="+Time.frameCount+" camera="+camera.name+" stage="+label+" valid="+n+" aboveOne="+above+" mean="+(sum/n)+" p50="+values[(n-1)/2]+" p95="+values[(int)((n-1)*.95)]+" p99="+values[(int)((n-1)*.99)]+" max="+max);
            } catch(Exception e) { o.Logger.LogWarning("XDR RESEARCH "+label+" "+e); }
            finally { RenderTexture.active=previous; if(pixels!=null) UnityEngine.Object.Destroy(pixels); if(cmd!=null) CommandBufferPool.Release(cmd); if(temp!=null) RenderTexture.ReleaseTemporary(temp); }
        }
    }
    private void EnqueueResearch(Camera camera) {
        if(!nativeProbe || camera==null || camera.cameraType!=CameraType.Game || camera.targetTexture!=null) return;
        if(camera.name!="Main Camera" && camera.name!="cockpitRenderer" && camera.name!="postProcessingRenderer") return;
        var a=camera.GetComponent<UniversalAdditionalCameraData>();
        if(a==null || a.scriptableRenderer==null) return;
        a.scriptableRenderer.EnqueuePass(new ResearchPass(this,RenderPassEvent.BeforeRenderingPostProcessing,"PRE"));
        a.scriptableRenderer.EnqueuePass(new ResearchPass(this,RenderPassEvent.AfterRenderingPostProcessing,"POST"));
    }
    private void BeginCamera(ScriptableRenderContext context, Camera camera) {
        RestoreStack();
        currentCamera=camera;
        if(nativeProbe && camera!=null) Logger.LogInfo("XDR RESEARCH camera="+camera.name+" type="+camera.cameraType);
        if(nativeCurve && camera!=null && camera.name=="postProcessingRenderer" && camera.targetTexture==null) { var a=camera.GetComponent<UniversalAdditionalCameraData>(); if(a!=null && a.scriptableRenderer!=null) a.scriptableRenderer.EnqueuePass(nativePass); }
        if(camera != null && camera.name == "Menu Camera") { menuCameraFrame=Time.frameCount; lastGameplayCamera=-100f; }
        if(camera == null || camera.cameraType != CameraType.Game || camera.targetTexture != null || camera.name != "Main Camera") return;
        lastGameplayCamera = Time.realtimeSinceStartup;
        if((!testing && !autoSample && !probeRunning) || !repair) return;
        var additional = camera.GetComponent<UniversalAdditionalCameraData>();
        if(additional != null && additional.renderType != CameraRenderType.Base) return;
        var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        var renderer = additional != null ? additional.scriptableRenderer : (asset != null ? asset.scriptableRenderer : null);
        if(additional != null && testing && disablePost) { if(!savedPost.ContainsKey(additional)) savedPost.Add(additional,additional.renderPostProcessing); additional.renderPostProcessing=false; }
        capture.renderPassEvent = stage == 0 ? RenderPassEvent.AfterRenderingOpaques : stage == 1 ? RenderPassEvent.AfterRenderingTransparents : stage == 2 ? RenderPassEvent.BeforeRenderingPostProcessing : RenderPassEvent.AfterRenderingPostProcessing;
        if(renderer != null) renderer.EnqueuePass(capture);
    }
    private void Awake() {
        testKey = Config.Bind("Keys", "HDRTest", KeyCode.F6);
        toneKey = Config.Bind("Keys", "ToneMapping", KeyCode.F7);
        probeKey = Config.Bind("Keys", "Readback", KeyCode.B);
        recoveryKey = Config.Bind("Keys", "Recovery", KeyCode.F9);
        patternKey = Config.Bind("Keys", "Pattern", KeyCode.P);
        Logger.LogInfo("Nuclear Option XDR 1.0.3");
        repairKey = Config.Bind("Keys", "SceneRepair", KeyCode.J);
        stageKey = Config.Bind("Keys", "CaptureStage", KeyCode.K);
        copyKey = Config.Bind("Keys", "CopyMethod", KeyCode.L);
        postKey = Config.Bind("Keys", "PostProcessing", KeyCode.M);
        stage = 3;
        persistentKey = Config.Bind("Keys", "PersistentHDR", KeyCode.H);
        testSeconds = Config.Bind("HDR", "TestSeconds", 15f);
        autoMenuSDR=Config.Bind("HDR","AutoMenuSDR",false);
        resumeMissionHDR=Config.Bind("HDR","AutoEnableOnLaunch",false).Value;
        uiRepair=Config.Bind("UI","RepairMode",2);
        uiScale=Config.Bind("UI","LinearScale",5f);
        hudScale=Config.Bind("UI","HUDBrightness",5f);
        hudCorrection=Config.Bind("UI","HUDCorrection",1f);
        hudBlend=Config.Bind("UI","HUDBlend",3);
        hudAuto=Config.Bind("UI","AutoHUDCorrection",true);
        hudIgnoreCursor=Config.Bind("UI","HUDIgnoreCursor",true);
        hudMixed=Config.Bind("UI","MixedUIBlackCorrection",false);
        hudMixed.Value=false;
        materialAlphaRepair=Config.Bind("UI","MaterialAlphaRepair",true);
        materialTextureMode=Config.Bind("UI","MaterialTextureMode",0);
        var migration147=Config.Bind("UI","Migration147",false);
        if(!migration147.Value) { hudMixed.Value=false; migration147.Value=true; Config.Save(); }
        uiFlip=Config.Bind("UI","FlipY",false);
        uiStraight=Config.Bind("UI","StraightAlpha",false);
        var uiMigration=Config.Bind("UI","Repair144Applied",false);
        if(!uiMigration.Value) { autoMenuSDR.Value=false; uiRepair.Value=2; uiMigration.Value=true; Config.Save(); }
        contrast=Config.Bind("Output","Contrast",1.25f);
        highlightExponent=Config.Bind("Output","HighlightExponent",2.2f);
        diffuseReference=Config.Bind("Output","DiffuseReference",0.55f);
        exposure=Config.Bind("Calibration","ExposureEV",0f);
        paperWhite=Config.Bind("Calibration","PaperWhiteNits",200f);
        peak=Config.Bind("Calibration","PeakNits",1600f);
        saturation=Config.Bind("Calibration","Saturation",0f);
        calibrate=Config.Bind("Calibration","Enabled",true);
        brighter=Config.Bind("Keys","ExposureUp",KeyCode.Equals);
        darker=Config.Bind("Keys","ExposureDown",KeyCode.Minus);
        calibrationKey=Config.Bind("Keys","CalibrationToggle",KeyCode.U);
        gradingKey=Config.Bind("Keys","GradingMode",KeyCode.G);
        gradingMode=Config.Bind("Calibration","GradingMode",2);
        outputKey=Config.Bind("Keys","OutputMode",KeyCode.Y);
        outputMode=Config.Bind("Output","Mode",0);
        correctionKey=Config.Bind("Keys","FinalCorrection",KeyCode.I);
        outputGain=Config.Bind("Output","Gain",2f);
        highlightStrength=Config.Bind("Output","HighlightStrength",4f);
        highlightThreshold=Config.Bind("Output","HighlightThreshold",.7f);
        shaderKey=Config.Bind("Keys","ShaderMode",KeyCode.T);
        inspectKey=Config.Bind("Keys","InspectShaders",KeyCode.O);
        preserveExposure=Config.Bind("NativeResearch","PreserveGameExposure",true);
        bypassKey=Config.Bind("Keys","NativeBypassV2",KeyCode.Backslash);
        sceneHDRKey=Config.Bind("Keys","SceneHDR",KeyCode.Period);
        sceneFlipKey=Config.Bind("Keys","SceneHDRFlip",KeyCode.Comma);
        sceneFlip=Config.Bind("SceneHDR","FlipSourceY",true);
        selectiveHDR=Config.Bind("SceneHDR","SelectiveHighlights",true);
        originalACES=Config.Bind("SDRMatch","OriginalACES",true);
        sdrLut=Config.Bind("SDRMatch","LiveSDRLut",true);
        baseScale=Config.Bind("SDRMatch","BaseScale",.8f);
        directLut=Config.Bind("DirectLUT","Enabled",true);
        directMode=Config.Bind("DirectLUT","Mode",1);
        directDiagnostic=Config.Bind("DirectLUT","Diagnostic",0); directDiagnostic.Value=0;
        directMaxChannel=Config.Bind("DirectLUT","MaximumChannel",false);
        autoBaseScale=Config.Bind("SDRMatch","AutoBaseScale",true);
        sdrReferenceWhite=Config.Bind("SDRMatch","ReferenceWhiteNits",500f);
        var whiteMigration=Config.Bind("SDRMatch","Reference137Applied",false);
        if(!whiteMigration.Value) { baseScale.Value=1f; autoBaseScale.Value=true; sdrReferenceWhite.Value=500f; paperWhite.Value=500f; whiteMigration.Value=true; Config.Save(); }
        highlightTransition=Config.Bind("SceneHDR","HighlightTransition",.5f);
        guiKey=Config.Bind("Keys","CalibrationGUI",KeyCode.Slash);
        var migration=Config.Bind("SceneHDR","Alignment134Applied",false);
        if(!migration.Value) { sceneFlip.Value=true; migration.Value=true; Config.Save(); }
        sceneMix=Config.Bind("SceneHDR","SceneWeight",0.85f);
        sceneExposure=Config.Bind("SceneHDR","ExposureEV",0f);
        sceneContrast=Config.Bind("SceneHDR","Contrast",1.15f);
        sceneHighlight=Config.Bind("SceneHDR","HighlightGain",1f);
        sceneShadow=Config.Bind("SceneHDR","ShadowGamma",1f);
        sceneThreshold=Config.Bind("SceneHDR","HighlightThreshold",.7f);
        var migration139=Config.Bind("DirectLUT","Calibration139Applied",false);
        if(!migration139.Value) { baseScale.Value=.8f; sceneHighlight.Value=12f; sceneThreshold.Value=.7f; sceneMix.Value=1f; migration139.Value=true; Config.Save(); }
        var migration140=Config.Bind("DirectLUT","Calibration140Applied",false);
        if(!migration140.Value) { sceneHighlight.Value=1f; sceneThreshold.Value=.7f; highlightTransition.Value=1f; directDiagnostic.Value=0; directMaxChannel.Value=false; migration140.Value=true; Config.Save(); }
        var releaseMigration=Config.Bind("HDR","Release100Applied",false);
        if(!releaseMigration.Value) { releaseMigration.Value=true; }
        directLut.Value=true; directMode.Value=2; directDiagnostic.Value=0; directMaxChannel.Value=false;
        originalACES.Value=true; sdrLut.Value=true; autoBaseScale.Value=true; sceneMix.Value=1f;
        uiRepair.Value=2; hudMixed.Value=false; materialAlphaRepair.Value=true; autoMenuSDR.Value=false;
        outputMode.Value=0; gradingMode.Value=1; calibrate.Value=true;
        Config.Save();
        InitCalibration();
        try { InitMaterialRepair(); } catch(Exception e) { Logger.LogWarning("XDR material repair init failed "+e); }
        try { InitUIHooks(); } catch(Exception e) { Logger.LogWarning("XDR UI init failed "+e); }
        InitResearchHooks();
        try { InitShaderHooks(); } catch(Exception e) { Logger.LogWarning("XDR SHADER init failed "+e); }
        try { InitOutputHooks(); } catch(Exception e) { Logger.LogWarning("XDR OUTPUT init failed "+e); }
        nativeKey=Config.Bind("Keys","NativeCurveV2",KeyCode.F4);
        diagnosticKey=Config.Bind("Keys","DiagnosticV2",KeyCode.D);
        flipKey=Config.Bind("Keys","FlipFinal",KeyCode.F5);
        gainUp=Config.Bind("Keys","GainUp",KeyCode.Equals);
        gainDown=Config.Bind("Keys","GainDown",KeyCode.Minus);
        flipFinal=Config.Bind("Output","FlipFinalY",true);
        nativeReference=Config.Bind("Output","NativeReference",1f);
        nativeProbeKey=Config.Bind("Keys","NativeResearch",KeyCode.F3);
        nativePass=new NativePass(this);
        capture = new CapturePass(this);
        RenderPipelineManager.beginCameraRendering += BeginCamera;
        RenderPipelineManager.endCameraRendering += EndCamera;
        Logger.LogInfo("XDR scene repair toggle=" + repairKey.Value);
        SceneManager.activeSceneChanged += MissionSceneChanged;
        StartCoroutine(PatternLoop());
        RenderPipelineManager.endFrameRendering += EndFrame;
    }
    private void Report() {
        var h = HDROutputSettings.main;
        Logger.LogInfo("available=" + h.available + " active=" + h.active + " automaticHDRTonemapping=" + h.automaticHDRTonemapping + " forceTone=" + forceTone);
        var asset=GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if(h.active && asset!=null) Logger.LogInfo("XDR GRADING mode="+gradingMode.Value+" asset="+asset.name+" grading="+asset.colorGradingMode+" LUT="+asset.colorGradingLutSize+" HDR_ENCODING="+Shader.IsKeywordEnabled("HDR_ENCODING")+" HDR_COLORSPACE_CONVERSION="+Shader.IsKeywordEnabled("HDR_COLORSPACE_CONVERSION"));
        if(h.active) Logger.LogInfo("format=" + h.graphicsFormat + " gamut=" + h.displayColorGamut + " paperWhite=" + h.paperWhiteNits + " peak=" + h.maxToneMapLuminance);
    }
    private void Recover() {
        RefreshMaterialRepair(true);
        SetCalibrationGUI(false); menuSuspended=false; nativeProbe=false; bypassTone=false; sceneHDR=false; sceneHDRFrame=-1;
        shaderMode=0; RestoreKeywords(); seenShaders.Clear();
        RestoreGrading();
        RestoreStack();
        if(testing) restoreTonePending=true;
        testing = false; persistent = false; RestorePost(); disablePost=false;
        pattern = false; correction=false; nativeCurve=false; diagnostic=false;
        autoSample = false;
        forceTone = false;
        HDROutputSettings.main.RequestHDRModeChange(false);
        if(restoreTonePending && !HDROutputSettings.main.active) { HDROutputSettings.main.automaticHDRTonemapping = savedTone; restoreTonePending=false; }
        Logger.LogInfo("SDR recovery requested");
    }
    private void Update() {
        try {
            RefreshMaterialRepair();
            if(restoreTonePending && !HDROutputSettings.main.active) { HDROutputSettings.main.automaticHDRTonemapping=savedTone; restoreTonePending=false; }
            if(Input.GetKeyDown(recoveryKey.Value)) { resumeMissionHDR=false; recoveryLatch=true; Recover(); resumeSceneHDR=resumeCorrection=resumeDiagnostic=resumeNative=false; return; }
            if(recoveryLatch && !testing && HDROutputSettings.main.active) { HDROutputSettings.main.RequestHDRModeChange(false); }
            if(!InMission) {
                if(testing || menuSuspended) { resumeMissionHDR |= (testing && persistent) || menuSuspended; Recover(); }
                if(HDROutputSettings.main.active) HDROutputSettings.main.RequestHDRModeChange(false);
                if(ShaderChord() && Input.GetKeyDown(guiKey.Value)) SetCalibrationGUI(!calibrationGUI);
                return;
            }
            if(resumeMissionHDR && !recoveryLatch && GameplayReady && !MenuBlocked && !restoreTonePending && !HDROutputSettings.main.active && HDROutputSettings.main.available) {
                resumeMissionHDR=false; savedTone=HDROutputSettings.main.automaticHDRTonemapping;
                testing=true; persistent=true; stage=3; repair=false; pattern=false;
                HDROutputSettings.main.RequestHDRModeChange(true);
                Logger.LogInfo("XDR MISSION restored HDR");
            }
            if(menuSuspended) {
                if(Input.GetKeyDown(persistentKey.Value)) { Recover(); return; }
                ResumeMenu(); return;
            }
            if(autoMenuSDR.Value && testing && MenuBlocked) { SuspendMenu(); return; }
            if(ShaderChord() && Input.GetKeyDown(guiKey.Value)) SetCalibrationGUI(!calibrationGUI);
            if(calibrationGUI) { if(Input.GetKeyDown(KeyCode.Escape)) SetCalibrationGUI(false); else { Cursor.lockState=CursorLockMode.None; Cursor.visible=true; } return; }
            if(!ShaderChord() && Input.GetKeyDown(persistentKey.Value)) {
                if(testing || HDROutputSettings.main.active) { resumeMissionHDR=false; Recover(); }
                else if(HDROutputSettings.main.available) {
                    recoveryLatch=false; persistent=true; repair=false; pattern=false; stage=3;
                    savedTone=HDROutputSettings.main.automaticHDRTonemapping;
                    testing=true; autoSample=false;
                    HDROutputSettings.main.RequestHDRModeChange(true);
                    Logger.LogInfo("HDR enabled");
                } else Logger.LogWarning("HDR unavailable");
            }
            ApplyGrading();
        } catch(Exception e) { Logger.LogWarning(e.GetBaseException()); }
    }
    private void EndFrame(ScriptableRenderContext context, Camera[] cameras) {
        if(nativeProbe && researchSamples>0) { nativeProbe=false; Logger.LogInfo("XDR RESEARCH completed samples="+researchSamples); }
        if(!testing) return;
        try { if(HDROutputSettings.main.active) HDROutputSettings.main.automaticHDRTonemapping = forceTone; }
        catch(Exception e) { forceTone = false; Logger.LogWarning(e.GetBaseException()); }
    }
    private IEnumerator Probe() {
        probeRunning = true;
        yield return new WaitForEndOfFrame();
        Texture2D tex = null;
        RenderTexture previous = RenderTexture.active;
        try {
            SampleScene();
            var h = HDROutputSettings.main;
            int w = Math.Min(Screen.width, 256), height = Math.Min(Screen.height, 256);
            tex = new Texture2D(w, height, TextureFormat.RGBAHalf, false, true);
            RenderTexture.active = null;
            if(pattern) {
                for(int i=0;i<Levels.Length;i++) {
                    tex.ReadPixels(new Rect((i+0.5f)*Screen.width/8f-w/2f,Screen.height/2f-height/2f,w,height),0,0,false);
                    var c=tex.GetPixel(w/2,height/2);
                    Logger.LogInfo("XDR PATCHLEVEL requested="+Levels[i]+" measured="+c.r);
                }
            }
            foreach(var region in new[]{new Vector2(.5f,.5f),new Vector2(.2f,.8f),new Vector2(.8f,.8f),new Vector2(.2f,.2f),new Vector2(.8f,.2f)}) {
            tex.ReadPixels(new Rect((Screen.width-w)*region.x, (Screen.height-height)*region.y, w, height), 0, 0, false);
            var pixels = tex.GetPixels();
            double sum = 0; float max = 0; int valid = 0, nonblack = 0, aboveOne=0;
            var luminances=new System.Collections.Generic.List<float>(pixels.Length);
            foreach (var c in pixels) {
                float v = Math.Max(c.r, Math.Max(c.g,c.b));
                if(float.IsNaN(v) || float.IsInfinity(v)) continue;
                valid++; sum += v; max = Math.Max(max,v);
                if(v>1f) aboveOne++;
                luminances.Add(Math.Max(0f,0.2126f*c.r+0.7152f*c.g+0.0722f*c.b));
                if(v > 0.001f) nonblack++;
            }
            luminances.Sort();
            float p95=valid>0?luminances[(int)((valid-1)*0.95)]:0f;
            float p99=valid>0?luminances[(int)((valid-1)*0.99)]:0f;
            Logger.LogInfo("XDR HIST region="+region+" aboveOne="+aboveOne+" p95="+p95+" p99="+p99);
            Logger.LogInfo("XDR READBACK sceneHDR="+sceneHDR+" native="+nativeCurve+" final="+correction+" region="+region+" repair="+repair+" calibration="+calibrate.Value+" EV="+exposure.Value+" pattern=" + pattern + " active=" + h.active + " format=" + h.graphicsFormat + " valid=" + valid + "/" + pixels.Length + " nonblack=" + nonblack + " meanMaxRGB=" + (valid == 0 ? 0 : sum/valid) + " maxRGB=" + max);
            }
        } catch(Exception e) { Logger.LogWarning("XDR READBACK failed: " + e); }
        finally { RenderTexture.active = previous; if(tex != null) Destroy(tex); probeRunning = false; }
    }
    private IEnumerator PatternLoop() {
        while(true) {
            yield return new WaitForEndOfFrame();
            if(calibrationGUI) continue;
            if(referenceFrame==Time.frameCount) { CaptureReferenceOutput(); continue; }
            if(autoMenuSDR.Value && (menuSuspended || (testing && MenuBlocked))) continue;
            if(sceneHDR && !pattern && !repair && testing && GameplayReady && HDROutputSettings.main.active) { try { PresentSceneHDR(); } catch(Exception e) { sceneHDR=false; Logger.LogWarning("XDR SCENE HDR present failed "+e); } continue; }
            if(correction && !pattern && testing && GameplayReady && !repair && HDROutputSettings.main.active) {
                try { CorrectFinal(); } catch(Exception e) { correction=false; diagnostic=false; Logger.LogWarning("XDR FINAL failed "+e); }
                continue;
            }
            if(UIActive && uiRepair.Value>=2) PresentUIAtEnd();
            if(!pattern && !(testing && GameplayReady && repair && HDROutputSettings.main.active && capturedFrame == Time.frameCount && scene != null)) continue;
            try {
                if(pattern && patternTexture == null) {
                    patternTexture = new Texture2D(80, 40, TextureFormat.RGBAHalf, false, true);
                    patternTexture.filterMode = FilterMode.Point;
                    patternTexture.wrapMode = TextureWrapMode.Clamp;
                    var colors = new Color[80*40];
                    for(int y=0;y<40;y++) for(int x=0;x<80;x++) {
                        float level=(y>=18 && y<22 && x%10>=2 && x%10<8)?Levels[x/10]:0.02f;
                        colors[y*80+x]=new Color(level,level,level,1f);
                    }
                    patternTexture.SetPixels(colors); patternTexture.Apply(false);
                }
                var old = RenderTexture.active;
                bool srgb = GL.sRGBWrite;
                try {
                    RenderTexture.active = null;
                    GL.sRGBWrite = false;
                    // Direct end-of-frame clear: no game shader required.
                    GL.Clear(false, true, new Color(0.25f,0.25f,0.25f,1f));
                    // Built-in blit, independent of URP final-blit material.
                    Graphics.Blit(pattern ? (Texture)patternTexture : scene, (RenderTexture)null);
                } finally { GL.sRGBWrite = srgb; RenderTexture.active = old; }
            } catch(Exception e) { pattern = false; Logger.LogWarning("XDR pattern failed: " + e); }
        }
    }
    private void OnDestroy() {
        RefreshMaterialRepair(true);
        foreach(var m in additiveMaterials.Values) if(m!=null) Destroy(m);
        additiveMaterials.Clear();
        SceneManager.activeSceneChanged -= MissionSceneChanged;
        SetCalibrationGUI(false);
        RestoreKeywords();
        RestoreGrading();
        RestoreStack();
        RestorePost();
        RenderPipelineManager.endCameraRendering -= EndCamera;
        if(harmony!=null) harmony.UnpatchSelf();
        instance=null;
        if(patternTexture != null) Destroy(patternTexture);
        if(finalCopy!=null) { finalCopy.Release(); Destroy(finalCopy); }
        if(nativeCopy!=null) { nativeCopy.Release(); Destroy(nativeCopy); }
        if(nativeMaterial!=null) Destroy(nativeMaterial);
        ReleaseDirectLut();
        if(directMaterial!=null) Destroy(directMaterial);
        if(sceneHDRMaterial!=null) Destroy(sceneHDRMaterial);
        if(sceneHDRSource!=null) { sceneHDRSource.Release(); Destroy(sceneHDRSource); }
        if(correctionMaterial!=null) Destroy(correctionMaterial);
        if(diagnosticMaterial!=null) Destroy(diagnosticMaterial);
        if(uiComposite!=null) Destroy(uiComposite);
        if(uiChecker!=null) Destroy(uiChecker);
        if(resolvedUI!=null) { resolvedUI.Release(); Destroy(resolvedUI); }
        if(correctionBundle!=null) correctionBundle.Unload(false);
        RenderPipelineManager.endFrameRendering -= EndFrame;
        RenderPipelineManager.beginCameraRendering -= BeginCamera;
        if(sceneHandle != null) sceneHandle.Release();
        if(scene != null) { scene.Release(); Destroy(scene); }
        if(testing) try { Recover(); } catch(Exception) {}
    }
}
