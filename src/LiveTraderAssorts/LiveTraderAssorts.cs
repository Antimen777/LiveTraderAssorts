using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using LiveTraderAssorts;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Range = SemanticVersioning.Range;
using Version = SemanticVersioning.Version;
using AssortItem = SPTarkov.Server.Core.Models.Eft.Common.Tables.Item;
using TraderAssort = SPTarkov.Server.Core.Models.Eft.Common.Tables.TraderAssort;

namespace LiveTraderAssorts;

/// <summary>
///     Live EFT 1.3 trader assort prices for SPT 4.1.6.
///     Replaces the price (and, where it moved in live, the loyalty level)
///     of cash / GP-coin / Lega-medal offers of the eight stock traders.
///     A small reviewed set of offers is also removed or re-created at the
///     trader who sells the item in live, so cash availability matches live;
///     stock, buy limits, restock timers and item-for-item barters otherwise
///     stay exactly as SPT 4.1.6 ships them. No database files are
///     touched, so the server file-integrity check is unaffected.
/// </summary>
public sealed record LiveTraderAssortsMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.antimen.livetraderassorts";
    public string Name { get; init; } = "EFT 1.3 Live Trader Assorts";
    public string Author { get; init; } = "svm-eft13";
    public List<string>? Contributors { get; init; } = [];
    public Version Version { get; init; } = new("1.0.0");
    public Range SptVersion { get; init; } = new("~4.1.0");
    public bool HasPrepatcher { get; init; } = false;
    public List<string>? Incompatibilities { get; init; } = [];
    public Dictionary<string, Range>? ModDependencies { get; init; } = [];
    public string? Url { get; init; }
    public string License { get; init; } = "MIT";
}

/// <summary>
///     Baseline pass: runs at Preload + 1, before SVM (Preload + 10) and most
///     other price mods, so live prices become the baseline that later mods
///     may deliberately scale further. Downstream systems that snapshot
///     trader assorts — e.g. trader offers generated for the flea market —
///     see the final combined result, because they run much later.
/// </summary>
[Injectable(TypePriority = OnLoadOrder.Preload + 1)]
public sealed class LiveTraderAssortsPreload(ISptLogger<LiveTraderAssortsPreload> logger, ModHelper modHelper, TradersTable tradersTable) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        LiveAssortRunner.Run(tradersTable, modHelper, "preload", text => logger.Info(text), text => logger.Warning(text), text => logger.Success(text));
        return Task.CompletedTask;
    }
}

/// <summary>
///     Optional strict pass: only active when "enforceExactPrices" is enabled
///     in config.json. Re-applies the absolute live prices after the bulk of
///     mods have loaded, overriding any multipliers they applied. Disabled
///     by default so other mods stay free to adjust prices on top of the
///     live baseline set by the early pass.
/// </summary>
[Injectable(TypePriority = OnLoadOrder.PostLoad + 100)]
public sealed class LiveTraderAssortsPostload(ISptLogger<LiveTraderAssortsPostload> logger, ModHelper modHelper, TradersTable tradersTable) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        LiveAssortRunner.Run(tradersTable, modHelper, "postload", text => logger.Info(text), text => logger.Warning(text), text => logger.Success(text));
        return Task.CompletedTask;
    }
}

public static class LiveAssortRunner
{
    public static void Run(
        TradersTable tradersTable,
        ModHelper modHelper,
        string stage,
        Action<string> info,
        Action<string> warning,
        Action<string> success
    )
    {
        try
        {
            var modFolder = modHelper.GetAbsolutePathToModFolder(typeof(LiveAssortRunner).Assembly);
            var config = LiveAssortConfig.Load(modFolder, warning);
            if (!config.Enabled)
            {
                info("[LiveTraderAssorts] Disabled in config.json, skipping.");
                return;
            }

            if (stage == "postload" && !config.EnforceExactPrices)
            {
                info("[LiveTraderAssorts] Postload re-apply is off (enforceExactPrices=false): other mods may adjust prices on top of the live baseline.");
                return;
            }

            var (data, source) = LiveAssortData.Load(modFolder, warning);
            if (data is null)
            {
                warning("[LiveTraderAssorts] No price data found (neither overrides.json next to the DLL nor the embedded copy). Nothing changed.");
                return;
            }

            var result = LiveAssortData.ApplyTo(tradersTable, data, config, info, warning);
            success(
                $"[LiveTraderAssorts] {stage}: applied {result.Applied} live prices, removed {result.Removed} offers, " +
                $"added {result.Added} offers from {source} " +
                $"({result.SkippedMissing} offers not found, {result.SkippedMismatch} skipped on safety checks, " +
                $"{result.SkippedDisabled} disabled in config)."
            );
        }
        catch (Exception ex)
        {
            // Never take the whole server down over trader prices.
            warning($"[LiveTraderAssorts] Failed to apply live assort prices ({stage}): {ex.Message}");
        }
    }
}

