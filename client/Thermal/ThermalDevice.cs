using System;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP.Configuration;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace UstAchae.Justachae;

internal enum Look { None, Outline, Full, Patrol }

// One way a device shows its thermal picture.
internal sealed class ThermalMode
{
    internal readonly string Name, Written;    // its name in the settings, and as the device writes it
    internal readonly Look Look;
    internal readonly bool BlackHot;

    internal ThermalMode(string name, Look look, bool blackHot, string written)
    {
        Name = name; Look = look; BlackHot = blackHot; Written = written;
    }
}

// The three thermal devices: the ENVG-B and the F-PANO (goggles) and the ECOTI (clipped on a goggle). What sets one apart
// from another is here; the picture is made by the same code for all (ThermalView), for one is worn at a time.
internal sealed class ThermalDevice
{
    private const string Off = "纯夜视", Outline = "轮廓", White = "白热融合", Black = "黑热融合";
    private static ThermalMode[] Goggle() => new[]
    {
        new ThermalMode(Off, Look.None, false, ""), new ThermalMode(Outline, Look.Outline, false, "OUTLINE"),
        new ThermalMode(White, Look.Full, false, "WHITE HOT"), new ThermalMode(Black, Look.Full, true, "BLACK HOT"),
    };

    internal static readonly ThermalDevice EnvgB = new()
    {
        Name = "ENVG", Long = "ENVG-B", Section = "ENVG-B 热像", Shader = "Justachae/ENVG/Outline", Link = "nvg_envgb_psq42_LOD0",
        Ids = new[] { "6a3e9e4b0000000000000001", "6a3e9e4b0000000000000002" }, Modes = Goggle(), First = 1,
        HeatHistory = 22, FramesHeld = 24, DepthHalf = 37, DepthAcross = 38, DepthDown = 39, GlassOver = 36, HasGain = true,
        About = "ENVG-B 的四种模式（游戏里用 ← → 切换）：纯夜视：只有白磷夜视。轮廓：温差的边缘画成琥珀色的线。白热融合：整幅热像（热的亮）叠在夜视上。黑热融合：整幅热像（冷的亮，热的暗）叠在夜视上。",
    };
    internal static readonly ThermalDevice FPano = new()
    {
        Name = "FPANO", Long = "F-PANO", Section = "F-PANO 热像", Shader = "Justachae/FPANO/Outline", Link = "nvg_fpano_LOD0",
        Ids = new[] { "6a4f9a400000000000000001", "6a4f9a400000000000000002" }, Modes = Goggle(), First = 1,
        HeatHistory = 36, FramesHeld = 38, DepthHalf = 39, DepthAcross = 40, DepthDown = 22, GlassOver = 41, HasGain = true,
        About = "F-PANO 的四种模式（游戏里用 ← → 切换）：纯夜视：只有白磷夜视。轮廓：温差的边缘画成琥珀色的线。白热融合：整幅热像（热的亮）叠在夜视上。黑热融合：整幅热像（冷的亮，热的暗）叠在夜视上。",
    };
    // (its modes as the user has them, each white hot or black hot: "合进模式里". The outline black hot is the real one's
    // too, its maker's video: light lines, as every outline, on the cold side of each edge.)
    internal static readonly ThermalDevice Ecoti = new()
    {
        Name = "ECOTI", Long = "ECOTI", Section = "ECOTI 夹式热像", Shader = "Justachae/ECOTI/Outline", Link = "ecoti", ClipOn = true, FieldDegrees = 30f,
        Modes = new[]
        {
            new ThermalMode("全热像·白热", Look.Full, false, "FULL THERM"), new ThermalMode("全热像·黑热", Look.Full, true, "FULL THERM"),
            new ThermalMode("巡逻·白热", Look.Patrol, false, "PATROL"), new ThermalMode("巡逻·黑热", Look.Patrol, true, "PATROL"),
            new ThermalMode("轮廓·白热", Look.Outline, false, "OUTLINE"), new ThermalMode("轮廓·黑热", Look.Outline, true, "OUTLINE"),
        },
        HeatHistory = 36, FramesHeld = 38, DepthHalf = 39, DepthAcross = 40, DepthDown = 41, GlassOver = 42,
        About = "ECOTI 的六种模式（游戏里用 ← → 切换）：全热像（白热 / 黑热）：圆里整幅热像，盖住夜视。巡逻（白热 / 黑热）：夜视画面不变，只有比空气热的东西显出来，白热加亮，黑热压暗，越热越明显（脸和手最明显，其次裤子、上衣）。轮廓（白热 / 黑热）：温差的边缘画成亮线，白热描热的一侧，黑热描冷的一侧。",
    };
    internal static readonly ThermalDevice[] All = { EnvgB, FPano, Ecoti };

    internal string Name = "", Long = "", Section = "", Shader = "", Link = "", About = "";
    internal string[] Ids = Array.Empty<string>();
    internal ThermalMode[] Modes = Array.Empty<ThermalMode>();
    internal int First, HeatHistory, FramesHeld, DepthHalf, DepthAcross, DepthDown, GlassOver;
    internal bool ClipOn, HasGain;
    internal float FieldDegrees;

