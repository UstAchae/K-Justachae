using System;
using System.Linq;
using System.Reflection;
using Diz.LanguageExtensions;
using EFT;
using EFT.AssetsManager;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using EFT.UI.WeaponModding;
using HarmonyLib;
using UnityEngine;

namespace UstAchae.Justachae;

// Every game method patched. One whose machine code other methods share is left out and said.
internal static class GamePatches
{
    internal static void Install()
    {
        Harmony harmony = new(Plugin.Guid);
        HarmonyMethod Mine(string name) => new(typeof(GamePatches), name);
        Patch(harmony, AccessTools.DeclaredConstructor(typeof(ContainerCollectionView), new[] { typeof(AssetPoolObject), typeof(GameObject) }), "ContainerCollectionView's making", postfix: Mine(nameof(ModelMade)));
        Patch(harmony, AccessTools.DeclaredMethod(typeof(AssetPoolObject), "ReturnToPool", new[] { typeof(GameObject), typeof(bool) }), "AssetPoolObject.ReturnToPool", prefix: Mine(nameof(ToPool)));
        Patch(harmony, AccessTools.DeclaredMethod(typeof(ContainerCollectionView), "AddBone"), "ContainerCollectionView.AddBone", postfix: Mine(nameof(BoneAdded)));
        Patch(harmony, AccessTools.DeclaredMethod(typeof(ContainerCollectionView.SlotView), "InsertItem"), "SlotView.InsertItem", postfix: Mine(nameof(Inserted)));
        Patch(harmony, AccessTools.DeclaredMethod(typeof(ContainerCollectionView.SlotView), "RemoveItem"), "SlotView.RemoveItem", prefix: Mine(nameof(Removing)));
        Patch(harmony, AccessTools.DeclaredMethod(typeof(CustomItem), "ProceedItemChanged"), "CustomItem.ProceedItemChanged", postfix: Mine(nameof(MeshChanged)));
        Patch(harmony, AccessTools.DeclaredMethod(typeof(Slot), "CheckConditions"), "Slot.CheckConditions", postfix: Mine(nameof(Checked)));
        Patch(harmony, AccessTools.DeclaredMethod(typeof(ModSlotView), "Show", new[] { typeof(Slot), typeof(ItemContext), typeof(ItemController), typeof(ItemUiContext) }), "ModSlotView.Show", postfix: Mine(nameof(SlotShown)));
        Patch(harmony, AccessTools.GetDeclaredMethods(typeof(ModdingScreenSlotView)).Find(m => m.Name == "Show"), "ModdingScreenSlotView.Show", postfix: Mine(nameof(ModdingSlotShown)));
        Patch(harmony, AccessTools.DeclaredMethod(typeof(ItemIconCreator), "PoseModelByPivot"), "ItemIconCreator.PoseModelByPivot", prefix: Mine(nameof(IconPosed)));
        Patch(harmony, AccessTools.DeclaredMethod(typeof(IconsHash), "GetItemHash"), "IconsHash.GetItemHash", postfix: Mine(nameof(IconHashed)));
        Patch(harmony, AccessTools.DeclaredMethod(typeof(Player), "SwitchHeadLights"), "Player.SwitchHeadLights", Mine(nameof(HeadLightsPrefix)), Mine(nameof(HeadLightsPostfix)));
        Patch(harmony, AccessTools.DeclaredMethod(typeof(MenuScreen), "Show", new[] { typeof(MenuScreen.MainMenuBaseScreenController) }), "MenuScreen.Show", postfix: Mine(nameof(MenuShown)));
        // The thermal devices: their work goes in before the game (and K-3PS-C) write the image effects, over the screen after them all.
        HarmonyMethod last = Mine(nameof(EffectsWritten));
        last.priority = Priority.Last;
        Patch(harmony, AccessTools.DeclaredMethod(typeof(RenderStackStructure.Core.ImageEffects), "Render", Type.EmptyTypes), "ImageEffects.Render", Mine(nameof(EffectsStarting)), last);
        ThermalScene.Hook(harmony);
        ClipOnPatches.Install(harmony);
    }

    private static void MenuShown() => Il2.Safely("The missing addon's notice", EyepieceLink.SayMissing);

    internal static bool Patch(Harmony harmony, MethodBase? target, string name, HarmonyMethod? prefix = null, HarmonyMethod? postfix = null)
    {
        if (target == null || target.CustomAttributes.Any(a => a.AttributeType.Name == "SharedBodyAttribute"))
        {
            Plugin.Log?.LogWarning($"Not patched ({name}): {(target == null ? "the game method was not found" : "other game methods share its machine code")}.");
            return false;
        }
        try
        {
            harmony.Patch(target, prefix, postfix);
            return true;
        }
        catch (Exception e)
        {
            Plugin.Log?.LogError($"Patching {name} failed: {e}");
            return false;
        }
    }

    // A model about to be put together, new or out of the pool. (Before anything looks for its bones.)
    private static void ModelMade(GameObject __1) => Il2.Safely("Readying a model", () =>
    {
        Il2.Once("The game's models are seen as they are made.");
        if (__1 == null)
            return;
        Railink.Clean(__1.transform);
        EcotiSlots.Made(__1.transform);
    });

    private static void ToPool(GameObject __0) => Il2.Safely("Readying a model for the pool", () =>
    {
        if (__0 != null)
            Railink.Clean(__0.transform);
    });

