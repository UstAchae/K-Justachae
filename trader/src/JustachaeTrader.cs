using System.Reflection;
using System.Security.Cryptography;
using SPTarkov.Server.Core.Routers;
using System.Text.Json;
using System.Text.Json.Nodes;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;
using Path = System.IO.Path;

namespace UstAchae.Justachae;

public record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.ustachae.justachae";
    public string Name { get; init; } = "Justachae (trader)";
    public string Author { get; init; } = "UstAchae";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new("0.3.1");  // bump on every change
    public SemanticVersioning.Range SptVersion { get; init; } = new("~4.1.6");
    public bool HasPrepatcher { get; init; }
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public string? Url { get; init; } = "https://github.com/UstAchae/K-Justachae";
    public string License { get; init; } = "MIT";
}

// The trader Justachae. Sells only the presets in db/goods.json (exported from the THICC case by
// scripts/export_case.py), each as one assembled offer: roubles, the sum of its parts' handbook prices,
// loyalty 1, unlimited stock. An offer with a part whose mod is not installed is skipped, never sold half-built.
// Runs after the item mods (Preload + 50000) and the trader registration, before the trader/flea callbacks.
[Injectable(InjectionType.Transient, TypePriority = OnLoadOrder.TraderRegistration + 99980)]
public class JustachaeTrader(
    ISptLogger<JustachaeTrader> logger, ModHelper modHelper, TemplateTable templates, TradersTable traders,
    LocaleTable locales, TraderConfig traderConfig, RagfairConfig ragfairConfig, ImageRouter imageRouter
) : IOnLoad
{
    const string Roubles = "5449016a4bdc2d6f028b456f";

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        string modPath = modHelper.GetAbsolutePathToModFolder(Assembly.GetExecutingAssembly());
        var options = JsonUtil.JsonSerializerOptionsNoIndent ?? new JsonSerializerOptions();
        var baseJson = JsonNode.Parse(File.ReadAllText(Path.Combine(modPath, "db", "trader-base.json")))!.AsObject();
        var goods = JsonNode.Parse(File.ReadAllText(Path.Combine(modPath, "db", "goods.json")))!["offers"]!.AsArray();

        var prices = new Dictionary<MongoId, double>();
        foreach (var h in templates.Handbook.Items) prices[h.Id] = h.Price ?? 0;

        var assort = new TraderAssort { NextResupply = 0, Items = [], BarterScheme = [], LoyalLevelItems = [] };
        var skipped = new List<string>();
        foreach (var offer in goods)
        {
            var tree = offer!["items"]!.AsArray();
            var missing = tree.Select(x => x!["_tpl"]!.GetValue<string>()).Where(t => !templates.Items.ContainsKey(new MongoId(t))).Distinct().ToList();
            string root = tree[0]!["_tpl"]!.GetValue<string>();
            if (missing.Count > 0)
            {
                skipped.Add($"{root} (missing {string.Join(", ", missing)})");
                continue;
            }
            double price = 0;
            var rootId = new MongoId(tree[0]!["_id"]!.GetValue<string>());
            foreach (var node in tree)
            {
                var item = JsonSerializer.Deserialize<Item>(node, options)!;
                price += prices.TryGetValue(item.Template, out var p) ? p : 0;
                if (item.Id == rootId)
                {
                    item.ParentId = "hideout";
                    item.SlotId = "hideout";
                    item.Upd ??= new Upd();
                    item.Upd.UnlimitedCount = true;
                    item.Upd.StackObjectsCount = 999999;
                }
                assort.Items.Add(item);
            }
            assort.BarterScheme[rootId] = [[new BarterScheme { Count = Math.Max(1, Math.Round(price)), Template = new MongoId(Roubles) }]];
            assort.LoyalLevelItems[rootId] = 1;
        }

        // The portrait, under a name that carries its hash so the game's image cache picks up a new one.
        string avatarFile = Path.Combine(modPath, "res", "avatar.jpg");
        string avatarKey = "justachae_" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(avatarFile))).ToLowerInvariant()[..8];
        baseJson["avatar"] = $"/files/trader/avatar/{avatarKey}.jpg";
        imageRouter.AddRoute($"/files/trader/avatar/{avatarKey}", avatarFile);

        var traderBase = JsonSerializer.Deserialize<TraderBase>(baseJson, options)!;
        var trader = new Trader
        {
            Base = traderBase, Assort = assort, Dialogue = [],
            QuestAssort = new Dictionary<string, Dictionary<MongoId, MongoId>> { ["started"] = [], ["success"] = [], ["fail"] = [] }
        };
        if (!traders.TryAdd(traderBase.Id, trader))
        {
            logger.Error($"Justachae not loaded: trader id {traderBase.Id} is already taken");
            return Task.CompletedTask;
        }
        traderConfig.UpdateTime.Add(new UpdateTime { TraderId = traderBase.Id, Seconds = new MinMax<int>(3600, 3600) });
        ragfairConfig.Traders[traderBase.Id] = false;   // his goods are not put on the flea market

        string id = traderBase.Id.ToString();
        foreach (var (lang, table) in locales.Global)
        {
            bool chinese = lang is "ch" or "zh" or "zh-cn";
            table.AddTransformer(d =>
            {
                d ??= [];
                foreach (var field in new[] { "FullName", "FirstName", "Nickname" }) d[$"{id} {field}"] = "Justachae";
                d[$"{id} Location"] = chinese ? "塔科夫" : "Tarkov";
                d[$"{id} Description"] = chinese ? "只卖自己装好的东西。" : "Sells only what he has put together himself.";
                return d;
            });
        }

        int sold = assort.LoyalLevelItems.Count;
        logger.Success($"Justachae loaded: {sold} of {goods.Count} presets on sale");
        foreach (var s in skipped) logger.Warning($"Justachae: skipped {s}");
        return Task.CompletedTask;
    }
}
