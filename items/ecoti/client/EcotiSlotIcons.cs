using System.Collections.Generic;
using System.IO;
using System.Reflection;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using HarmonyLib;
using UnityEngine;

namespace EcotiFusion;

// The goggles' ECOTI slots (mod_ecoti on the PVS-14, mod_ecoti_000 / _001 on the PVS-31A and the GPNVG-18) are slots the game has no
// picture for: ModSlotView.Show finds no "Slots/<name>" sprite and leaves the slot's back white. Our own silhouette
// (item/ui/slot_mod_ecoti.png, built into this DLL, one for all three) is put there instead, once Show has run. Made
// once, kept.
internal static class EcotiSlotIcons
{
    private const string Picture = "mod_ecoti";
    private static readonly Dictionary<string, Sprite?> _sprites = new Dictionary<string, Sprite?>();

    internal static void Patch(Harmony harmony)
    {
        MethodInfo? show = AccessTools.Method(typeof(ModSlotView), nameof(ModSlotView.Show),
            new[] { typeof(Slot), typeof(ItemContext), typeof(ItemController), typeof(ItemUiContext) });
        if (show != null)
            harmony.Patch(show, postfix: new HarmonyMethod(typeof(EcotiSlotIcons), nameof(AfterShow)));
        else
            EnvgFusionPlugin.Log?.LogWarning("ECOTI: ModSlotView.Show not found; the ECOTI slots keep the game's blank picture");
    }

    private static void AfterShow(ModSlotView __instance, Slot slot)
    {
        if (slot == null || (slot.Name != "mod_ecoti" && slot.Name != "mod_ecoti_000" && slot.Name != "mod_ecoti_001"))
            return;
        Sprite? sprite = SpriteFor(Picture);
        if (sprite != null)
            __instance.SetSlotBackImage(sprite);
    }

    private static Sprite? SpriteFor(string name)
    {
        if (_sprites.TryGetValue(name, out Sprite? made))
            return made;
        Sprite? sprite = null;
        try
        {
            using Stream? stream = typeof(EcotiSlotIcons).Assembly.GetManifestResourceStream("slot_" + name + ".png");
            if (stream == null)
                EnvgFusionPlugin.Log?.LogWarning("ECOTI: the " + name + " slot picture is missing from the DLL");
            else
            {
                var bytes = new byte[stream.Length];
                stream.Read(bytes, 0, bytes.Length);
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "Justachae ECOTI " + name + " slot", hideFlags = HideFlags.HideAndDontSave };
                if (!texture.LoadImage(bytes))
                    EnvgFusionPlugin.Log?.LogWarning("ECOTI: the " + name + " slot picture could not be read");
                else
                {
                    texture.wrapMode = TextureWrapMode.Clamp;
                    sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
                    sprite.name = "Slots/" + name;
                    sprite.hideFlags = HideFlags.HideAndDontSave;
                    EnvgFusionPlugin.Log?.LogInfo("ECOTI: " + name + " slot picture made (" + texture.width + "x" + texture.height + ")");
                }
            }
        }
        catch (System.Exception e)
        {
            EnvgFusionPlugin.Log?.LogWarning("ECOTI: the " + name + " slot picture failed: " + e.Message);
        }
        _sprites[name] = sprite;
        return sprite;
    }
}
