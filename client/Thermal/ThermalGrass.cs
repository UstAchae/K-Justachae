using System;
using System.Collections.Generic;
using HarmonyLib;
using RenderStackStructure.Core;
using RenderStackStructure.DetailsStructure;
using UnityEngine;
using UnityEngine.Rendering;

namespace UstAchae.Justachae;

// The grass of SPT 5.0.0's maps. The game draws it with a system of its own (RenderStack's Details), no longer with GPU
// Instancer: one renderer for each camera, which holds what that camera sees (its _visible) and how many of each kind to draw
// (its _args). The same draws once more, against the depth they left, give the grass's shape.
internal static class ThermalGrass
{
    private static readonly int VisibleId = Shader.PropertyToID("_DetailVisible");
    private static readonly List<DetailsRenderer> Renderers = new();   // as the game makes them: one for each camera
    private static DetailsRenderer? _mine;
    private static IntPtr _of, _layout;                                // the camera's context it was found for; whose draws are kept
    private static DetailDraw[] _draws = Array.Empty<DetailDraw>();
    private static int _version = -1;
    private static bool _failed;

    internal static void Hook(Harmony harmony) =>
        GamePatches.Patch(harmony, AccessTools.DeclaredMethod(typeof(Details), "RegisterRenderer"), "Details.RegisterRenderer", postfix: new HarmonyMethod(typeof(ThermalGrass), nameof(Made)));

    private static void Made(DetailsRenderer __0)
    {
        try
        {
            // (the cameras that are gone: a map left behind)
            for (int i = Renderers.Count - 1; i >= 0; i--)
                if (Renderers[i]._featureContext?._Camera_k__BackingField == null)
                    Renderers.RemoveAt(i);
            if (__0 != null)
                Renderers.Add(__0);
            _mine = null;
            _of = _layout = IntPtr.Zero;
        }
        catch (Exception e)
        {
            Il2.Once($"The grass's renderer was not kept: {e}");
        }
    }

    // Draws the grass this camera sees into the target set; how many draws.
    internal static int Draw(CommandBuffer cb, FeatureContext context)
    {
        if (_failed)
            return 0;
        try
        {
            if (_of != context.Pointer)
            {
                _of = context.Pointer;
                _mine = null;
                for (int i = Renderers.Count - 1; i >= 0 && _mine == null; i--)
                    if (Il2.Same(Renderers[i]._featureContext, context))
                        _mine = Renderers[i];
            }
            if (_mine is not { } mine || mine._args is not { } args || mine._visible is not { } visible || mine._feature?._resources is not { } resources || resources._drawLayout is not { } layout)
                return 0;
            int version = resources._CommandVersion_k__BackingField;
            if (_layout != layout.Pointer || _version != version || _draws.Length != layout._draws._size)
            {
                _layout = layout.Pointer;
                _version = version;
                var list = layout._draws;
                int count = list._size;
                if (_draws.Length != count)
                    _draws = new DetailDraw[count];
                for (int i = 0; i < count; i++)
                    _draws[i] = list[i];
            }
            // (with the very shader the game drew them with this frame: another's depth is not the same to the last bit)
            bool motion = mine._recordedWithMotion;
            cb.SetGlobalBuffer(VisibleId, visible);
            int draws = 0;
            foreach (DetailDraw draw in _draws)
            {
                if (draw == null)
                    continue;
                draw.Record(cb, args, motion);
                draws++;
            }
            return draws;
        }
        catch (Exception e)
        {
            _failed = true;
            Plugin.Log?.LogError($"The grass in the outline mode failed and is left out: {e}");
            return 0;
        }
    }
}
