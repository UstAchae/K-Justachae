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

    private static readonly Dictionary<string, string> En = new()
    {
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