    // ---- as it is set ----
    internal ConfigEntry<string>? Show;
    internal ConfigEntry<float>? ContrastSet, GainSet, GrassSet, BrightnessSet, AmountSet;
    internal ConfigEntry<bool>? WritingSet;
    internal ThermalMode Mode = new("", Look.None, false, "");
    internal bool Lines => Mode.Look == Look.Outline;
    // (while a key is held the value moves here, and is saved as it settles: the config file is written on every change)
    private float _contrastLive = -1f, _gainLive = -1f;
    internal float ContrastShownUntil, GainShownUntil, ModeChangedAt = -10f;
    internal float Contrast => _contrastLive >= 0f ? _contrastLive : ContrastSet?.Value ?? 1f;
    internal float Gain => !HasGain ? 1f : _gainLive >= 0f ? _gainLive : Mathf.Clamp01(GainSet?.Value ?? 1f);

    // ---- settings ----
    private static KeyboardShortcut _next, _previous, _contrastUp, _contrastDown, _gainUp, _gainDown;

    internal static void Bind(ConfigFile file)
    {
        const string keys = "热像设备按键";
        void Key(int order, string name, KeyCode main, KeyCode with, string about, Action<KeyboardShortcut> set)
        {
            ConfigEntry<KeyboardShortcut> entry = Setting(file, keys, order, name, with == KeyCode.None ? new KeyboardShortcut(main) : new KeyboardShortcut(main, with), about);
            entry.SettingChanged += (_, _) => set(entry.Value);
            set(entry.Value);
        }
        Key(10, "下一个模式", KeyCode.RightArrow, KeyCode.None, "切到下一个模式。ENVG-B、F-PANO 和 ECOTI 共用这些键，戴着哪一个就调哪一个。", v => _next = v);
        Key(9, "上一个模式", KeyCode.LeftArrow, KeyCode.None, "切到上一个模式。", v => _previous = v);
        Key(8, "夜视增益 +", KeyCode.UpArrow, KeyCode.None, "调高夜视管增益：点一下微调，按住连续变化（从 0 到满约 2.5 秒）。只在 ENVG-B 和 F-PANO 上有效。", v => _gainUp = v);
        Key(7, "夜视增益 -", KeyCode.DownArrow, KeyCode.None, "调低夜视管增益：点一下微调，按住连续变化；调到 0 夜视画面全黑，只剩热像。", v => _gainDown = v);
        Key(6, "轮廓对比度 +", KeyCode.UpArrow, KeyCode.LeftAlt, "调高轮廓对比度（更多线）。", v => _contrastUp = v);
        Key(5, "轮廓对比度 -", KeyCode.DownArrow, KeyCode.LeftAlt, "调低轮廓对比度（温差小的线先消失）。", v => _contrastDown = v);
        foreach (ThermalDevice device in All)
            device.BindOwn(file);
    }

    private void BindOwn(ConfigFile file)
    {
        string[] names = Array.ConvertAll(Modes, m => m.Name);
        Show = Setting(file, Section, 9, "显示内容", names[First], About, new AcceptableValueList<string>(names), Lang.ChoiceDrawer(names));
        void Turned()
        {
            Mode = Array.Find(Modes, m => m.Name == Show!.Value) ?? Modes[First];
            ModeChangedAt = Time.unscaledTime;
            if (Worn == this)
                ThermalView.ModeChanged();
        }
        Show.SettingChanged += (_, _) => Turned();
        Turned();
        ModeChangedAt = -10f;
        var share = new AcceptableValueRange<float>(0f, 1f);
        ContrastSet = Setting(file, Section, 8, "轮廓对比度", 1f, "轮廓模式里，一条边两侧至少差多少度才画线：1 是所有的线；越低，温差小的线（草、地面、墙）越先消失，最低 0 时两侧要差 8°C 以上，大多只剩人。", share);
        if (HasGain)
            GainSet = Setting(file, Section, 7, "夜视管增益", 1f, "夜视管增益，0 到 1（游戏里按住 ↑ ↓ 调）。0 是关掉夜视画面，只看热像。只在 K-3PS-C 或 K-3PS-C's NVGs for Vanilla 的目镜里有效。", share);
        BrightnessSet = Setting(file, Section, 6, "轮廓亮度", 1f, "轮廓线有多亮。", new AcceptableValueRange<float>(0f, 4f));
        AmountSet = Setting(file, Section, 5, "轮廓多少", 1f, "画多少线：越大，越弱的边缘也画出来（更多细纹）；越小，只剩明显的轮廓。", share);
        GrassSet = Setting(file, Section, 4, "草的轮廓强度", 2f, "轮廓模式里，草比地面冷多少（°C）：草丛和草地边缘（路边、空地）的线由此而来。越大线越多越亮；0 是没有草的线。", new AcceptableValueRange<float>(0f, 5f));
        if (this == EnvgB)
            WritingSet = Setting(file, Section, 3, "目镜显示信息", true, "目镜热像框里的设备信息（青色发光）：坐标、测距、方位刻度、时间（Zulu）、电池、显示模式。只在 K-3PS-C 或 K-3PS-C's NVGs for Vanilla 的目镜里出现。");
    }

