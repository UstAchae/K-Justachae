using System.Collections.Generic;
using BepInEx.Unity.IL2CPP.Configuration;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace UstAchae.Justachae;

// The RAILINK's lights on the player's head, each switched on its own: the game's change of mode (Ctrl+H) is for the strobes
// and passes the two front lights by; these have a key each. The game's H still turns all of them on and off. What they are
// at then is shown in the game's own panel at the lower right.
internal static class LightKeys
{
    private const string LeftSlot = "mod_flashlight_000", RightSlot = "mod_flashlight_001";
    internal static KeyboardShortcut Left, Right;
    private static readonly List<string> Shown = new();
    private static bool _busyBefore;

    internal static Player? MainPlayer
    {
        get
        {
            GameWorld? world = Singleton<GameWorld>.Instance;
            Player? player = world != null ? world.MainPlayer : null;
            return player != null ? player : null;
        }
    }

    // The head's lights as the game last took them from the helmet's model.
    private static List<TacticalComboVisualController> Of(Player player)
    {
        var all = new List<TacticalComboVisualController>();
        if (player._helmetLightControllers is not { } source)
            return all;
        var copy = new Il2CppSystem.Collections.Generic.List<TacticalComboVisualController>(source);
        for (int i = 0; i < copy.Count; i++)
            if (copy[i] is { } one && one != null && one.LightMod != null)
                all.Add(one);
        return all;
    }

    // The RAILINK's front slot it hangs in, or none.
    private static string SideOf(TacticalComboVisualController light) =>
        Il2.SlotOf(light.LightMod.Item) is { } slot && Railink.IsRails(slot.ParentItem) && slot.ID is LeftSlot or RightSlot ? Il2.SlotOf(light.LightMod.Item)!.ID : "";

    private static bool OnRails(TacticalComboVisualController light) => Railink.IsRails(Il2.SlotOf(light.LightMod.Item)?.ParentItem);

    // The game's own switching, about to run. False: done here instead.
    internal static bool Switching(Player player, bool onOff, bool changes)
    {
        if (player == null || !player.IsYourPlayer)
            return true;
        _busyBefore = player.IsHeadLightsAnimationActive;
        if (onOff || !changes || !Of(player).Exists(l => SideOf(l).Length > 0))
            return true;
        Switch(player, "");
        return false;
    }

    // The game's H, when it did switch (the hand's motion began with it).
    internal static void Switched(Player player, bool onOff)
    {
        if (!onOff || player == null || !player.IsYourPlayer || _busyBefore || !player.IsHeadLightsAnimationActive)
            return;
        if (Of(player).Find(OnRails) is { } light)
            player.ShowAmmoCountZeroingPanel(Lang.T("RAILINK 照明：") + Lang.T(light.LightMod.IsActive ? "开" : "关"));
    }

    private static void Switch(Player player, string side)
    {
        if (player.IsHeadLightsAnimationActive || !player.StateIsSuitableForHandInput)
            return;
        Shown.Clear();
        foreach (TacticalComboVisualController light in Of(player))
        {
            if (SideOf(light) != side)
                continue;
            LightComponent mod = light.LightMod;
            mod.SetLightState(mod.GetLightState(false, true));
            string line = Say(mod);
            if (!Shown.Contains(line))
                Shown.Add(line);
        }
        if (Shown.Count == 0)
            return;
        player.SendHeadlightsPacket(false);
        player.SwitchHeadLightsAnimation();
        player.ShowAmmoCountZeroingPanel(string.Join("\n", Shown));
    }

    private static string Say(LightComponent mod)
    {
        int mode = mod.SelectedMode;
        string line = Lights.KindOf(mod.Item) switch
        {
            '4' => "HL2-A" + Lang.Colon + Name(mode, "红外 弱", "红外 强", "白光 弱", "白光 强"),
            '5' => "MPLS" + Lang.Colon + Name(mode, "红光", "白光"),
            '6' => Lang.T("HEL-STAR 频闪：") + Name(mode, "红外 弱", "红外 强", "可见光 弱", "可见光 强"),
            _ => Name(mode),
        };
        return mod.IsActive ? line : line + Lang.T("（关）");
    }

    private static string Name(int mode, params string[] names) => mode >= 0 && mode < names.Length ? Lang.T(names[mode]) : Lang.T("模式 ") + (mode + 1);

    internal static void Update()
    {
        bool left = KeyCheck.Down(Left), right = !left && KeyCheck.Down(Right);
        if ((left || right) && !Cursor.visible && MainPlayer is { } player)
            Switch(player, left ? LeftSlot : RightSlot);
    }
}
