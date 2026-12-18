using System;
using System.Reflection;
using System.Collections;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Experimental.Rendering;
using UnityEngine.SceneManagement;

[BepInPlugin("local.nuclearoption.xdr", "Nuclear Option XDR", "1.1.0")]
public sealed class XDR : BaseUnityPlugin {
    static XDR instance;
    Harmony harmony;
    BepInEx.Configuration.ConfigEntry<float> white, peak;
    bool calibrate = false;
    bool outputLogged;
    static void OutputRef(ref Vector4 __3) { if(instance!=null) __3=instance.AdjustOutput(__3); }
    static void OutputVector(ref Vector4 __result) { if(instance!=null) __result=instance.AdjustOutput(__result); }
    Vector4 AdjustOutput(Vector4 v) {
        if(!calibrate || !HDROutputSettings.main.active) return v;
        bool valid=v.x>=0 && v.x<10 && v.y>=100 && v.z>=40 && v.z<=1000 && Mathf.Abs(v.z*v.w-1f)<.02f;
        var old=v;
        if(valid) { v.y=Mathf.Clamp(peak.Value,400,1600); v.z=Mathf.Clamp(white.Value,80,500); v.w=1f/v.z; }
        if(!outputLogged) { outputLogged=true; Logger.LogInfo("XDR luminance layout="+valid+" before="+old+" after="+v); }
        return v;
    }
    void InitOutput() {
        int count=0;
        foreach(var a in AppDomain.CurrentDomain.GetAssemblies()) {
            if(a.GetName().Name!="Unity.RenderPipelines.Universal.Runtime") continue;
            var t=a.GetType("UnityEngine.Rendering.Universal.UniversalRenderPipeline"); if(t==null) continue;
            foreach(var m in t.GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance)) {
                if(m.Name!="GetHDROutputLuminanceParameters" || m.ContainsGenericParameters) continue;
                var ps=m.GetParameters();
                string hook=m.ReturnType==typeof(Vector4)?"OutputVector":m.ReturnType==typeof(void)&&ps.Length==4&&ps[3].ParameterType==typeof(Vector4).MakeByRefType()?"OutputRef":null;
                if(hook==null) continue;
                try { harmony.Patch(m,postfix:new HarmonyMethod(typeof(XDR).GetMethod(hook,BindingFlags.Static|BindingFlags.NonPublic))); count++; Logger.LogInfo("XDR luminance hook "+m); } catch(Exception e) { Logger.LogWarning(e); }
            }
        }
        Logger.LogInfo("XDR luminance hooks="+count);
    }
    bool requested;
    bool automatic = false;
    int gainMode = 3;
    BepInEx.Configuration.ConfigEntry<KeyCode> gainKey;
    AssetBundle lutBundle;
    Material[] lutMaterials;
    static bool gainLogged;
    static int lutIndex = -1;
    static int cameraIndex = -1;
    BepInEx.Configuration.ConfigEntry<bool> mainOnly;
    readonly System.Collections.Generic.HashSet<string> cameraReports=new System.Collections.Generic.HashSet<string>();
    void InitLut() {
        try {
            lutBundle=AssetBundle.LoadFromFile(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(XDR).Assembly.Location),"xdrrepair"));
            if(lutBundle==null) throw new Exception("Missing LUT bundle; run build_shader.sh");
            var shader=lutBundle.LoadAsset<Shader>("Assets/XDRDirectLut.shader");
            if(shader==null || !shader.isSupported) throw new Exception("Direct LUT shader unsupported");
            lutMaterials=new Material[4];
            for(int i=1;i<4;i++) lutMaterials[i]=new Material(shader);
            var t=AccessTools.TypeByName("UnityEngine.Rendering.Universal.PostProcessPassRenderGraph");
            if(t==null) throw new Exception("RenderGraph post process type missing");
            foreach(var m in t.GetMethods(BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public)) {
                if(m.Name!="RenderUberPost") continue;
                var ps=m.GetParameters();
                int idx=Array.FindIndex(ps,p=>p.ParameterType==typeof(TextureHandle).MakeByRefType() && p.Name!=null && p.Name.IndexOf("lut",StringComparison.OrdinalIgnoreCase)>=0 && p.Name.IndexOf("user",StringComparison.OrdinalIgnoreCase)<0);
                Logger.LogInfo("XDR LUT candidate "+string.Join(", ",Array.ConvertAll(ps,p=>p.Name+":"+p.ParameterType.Name)));
                if(idx<0 || ps[0].ParameterType!=typeof(RenderGraph)) continue;
                lutIndex=idx; cameraIndex=Array.FindIndex(ps,p=>p.Name=="cameraData");
                harmony.Patch(m,prefix:new HarmonyMethod(typeof(XDR).GetMethod("LutPrefix",BindingFlags.Static|BindingFlags.NonPublic)));
                Logger.LogInfo("XDR LUT hook index="+idx+" name="+ps[idx].Name); return;
            }
            throw new Exception("No verified internal LUT argument");
        } catch(Exception e) { Logger.LogWarning("XDR LUT init: "+e); }
    }
    static void LutPrefix(object[] __args) {
        var self=instance;
        if(self==null || self.gainMode==0 || !HDROutputSettings.main.active || self.lutMaterials==null || lutIndex<0) return;
        try {
            if(self.mainOnly.Value) {
                var data=cameraIndex>=0?__args[cameraIndex]:null;
                var camera=data==null?null:(AccessTools.Property(data.GetType(),"camera")?.GetValue(data,null) ?? AccessTools.Field(data.GetType(),"camera")?.GetValue(data)) as Camera;
                bool allow=camera!=null && camera.targetTexture==null && camera.cameraType==CameraType.Game;
                string key=(camera==null?"unknown":UIPath(camera.transform))+" allow="+allow;
                if(self.cameraReports.Add(key)) self.Logger.LogInfo("XDR LUT camera "+key);
                if(!allow) return;
            }
            var graph=(RenderGraph)__args[0]; var src=(TextureHandle)__args[lutIndex];
            if(!src.IsValid()) return;
            var desc=graph.GetTextureDesc(src);
            if(desc.height<2 || desc.width!=desc.height*desc.height) { if(!gainLogged) {gainLogged=true; self.Logger.LogWarning("XDR LUT unexpected size "+desc.width+"x"+desc.height);} return; }
            var mat=self.lutMaterials[self.gainMode];
            mat.SetFloat("_Size",desc.height);
            mat.SetFloat("_BaseScale",Mathf.Clamp(self.white.Value,80,500)/80f*Mathf.Clamp(self.baseTrim.Value,.25f,2f));
            mat.SetFloat("_Peak",Mathf.Clamp(self.peak.Value,400,1600)/80f);
            mat.SetFloat("_Threshold",Mathf.Clamp(self.threshold.Value,.05f,8f)); mat.SetFloat("_Transition",Mathf.Clamp(self.transition.Value,.05f,2f)); mat.SetFloat("_Gain",self.gainMode==3?Mathf.Clamp(self.highlight.Value,0,8):0f);
            mat.SetFloat("_Mix",1f); mat.SetFloat("_Diagnostic",self.gainMode==1?1f:0f); mat.SetFloat("_MaxChannel",0f);
            desc.name="XDR Direct LUT"; desc.colorFormat=GraphicsFormat.R16G16B16A16_SFloat; desc.clearBuffer=false;
            var dst=graph.CreateTexture(desc);
            var blit=new RenderGraphUtils.BlitMaterialParameters(src,dst,mat,0);
            graph.AddBlitPass(blit,"XDR Direct LUT");
            __args[lutIndex]=dst;
            if(!gainLogged) { gainLogged=true; self.Logger.LogInfo("XDR LUT scheduled mode="+self.gainMode+" size="+desc.width+"x"+desc.height); }
        } catch(Exception e) { if(!gainLogged) {gainLogged=true; self.Logger.LogWarning("XDR LUT scheduling failed: "+e);} }
    }
    bool pending;
    int requestGeneration;
    BepInEx.Configuration.ConfigEntry<KeyCode> reportKey;
    BepInEx.Configuration.ConfigEntry<KeyCode> hdrKey;
    BepInEx.Configuration.ConfigEntry<KeyCode> sdrKey;
    void Awake() {
        instance=this; harmony=new Harmony("local.nuclearoption.xdr.alpha23");
        mainOnly=Config.Bind("Calibration","ExcludeAuxiliaryCameras",true);
        white=Config.Bind("Calibration","PaperWhiteNits",500f); peak=Config.Bind("Calibration","PeakNits",1600f);
        baseTrim=Config.Bind("Calibration","BaseFineTrim",.8f);
        highlight=Config.Bind("Calibration","HighlightGain",1f);
        threshold=Config.Bind("Calibration","HighlightThreshold",.7f);
        transition=Config.Bind("Calibration","HighlightTransition",.5f);
        uiGain=Config.Bind("Calibration","MenuAndMapBrightness",2f);
        instrumentGain=Config.Bind("Calibration","CockpitInstrumentBrightness",.65f);
        hudGain=Config.Bind("Calibration","OverlayBrightness",2f);
        flightGain=Config.Bind("Calibration","HelmetHUDBrightness",2.5f);
        menuKey=Config.Bind("Keys","CalibrationGUI",KeyCode.Slash,"Ctrl + Shift + key");
        gainKey=Config.Bind("DiagnosticKeys","SceneGain",KeyCode.Alpha4,"Requires Ctrl + Shift");
        reportKey = Config.Bind("DiagnosticKeys", "Report", KeyCode.F8, "Requires Ctrl + Shift");
        hdrKey = Config.Bind("DiagnosticKeys", "HDR", KeyCode.H);
        sdrKey = Config.Bind("DiagnosticKeys", "SDR", KeyCode.F9);
        Logger.LogInfo("XDR v1.1.0; direct LUT and calibration menu");
        SceneManager.activeSceneChanged += SceneChanged;
        StartCoroutine(Startup());
    }
    IEnumerator Startup() { yield return new WaitForSecondsRealtime(3); Report("startup"); if (HDROutputSettings.main.available && HDROutputSettings.main.active && SceneManager.GetActiveScene().name.StartsWith("MainMenu")) Request(false); }
    void SceneChanged(Scene oldScene, Scene newScene) {
        SetMenu(false); RestorePhysical(); nextUIRefresh=0;
        if (newScene.name.StartsWith("MainMenu") || newScene.name == "MissionsMenu") { if(requested || HDROutputSettings.main.active) Request(false); }
        Report("scene " + newScene.name);
        if (newScene.name == "GameWorld") StartCoroutine(MissionReport());
    }
    IEnumerator MissionReport() { yield return new WaitForSecondsRealtime(5); Report("mission delayed");  }
    void OnDestroy() { SetMenu(false); if(harmony!=null) harmony.UnpatchSelf(); RestorePhysical(); RefreshUI(true); foreach(var m in uiCopies.Values) if(m!=null) Destroy(m); uiCopies.Clear(); if(harmony!=null) harmony.UnpatchSelf(); if(lutMaterials!=null) foreach(var m in lutMaterials) if(m!=null) Destroy(m); if(lutBundle!=null) lutBundle.Unload(false); instance=null; SceneManager.activeSceneChanged -= SceneChanged; if(requested) Request(false); }
    void Update() {
        RefreshUI();
        bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        if(ctrl && shift && Input.GetKeyDown(KeyCode.F7)) { DumpUI("Keyboard capture"); return; }
        if(ctrl && shift && Input.GetKeyDown(menuKey.Value)) { SetMenu(!menuOpen); return; }
        if(menuOpen && Input.GetKeyDown(KeyCode.Escape)) { SetMenu(false); return; }
        if(ctrl && shift && Input.GetKeyDown(gainKey.Value)) { gainMode=(gainMode+1)%4; gainLogged=false; Logger.LogInfo("XDR LUT mode="+gainMode); }
        if(ctrl && shift && Input.GetKeyDown(reportKey.Value)) { Report("manual"); }
        else if(ctrl && shift && Input.GetKeyDown(KeyCode.T)) { automatic = !automatic; ApplyToneMapping(); Report("tone mapping toggle"); }
        else if(!ctrl && !shift && Input.GetKeyDown(hdrKey.Value)) Request(!(pending ? requested : HDROutputSettings.main.active));
        else if(!ctrl && !shift && Input.GetKeyDown(sdrKey.Value)) Request(false);
    }
    void Request(bool on) {
        if(!on) SetMenu(false);
        Report("before request " + on);
        try { var h=HDROutputSettings.main; if(h==null) return; if(on && !h.available) { Logger.LogWarning("XDR HDR unavailable; no activation attempted"); return; } if(on) ApplyToneMapping(); else { gainLogged=false; } h.RequestHDRModeChange(on); requested=on; pending=true; StartCoroutine(After(++requestGeneration)); }
        catch(Exception e) { Logger.LogWarning("XDR request failed: "+e); }
    }
    void ApplyToneMapping() {
        try { HDROutputSettings.main.automaticHDRTonemapping = automatic; Logger.LogInfo("XDR requested automaticHDRTonemapping="+automatic); }
        catch(Exception e) { Logger.LogWarning("XDR tone mapping setting failed: "+e); }
    }
    IEnumerator After(int generation) {
        yield return new WaitForEndOfFrame();
        if(generation!=requestGeneration) yield break;
        if(requested) ApplyToneMapping();
        Report("end of frame");
        yield return new WaitForSecondsRealtime(2);
        if(generation!=requestGeneration) yield break;
        pending=false;
        Report("two seconds after request");
    }
    void Dump(object obj, string label) {
        if(obj==null) { Logger.LogInfo("XDR "+label+" null"); return; }
        foreach(var p in obj.GetType().GetProperties(BindingFlags.Public|BindingFlags.Instance)) {
            if(p.GetIndexParameters().Length!=0 || !p.CanRead) continue;
            if(!(p.PropertyType.IsPrimitive || p.PropertyType.IsEnum || p.PropertyType==typeof(string))) continue;
            try { Logger.LogInfo("XDR "+label+" "+p.Name+"="+p.GetValue(obj,null)); } catch(Exception e) { Logger.LogWarning("XDR "+p.Name+": "+e.GetBaseException().Message); }
        }
    }
    void Report(string reason) {
        try {
            Logger.LogInfo("XDR REPORT "+reason+" unity="+Application.unityVersion+" API="+SystemInfo.graphicsDeviceType+" GPU="+SystemInfo.graphicsDeviceName+" fullscreen="+Screen.fullScreenMode+" displays="+Display.displays.Length);
            Dump(HDROutputSettings.main,"HDR main");
            Logger.LogInfo("XDR LUT mode="+gainMode+" pass scheduled="+gainLogged);
        } catch(Exception e) { Logger.LogWarning("XDR report failed: "+e); }
    }
    static bool DirectUI(bool nativeHDR) {
        return nativeHDR && !(instance!=null && HDROutputSettings.main.active);
    }
    static System.Collections.Generic.IEnumerable<CodeInstruction> UIScheduleIL(System.Collections.Generic.IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod) {
        var list=new System.Collections.Generic.List<CodeInstruction>(instructions);
        var filter=typeof(XDR).GetMethod("DirectUI",BindingFlags.Static|BindingFlags.NonPublic);
        int count=0;
        foreach(var ins in list) {
            yield return ins;
            var m=ins.operand as MethodInfo;
            if(m!=null && m.ReturnType==typeof(bool) && (m.Name=="get_isHDROutputActive" || m.Name=="get_IsHDROutputActive") && (ins.opcode==System.Reflection.Emit.OpCodes.Call || ins.opcode==System.Reflection.Emit.OpCodes.Callvirt)) {
                count++; yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Call,filter);
            }
        }
        if(instance!=null) instance.Logger.LogInfo("XDR UI SCHEDULE sites="+count+" method="+__originalMethod);
    }
    void InitUIScheduling() {
        var flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance|BindingFlags.DeclaredOnly;
        foreach(var a in AppDomain.CurrentDomain.GetAssemblies()) {
            var renderer=a.GetType("UnityEngine.Rendering.Universal.UniversalRenderer");
            if(renderer!=null) foreach(var m in renderer.GetMethods(flags)) {
                if((m.Name!="OnMainRendering" && m.Name!="OnAfterRendering") || m.ContainsGenericParameters || m.GetMethodBody()==null) continue;
                // Only patch methods containing a direct call to RenderOverlay or RenderOffscreen.
                var il=m.GetMethodBody().GetILAsByteArray(); bool ui=false;
                for(int i=0;i+4<il.Length;i++) if(il[i]==0x28 || il[i]==0x6f) {
                    try { var target=m.Module.ResolveMethod(BitConverter.ToInt32(il,i+1)); if(target.DeclaringType!=null && target.DeclaringType.Name=="DrawScreenSpaceUIPass" && (target.Name=="RenderOverlay" || target.Name=="RenderOffscreen")) {ui=true;break;} } catch {}
                }
                if(!ui) continue;
                try { harmony.Patch(m,transpiler:new HarmonyMethod(typeof(XDR).GetMethod("UIScheduleIL",BindingFlags.Static|BindingFlags.NonPublic))); } catch(Exception e) { Logger.LogWarning("XDR UI schedule failed "+e.Message); }
            }

        }
    }
    void Start() {
        InitOutput();
        InitUIScheduling();
        InitLut();
        InitUIBrightness();
    }

    BepInEx.Configuration.ConfigEntry<float> baseTrim, highlight, threshold, transition, uiGain, hudGain, flightGain, instrumentGain;
    BepInEx.Configuration.ConfigEntry<KeyCode> menuKey;
    bool menuOpen, savedCursorVisible;
    CursorLockMode savedCursorLock;
    Rect menuRect=new Rect(30,30,540,720);
    Vector2 menuScroll;
    void SetMenu(bool open) {
        if(menuOpen==open) return;
        menuOpen=open;
        if(open) { savedCursorVisible=Cursor.visible; savedCursorLock=Cursor.lockState; Cursor.lockState=CursorLockMode.None; Cursor.visible=true; }
        else { Cursor.lockState=savedCursorLock; Cursor.visible=savedCursorVisible; Config.Save(); }
    }
    void Slider(string label,BepInEx.Configuration.ConfigEntry<float> entry,float min,float max,float step) {
        GUILayout.Label(label+": "+entry.Value.ToString("0.00"));
        float old=Mathf.Clamp(entry.Value,min,max), next=GUILayout.HorizontalSlider(old,min,max);
        if(Mathf.Abs(next-old)>0.00001f) entry.Value=Mathf.Clamp(Mathf.Round(next/step)*step,min,max);
    }
    GUIStyle highWindow;
    GUISkin highSkin;
    Texture2D menuBackground;
    void OnGUI() {
        if(!menuOpen) return;
        var oldSkin=GUI.skin; var oldColor=GUI.color; var oldContent=GUI.contentColor; var oldBackground=GUI.backgroundColor;
        try {
            GUI.color=Color.white; GUI.contentColor=Color.white; GUI.backgroundColor=Color.white;
            if(highSkin==null) {
                highSkin=Instantiate(oldSkin);
                menuBackground=new Texture2D(1,1); menuBackground.SetPixel(0,0,new Color(.08f,.08f,.08f,1)); menuBackground.Apply();
                highWindow=highSkin.window;
                highWindow.normal.background=menuBackground; highWindow.onNormal.background=menuBackground;
                highWindow.focused.background=menuBackground; highWindow.onFocused.background=menuBackground;
                foreach(var style in new[]{highWindow,highSkin.label,highSkin.button,highSkin.textField}) {
                    style.normal.textColor=Color.white; style.onNormal.textColor=Color.white;
                    style.hover.textColor=Color.white; style.active.textColor=Color.white; style.focused.textColor=Color.white;
                }
                highSkin.label.wordWrap=true;
                foreach(var style in new[]{highWindow,highSkin.label,highSkin.button,highSkin.textField,highSkin.toggle}) style.fontSize=16;
            }
            GUI.skin=highSkin;
            menuRect=GUI.Window(913404,menuRect,DrawMenu,"Nuclear Option XDR v1.1.0",highWindow);
        } finally { GUI.skin=oldSkin; GUI.color=oldColor; GUI.contentColor=oldContent; GUI.backgroundColor=oldBackground; }
    }
    void DrawMenu(int id) {
        menuScroll=GUILayout.BeginScrollView(menuScroll);
        GUILayout.Label("Display calibration");
        Slider("SDR reference white (nits)",white,80,500,5);
        Slider("Base fine trim",baseTrim,.25f,2f,.05f);
        Slider("Peak brightness (nits)",peak,400,1600,50);
        GUILayout.Label("Extended ACES highlights");
        mainOnly.Value=GUILayout.Toggle(mainOnly.Value,"Exclude auxiliary render-texture cameras");
        Slider("Highlight gain",highlight,0,8,.05f);
        Slider("Highlight threshold",threshold,.05f,8,.05f);
        Slider("Highlight transition",transition,.05f,2,.05f);
        GUILayout.Label("Interface brightness (experimental)");
        Slider("Helmet HUD brightness",flightGain,.25f,8,.05f);
        Slider("Cockpit instruments",instrumentGain,.25f,8,.05f);
        Slider("Overlay brightness",hudGain,.25f,8,.05f);
        Slider("Menu and map brightness",uiGain,.25f,8,.05f);
        if(GUILayout.Button("Reset calibration")) { white.Value=500; peak.Value=1600; baseTrim.Value=.8f; highlight.Value=1; threshold.Value=.7f; transition.Value=.5f; hudGain.Value=2; uiGain.Value=2; flightGain.Value=2.5f; instrumentGain.Value=.65f; mainOnly.Value=true; gainMode=3; }
        GUILayout.Label("UI diagnostics - captures: "+dumpNumber);
        dumpDescription=GUILayout.TextField(dumpDescription,120);
        if(GUILayout.Button("Capture UI snapshot")) DumpUI(dumpDescription);
        GUILayout.Label(dumpStatus);
        GUILayout.Label(DumpPath);
        if(GUILayout.Button("Save and close")) SetMenu(false);
        GUILayout.EndScrollView(); GUI.DragWindow(new Rect(0,0,10000,22));
    }
    Type graphicType;
    MethodInfo dirtyMethod;
    bool uiActive;
    float lastUI=-1,lastHUD=-1,lastFlight=-1,lastInstrument=-1,nextUIRefresh;
    readonly System.Collections.Generic.Dictionary<string,Material> uiCopies=new System.Collections.Generic.Dictionary<string,Material>();
    static int UIKind(Behaviour g) {
        if(g==null || !g.gameObject.scene.IsValid()) return 0;
        string path=UIPath(g.transform).ToLowerInvariant();
        if(path.StartsWith("/cockpit_") || path.Contains("/cockpit_f_interior/") || path.Contains("/cockpit_r_interior/")) return 4;
        if(path.Contains("/maximizedmapcanvas/") || path.Contains("/menucanvas/")) return 1;
        if(path.Contains("/hudrenderer/") || path.Contains("/hudcanvas/hmdcenter/") || path.Contains("/hudcanvas/hudcenter/")) return 3;
        if(path.Contains("/hudcanvas/") || path.Contains("/gameplayuicanvas/")) return 2;
        var canvas=g.GetComponentInParent<Canvas>(true);
        return canvas!=null && canvas.renderMode==RenderMode.ScreenSpaceOverlay ? 1 : 0;
    }
    sealed class PhysicalState {
        public Renderer renderer;
        public float baseline, applied;
        public bool written;
        public bool text;
        public Color baseColor, appliedColor;
    }
    readonly System.Collections.Generic.Dictionary<int,PhysicalState> physical=new System.Collections.Generic.Dictionary<int,PhysicalState>();
    readonly MaterialPropertyBlock physicalBlock=new MaterialPropertyBlock();
    float nextPhysicalScan;
    static readonly int faceID=Shader.PropertyToID("_FaceColor");
    static readonly int brightnessID=Shader.PropertyToID("_Brightness");
    void RestorePhysical() {
        foreach(var state in physical.Values) {
            var r=state.renderer; if(r==null || !state.written) continue;
            r.GetPropertyBlock(physicalBlock);
            if(state.text) {
                if(physicalBlock.HasColor(faceID) && physicalBlock.GetColor(faceID)==state.appliedColor) { physicalBlock.SetColor(faceID,state.baseColor); r.SetPropertyBlock(physicalBlock); }
                continue;
            }
            if(physicalBlock.HasFloat(brightnessID) && Mathf.Approximately(physicalBlock.GetFloat(brightnessID),state.applied)) {
                physicalBlock.SetFloat(brightnessID,state.baseline); r.SetPropertyBlock(physicalBlock);
            }
        }
        physical.Clear(); nextPhysicalScan=0;
    }
    void LateUpdate() {
        if(!HDROutputSettings.main.active || SceneManager.GetActiveScene().name!="GameWorld") { if(physical.Count>0) RestorePhysical(); return; }
        if(Time.unscaledTime>=nextPhysicalScan) {
            nextPhysicalScan=Time.unscaledTime+1f;
            var dead=new System.Collections.Generic.List<int>();
            foreach(var pair in physical) if(pair.Value.renderer==null) dead.Add(pair.Key);
            foreach(int id in dead) physical.Remove(id);
            foreach(var r in Resources.FindObjectsOfTypeAll<MeshRenderer>()) {
                if(r==null || !r.gameObject.scene.IsValid() || !UIPath(r.transform).StartsWith("/SceneEssentials/HUDRenderer/")) continue;
                var m=r.sharedMaterial;
                if(m==null || m.shader==null) continue;
                bool text=m.shader.name.StartsWith("TextMeshPro/") && m.HasProperty(faceID);
                if(!text && (m.shader.name!="NuclearOption/PhysicalHUD/HUDQuadAdditive" || !m.HasProperty(brightnessID))) continue;
                int id=r.GetInstanceID(); if(physical.ContainsKey(id)) continue;
                physical[id]=new PhysicalState {renderer=r,text=text};
                Logger.LogInfo("XDR physical HUD discovered "+UIPath(r.transform));
            }
        }
        float gain=Mathf.Clamp(flightGain.Value,.25f,8f);
        foreach(var state in physical.Values) {
            var r=state.renderer; if(r==null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
            var m=r.sharedMaterial; if(m==null) continue;
            if(state.text) {
                if(!m.HasProperty(faceID)) continue;
                r.GetPropertyBlock(physicalBlock);
                Color currentColor=physicalBlock.HasColor(faceID)?physicalBlock.GetColor(faceID):m.GetColor(faceID);
                if(!state.written || currentColor!=state.appliedColor) state.baseColor=currentColor;
                Color b=state.baseColor;
                Color targetColor=new Color(b.r*gain,b.g*gain,b.b*gain,b.a);
                if(!state.written || currentColor!=targetColor) { physicalBlock.SetColor(faceID,targetColor); r.SetPropertyBlock(physicalBlock); }
                state.appliedColor=targetColor; state.written=true; continue;
            }
            if(!m.HasProperty(brightnessID)) continue;
            r.GetPropertyBlock(physicalBlock);
            float current=physicalBlock.HasFloat(brightnessID)?physicalBlock.GetFloat(brightnessID):m.GetFloat(brightnessID);
            if(!state.written || !Mathf.Approximately(current,state.applied)) state.baseline=current;
            float target=state.baseline*gain;
            if(!state.written || !Mathf.Approximately(current,target)) { physicalBlock.SetFloat(brightnessID,target); r.SetPropertyBlock(physicalBlock); }
            state.applied=target; state.written=true;
        }
    }
    void InitUIBrightness() {
        graphicType=AccessTools.TypeByName("UnityEngine.UI.Graphic");
        if(graphicType==null) { Logger.LogWarning("XDR UI brightness: Graphic unavailable"); return; }
        dirtyMethod=graphicType.GetMethod("SetMaterialDirty",Type.EmptyTypes);
        try { harmony.Patch(graphicType.GetProperty("materialForRendering").GetGetMethod(),postfix:new HarmonyMethod(typeof(XDR).GetMethod(nameof(UIBrightnessPostfix),BindingFlags.Static|BindingFlags.NonPublic)));
            var tmp=AccessTools.TypeByName("TMPro.TextMeshProUGUI");
            var getter=tmp==null?null:tmp.GetProperty("materialForRendering")?.GetGetMethod();
            if(getter!=null && getter.DeclaringType!=graphicType) harmony.Patch(getter,postfix:new HarmonyMethod(typeof(XDR).GetMethod(nameof(UIBrightnessPostfix),BindingFlags.Static|BindingFlags.NonPublic))); }
        catch(Exception e) { Logger.LogWarning("XDR UI brightness hook: "+e); }
    }
    static void UIBrightnessPostfix(object __instance,ref Material __result) {
        var self=instance;
        if(self==null || !self.uiActive || __result==null) return;
        int kind=UIKind(__instance as Behaviour); if(kind==0) return;
        float gain=Mathf.Clamp(kind==4?self.instrumentGain.Value:kind==3?self.flightGain.Value:kind==2?self.hudGain.Value:self.uiGain.Value,.25f,8); if(Mathf.Approximately(gain,1f)) return;
        var original=__result;
        if(self.uiCopies.ContainsValue(original)) return;
        string prop=original.HasProperty("_FaceColor")?"_FaceColor":original.HasProperty("_Color")?"_Color":original.HasProperty("_BaseColor")?"_BaseColor":null;
        if(prop==null) return;
        string key=original.GetInstanceID()+":"+kind;
        if(!self.uiCopies.TryGetValue(key,out var copy) || copy==null) {
            copy=new Material(original); copy.hideFlags=HideFlags.HideAndDontSave; self.uiCopies[key]=copy;
            self.Logger.LogInfo("XDR UI material kind="+kind+" object="+((Behaviour)__instance).name+" shader="+original.shader.name+" property="+prop);
        }
        copy.CopyPropertiesFromMaterial(original);
        Color c=original.GetColor(prop); copy.SetColor(prop,new Color(c.r*gain,c.g*gain,c.b*gain,c.a));
        __result=copy;
    }
    void RefreshUI(bool forceOff=false) {
        if(graphicType==null || dirtyMethod==null) return;
        bool active=!forceOff && HDROutputSettings.main.active;
        float u=uiGain.Value,h=hudGain.Value,f=flightGain.Value;
        bool changed=active!=uiActive || u!=lastUI || h!=lastHUD || f!=lastFlight || instrumentGain.Value!=lastInstrument;
        if(!changed && (Time.unscaledTime<nextUIRefresh || !active)) return;
        uiActive=active; lastUI=u; lastHUD=h; lastFlight=f; lastInstrument=instrumentGain.Value; nextUIRefresh=Time.unscaledTime+2;
        foreach(var obj in Resources.FindObjectsOfTypeAll(graphicType)) {
            var g=obj as Behaviour;
            if(UIKind(g)!=0) try { dirtyMethod.Invoke(g,null); } catch(Exception e) { if(changed) Logger.LogWarning("XDR UI refresh: "+e.Message); }
        }
    }

    int dumpNumber;
    string dumpDescription="";
    string dumpStatus="No captures this session";
    string DumpPath { get { return System.IO.Path.GetFullPath(System.IO.Path.Combine(Paths.BepInExRootPath,"XDR-UI-Dump.txt")); } }
    static string UIPath(Transform t) {
        string path=""; for(;t!=null;t=t.parent) path="/"+t.name+path; return path;
    }
    static void DumpMaterial(System.IO.TextWriter w, Material m) {
        if(m==null) return;
        w.Write(" material="+m.name+" id="+m.GetInstanceID()+" shader="+(m.shader==null?"null":m.shader.name));
        if(m.shader!=null) for(int i=0;i<m.shader.GetPropertyCount();i++) {
            string n=m.shader.GetPropertyName(i); var type=m.shader.GetPropertyType(i);
            if(type==ShaderPropertyType.Color) w.Write(" "+n+"="+m.GetColor(n));
            else if(type==ShaderPropertyType.Float || type==ShaderPropertyType.Range) w.Write(" "+n+"="+m.GetFloat(n));
            else if(type==ShaderPropertyType.Texture) { var t=m.GetTexture(n); if(t!=null) w.Write(" "+n+"="+t.name+"#"+t.GetInstanceID()+"("+t.width+"x"+t.height+")"); }
        }
        w.WriteLine();
    }
    void DumpUI(string description="Keyboard shortcut") {
        Logger.LogInfo("XDR UI dump requested: "+description);
        try {
            string path=DumpPath;
            using(var w=new System.IO.StreamWriter(path,true)) {
                w.WriteLine("=== SNAPSHOT "+(dumpNumber+1)+" "+DateTime.UtcNow.ToString("o")+" HDR="+HDROutputSettings.main.active+" LUT="+gainMode+" scene="+SceneManager.GetActiveScene().name+" gains="+flightGain.Value+","+hudGain.Value+","+uiGain.Value+" ===");
                w.WriteLine("Description: "+description.Replace("\r"," ").Replace("\n"," "));
                foreach(var t in Resources.FindObjectsOfTypeAll<Transform>()) {
                    if(t==null || !t.gameObject.scene.IsValid()) continue;
                    var go=t.gameObject; var canvas=go.GetComponentInParent<Canvas>(true);
                    var r=go.GetComponent<Renderer>(); var cr=go.GetComponent<CanvasRenderer>(); var cam=go.GetComponent<Camera>();
                    if(canvas==null && r==null && cr==null && cam==null) continue;
                    try {
                        w.WriteLine(UIPath(t)+" id="+go.GetInstanceID()+" active="+go.activeInHierarchy+" self="+go.activeSelf+" layer="+go.layer);
                        foreach(var c in go.GetComponents<Component>()) if(c!=null) { var b=c as Behaviour; w.WriteLine(" component="+c.GetType().FullName+(b!=null?" enabled="+b.enabled+" kind="+UIKind(b):"")); }
                        if(canvas!=null) w.WriteLine(" canvas="+UIPath(canvas.transform)+" root="+UIPath(canvas.rootCanvas.transform)+" mode="+canvas.renderMode+" camera="+(canvas.worldCamera==null?"null":UIPath(canvas.worldCamera.transform)));
                        if(cam!=null) w.WriteLine(" camera enabled="+cam.enabled+" target="+(cam.targetTexture==null?"screen":cam.targetTexture.name+"#"+cam.targetTexture.GetInstanceID())+" mask="+cam.cullingMask);
                        if(r!=null) { w.WriteLine(" renderer enabled="+r.enabled+" propertyBlock="+r.HasPropertyBlock()); foreach(var m in r.sharedMaterials) DumpMaterial(w,m); }
                        if(cr!=null) { w.WriteLine(" canvasRenderer culled="+cr.cull+" color="+cr.GetColor()); for(int i=0;i<cr.materialCount;i++) DumpMaterial(w,cr.GetMaterial(i)); }
                        if(graphicType!=null) { var g=go.GetComponent(graphicType) as Behaviour; if(g!=null) { w.WriteLine(" graphic kind="+UIKind(g)); var prop=graphicType.GetProperty("material"); if(prop!=null) DumpMaterial(w,prop.GetValue(g,null) as Material); } }
                    } catch(Exception e) { w.WriteLine(" object inspection error: "+e.Message); }
                }
                w.WriteLine("=== END SNAPSHOT ===");
            }
            dumpNumber++; dumpStatus="Saved snapshot "+dumpNumber;
            dumpStatus="Saved #"+dumpNumber+": "+path; Logger.LogInfo("XDR UI dump saved: "+path);
        } catch(Exception e) { dumpStatus="Capture failed: "+e.Message; Logger.LogWarning("XDR UI dump failed: "+e); }
    }
}
