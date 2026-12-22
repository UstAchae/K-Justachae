#nullable enable
using System;
using System.IO;
using System.Reflection;
using BepInEx;

namespace UstAchae.Justachae;

// Justachae's client: the one plugin BepInEx sees for everything the trader sells (the user's, 2026-12-22: "Justachae 是一个
// 模组，只应该看到 Justachae"). The parts (ENVG-B, F-PANO, ECOTI, the clip-on sights) are libraries beside it, started here
// as components of this plugin; their settings are bound into this plugin's config, one entry in the F12 window
// (their JustachaeSettings.cs), and they log as Justachae. Version: the trader's.
[BepInPlugin(Guid, "Justachae", Version)]
[BepInDependency("justachae.thirdpersoncamera", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class JustachaePlugin : BaseUnityPlugin
{
    public const string Guid = "com.ustachae.justachae.client";
    public const string Version = "1.0.0";

    // Each part: its file, its component, what it is called in the log.
    private static readonly string[][] Parts =
    {
        new[] { "JustachaeENVGB.dll", "EnvgFusion.EnvgFusionPlugin", "ENVG-B" },
        new[] { "JustachaeFPANO.dll", "EnvgFusion.EnvgFusionPlugin", "F-PANO" },
        new[] { "JustachaeECOTI.dll", "EcotiFusion.EnvgFusionPlugin", "ECOTI" },
        new[] { "UstAchae.ClipOnSight.Client.dll", "UstAchae.PVS22.PVS22Plugin", "clip-on sights" },
    };

    // In Start, not Awake: by then BepInEx has this plugin's instance on record, which the parts bind their settings
    // through.
    private void Start()
    {
        string here = Path.GetDirectoryName(Info.Location) ?? Paths.PluginPath;
        int started = 0;
        foreach (string[] part in Parts)
        {
            try
            {
                string? file = Find(here, part[0]);
                if (file == null)
                {
                    Logger.LogWarning(part[2] + ": " + part[0] + " not found");
                    continue;
                }
                Type? type = Assembly.LoadFrom(file).GetType(part[1]);
                if (type == null)
                {
                    Logger.LogWarning(part[2] + ": " + part[1] + " not in " + part[0]);
                    continue;
                }
                gameObject.AddComponent(type);
                started++;
            }
            catch (Exception e)
            {
                Logger.LogError(part[2] + " did not start: " + e);
            }
        }
        Logger.LogInfo(started + " of " + Parts.Length + " parts started");
    }

    // Beside this plugin (as released); else anywhere among the plugins (each in a folder of its own while being worked
    // on). Looked for once, at start.
    private static string? Find(string here, string name)
    {
        string beside = Path.Combine(here, name);
        if (File.Exists(beside))
            return beside;
        string[] found = Directory.GetFiles(Paths.PluginPath, name, SearchOption.AllDirectories);
        return found.Length > 0 ? found[0] : null;
    }
}
