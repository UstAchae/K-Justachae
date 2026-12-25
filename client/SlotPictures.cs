using System.Collections.Generic;
using System.IO;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace UstAchae.Justachae;

// The slots the game has no picture for (the RAILINK's on a helmet, the ENVG-B's eyecup, the ECOTI's on a goggle) are given
// our own; the slots of the RAILINK's built-in lights are not shown, the rails are one item.
internal static class SlotPictures
{
    private static readonly Dictionary<string, Sprite?> Sprites = new();

    private static bool Hidden(Slot? slot) => slot != null && slot.Locked && Railink.IsRails(slot.ParentItem);

    internal static void Shown(ModSlotView view, Slot? slot)
    {
        if (slot == null)
            return;
        if (Hidden(slot))
        {
            view.gameObject.SetActive(false);
            return;
        }
        string id = slot.ID;
        string picture = id == Railink.NewSlot || id == "mod_eyecup" ? id : id.StartsWith(EcotiSlots.Prefix) ? EcotiSlots.Prefix : "";
        if (picture.Length > 0 && Of(picture) is { } sprite)
            view.SetSlotBackImage(sprite);
    }

    internal static void ShownModding(Component view, Slot? slot)
    {
        if (Hidden(slot))
            view.gameObject.SetActive(false);
    }

    private static Sprite? Of(string name)
    {
        if (Sprites.TryGetValue(name, out Sprite? made) && (made is null || made != null))
            return made;
        Sprite? sprite = null;
        using Stream? stream = typeof(SlotPictures).Assembly.GetManifestResourceStream($"slot_{name}.png");
        if (stream != null)
        {
            byte[] bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            Texture2D texture = new(2, 2, TextureFormat.RGBA32, false) { name = $"Justachae {name} slot", hideFlags = HideFlags.HideAndDontSave };
            if (ImageConversion.LoadImage(texture, new Il2CppStructArray<byte>(bytes)))
            {
                texture.wrapMode = TextureWrapMode.Clamp;
                sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
                sprite.name = "Slots/" + name;
                sprite.hideFlags = HideFlags.HideAndDontSave;
            }
        }
        if (sprite == null)
            Plugin.Log?.LogWarning($"The picture for {name} could not be read.");
        Sprites[name] = sprite;
        return sprite;
    }
}
