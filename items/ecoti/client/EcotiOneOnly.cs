using Diz.LanguageExtensions;
using EFT.InventoryLogic;
using HarmonyLib;

namespace EcotiFusion;

// One ECOTI to a goggle. A goggle with two tubes (WTT's PVS-31A; the GPNVG-18's inner pair) has an ECOTI slot before each (mod_ecoti_000 / _001),
// and the server's "conflicts with itself" is checked by the game only on worn gear (Slot.CheckConflictingItems returns
// at once where the slot does not merge with its children, as in the stash). So an ECOTI is refused in one of a
// goggle's ECOTI slots while another of them holds one (the user's: "PVS-31 怎么能放两个 ECOTI 呢，改成只允许放一个吧").
// Moving the one ECOTI from one tube's slot to the other's is still allowed. A goggle that already holds two keeps them
// (only new inserts are checked).
internal static class EcotiOneOnly
{
    private const string SlotPrefix = "mod_ecoti";

    internal static void Patch(Harmony harmony)
    {
        var check = AccessTools.Method(typeof(Slot), nameof(Slot.CheckConditions), new[] { typeof(Item), typeof(bool), typeof(bool) });
        if (check == null)
        {
            EnvgFusionPlugin.Log?.LogWarning("ECOTI: Slot.CheckConditions not found: two ECOTIs on one goggle are not refused");
            return;
        }
        try { harmony.Patch(check, postfix: new HarmonyMethod(typeof(EcotiOneOnly), nameof(AfterCheck))); }
        catch (System.Exception e) { EnvgFusionPlugin.Log?.LogWarning("ECOTI: Slot.CheckConditions not hooked: " + e.Message); }
    }

    private static void AfterCheck(Slot __instance, Item item, bool ignoreRestrictions, ref Option<bool> __result)
    {
        if (ignoreRestrictions || __result.Failed || item == null || __instance.ID == null
            || !__instance.ID.StartsWith(SlotPrefix, System.StringComparison.OrdinalIgnoreCase)
            || __instance.ParentItem is not CompoundItem goggle || goggle.Slots == null)
            return;
        foreach (Slot other in goggle.Slots)
        {
            if (other == null || other == __instance || other.ID == null
                || !other.ID.StartsWith(SlotPrefix, System.StringComparison.OrdinalIgnoreCase))
                continue;
            Item? there = other.ContainedItem;
            if (there != null && there != item)
            {
                __result = new Slot.ConflictingSlotBlockedError(item, __instance, other);
                return;
            }
        }
    }
}
