using System;
using UnityEngine;
using BepInEx.Configuration;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace UstAchae.Justachae;

// Chinese when the game is set to Chinese, English otherwise (read once at the start from the game's own settings file).
// Settings keep their Chinese names in the config file: only what is shown changes.
internal static class Lang
{
    internal static readonly bool Zh = ReadZh();

    private static bool ReadZh()
    {
        try
        {
            string path = Path.Combine(BepInEx.Paths.GameRootPath, "SPT_Runtime", "user", "sptSettings", "Game.ini");
            if (!File.Exists(path))
                return false;
            Match m = Regex.Match(File.ReadAllText(path), "\"Language\"\\s*:\\s*\"(ch|zh)", RegexOptions.IgnoreCase);
            return m.Success;
        }
        catch
        {
            return false;
        }
    }

    internal static string Colon => Zh ? "：" : ": ";

    internal static string T(string zh) => Zh ? zh : En.TryGetValue(zh, out string? en) ? en : zh;

    // Words to choose from in the F12 window, drawn as buttons, two to a row (it shows a list's values as they are stored,
    // which stay Chinese).
    internal static Action<ConfigEntryBase> ChoiceDrawer(string[] values) => entry =>
    {
        _choice ??= new GUIStyle(GUI.skin.button) { wordWrap = true };
        GUILayout.BeginVertical();
        for (int row = 0; row < values.Length; row += 2)
        {
            GUILayout.BeginHorizontal();
            for (int i = row; i < Math.Min(row + 2, values.Length); i++)
            {
                bool on = Equals(entry.BoxedValue, values[i]);
                if (GUILayout.Toggle(on, T(values[i]), _choice, GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true)) && !on)
                    entry.BoxedValue = values[i];
            }
            GUILayout.EndHorizontal();
        }
        GUILayout.EndVertical();
    };
    private static GUIStyle? _choice;

    private static readonly Dictionary<string, string> En = new()
    {
        ["纯夜视"] = "Night vision only",
        ["轮廓"] = "Outline",
        ["白热融合"] = "White hot fusion",
        ["黑热融合"] = "Black hot fusion",
        ["夹式瞄具"] = "Clip-on sights",
        ["与瞄具的距离"] = "Distance to the sight",
        ["夹式瞄具离它后面的瞄具多远（毫米）。0 是紧贴着；调大就沿导轨往前移，增高架跟着一起移，拖动时马上生效。后面没有瞄具时不起作用；前移太多会超出护木。"] = "How far the clip-on stands ahead of the sight behind it (millimetres). 0 is right up against it; more slides it forward along the rail, risers and all, at once as the slider moves. Without a sight behind it this does nothing; too far and it runs past the handguard.",
        ["像管增益"] = "Tube gain",
        ["夜视夹式瞄具（PVS-27、PVS-30）的增益旋钮拧到头时有多亮；两款再按各自的参数放大。"] = "How bright the night-vision clip-ons (PVS-27, PVS-30) are with their gain knob turned all the way up; each multiplies it by its own figure.",
        ["像管噪点"] = "Tube noise",
        ["夜视夹式瞄具画面的噪点：颗粒、闪点和固定花纹。0 是没有。"] = "The night-vision clip-ons' noise: grain, sparkles and the still pattern. 0 is none.",
        ["增益旋钮 +"] = "Gain knob +",
        ["透过夜视夹式瞄具瞄准时调高增益：点一下微调，按住连续变化。"] = "Turns the gain up while aiming through a night-vision clip-on: tap for a small step, hold to sweep.",
        ["增益旋钮 -"] = "Gain knob -",
        ["透过夜视夹式瞄具瞄准时调低增益。"] = "Turns the gain down while aiming through a night-vision clip-on.",
        ["热像黑热"] = "Thermal in black hot",
        ["UTC XII 的画面：热的东西黑、景物亮（黑热），或反过来（白热）。"] = "The UTC XII's picture: hot things dark on a light scene (black hot), or the other way round (white hot).",
        ["白热 / 黑热"] = "White hot / black hot",
        ["透过 UTC XII 瞄准时在白热和黑热之间切换。"] = "Switches between white hot and black hot while aiming through the UTC XII.",
        ["白热 / 黑热（第二个键）"] = "White hot / black hot (second key)",
        ["同上。"] = "The same.",
        ["ENVG-B 热像"] = "ENVG-B thermal",
        ["ENVG-B 的四种模式（游戏里用 ← → 切换）：纯夜视：只有白磷夜视。轮廓：温差的边缘画成琥珀色的线。白热融合：整幅热像（热的亮）叠在夜视上。黑热融合：整幅热像（冷的亮，热的暗）叠在夜视上。"] = "The ENVG-B's four modes (← → in game): Night vision only: white phosphor alone. Outline: the edges of heat differences drawn as amber lines. White hot fusion: the whole thermal picture (hot is bright) over the night vision. Black hot fusion: the whole thermal picture (cold bright, hot dark) over the night vision.",
        ["F-PANO 热像"] = "F-PANO thermal",
        ["F-PANO 的四种模式（游戏里用 ← → 切换）：纯夜视：只有白磷夜视。轮廓：温差的边缘画成琥珀色的线。白热融合：整幅热像（热的亮）叠在夜视上。黑热融合：整幅热像（冷的亮，热的暗）叠在夜视上。"] = "The F-PANO's four modes (← → in game): Night vision only: white phosphor alone. Outline: the edges of heat differences drawn as amber lines. White hot fusion: the whole thermal picture (hot is bright) over the night vision. Black hot fusion: the whole thermal picture (cold bright, hot dark) over the night vision.",
        ["ECOTI 夹式热像"] = "ECOTI clip-on thermal",
        ["全热像·白热"] = "Full thermal · white hot",
        ["全热像·黑热"] = "Full thermal · black hot",
        ["巡逻·白热"] = "Patrol · white hot",
        ["巡逻·黑热"] = "Patrol · black hot",
        ["轮廓·白热"] = "Outline · white hot",
        ["轮廓·黑热"] = "Outline · black hot",
        ["ECOTI 的六种模式（游戏里用 ← → 切换）：全热像（白热 / 黑热）：圆里整幅热像，盖住夜视。巡逻（白热 / 黑热）：夜视画面不变，只有比空气热的东西显出来，白热加亮，黑热压暗，越热越明显（脸和手最明显，其次裤子、上衣）。轮廓（白热 / 黑热）：温差的边缘画成亮线，白热描热的一侧，黑热描冷的一侧。"] = "The ECOTI's six modes (← → in game): Full thermal (white / black hot): the whole thermal picture in the circle, covering the night vision. Patrol (white / black hot): the night vision unchanged, only things warmer than the air show, brightened in white hot and darkened in black hot, more the hotter (faces and hands most, then trousers and tops). Outline (white / black hot): the edges of heat differences as bright lines, on the hot side in white hot and the cold side in black hot.",
        ["热像设备按键"] = "Thermal device keys",
        ["下一个模式"] = "Next mode",
        ["切到下一个模式。ENVG-B、F-PANO 和 ECOTI 共用这些键，戴着哪一个就调哪一个。"] = "Switches to the next mode. The ENVG-B, the F-PANO and the ECOTI share these keys: they work the one you wear.",
        ["上一个模式"] = "Previous mode",
        ["切到上一个模式。"] = "Switches to the previous mode.",
        ["夜视增益 +"] = "Night vision gain +",
        ["调高夜视管增益：点一下微调，按住连续变化（从 0 到满约 2.5 秒）。只在 ENVG-B 和 F-PANO 上有效。"] = "Turns the tube gain up: tap for a small step, hold to sweep (0 to full in about 2.5 s). ENVG-B and F-PANO only.",
        ["夜视增益 -"] = "Night vision gain -",
        ["调低夜视管增益：点一下微调，按住连续变化；调到 0 夜视画面全黑，只剩热像。"] = "Turns the tube gain down: tap for a small step, hold to sweep; at 0 the night vision is dark and only the thermal picture is left.",
        ["轮廓对比度 +"] = "Outline contrast +",
        ["调高轮廓对比度（更多线）。"] = "Raises the outline contrast (more lines).",
        ["轮廓对比度 -"] = "Outline contrast -",
        ["调低轮廓对比度（温差小的线先消失）。"] = "Lowers the outline contrast (lines of small differences go first).",
        ["显示内容"] = "Mode",
        ["轮廓对比度"] = "Outline contrast",
        ["轮廓模式里，一条边两侧至少差多少度才画线：1 是所有的线；越低，温差小的线（草、地面、墙）越先消失，最低 0 时两侧要差 8°C 以上，大多只剩人。"] = "In outline mode, how big the heat difference across an edge must be for a line: 1 draws all lines; lower makes lines of small differences (grass, ground, walls) go first; at 0 an edge needs more than 8°C, mostly leaving only people.",
        ["夜视管增益"] = "Tube gain",
        ["夜视管增益，0 到 1（游戏里按住 ↑ ↓ 调）。0 是关掉夜视画面，只看热像。只在 K-3PS-C 或 K-3PS-C's NVGs for Vanilla 的目镜里有效。"] = "The tube gain, 0 to 1 (hold ↑ ↓ in game). 0 turns the night vision off, leaving the thermal picture alone. Works only in the eyepieces of K-3PS-C or K-3PS-C's NVGs for Vanilla.",
        ["轮廓亮度"] = "Outline brightness",
        ["轮廓线有多亮。"] = "How bright the outline lines are.",
        ["轮廓多少"] = "Outline amount",
        ["画多少线：越大，越弱的边缘也画出来（更多细纹）；越小，只剩明显的轮廓。"] = "How many lines: larger draws weaker edges too (more fine lines); smaller leaves only clear outlines.",
        ["草的轮廓强度"] = "Grass outline strength",
        ["轮廓模式里，草比地面冷多少（°C）：草丛和草地边缘（路边、空地）的线由此而来。越大线越多越亮；0 是没有草的线。"] = "In outline mode, how much colder grass is than the ground (°C): the lines round grass come from it. Larger gives more and brighter lines; 0 none.",
        ["热成像"] = "Thermal",
        ["DLSS 省性能"] = "DLSS performance model",
        ["游戏画面和热成像一起改用更省显卡的 DLSS 模型，只在游戏开着 DLSS 时有用。帧数更高、移动物体的拖影更少，但移动视角时铁丝网、电线这类细线会软一些，游戏本身的画面也一样。开关时画面会卡一下。"] = "A lighter DLSS model for the game's picture and the thermal one together; only with DLSS on. More frames and less trailing behind what moves, but thin lines (fences, wires) are a little softer as the view moves, in the game's own picture too. The picture stops for a moment when this is switched.",
        ["目镜显示信息"] = "Eyepiece display",
        ["目镜热像框里的设备信息（青色发光）：坐标、测距、方位刻度、时间（Zulu）、电池、显示模式。只在 K-3PS-C 或 K-3PS-C's NVGs for Vanilla 的目镜里出现。"] = "What the device writes in its thermal frame (glowing cyan): position, range, heading, time (Zulu), battery, mode. Shown only in the eyepieces of K-3PS-C or K-3PS-C's NVGs for Vanilla.",
        ["RAILINK 照明"] = "RAILINK lights",
        ["左侧照明切换模式"] = "Left light mode",
        ["切换 RAILINK 左侧（佩戴者的左边）前灯的模式。H 仍然开关全部头灯，Ctrl+H 只切换频闪灯的效果。"] = "Changes the mode of the RAILINK's left front light (the wearer's left). H still turns all head lights on and off; Ctrl+H switches only the strobe's effect.",
        ["右侧照明切换模式"] = "Right light mode",
        ["切换 RAILINK 右侧前灯的模式。"] = "Changes the mode of the RAILINK's right front light.",
        ["开"] = "on",
        ["关"] = "off",
        ["RAILINK 照明："] = "RAILINK lights: ",
        ["红外 弱"] = "IR low",
        ["红外 强"] = "IR high",
        ["白光 弱"] = "white low",
        ["白光 强"] = "white high",
        ["红光"] = "red",
        ["白光"] = "white",
        ["HEL-STAR 频闪："] = "HEL-STAR strobe: ",
        ["可见光 弱"] = "visible low",
        ["可见光 强"] = "visible high",
        ["（关）"] = " (off)",
        ["模式 "] = "mode ",
    };
}