    private static void BoneAdded(IContainer __0, Transform __1) => Il2.Safely("The RAILINK's bone", () => Railink.BoneGiven(__0, __1));

    private static void Inserted(ContainerCollectionView.SlotView __instance, Item __0, GameObject __1) => Il2.Safely("Setting a part in its slot", () =>
    {
        if (__0 == null || __1 == null || __instance.Bone is not { } bone || bone == null)
            return;
        Railink.Inserted(bone, __0, __1.transform);
        Lights.Inserted(__0, __1);
        EcotiSlots.Inserted(__0, __1.transform);
        ClipOnFit.Inserted(bone, __1.transform);
    });

    private static void Removing(ContainerCollectionView.SlotView __instance) => Il2.Safely("Taking a part off", () =>
    {
        if (__instance.Item is not { } item || __instance.Bone is not { } bone || bone == null)
            return;
        Railink.Removing(bone, item);
        if (__instance.ItemView is { } model && model != null)
            ClipOnFit.Removing(bone, model);
    });

    private static void MeshChanged(CustomItem __instance) => Il2.Safely("The helmet's other mesh", () => Railink.MeshChanged(__instance.transform));

    private static void Checked(Slot __instance, Item __0, bool __1, ref Option<bool> __result)
    {
        if (__1 || __0 == null || __result == null || __result._Error_k__BackingField != null)
            return;
        try
        {
            string id = __instance.ID;
            if (id.StartsWith(EcotiSlots.Prefix, StringComparison.Ordinal))
                EcotiSlots.Check(__instance, __0, ref __result);
            else if (id is "mod_nvg" or "mod_mount" || id.StartsWith("mod_equipment", StringComparison.Ordinal))
                Railink.Check(__instance, __0, ref __result);
        }
        catch (Exception e)
        {
            Il2.Once($"The slot rules failed (said once): {e}");
        }
    }

    private static void SlotShown(ModSlotView __instance, Slot __0) => Il2.Safely("A slot's picture", () => SlotPictures.Shown(__instance, __0));

    private static void ModdingSlotShown(ModdingScreenSlotView __instance, Slot __2) => Il2.Safely("A slot in the modding screen", () => SlotPictures.ShownModding(__instance, __2));

    private static void IconPosed(GameObject __0, PreviewPivot.IconSettings __3) => Il2.Safely("An icon with our parts", () =>
    {
        if (__0 == null)
            return;
        Railink.PoseIcon(__0, __3);
        ClipOnFit.Pictured(__0.transform);
    });

    // The game keeps its icons on disk by this number. Those with our parts on them are told apart from the ones 2.0.0-dev.1
    // left there, made without this plugin. (Raise the number when a change of ours changes a picture.)
    private const int Pictures = 0x4A755301;

    private static void IconHashed(Item __0, ref int __result)
    {
        try
        {
            if (__0 == null)
                return;
            if (__0.TryCast<Weapon>() != null)
            {
                if (HasClipOn(__0, 0))
                    __result ^= Pictures ^ ClipOnFit.PictureOf(__0);
            }
            else if (HasOurs(__0, 0))
                __result ^= Pictures;
        }
        catch (Exception e)
        {
            Il2.Once($"An icon's number failed (said once): {e}");
        }
    }

    private static bool HasOurs(Item item, int deep)
    {
        if (Railink.IsRails(item) || EcotiSlots.IsEcoti(item) || ClipOnFit.IsOurs(item))
            return true;
        if (deep > 5 || item.TryCast<CompoundItem>() is not { } compound || compound.Slots == null)
            return false;
        foreach (Slot slot in compound.Slots)
            if (slot?.ContainedItem is { } inside && HasOurs(inside, deep + 1))
                return true;
        return false;
    }

    // (on a weapon the picture is another for a clip-on's place, which goes by the scope behind it)
    private static bool HasClipOn(Item item, int deep)
    {
        if (ClipOnFit.IsOurs(item))
            return true;
        if (deep > 8 || item.TryCast<CompoundItem>() is not { } compound || compound.Slots == null)
            return false;
        foreach (Slot slot in compound.Slots)
            if (slot?.ContainedItem is { } inside && HasClipOn(inside, deep + 1))
                return true;
        return false;
    }

    private static bool HeadLightsPrefix(Player __instance, bool __0, bool __1)
    {
        try
        {
            return LightKeys.Switching(__instance, __0, __1);
        }
        catch (Exception e)
        {
            Il2.Once($"Switching the head's lights failed (said once): {e}");
            return true;
        }
    }

    private static void HeadLightsPostfix(Player __instance, bool __0) => Il2.Safely("Showing the head's lights", () => LightKeys.Switched(__instance, __0));

    private static void EffectsStarting(RenderStackStructure.Core.ImageEffects __instance) => ThermalGuard.Run("The thermal picture", __instance, ThermalView.Prepare);

    private static void EffectsWritten(RenderStackStructure.Core.ImageEffects __instance) => ThermalGuard.Run("Laying the thermal picture over the screen", __instance, ThermalView.Finish);
}

// The thermal picture's steps: one that keeps failing is given up rather than tried every frame.
internal static class ThermalGuard
{
    private static int _failed;

    internal static void Run<T>(string what, T with, Action<T> act)
    {
        if (_failed >= 5)
            return;
        try
        {
            act(with);
        }
        catch (Exception e)
        {
            _failed++;
            Plugin.Log?.LogError($"{what} failed{(_failed >= 5 ? " and is given up until the game is started again" : "")}: {e}");
        }
    }
}
