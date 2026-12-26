using System;
using EFT.UI.WeaponModding;
using HarmonyLib;
using RenderStackStructure.Core;
using RenderStackStructure.GlobalFogStructure;
using RenderStackStructure.ThermalVisionStructure;
using UnityEngine;
using GameEffects = RenderStackStructure.Core.ImageEffects;
using GameNightVision = RenderStackStructure.ImageEffects.NightVisionStructure.NightVision;

namespace UstAchae.Justachae;

// The game's methods the clip-on sights hang on. (Parts going on and off, and icons, come from GamePatches.)
internal static class ClipOnPatches
{
    internal static void Install(Harmony harmony)
    {
        HarmonyMethod Mine(string name, int priority = Priority.Normal) => new(typeof(ClipOnPatches), name) { priority = priority };
        // (after K-3PS-C, which places the camera and the gun in the same step)
        GamePatches.Patch(harmony, AccessTools.DeclaredMethod(typeof(RenderStack), "OnCameraPreCull", new[] { typeof(Camera) }), "RenderStack.OnCameraPreCull", Mine(nameof(CameraCulls), Priority.Last));
        GamePatches.Patch(harmony, AccessTools.DeclaredMethod(typeof(GameEffects), "Render", Type.EmptyTypes), "ImageEffects.Render (clip-ons)", Mine(nameof(EffectsStarting), Priority.Last), Mine(nameof(EffectsWritten), Priority.Last));
        GamePatches.Patch(harmony, AccessTools.DeclaredMethod(typeof(GameNightVision), "Render"), "NightVision.Render", Mine(nameof(FilterDrawn)));
        GamePatches.Patch(harmony, AccessTools.DeclaredMethod(typeof(ThermalVisionRenderer), "Render", Type.EmptyTypes), "ThermalVisionRenderer.Render", postfix: Mine(nameof(HeatWritten)));
        GamePatches.Patch(harmony, AccessTools.DeclaredMethod(typeof(GlobalFogRenderer), "Render", Type.EmptyTypes), "GlobalFogRenderer.Render", Mine(nameof(FogDrawn)), Mine(nameof(FogWritten)));
        GamePatches.Patch(harmony, AccessTools.DeclaredMethod(typeof(ShaderReplacer), "Replace"), "ShaderReplacer.Replace", Mine(nameof(ShadersReplacing)), Mine(nameof(ShadersReplaced)));
        GamePatches.Patch(harmony, AccessTools.DeclaredMethod(typeof(WeaponPreview), "SetPreviewMaskToChildrenLights"), "WeaponPreview.SetPreviewMaskToChildrenLights", Mine(nameof(PreviewPlaced)));
    }

    private static void CameraCulls(Camera __0)
    {
        try
        {
            ClipOns.PreCull(__0);
        }
        catch (Exception e)
        {
            Il2.Once($"Placing the clip-on's camera failed (said once): {e}");
        }
    }

    private static bool EffectsStarting(GameEffects __instance)
    {
        try
        {
            return !ClipOns.Alone(__instance);
        }
        catch (Exception e)
        {
            Il2.Once($"The picture in a clip-on's eyepiece failed (said once): {e}");
            return true;
        }
    }

    private static void EffectsWritten(GameEffects __instance)
    {
        try
        {
            ClipOns.Over(__instance);
        }
        catch (Exception e)
        {
            Il2.Once($"A clip-on's picture in the scope failed (said once): {e}");
        }
    }

    private static bool FilterDrawn(GameNightVision __instance, ref RenderResult __result)
    {
        if (!ClipOns.SkipsFilter(__instance))
            return true;
        __result = RenderResult.Skip;
        return false;
    }

    private static bool FogDrawn(GlobalFogRenderer __instance)
    {
        try
        {
            if (!ClipOns.SkipsFog(__instance))
                return true;
            __instance._commandBuffer.Clear();   // (its own first step; what it drew last is not to stay)
            return false;
        }
        catch (Exception e)
        {
            Il2.Once($"Keeping the fog out of a clip-on's picture failed (said once): {e}");
            return true;
        }
    }

    private static void FogWritten(GlobalFogRenderer __instance)
    {
        try
        {
            ClipOns.FogWritten(__instance);
        }
        catch (Exception e)
        {
            Il2.Once($"Keeping the fog out of a clip-on's eyepiece failed (said once): {e}");
        }
    }

    private static void HeatWritten(ThermalVisionRenderer __instance)
    {
        try
        {
            ClipOns.HeatWritten(__instance);
        }
        catch (Exception e)
        {
            Il2.Once($"The clip-on's heat failed (said once): {e}");
        }
    }

    // (a clip-on drawn by itself sits in no slot, and is met here first)
    private static void ShadersReplacing(GameObject __0) => Il2.Safely("The clip-ons' glass in an icon", () =>
    {
        if (__0 != null)
            ClipOn.Seen(__0.transform);
    });

    private static void ShadersReplaced(GameObject __0) => Il2.Safely("The clip-ons' glass in an icon", () =>
    {
        if (__0 != null)
            ClipOnFit.KeepShaders(__0.transform);
    });

    // The step after the model is placed (the placing itself takes a kind of argument Harmony does not pass on safely).
    private static void PreviewPlaced(WeaponPreview __instance) => Il2.Safely("A loaded riser in the inspect view", () =>
    {
        if (__instance._originalObject is { } item && item != null)
            ClipOnFit.Centre(item.transform);
    });
}