public sealed class LiveAssortConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    /// <summary>Trader ids or display names ("Ref", "Prapor", ...) to leave untouched.</summary>
    [JsonPropertyName("disabledTraders")]
    public List<string> DisabledTraders { get; set; } = [];

    /// <summary>
    ///     Strict mode: re-apply absolute live prices at PostLoad, overriding
    ///     multipliers of mods that loaded in between. Default false — the
    ///     mod then only sets the baseline and lets other mods scale it.
    /// </summary>
    [JsonPropertyName("enforceExactPrices")]
    public bool EnforceExactPrices { get; set; } = false;

    [JsonPropertyName("verbosePerTraderLog")]
    public bool VerbosePerTraderLog { get; set; } = true;

    public static LiveAssortConfig Load(string modFolder, Action<string> warning)
    {
        try
        {
            var path = Path.Combine(modFolder, "config.json");
            if (!File.Exists(path))
            {
                return new LiveAssortConfig();
            }

            var config = JsonSerializer.Deserialize<LiveAssortConfig>(File.ReadAllText(path));
            return config ?? new LiveAssortConfig();
        }
        catch (Exception ex)
        {
            warning($"[LiveTraderAssorts] Could not read config.json ({ex.Message}); using defaults.");
            return new LiveAssortConfig();
        }
    }
}

public sealed class OverridesFile
{
    [JsonPropertyName("dataVersion")]
    public string DataVersion { get; set; } = "";

    [JsonPropertyName("sptVersion")]
    public string SptVersion { get; set; } = "";

    [JsonPropertyName("totalOverrides")]
    public int TotalOverrides { get; set; }

    [JsonPropertyName("totalRemovals")]
    public int TotalRemovals { get; set; }

    [JsonPropertyName("totalAdditions")]
    public int TotalAdditions { get; set; }

    [JsonPropertyName("traders")]
    public Dictionary<string, TraderOverrides> Traders { get; set; } = [];
}

public sealed class TraderOverrides
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("offers")]
    public Dictionary<string, OfferOverride> Offers { get; set; } = [];

    /// <summary>Offers to delete from this trader (live sells them elsewhere or not at all).</summary>
    [JsonPropertyName("removals")]
    public List<OfferRemoval> Removals { get; set; } = [];

    /// <summary>Offers to create at this trader (live sells them here, SPT 4.1.6 does not).</summary>
    [JsonPropertyName("additions")]
    public List<OfferAddition> Additions { get; set; } = [];
}

public sealed class OfferRemoval
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    /// <summary>Root item template id — safety check against reused offer ids.</summary>
    [JsonPropertyName("tpl")]
    public string Tpl { get; set; } = "";
}

public sealed class OfferAddition
{
    /// <summary>Root offer id (also the root item's id).</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    /// <summary>Root item template id — safety check against reused offer ids.</summary>
    [JsonPropertyName("tpl")]
    public string Tpl { get; set; } = "";

    [JsonPropertyName("scheme")]
    public List<SchemeComponent> Scheme { get; set; } = [];

    [JsonPropertyName("loyalLevel")]
    public int LoyalLevel { get; set; } = 1;

    /// <summary>Item subtree to create, root first. Stock/limits come from the cloned SPT offer.</summary>
    [JsonPropertyName("items")]
    public List<AssortItemData> Items { get; set; } = [];
}

public sealed class AssortItemData
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("tpl")]
    public string Tpl { get; set; } = "";

    [JsonPropertyName("parentId")]
    public string? ParentId { get; set; }

    [JsonPropertyName("slotId")]
    public string? SlotId { get; set; }

    [JsonPropertyName("upd")]
    public AssortItemUpdData? Upd { get; set; }
}

public sealed class AssortItemUpdData
{
    [JsonPropertyName("unlimitedCount")]
    public bool? UnlimitedCount { get; set; }

    [JsonPropertyName("stackObjectsCount")]
    public double? StackObjectsCount { get; set; }

    [JsonPropertyName("buyRestrictionMax")]
    public int? BuyRestrictionMax { get; set; }

    [JsonPropertyName("buyRestrictionCurrent")]
    public int? BuyRestrictionCurrent { get; set; }
}