    private static ConfigEntry<T> Setting<T>(ConfigFile file, string section, int order, string key, T value, string about, AcceptableValueBase? within = null, Action<ConfigEntryBase>? drawer = null) =>
        file.Bind(section, key, value, new ConfigDescription(about, within, new ConfigurationManagerAttributes
        {
            Order = order, DispName = Lang.T(key), Category = Lang.T(section), Description = Lang.T(about), CustomDrawer = drawer,
        }));

    // ---- which is worn: read once a frame ----
    internal static ThermalDevice? Worn { get; private set; }     // on the head, up or down
    internal static bool Down { get; private set; }               // before the eyes and on
    internal static bool Unpowered { get; private set; }          // the F-PANO's rails without a battery: tubes dark, no thermal
    internal static Item? GoggleItem { get; private set; }           // the goggle's own item
    internal static Player? Wearer { get; private set; }
    private static IntPtr _itemWas;
    private static ThermalDevice? _itemIs;
    private static int _readAt = -1;

    private static void Read()
    {
        int frame = Time.frameCount;
        if (_readAt == frame)
            return;
        _readAt = frame;
        Down = false;
        Player? player = Singleton<GameWorld>.Instance?.MainPlayer;
        NightVisionComponent? night = player != null ? player.NightVisionObserver?.Component : null;
        Item? item = night?.Item;
        if (item == null)
        {
            if (Worn != null)
                Set(null, null, null);
            _itemWas = IntPtr.Zero;
            return;
        }
        // (the goggle's slots are gone over again a few times a second only: an ECOTI put on or taken off)
        if (item.Pointer != _itemWas || frame % 15 == 0)
        {
            _itemWas = item.Pointer;
            _itemIs = Of(item);
            Unpowered = _itemIs == FPano && Railink.Unpowered(item);
        }
        if (_itemIs != Worn || !Il2.Same(GoggleItem, item))
            Set(_itemIs, item, player);
        Down = Worn != null && (night!.Togglable == null || night.Togglable.On);
    }

    private static void Set(ThermalDevice? device, Item? item, Player? player)
    {
        Worn = device;
        GoggleItem = device != null ? item : null;
        Wearer = device != null ? player : null;
        if (device == null)
            return;
        Plugin.Log?.LogInfo($"{device.Long} on the head ({Il2.Kind(item)}): the thermal picture follows the goggle's toggle.");
        ThermalView.Use(device);
    }

    private static ThermalDevice? Of(Item item)
    {
        string id = Il2.Kind(item);
        foreach (ThermalDevice device in All)
            if (Array.IndexOf(device.Ids, id) >= 0)
                return device;
        return EcotiSlots.On(item) ? Ecoti : null;
    }

    // ---- each frame ----
    private const float FullTravel = 2.5f;    // seconds from one end to the other with a key held
    private const float BarShown = 2.5f;

    internal static void Update()
    {
        Read();
        ThermalDevice? device = Worn;
        if (device != null)
            device.Keys();
        if (device != null && Down)
            EyepieceLink.SetGain(device, Unpowered ? 0f : device.Gain);
        if (device == Ecoti)
            EyepieceLink.Fit(EcotiSlots.Fitted(GoggleItem, Wearer));
        else
            EyepieceLink.Fit(null);
        Warmup.Watch(device != null && Down, device?.Long ?? "the device");
    }

    private void Keys()
    {
        // (not while a menu, the inventory or the map has the cursor)
        if (!Down || Cursor.visible)
            return;
        // (while a clip-on sight is aimed through, the arrows are its own: up and down for a tube, left and right for the thermal)
        int step = ClipOns.TakesModeArrows ? 0 : KeyCheck.Down(_next) ? 1 : KeyCheck.Down(_previous) ? -1 : 0;
        if (step != 0 && Show != null)
            Show.Value = Modes[(Array.IndexOf(Modes, Mode) + step + Modes.Length) % Modes.Length].Name;
        if (Knob(_contrastUp, _contrastDown, 0.05f, Contrast, ContrastSet, ref _contrastLive))
            ContrastShownUntil = Time.unscaledTime + BarShown;
        if (HasGain && !ClipOns.TakesArrows && Knob(_gainUp, _gainDown, 0.03f, Gain, GainSet, ref _gainLive))
            GainShownUntil = Time.unscaledTime + BarShown;
    }

    // a tap nudges it, held it runs; saved when it is let go
    private static bool Knob(KeyboardShortcut more, KeyboardShortcut less, float nudge, float now, ConfigEntry<float>? saved, ref float live)
    {
        float turn = (KeyCheck.Down(more) ? nudge : 0f) - (KeyCheck.Down(less) ? nudge : 0f);
        bool up = KeyCheck.Held(more), down = KeyCheck.Held(less);
        if (up || down)
        {
            live = Mathf.Clamp01(now + turn + ((up ? 1f : 0f) - (down ? 1f : 0f)) * Time.unscaledDeltaTime / FullTravel);
            return true;
        }
        if (live >= 0f && saved != null)
        {
            saved.Value = live;
            live = -1f;
        }
        return false;
    }
}
