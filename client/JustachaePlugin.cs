using BepInEx;

namespace UstAchae.Justachae;

// The one entry in the F12 window for everything the trader sells: with this here, the item mods (ENVG-B, F-PANO, ECOTI,
// the clip-on sights) bind their settings into its config (their JustachaeSettings.cs). It does nothing else; without it
// each of them keeps its own entry. Version: the trader's.
[BepInPlugin(Guid, "Justachae", Version)]
public sealed class JustachaePlugin : BaseUnityPlugin
{
    public const string Guid = "com.ustachae.justachae.client";
    public const string Version = "0.4.12";
}