public sealed class SchemeComponent
{
    [JsonPropertyName("tpl")]
    public string Tpl { get; set; } = "";

    [JsonPropertyName("count")]
    public double Count { get; set; }
}

public sealed class OfferOverride
{
    /// <summary>Root item template id — safety check against reused offer ids.</summary>
    [JsonPropertyName("tpl")]
    public string Tpl { get; set; } = "";

    /// <summary>
    ///     Full live cost of the offer. Usually a single money component;
    ///     most of Ref's Lega offers also require GP coins
    ///     (e.g. Weapon case = 1 Lega + 220 GP).
    /// </summary>
    [JsonPropertyName("scheme")]
    public List<SchemeComponent>? Scheme { get; set; }

    // Legacy v1.0 data format (single-component offers only)
    [JsonPropertyName("currency")]
    public string? Currency { get; set; }

    [JsonPropertyName("price")]
    public double? Price { get; set; }

    [JsonPropertyName("loyalLevel")]
    public int LoyalLevel { get; set; } = 1;

    public List<SchemeComponent> EffectiveScheme()
    {
        if (Scheme is { Count: > 0 })
        {
            return Scheme;
        }

        if (Currency is not null && Price is not null)
        {
            return [new SchemeComponent { Tpl = Currency, Count = Price.Value }];
        }

        return [];
    }
}

public sealed record ApplyResult(int Applied, int Removed, int Added, int SkippedMissing, int SkippedMismatch, int SkippedDisabled);

public static class LiveAssortData
{
    // RUB, USD, EUR, GP coin, Lega medal — the only templates a priced
    // (non-barter) trader offer may cost.
    private static readonly HashSet<string> MoneyTpls =
    [
        "5449016a4bdc2d6f028b456f",
        "569668774bdc2da2298b4568",
        "5696686a4bdc2da3298b456a",
        "5d235b4d86f7742e017bc88a",
        "6656560053eaaa7a23349c86",
    ];

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>
    ///     An external overrides.json next to the DLL wins over the embedded
    ///     copy, so the price data can be refreshed without recompiling.
    /// </summary>
    public static (OverridesFile? Data, string Source) Load(string modFolder, Action<string> warning)
    {
        try
        {
            var externalPath = Path.Combine(modFolder, "overrides.json");
            if (File.Exists(externalPath))
            {
                var external = JsonSerializer.Deserialize<OverridesFile>(File.ReadAllText(externalPath), JsonOptions);
                if (external is not null)
                {
                    return (external, "overrides.json");
                }

                warning("[LiveTraderAssorts] overrides.json next to the DLL is empty/invalid, falling back to the embedded copy.");
            }
        }
        catch (Exception ex)
        {
            warning($"[LiveTraderAssorts] Could not read external overrides.json ({ex.Message}); falling back to the embedded copy.");
        }

        var assembly = typeof(LiveAssortData).Assembly;
        using var stream = assembly.GetManifestResourceStream("LiveTraderAssorts.overrides.json");
        if (stream is null)
        {
            return (null, "none");
        }

        using var reader = new StreamReader(stream);
        var embedded = JsonSerializer.Deserialize<OverridesFile>(reader.ReadToEnd(), JsonOptions);
        return (embedded, "embedded data");
    }

