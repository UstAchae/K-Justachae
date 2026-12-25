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
    public SemanticVersioning.Version Version { get; init; } = new("0.4.12");  // bump on every change, with client/JustachaePlugin.cs
    public SemanticVersioning.Range SptVersion { get; init; } = new("~5.0.0");
    public bool HasPrepatcher { get; init; }
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public string? Url { get; init; } = "https://github.com/UstAchae/K-Justachae";
    public string License { get; init; } = "MIT";
}

// The trader Justachae. Sells only the presets in db/goods.json (exported from the THICC case by
// scripts/export_case.py), each as one assembled offer, plus each of the item mods' items (db/prices.json) on its own.
// He is the only seller of those items: their listings elsewhere are removed and they are kept off the flea market.
// Price: db/prices.json for those items, the handbook for the rest; black ones for roubles, FDE ones and ECOTI by
// barter: the item's own list (the user's, deliberately not value-matched) or everyday goods worth barterShare of it. Loyalty 1, unlimited stock. An offer with a part whose mod is not
// installed is skipped, never sold half-built.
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

        var priceTable = JsonNode.Parse(File.ReadAllText(Path.Combine(modPath, "db", "prices.json")))!.AsObject();

        var prices = new Dictionary<MongoId, double>();
        foreach (var h in templates.Handbook.Items) prices[h.Id] = h.Price ?? 0;
        // His own items (db/prices.json): his price, whether it is bartered, its fixed barter list if it has one, and
        // whether it is also sold on its own; only those whose mod is installed.
        var own = new Dictionary<MongoId, Own>();
        foreach (var e in priceTable["items"]!.AsArray())
        {
            var tplId = new MongoId(e!["id"]!.GetValue<string>());
            if (!templates.Items.ContainsKey(tplId)) continue;
            List<(MongoId, int)>? recipe = e["recipe"]?.AsArray()
                .Select(r => (new MongoId(r![0]!.GetValue<string>()), r[1]!.GetValue<int>())).ToList();
            own[tplId] = new Own(e["price"]!.GetValue<double>(), e["barter"]?.GetValue<bool>() ?? false, recipe, e["single"]?.GetValue<bool>() ?? true, e["flea"]?.GetValue<bool>() ?? false);
        }
        double share = priceTable["barterShare"]!.GetValue<double>();
        var barterGoods = priceTable["barterGoods"]!.AsArray().Select(x => new MongoId(x!.GetValue<string>()))
            .Where(g => prices.GetValueOrDefault(g) > 0).OrderByDescending(g => prices[g]).ToList();

        // Presets with a barter list of their own (by the root item's id in goods.json): exactly that, whatever the colour.
        var presetRecipes = new Dictionary<MongoId, List<(MongoId, int)>?>();   // null: for roubles
        if (priceTable["presetRecipes"] is JsonObject pr)
            foreach (var (rid, v) in pr)
                presetRecipes[new MongoId(rid)] = v!["roubles"]?.GetValue<bool>() == true ? null
                    : v["recipe"]!.AsArray().Select(r => (new MongoId(r![0]!.GetValue<string>()), r[1]!.GetValue<int>())).ToList();

        var assort = new TraderAssort { NextResupply = 0, Items = [], BarterScheme = [], LoyalLevelItems = [] };
        var skipped = new List<string>();
        var presetRoots = new HashSet<MongoId>();
        int bartered = 0;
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
            // Slots other mods add (the dual dovetail's left eye is K-3PS-C's): without that mod the part has no place.
            string? lostSlot = LostSlot(tree);
            if (lostSlot is not null)
            {
                skipped.Add($"{root} (no {lostSlot}: the mod that adds it is not installed)");
                continue;
            }
            double price = 0, rest = 0;   // rest: the parts with no barter list of their own
            bool barter = false;
            var recipes = new List<(MongoId, int)>();
            var rootId = new MongoId(tree[0]!["_id"]!.GetValue<string>());
            foreach (var node in tree)
            {
                var item = JsonSerializer.Deserialize<Item>(node, options)!;
                if (own.TryGetValue(item.Template, out var o))
                {
                    price += o.Price;
                    barter |= o.Barter;
                    if (o.Recipe is { } r) recipes.AddRange(r);
                    else rest += o.Price;
                }
                else
                {
                    price += prices.GetValueOrDefault(item.Template);
                    rest += prices.GetValueOrDefault(item.Template);
                }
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
            presetRoots.Add(new MongoId(root));
            if (presetRecipes.TryGetValue(rootId, out var own_))
            {
                if (own_ is null) barter = false;
                else { barter = true; recipes = own_; rest = 0; }
            }
            if (barter) bartered++;
            assort.BarterScheme[rootId] = barter ? Barter(recipes, rest * share, barterGoods, prices) : Roubles_(price);
            assort.LoyalLevelItems[rootId] = 1;
        }
        // Each of his items that is not already the base of a preset is also sold on its own (unless marked not to be).
        int singles = 0;
        foreach (var (tpl, o) in own)
        {
            if (presetRoots.Contains(tpl) || !o.Single) continue;
            var offerId = new MongoId(Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("justachae:single:" + tpl))).ToLowerInvariant()[..24]);
            assort.Items.Add(new Item
            {
                Id = offerId, Template = tpl, ParentId = "hideout", SlotId = "hideout",
                Upd = new Upd { UnlimitedCount = true, StackObjectsCount = 999999 }
            });
            assort.BarterScheme[offerId] = !o.Barter ? Roubles_(o.Price)
                : o.Recipe is { } r ? Barter(r, 0, barterGoods, prices) : Barter([], o.Price * share, barterGoods, prices);
            assort.LoyalLevelItems[offerId] = 1;
            singles++;
            if (o.Barter) bartered++;
        }

        // Only he sells them: their listings at every other trader go, and they stay off the flea market.
        int removed = 0;
        foreach (var (tid, other) in traders)
        {
            if (other.Assort?.Items is null) continue;
            var drop = other.Assort.Items.Where(i => i.ParentId == "hideout" && own.ContainsKey(i.Template)).Select(i => i.Id).ToHashSet();
            if (drop.Count == 0) continue;
            var dropText = drop.Select(d => d.ToString()).ToHashSet();
            bool grew = true;
            while (grew)
            {
                grew = false;
                foreach (var i in other.Assort.Items)
                    if (i.ParentId is { } p && !drop.Contains(i.Id) && dropText.Contains(p)) { drop.Add(i.Id); dropText.Add(i.Id.ToString()); grew = true; }
            }
            removed += other.Assort.Items.Count(i => i.ParentId == "hideout" && drop.Contains(i.Id));
            other.Assort.Items.RemoveAll(i => drop.Contains(i.Id));
            foreach (var d in drop) { other.Assort.BarterScheme.Remove(d); other.Assort.LoyalLevelItems.Remove(d); }
        }
        foreach (var (tpl, o) in own)
        {
            if (o.Flea) continue;   // these the players may still trade on the flea market
            ragfairConfig.Dynamic.Blacklist.Custom.Add(tpl);
            if (templates.Items[tpl].Properties is { } props) props.CanSellOnRagfair = false;
        }
        logger.Info($"Justachae: {singles} single items, {bartered} offers by barter; removed {removed} listings of his items from other traders");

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
        // What he sells and for what, for checking (written each start; not read back).
        var report = assort.Items.Where(i => i.ParentId == "hideout").Select(i =>
        {
            var pay = assort.BarterScheme[i.Id][0];
            double worth = pay.Sum(b => (b.Count ?? 0) * (b.Template == new MongoId(Roubles) ? 1 : prices.GetValueOrDefault(b.Template)));
            return $"{i.Template} parts={assort.Items.Count(x => x.ParentId == i.Id.ToString()) + 1} worth={worth:0} pay={string.Join(" + ", pay.Select(b => $"{b.Count}x{b.Template}"))}";
        });
        File.WriteAllLines(Path.Combine(modPath, "last-offers.txt"), report);
        logger.Success($"Justachae loaded: {sold} offers ({sold - singles} of {goods.Count} presets)");
        foreach (var s in skipped) logger.Warning($"Justachae: skipped {s}");
        return Task.CompletedTask;
    }

    // The first slot an offer's part goes in that its host does not have, or null.
    string? LostSlot(JsonArray tree)
    {
        var tplOf = tree.ToDictionary(x => x!["_id"]!.GetValue<string>(), x => new MongoId(x!["_tpl"]!.GetValue<string>()));
        foreach (var part in tree)
        {
            if (part!["parentId"]?.GetValue<string>() is not { } parent || !tplOf.TryGetValue(parent, out var host)) continue;
            string slot = part["slotId"]!.GetValue<string>();
            var props = templates.Items[host].Properties;
            if (props?.Slots?.Any(s => s.Name == slot) != true && props?.Chambers?.Any(s => s.Name == slot) != true
                && props?.Cartridges?.Any(s => s.Name == slot) != true)
                return $"{templates.Items[host].Name}/{slot}";
        }
        return null;
    }

    record Own(double Price, bool Barter, List<(MongoId, int)>? Recipe, bool Single, bool Flea);

    static List<List<BarterScheme>> Roubles_(double price) =>
        [[new BarterScheme { Type = "ItemRequirement", Count = Math.Max(1, Math.Round(price)), Template = new MongoId(Roubles) }]];

    // Type: every price of the 5.0.0 traders says what it asks for; left out it would be sent as null.
    // The fixed barter lists, plus goods worth up to fillValue for the rest (Fill); the same goods merged into one count.
    static List<List<BarterScheme>> Barter(List<(MongoId, int)> fixedGoods, double fillValue, List<MongoId> goods, Dictionary<MongoId, double> prices)
    {
        var all = new List<(MongoId, int)>(fixedGoods);
        if (fillValue >= (goods.Count > 0 ? prices[goods[^1]] : double.MaxValue)) all.AddRange(Fill(fillValue, goods, prices));
        if (all.Count == 0 && goods.Count > 0) all.Add((goods[^1], 1));
        return [all.GroupBy(g => g.Item1).Select(g => new BarterScheme { Type = "ItemRequirement", Count = g.Sum(x => x.Item2), Template = g.Key }).ToList()];
    }

    // Goods (at most three kinds, at most 30 of each) worth no more than target: of the picks within 3% under it,
    // the one with the fewest items; failing that, the dearest pick.
    const int MaxEach = 30;
    static List<(MongoId, int)> Fill(double target, List<MongoId> goods, Dictionary<MongoId, double> prices)
    {
        double best = -1;
        int bestItems = int.MaxValue;
        (int, int)[] bestPick = [];
        var v = goods.Select(g => prices[g]).ToArray();
        int k = v.Length;
        // a <= b <= c index the goods (dearest first); counts of the first two are searched, the third fills the rest.
        for (int a = 0; a < k; a++)
        for (int b = a; b < k; b++)
        for (int c = b; c < k; c++)
        {
            int maxA = (int)Math.Min(MaxEach, Math.Floor(target / v[a]));
            for (int na = 1; na <= maxA; na++)
            {
                double ra = target - na * v[a];
                int maxB = b == a ? 0 : (int)Math.Min(MaxEach, Math.Floor(ra / v[b]));
                for (int nb = 0; nb <= maxB; nb++)
                {
                    double rb = ra - nb * v[b];
                    int nc = c == b || c == a ? 0 : (int)Math.Min(MaxEach, Math.Floor(rb / v[c]));
                    double total = target - rb + nc * v[c];
                    int items = na + nb + nc;
                    bool close = total >= target * 0.97, bestClose = best >= target * 0.97;
                    if (close ? !bestClose || items < bestItems || (items == bestItems && total > best) : !bestClose && total > best)
                    {
                        best = total;
                        bestItems = items;
                        bestPick = [(a, na), (b, nb), (c, nc)];
                    }
                }
            }
        }
        return bestPick.Where(p => p.Item2 > 0).Select(p => (goods[p.Item1], p.Item2)).ToList();
    }
}
