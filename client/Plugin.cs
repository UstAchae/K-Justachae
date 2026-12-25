using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.IL2CPP.Configuration;
using UnityEngine;

namespace UstAchae.Justachae;

// Justachae's client for SPT 5.0.0: how the trader's items sit on the gear, their slots and the RAILINK's lights. (The thermal
// devices' pictures and the clip-on sights are still to come.) The version is the whole mod's.
[BepInPlugin(Guid, "Justachae", Version)]
public sealed class Plugin : BasePlugin
{
    public const string Guid = "com.ustachae.justachae.client";
    public const string Version = "2.0.0-dev.2";

    internal new static ManualLogSource? Log;

    public override void Load()
    {
        Log = base.Log;
        Effects.Begin();
        Railink.ReadTables();
        EcotiSlots.ReadTable();
        const string lights = "RAILINK 照明";
        Key(lights, 2, "左侧照明切换模式", KeyCode.LeftArrow, "切换 RAILINK 左侧（佩戴者的左边）前灯的模式。H 仍然开关全部头灯，Ctrl+H 只切换频闪灯的效果。", v => LightKeys.Left = v);
        Key(lights, 1, "右侧照明切换模式", KeyCode.RightArrow, "切换 RAILINK 右侧前灯的模式。", v => LightKeys.Right = v);
        GamePatches.Install();
        AddComponent<Host>();
        Log.LogInfo($"Justachae {Version} loaded.");
    }

    private void Key(string section, int order, string key, KeyCode main, string description, Action<KeyboardShortcut> set)
    {
        ConfigEntry<KeyboardShortcut> entry = Config.Bind(section, key, new KeyboardShortcut(main, KeyCode.LeftControl), new ConfigDescription(description, null, new ConfigurationManagerAttributes
        {
            Order = order, DispName = Lang.T(key), Category = Lang.T(section), Description = Lang.T(description),
        }));
        entry.SettingChanged += (_, _) => set(entry.Value);
        set(entry.Value);
    }
}

// The per-frame part, on an object of BepInEx's own that lives as long as the game.
public sealed class Host : MonoBehaviour
{
    public Host(IntPtr pointer) : base(pointer) { }

    private static Camera.CameraCallback? _preCull;   // kept: the game holds only the native side of it

    public void Start()
    {
        // (After the others': the camera and the head are in their places by then.)
        _preCull = (Camera.CameraCallback)new Action<Camera>(PreCull);
        Camera.onPreCull = Il2CppSystem.Delegate.Combine(Camera.onPreCull, _preCull).Cast<Camera.CameraCallback>();
    }

    private static void PreCull(Camera camera)
    {
        try
        {
            Lights.PreCull(camera);
        }
        catch (Exception e)
        {
            Il2.Once($"Drawing the lights failed (said once): {e}");
        }
    }

    public void Update()
    {
        try
        {
            LightKeys.Update();
            Lights.Update();
        }
        catch (Exception e)
        {
            Il2.Once($"The frame's update failed (said once): {e}");
        }
    }
}
