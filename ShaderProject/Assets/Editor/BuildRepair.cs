using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine.Rendering.Universal;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
public static class BuildRepair {
 static Type FindType(string name) { return AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType(name)).FirstOrDefault(t=>t!=null); }
 static void ConfigurePipeline() {
        RenderPipelineAsset asset = null;
        if (true)
        {
            var rendererType = FindType("UnityEngine.Rendering.Universal.UniversalRendererData");
            var assetType = FindType("UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset");
            if (rendererType == null || assetType == null) throw new Exception("URP types unavailable; inspect package resolution in build log.");
            const string rendererPath = "Assets/ProbeRenderer.asset";
            const string assetPath = "Assets/ProbePipeline.asset";
            var renderer = AssetDatabase.LoadAssetAtPath<ScriptableObject>(rendererPath);
            if (renderer == null)
            {
                renderer = ScriptableObject.CreateInstance(rendererType);
                AssetDatabase.CreateAsset(renderer, rendererPath);
            }
            asset = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(assetPath);
            if (asset == null)
            {
                var create = assetType.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                    .FirstOrDefault(m => m.Name == "Create" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsAssignableFrom(rendererType));
                if (create != null) asset = (RenderPipelineAsset)create.Invoke(null, new object[] { renderer });
                else
                {
                    asset = (RenderPipelineAsset)ScriptableObject.CreateInstance(assetType);
                    var serialized = new SerializedObject(asset);
                    var list = serialized.FindProperty("m_RendererDataList");
                    if (list == null || !list.isArray) throw new Exception("URP renderer list unavailable.");
                    list.arraySize = 1;
                    list.GetArrayElementAtIndex(0).objectReferenceValue = renderer;
                    var index = serialized.FindProperty("m_DefaultRendererIndex");
                    if (index != null) index.intValue = 0;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                AssetDatabase.CreateAsset(asset, assetPath);
            }
            var so = new SerializedObject(asset);
            var hdr = so.FindProperty("m_SupportsHDR");
            if (hdr == null) throw new Exception("URP HDR setting unavailable.");
            hdr.boolValue = true;
            // Match the game's 32-bit internal HDR color buffer where possible.
            var precision = so.FindProperty("m_HDRColorBufferPrecision");
            if (precision != null && precision.propertyType == SerializedPropertyType.Enum)
            {
                int idx = Array.FindIndex(precision.enumNames, n => n.Contains("32"));
                if (idx >= 0) precision.enumValueIndex = idx;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
        }
        GraphicsSettings.defaultRenderPipeline = asset;
        int oldQuality = QualitySettings.GetQualityLevel();
        for (int i = 0; i < QualitySettings.names.Length; ++i)
        {
            QualitySettings.SetQualityLevel(i, false);
            QualitySettings.renderPipeline = asset;
        }
        QualitySettings.SetQualityLevel(oldQuality, false);
        AssetDatabase.SaveAssets();
 }
 public static void Run() {
  PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64,false);
  PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,new[]{GraphicsDeviceType.Direct3D11});
  PlayerSettings.colorSpace=ColorSpace.Linear;
  PlayerSettings.allowHDRDisplaySupport=true;
  PlayerSettings.useHDRDisplay=true;
  ConfigurePipeline();
  var paths=new[]{"Assets/XDRDirectLut.shader"};
  var dir=Path.GetFullPath(Path.Combine(Application.dataPath,"../../BundleOutput")); Directory.CreateDirectory(dir);
  var result=BuildPipeline.BuildAssetBundles(dir,new[]{new AssetBundleBuild{assetBundleName="xdrrepair",assetNames=paths}},BuildAssetBundleOptions.ForceRebuildAssetBundle|BuildAssetBundleOptions.StrictMode|BuildAssetBundleOptions.UncompressedAssetBundle,BuildTarget.StandaloneWindows64);
  if(result==null) throw new Exception("Bundle build failed");
 }
}
