using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using System.IO;
public static class BuildXDR {
 public static void Run() {
  string dir=Path.GetFullPath(Path.Combine(Application.dataPath,"../../BundleOutput"));
  Directory.CreateDirectory(dir);
  PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64,false);
  PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,new[]{GraphicsDeviceType.Direct3D11});
  var names=new[]{"Assets/XDRCorrection.shader","Assets/XDRNative.shader","Assets/XDRDiagnostic.shader","Assets/XDRSceneHDR.shader","Assets/XDRDirectLut.shader","Assets/XDRUIComposite.shader","Assets/XDRAdditiveUI.shader"};
  var build=new AssetBundleBuild { assetBundleName="xdrshader", assetNames=names };
  var result=BuildPipeline.BuildAssetBundles(dir,new[]{build},BuildAssetBundleOptions.ForceRebuildAssetBundle|BuildAssetBundleOptions.UncompressedAssetBundle|BuildAssetBundleOptions.StrictMode,BuildTarget.StandaloneWindows64);
  if(result==null) throw new System.Exception("Shader bundle build failed");
  var path=Path.Combine(dir,"xdrshader");
  var bundle=AssetBundle.LoadFromFile(path);
  if(bundle==null) throw new System.Exception("Editor bundle reload failed");
  try { foreach(var name in names) { if(bundle.LoadAsset<Shader>(name)==null) throw new System.Exception("Missing shader: "+name); } }
  finally { bundle.Unload(true); }
  Debug.Log("XDR BUILD VALIDATED: seven shader assets loaded (not GPU execution)");
 }
}
