using System.IO;
using UnityEditor;

// Unity.exe -batchmode -quit -projectPath Unity -executeMethod BuildShaders.Build (Unity 2022.3: the game loads its bundles)
public static class BuildShaders
{
    const string Out = "../_build/bundle";

    public static void Build()
    {
        Directory.CreateDirectory(Out);
        var build = new AssetBundleBuild
        {
            assetBundleName = "justachae.bundle",
            assetNames = new[] { "Assets/Shaders/MeshRead.shader", "Assets/Shaders/StrobeGlow.shader", "Assets/Shaders/DomeLit.shader",
                "Assets/Shaders/OutlineEnvg.shader", "Assets/Shaders/OutlineFpano.shader", "Assets/Shaders/OutlineEcoti.shader", "Assets/Shaders/BodyMask.shader", "Assets/Shaders/GlassSurface.shader", "Assets/Shaders/Upscale.shader",
                "Assets/Shaders/ClipOnTube.shader", "Assets/Shaders/ClipOnThermal.shader", "Assets/Shaders/ClipOnBack.shader", "Assets/Shaders/TubesDown.shader" },
        };
        if (BuildPipeline.BuildAssetBundles(Out, new[] { build }, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode, BuildTarget.StandaloneWindows64) == null)
            throw new System.Exception("Build failed");
        UnityEngine.Debug.Log("SHADER_BUNDLE_SUCCESS");
    }
}
