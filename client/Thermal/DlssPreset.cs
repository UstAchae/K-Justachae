using System;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UstAchae.Justachae;

// The cheap DLSS model for the game's picture and the thermal one together (off by default; the user's, 2026-12-25). The
// game's library has ONE preset for all its instances, read at every use: when it changes every one of them is made anew
// (offline: 45 ms a time), so the thermal picture cannot have one of its own. Model E is an older, lighter kind than the
// default (offline, RTX 4060 Laptop: 1707x960 to 2560x1440 in 1.1 ms for 2.9, 608x480 to 912x720 in 0.24 for 0.7): thin
// lines softer as the view moves, less trailing.
// The preset the game asked for is read from where the library keeps it (its SetPreset is "xchg [there], ecx; ret"), so it is
// given back when this is switched off, and one the player picks in the game's settings meanwhile is not lost.
internal static unsafe class DlssPreset
{
    private const int Cheap = 5;        // E

    internal static bool On { get; private set; }       // wanted, and set
    private static bool _wanted, _looked;
    private static int* _kept;                          // the library's preset
    private static delegate* unmanaged<uint, void> _set;
    private static int _games;                          // what the game had

    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr GetModuleHandleW(string name);

    [DllImport("kernel32", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);

    internal static void Bind(ConfigFile file)
    {
        const string section = "热成像", key = "DLSS 省性能",
            about = "游戏画面和热成像一起改用更省显卡的 DLSS 模型，只在游戏开着 DLSS 时有用。帧数更高、移动物体的拖影更少，但移动视角时铁丝网、电线这类细线会软一些，游戏本身的画面也一样。开关时画面会卡一下。";
        ConfigEntry<bool> entry = file.Bind(section, key, false, new ConfigDescription(about, null, new ConfigurationManagerAttributes
        {
            DispName = Lang.T(key), Category = Lang.T(section), Description = Lang.T(about),
        }));
        entry.SettingChanged += (_, _) => _wanted = entry.Value;
        _wanted = entry.Value;
    }

    // once a frame
    internal static void Update()
    {
        if (!_wanted && !On || !Found())
            return;
        int now = *_kept;
        if (_wanted)
        {
            if (now != Cheap)
            {
                _games = now;
                _set((uint)Cheap);
                Plugin.Log?.LogInfo($"DLSS: the cheap model (E) for the game's picture and the thermal one, in place of preset {now}.");
            }
            On = true;
            return;
        }
        if (now == Cheap)
            _set((uint)_games);
        On = false;
        Plugin.Log?.LogInfo($"DLSS: back to preset {_games}.");
    }

    private static bool Found()
    {
        if (_kept != null)
            return true;
        if (_looked)
            return false;
        IntPtr library = GetModuleHandleW("DLSSImporter.dll");
        if (library == IntPtr.Zero)
            return false;                               // (not loaded until the game first asks after DLSS)
        _looked = true;
        byte* code = (byte*)GetProcAddress(library, "SetPreset");
        if (code == null || code[0] != 0x87 || code[1] != 0x0D || code[6] != 0xC3)
        {
            Plugin.Log?.LogWarning("DLSS: the game's library is not the one this was written for; its model stays as it is.");
            return false;
        }
        _set = (delegate* unmanaged<uint, void>)code;
        _kept = (int*)(code + 6 + *(int*)(code + 2));
        return true;
    }
}
