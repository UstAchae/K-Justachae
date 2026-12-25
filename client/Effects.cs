using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace UstAchae.Justachae;

// The two files beside the DLL: our shaders, and the ComTacs' shapes on the RAILINK. Read at the start without holding the
// game up; taken when first wanted.
internal static class Effects
{
    private static AssetBundleCreateRequest? _shaders, _headsets;
    private static readonly Dictionary<string, Material?> Materials = new();
    private static readonly Dictionary<string, Mesh?> Meshes = new();

    internal static void Begin()
    {
        _shaders = Open("justachae.bundle");
        _headsets = Open("railink_headsets.bundle");
    }

    private static AssetBundleCreateRequest? Open(string name)
    {
        string path = Path.Combine(Path.GetDirectoryName(typeof(Effects).Assembly.Location) ?? "", name);
        if (File.Exists(path))
            return AssetBundle.LoadFromFileAsync(path);
        Plugin.Log?.LogError($"{name} is not beside the mod's DLL.");
        return null;
    }

    // A material of our shader, null when it is missing or does not run here (said once).
    internal static Material? Of(string shader)
    {
        if (Materials.TryGetValue(shader, out Material? made) && (made is null || made != null))
            return made;
        Material? material = null;
        AssetBundle? bundle = _shaders?.assetBundle;
        Il2CppReferenceArray<UnityEngine.Object>? all = bundle != null ? bundle.LoadAllAssets(Il2CppType.Of<Shader>()) : null;
        if (all != null)
            foreach (UnityEngine.Object asset in all)
                if (asset != null && asset.name == shader && asset.TryCast<Shader>() is { } found && found.isSupported)
                    material = new Material(found) { name = shader, hideFlags = HideFlags.HideAndDontSave };
        if (material == null)
            Plugin.Log?.LogError($"The shader {shader} is missing or does not run here.");
        Materials[shader] = material;
        return material;
    }

    internal static Mesh? HeadsetMesh(string name)
    {
        if (name.Length == 0)
            return null;
        if (Meshes.TryGetValue(name, out Mesh? kept) && (kept is null || kept != null))
            return kept;
        AssetBundle? bundle = _headsets?.assetBundle;
        Mesh? mesh = null;
        if (bundle != null)
        {
            foreach (UnityEngine.Object asset in bundle.LoadAllAssets(Il2CppType.Of<Mesh>()))
            {
                if (asset == null || asset.TryCast<Mesh>() is not { } one)
                    continue;
                one.hideFlags = HideFlags.DontUnloadUnusedAsset;
                Meshes[one.name] = one;
                if (one.name == name)
                    mesh = one;
            }
        }
        Meshes[name] = mesh;
        return mesh;
    }
}
