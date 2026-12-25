using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Modding.Custom;
using SPTarkov.Server.Core.Utils;

namespace UstAchae.Ecoti;

public record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.ustachae.ecoti";
    public string Name { get; init; } = "Justachae's ECOTI";
    public string Author { get; init; } = "UstAchae";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new("0.1.100");  // one version for the whole K-ECOTI mod (client and server); bump on every change
    public SemanticVersioning.Range SptVersion { get; init; } = new("~5.0.0");
    public bool HasPrepatcher { get; init; }
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public string? Url { get; init; }
    public string License { get; init; } = "All rights reserved";
}

// The AN/PAS-29B ECOTI (db/items.json): a plain attachment (the SCRA's template, its own bundle and size) sold by
// Peacekeeper, and a new slot on each host that clamps it onto an objective: the PVS-14 (mod_ecoti), the GPNVG-18 (mod_ecoti_000 / _001 on its inner right / left tube) and, when
// WTT-ContentBackport is installed, its PVS-31A (mod_ecoti_000 on device_01, mod_ecoti_001 on device_02). Never a
// dependency: a host that is not there is skipped. One ECOTI per goggle (user: "左右任选一边"): it conflicts with
// itself. The hosts' prefabs have no node for the new slots; the client adds them (the game skips a slot with no node).
// Runs after the database and other content mods, so the PVS-31A is there when WTT is.
[Injectable(InjectionType.Transient, TypePriority = OnLoadOrder.Preload + 50000)]
public class EcotiMod(
    ISptLogger<EcotiMod> logger, ModHelper modHelper, CustomItemService customItemService,
    TemplateTable templateTable, TradersTable tradersTable, LocaleTable localeTable
) : IOnLoad
{
    const string SlotProto = "55d30c4c4bdc2db4468b457e";

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        string modPath = modHelper.GetAbsolutePathToModFolder(Assembly.GetExecutingAssembly());
        var options = JsonUtil.JsonSerializerOptionsNoIndent ?? new JsonSerializerOptions();
        var db = JsonNode.Parse(File.ReadAllText(System.IO.Path.Combine(modPath, "db", "items.json")))!.AsObject();
        if (!templateTable.Items.TryGetValue(new MongoId(db["clone"]!.GetValue<string>()), out var source))
        {
            logger.Error("ECOTI not loaded: the template it is cloned from is missing");
            return Task.CompletedTask;
        }
        var e = db["item"]!.AsObject();
        string id = e["id"]!.GetValue<string>(), bundle = e["bundle"]!.GetValue<string>();
        if (!File.Exists(System.IO.Path.Combine(modPath, "bundles", bundle)))
        {
            logger.Error($"ECOTI not loaded: bundles/{bundle} is missing from {modPath}. Reinstall the mod.");
            return Task.CompletedTask;
        }
        // The slot's name in the item screens (slot names are global locale keys in upper case).
        var slotLocales = db["slotLocales"]!.AsObject();
        foreach (var (lang, table) in localeTable.Global)
        {
            string label = (slotLocales[lang] ?? slotLocales["en"])!.GetValue<string>();
            table.AddTransformer(d =>
            {
                if (d is not null) foreach (var key in new[] { "MOD_ECOTI", "MOD_ECOTI_000", "MOD_ECOTI_001" }) d[key] = label;
                return d;
            });
        }

        var node = JsonNode.Parse(JsonSerializer.Serialize(source, options))!.AsObject();
        node["_id"] = id;
        node["_name"] = e["name"]!.GetValue<string>();
        var props = node["_props"]!.AsObject();
        props["Prefab"] = new JsonObject { ["path"] = bundle, ["rcid"] = "" };
        props["Weight"] = db["weight"]!.GetValue<double>();
        props["Width"] = 1; props["Height"] = 1;
        props["Ergonomics"] = -2;
        props["Slots"] = new JsonArray();
        props["ConflictingItems"] = new JsonArray(id);   // one per goggle
        if (Create(node, e, options, db["handbookParentId"]!.GetValue<string>(), db["price"]!.GetValue<double>()) is not MongoId ecoti)
            return Task.CompletedTask;
        AddListing(ecoti, new MongoId(e["assortId"]!.GetValue<string>()), db["listing"]!.AsObject());

        int slots = 0;
        var hosts = new List<string>();
        foreach (var h in db["hosts"]!.AsArray())
        {
            var host = h!.AsObject();
            if (!templateTable.Items.TryGetValue(new MongoId(host["id"]!.GetValue<string>()), out var item) || item.Properties is null)
                continue;
            var list = (item.Properties.Slots ?? []).ToList();
            foreach (var s in host["slots"]!.AsArray())
            {
                string name = s![0]!.GetValue<string>(), slotId = s[1]!.GetValue<string>();
                if (list.Any(x => x.Name == name)) continue;
                list.Add(JsonSerializer.Deserialize<Slot>(new JsonObject
                {
                    ["_id"] = slotId, ["_name"] = name, ["_parent"] = item.Id.ToString(),
                    ["_props"] = new JsonObject { ["filters"] = new JsonArray(new JsonObject { ["Shift"] = 0, ["Filter"] = new JsonArray(id) }) },
                    ["_required"] = false, ["_mergeSlotWithChildren"] = false, ["_proto"] = SlotProto
                }, options)!);
                slots++;
            }
            item.Properties.Slots = list;
            hosts.Add(host["name"]!.GetValue<string>());
        }
        logger.Success($"ECOTI loaded: {slots} slots on {string.Join(", ", hosts)}");
        return Task.CompletedTask;
    }

    MongoId? Create(JsonObject node, JsonObject e, JsonSerializerOptions options, string handbookParent, double price)
    {
        var template = JsonSerializer.Deserialize<TemplateItem>(node, options)
            ?? throw new InvalidOperationException($"{e["name"]}: template did not deserialize");
        var locales = new Dictionary<string, LocaleDetails>();
        foreach (var pair in e["locales"]!.AsObject())
            locales[pair.Key] = new LocaleDetails
            {
                Name = pair.Value!["name"]!.GetValue<string>(),
                ShortName = pair.Value!["shortName"]!.GetValue<string>(),
                Description = pair.Value!["description"]!.GetValue<string>()
            };
        var result = customItemService.CreateItem(new NewItemDetails
        {
            NewItem = template, AddToHandbook = true, HandbookParentId = handbookParent,
            HandbookPriceRoubles = price, FleaPriceRoubles = price, AddToFleaPriceDb = true, Locales = locales
        }, Assembly.GetExecutingAssembly());
        if (result.Success) return template.Id;
        logger.Error($"ECOTI {e["name"]} was not created: " + string.Join("; ", result.Errors ?? []));
        return null;
    }

    void AddListing(MongoId item, MongoId assortId, JsonObject listing)
    {
        if (!tradersTable.TryGetValue(new MongoId(listing["traderId"]!.GetValue<string>()), out var trader) || trader.Assort is null)
        {
            logger.Warning("ECOTI trader missing; item is only on the flea market");
            return;
        }
        if (trader.Assort.Items.Any(i => i.Id == assortId)) return;
        trader.Assort.Items.Add(new Item
        {
            Id = assortId, Template = item, ParentId = "hideout", SlotId = "hideout",
            Upd = new Upd { UnlimitedCount = true, StackObjectsCount = 999999, BuyRestrictionMax = listing["limit"]?.GetValue<int>() ?? 1, BuyRestrictionCurrent = 0 }
        });
        trader.Assort.BarterScheme[assortId] =
        [
            [new BarterScheme { Type = "ItemRequirement", Count = listing["price"]!.GetValue<double>(), Template = new MongoId(listing["currency"]!.GetValue<string>()) }]
        ];
        trader.Assort.LoyalLevelItems[assortId] = listing["loyalty"]!.GetValue<int>();
    }
}
