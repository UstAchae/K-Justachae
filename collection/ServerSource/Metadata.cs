using SPTarkov.Server.Core.Models.Spt.Mod;

namespace UstAchaeCollection;

// The only mod metadata in the Justachae Collection folder. Each pack's DLL is the unchanged build from
// its own repository with its metadata removed and its db/res paths pointed at packs/<pack>/
// (see .codex-work/justachae-collection/build_collection.py).
public record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.ustachae.justachae.client";   // the same as the client plugin's: SPT Forge checks that the two agree
    public string Name { get; init; } = "Justachae";
    public string Author { get; init; } = "UstAchae";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new("2.0.0-dev.27");
    public SemanticVersioning.Range SptVersion { get; init; } = new("~5.0.0");
    public bool HasPrepatcher { get; init; }
    // If any pack is also installed as its own mod, SPT skips this collection instead of loading items twice.
    public List<string>? Incompatibilities { get; init; } =
    [
        "com.ustachae.cliponsight", "com.ustachae.cliponsight.pvs22", "com.ustachae.ecoti",
        "com.ustachae.envgb", "com.ustachae.fpano", "com.ustachae.justachae"
    ];
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public string? Url { get; init; }
    public string License { get; init; } = "All rights reserved (Justachae trader: MIT)";
}