    public static ApplyResult ApplyTo(
        TradersTable tradersTable,
        OverridesFile data,
        LiveAssortConfig config,
        Action<string> info,
        Action<string> warning
    )
    {
        var disabled = new HashSet<string>(config.DisabledTraders, StringComparer.OrdinalIgnoreCase);
        var applied = 0;
        var removed = 0;
        var added = 0;
        var skippedMissing = 0;
        var skippedMismatch = 0;
        var skippedDisabled = 0;

        foreach (var (traderIdText, traderOverrides) in data.Traders)
        {
            var operationCount = traderOverrides.Offers.Count + traderOverrides.Removals.Count + traderOverrides.Additions.Count;
            if (disabled.Contains(traderIdText) || disabled.Contains(traderOverrides.Name))
            {
                skippedDisabled += operationCount;
                continue;
            }

            if (!MongoId.IsValidMongoId(traderIdText) || !tradersTable.TryGetValue(new MongoId(traderIdText), out var trader) || trader.Assort is null)
            {
                warning($"[LiveTraderAssorts] Trader {traderOverrides.Name} ({traderIdText}) not found, its {operationCount} operations were not applied.");
                skippedMissing += operationCount;
                continue;
            }

            var assort = trader.Assort;
            assort.Items ??= [];
            assort.BarterScheme ??= [];
            assort.LoyalLevelItems ??= [];

            var itemsById = new Dictionary<MongoId, AssortItem>();
            foreach (var item in assort.Items)
            {
                itemsById[item.Id] = item;
            }

            var traderRemoved = 0;
            foreach (var removal in traderOverrides.Removals)
            {
                switch (RemoveOffer(assort, removal, itemsById))
                {
                    case OpStatus.Applied:
                        traderRemoved++;
                        break;
                    case OpStatus.Missing:
                        skippedMissing++;
                        break;
                    default:
                        skippedMismatch++;
                        break;
                }
            }

            var traderAdded = 0;
            foreach (var addition in traderOverrides.Additions)
            {
                switch (AddOffer(assort, addition, itemsById))
                {
                    case OpStatus.Applied:
                        traderAdded++;
                        break;
                    case OpStatus.Missing:
                        skippedMissing++;
                        break;
                    default:
                        skippedMismatch++;
                        break;
                }
            }

            // Structural changes may have replaced the item set; rebuild the
            // lookup before the price pass.
            itemsById = new Dictionary<MongoId, AssortItem>();
            foreach (var item in assort.Items)
            {
                itemsById[item.Id] = item;
            }

            var traderApplied = 0;
            foreach (var (offerIdText, offer) in traderOverrides.Offers)
            {
                if (!MongoId.IsValidMongoId(offerIdText))
                {
                    skippedMismatch++;
                    continue;
                }

                var offerId = new MongoId(offerIdText);
                var newScheme = offer.EffectiveScheme();
                if (newScheme.Count == 0 || newScheme.Any(c => !MongoId.IsValidMongoId(c.Tpl)))
                {
                    skippedMismatch++;
                    continue;
                }

                if (!assort.BarterScheme.TryGetValue(offerId, out var scheme) || scheme.Count != 1 || scheme[0].Count == 0)
                {
                    skippedMissing++;
                    continue;
                }

                // Safety checks: only money-priced offers are ever touched
                // (never item-for-item barters), the current first cost
                // component must be the same currency the live cost starts
                // with, and the root item must still be the same item. If
                // another mod repurposed this offer, leave it alone instead
                // of stamping a live price onto a different deal.
                var moneyTpls = MoneyTpls;
                if (scheme[0].Any(c => !moneyTpls.Contains(c.Template.ToString())) || scheme[0][0].Template != new MongoId(newScheme[0].Tpl))
                {
                    skippedMismatch++;
                    continue;
                }

                if (itemsById.TryGetValue(offerId, out var rootItem) && (!MongoId.IsValidMongoId(offer.Tpl) || rootItem.Template != new MongoId(offer.Tpl)))
                {
                    skippedMismatch++;
                    continue;
                }

                assort.BarterScheme[offerId] =
                [
                    newScheme
                        .Select(c => new SPTarkov.Server.Core.Models.Eft.Common.Tables.BarterScheme
                        {
                            Template = new MongoId(c.Tpl),
                            Count = c.Count,
                        })
                        .ToList(),
                ];
                assort.LoyalLevelItems[offerId] = offer.LoyalLevel;
                traderApplied++;
            }

            applied += traderApplied;
            removed += traderRemoved;
            added += traderAdded;
            if (config.VerbosePerTraderLog)
            {
                info(
                    $"[LiveTraderAssorts] {traderOverrides.Name}: {traderApplied}/{traderOverrides.Offers.Count} live prices applied, " +
                    $"{traderRemoved}/{traderOverrides.Removals.Count} offers removed, {traderAdded}/{traderOverrides.Additions.Count} offers added."
                );
            }
        }

        return new ApplyResult(applied, removed, added, skippedMissing, skippedMismatch, skippedDisabled);
    }

    private enum OpStatus
    {
        Applied,
        Missing,
        Mismatch,
    }

    private static List<List<SPTarkov.Server.Core.Models.Eft.Common.Tables.BarterScheme>> BuildScheme(List<SchemeComponent> scheme)
    {
        return
        [
            scheme
                .Select(c => new SPTarkov.Server.Core.Models.Eft.Common.Tables.BarterScheme
                {
                    Template = new MongoId(c.Tpl),
                    Count = c.Count,
                })
                .ToList(),
        ];
    }

    private static OpStatus RemoveOffer(TraderAssort assort, OfferRemoval removal, Dictionary<MongoId, AssortItem> itemsById)
    {
        if (!MongoId.IsValidMongoId(removal.Id) || !MongoId.IsValidMongoId(removal.Tpl))
        {
            return OpStatus.Mismatch;
        }

        var rootId = new MongoId(removal.Id);
        if (itemsById.TryGetValue(rootId, out var rootItem))
        {
            if (rootItem.Template != new MongoId(removal.Tpl))
            {
                return OpStatus.Mismatch;
            }

            // Collect the whole subtree (root + descendants) so no orphaned
            // child items stay behind in the assort.
            var childrenByParent = new Dictionary<string, List<AssortItem>>();
            foreach (var item in assort.Items)
            {
                if (item.ParentId is null)
                {
                    continue;
                }

                if (!childrenByParent.TryGetValue(item.ParentId, out var children))
                {
                    children = [];
                    childrenByParent[item.ParentId] = children;
                }

                children.Add(item);
            }

            var doomed = new HashSet<MongoId>();
            var stack = new Stack<MongoId>();
            stack.Push(rootId);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                if (!doomed.Add(current))
                {
                    continue;
                }

                if (childrenByParent.TryGetValue(current.ToString(), out var children))
                {
                    foreach (var child in children)
                    {
                        stack.Push(child.Id);
                    }
                }
            }

            assort.Items.RemoveAll(item => doomed.Contains(item.Id));
            foreach (var id in doomed)
            {
                itemsById.Remove(id);
            }
        }
        // If the root item is already gone (e.g. the strict post-load pass
        // running after this mod's own preload pass), fall through and make
        // sure the scheme/loyalty entries are gone too: removal is idempotent.

        assort.BarterScheme.Remove(rootId);
        assort.LoyalLevelItems.Remove(rootId);
        return OpStatus.Applied;
    }

    private static OpStatus AddOffer(TraderAssort assort, OfferAddition addition, Dictionary<MongoId, AssortItem> itemsById)
    {
        if (!MongoId.IsValidMongoId(addition.Id) || !MongoId.IsValidMongoId(addition.Tpl) ||
            addition.Scheme.Count == 0 || addition.Scheme.Any(c => !MongoId.IsValidMongoId(c.Tpl) || !MoneyTpls.Contains(c.Tpl)) ||
            addition.Items.Count == 0)
        {
            return OpStatus.Mismatch;
        }

        var rootId = new MongoId(addition.Id);
        var rootData = addition.Items.FirstOrDefault(i => i.Id == addition.Id);
        if (rootData is null || rootData.Tpl != addition.Tpl || rootData.ParentId != "hideout")
        {
            return OpStatus.Mismatch;
        }

        // The generator emits subtrees parents-first: every non-root item's
        // parent must be one of the items listed before it.
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var itemData in addition.Items)
        {
            if (!MongoId.IsValidMongoId(itemData.Id) || !MongoId.IsValidMongoId(itemData.Tpl) || !seenIds.Add(itemData.Id))
            {
                return OpStatus.Mismatch;
            }

            if (itemData.Id != addition.Id && (itemData.ParentId is null || !seenIds.Contains(itemData.ParentId)))
            {
                return OpStatus.Mismatch;
            }
        }

        if (itemsById.TryGetValue(rootId, out var existingRoot))
        {
            if (existingRoot.Template != new MongoId(addition.Tpl))
            {
                return OpStatus.Mismatch;
            }

            // Offer already exists (e.g. strict post-load pass): only the
            // price/loyalty below is re-asserted, items are not duplicated.
        }
        else
        {
            if (addition.Items.Any(i => itemsById.ContainsKey(new MongoId(i.Id))))
            {
                return OpStatus.Mismatch;
            }

            foreach (var itemData in addition.Items)
            {
                var item = new AssortItem
                {
                    Id = new MongoId(itemData.Id),
                    Template = new MongoId(itemData.Tpl),
                    ParentId = itemData.ParentId,
                    SlotId = itemData.SlotId,
                    Upd = itemData.Upd is null
                        ? null
                        : new SPTarkov.Server.Core.Models.Eft.Common.Tables.Upd
                        {
                            UnlimitedCount = itemData.Upd.UnlimitedCount,
                            StackObjectsCount = itemData.Upd.StackObjectsCount,
                            BuyRestrictionMax = itemData.Upd.BuyRestrictionMax,
                            BuyRestrictionCurrent = itemData.Upd.BuyRestrictionCurrent,
                        },
                };
                assort.Items.Add(item);
                itemsById[item.Id] = item;
            }
        }

        assort.BarterScheme[rootId] = BuildScheme(addition.Scheme);
        assort.LoyalLevelItems[rootId] = addition.LoyalLevel;
        return OpStatus.Applied;
    }
}
