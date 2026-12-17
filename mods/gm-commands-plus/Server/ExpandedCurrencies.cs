using System.Collections.Concurrent;
using System.Text.Json;

/// <summary>
/// /item_all's fill of the Expanded Currencies mod's virtual stash (the currencies no stash tab has a slot for: Ducats,
/// Scouting Reports, Runes, Omens, Tattoos, Reflecting Mists, Heist enchanting orbs and the like), when that mod is
/// loaded. It keeps its counts per account and league as a JSON object of metadata id to count in the stash's module
/// data <c>expandedcurrencies.counts</c>; its catalog is picked by the rules below (the mod's own: 1 × 1 currencies the
/// stash tabs have no slot for, plus the ones other mods register), so every kind its panel lists is filled.
/// </summary>
static class ExpandedCurrencies
{
    const string StorageKey = "expandedcurrencies.counts";
    // Present while the mod is loaded (its public registration API).
    const string RegisterKey = "localexile.expandedcurrencies.register";
    static readonly string[] ModsMapKeys = ["localexile.expandedcurrencies.mods", "localexile.qol.expandedcurrency.mods"];

    static readonly HashSet<string> NonFungible = new(StringComparer.OrdinalIgnoreCase)
    {
        "Metadata/Items/Currency/CurrencyImprint", "Metadata/Items/Currency/CurrencyItemisedCapturedMonster",
        "Metadata/Items/Currency/CurrencyItemisedNecropolisCorpse", "Metadata/Items/Currency/CurrencyItemisedProphecy",
        "Metadata/Items/Currency/CurrencyItemisedSextantModifier", "Metadata/Items/Currency/CurrencyAddGemExperience",
        "Metadata/Items/Currency/CurrencySkillGemToken", "Metadata/Items/Currency/CurrencyScryingOrb",
        "Metadata/Items/Currency/CurrencyIncursionCorrupt1", "Metadata/Items/Currency/CurrencyIncursionCorrupt2",
        "Metadata/Items/Currency/CurrencyIncursionCorruptGem", "Metadata/Items/Currency/CurrencyLabyrinthEnchant",
        "Metadata/Items/Currency/LocalExileSealedCosmetic", "Metadata/Items/Deepwater/DeepwaterBottledItem",
    };

    // Kept by a special tab: the Essence tab's Remnant of Corruption, the Blight tab's Tainted Oil, the Ultimatum tab's
    // Tainted Catalyst.
    static readonly HashSet<string> Elsewhere = new(StringComparer.OrdinalIgnoreCase)
    {
        "Metadata/Items/Currency/CurrencyCorruptMonolith", "Metadata/Items/Currency/MushruneCorrupt",
        "Metadata/Items/Currency/CurrencyJewelleryQualityVaal",
    };

    static readonly HashSet<string> ForceInclude = new(StringComparer.OrdinalIgnoreCase)
    {
        "Metadata/Items/Currency/CurrencyRerollSkillQualityType", "Metadata/Items/Currency/CurrencyRerollSupportQualityType",
        "Metadata/Items/Currency/ReflectiveMist", "Metadata/Items/Currency/ReflectiveMistWeak",
        "Metadata/Items/Currency/SentinelCurrencyArmour", "Metadata/Items/Currency/SentinelCurrencyWeapon",
        "Metadata/Items/Currency/SentinelCurrencyJewellery", "Metadata/Items/Currency/CurrencyHeistWeaponEnchant",
        "Metadata/Items/Currency/CurrencyHeistArmourEnchant", "Metadata/Items/Currency/CurrencyImprintOrb",
        "Metadata/Items/Currency/CurrencyLabyrinthEnchantCorrupt",
    };

    static readonly string[] ExcludedIdParts = ["Quest", "Royale", "HardMode", "Microtransaction", "Dummy", "Test",
        "IncursionVial", "BestiaryNet", "Sanctum", "Crucible", "AzmeriDust", "Classic/"];

    internal static bool Loaded => AppDomain.CurrentDomain.GetData(RegisterKey) is not null;

    /// <summary>Raises every kind the Expanded Currencies panel lists to <paramref name="amount"/> (one above it keeps
    /// its count); the chat line, or null when the mod is not loaded.</summary>
    internal static string? Fill(Player player, AccountStash stash, long amount)
    {
        if (!Loaded) return null;
        var ids = Catalog(ItemsFor(player));
        int raised = 0;
        stash.ChangeModuleData(StorageKey, old =>
        {
            var counts = Parse(old);
            raised = 0;
            foreach (string id in ids)
                if (counts.GetValueOrDefault(id) < amount) { counts[id] = amount; raised++; }
            return raised == 0 ? null : JsonSerializer.Serialize(counts);
        });
        if (raised == 0) return $"Expanded Currencies: all {ids.Count} kind(s) already hold {amount:N0} or more.";
        return $"Expanded Currencies: {raised} of {ids.Count} kind(s) raised to {amount:N0}" +
            (raised < ids.Count ? ", the others already held more" : "") + " (click Sync in its panel, or reopen it, to see them).";
    }

    static Dictionary<string, long> Parse(string? raw)
    {
        var counts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(raw)) return counts;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return counts;
            foreach (var p in doc.RootElement.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt64(out long v) && v > 0) counts[p.Name] = v;
        }
        catch (JsonException) { }
        return counts;
    }

    // The metadata ids the panel lists: the ones mods register, then LocalExile's own stackable currencies, then the
    // vanilla 1 × 1 currencies no stash tab has a slot for.
    static List<string> Catalog(ItemCatalog catalog)
    {
        var ids = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(ItemCatalog.BaseType t) { if (t.Supported && seen.Add(t.Id)) ids.Add(t.Id); }

        foreach (string key in ModsMapKeys)
            if (AppDomain.CurrentDomain.GetData(key) is ConcurrentDictionary<string, List<(string MetadataId, string, string, string, int)>> map)
                foreach (var entries in map.Values)
                {
                    List<(string MetadataId, string, string, string, int)> snap;
                    lock (entries) snap = [.. entries];
                    foreach (var e in snap)
                        if (catalog.Find(e.MetadataId) is { } t) Add(t);
                }

        var slotted = SlottedRows();
        var gold = GoldRows();
        foreach (var t in catalog.All)
        {
            if (!t.Supported || seen.Contains(t.Id) || t.Width != 1 || t.Height != 1) continue;
            if (t.Id.StartsWith("Metadata/Items/Currency/LocalExile", StringComparison.OrdinalIgnoreCase))
            {
                if (!NonFungible.Contains(t.Id) && !t.Id.EndsWith("Test", StringComparison.OrdinalIgnoreCase)) Add(t);
                continue;
            }
            if (!ForceInclude.Contains(t.Id)
                && (slotted.Contains(t.Row) || t.Class is not ("StackableCurrency" or "Currency" or "CursedDucat")
                    || Excluded(t.Id, t.Name) || gold.Contains(t.Row)))
                continue;
            Add(t);
        }
        return ids;
    }

    static bool Excluded(string id, string name) =>
        string.IsNullOrWhiteSpace(name)
        || name.Contains("[DNT]", StringComparison.OrdinalIgnoreCase) || name.Contains("UNUSED", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Playtest", StringComparison.OrdinalIgnoreCase)
        || NonFungible.Contains(id) || Elsewhere.Contains(id)
        || ExcludedIdParts.Any(p => id.Contains(p, StringComparison.OrdinalIgnoreCase))
        || id.EndsWith("AfflictionOrbGeneric", StringComparison.OrdinalIgnoreCase);

    // BaseItemTypes rows a stash tab layout has a slot for.
    static HashSet<int> SlottedRows()
    {
        var rows = new HashSet<int>();
        void Column(string table, string column)
        {
            if (GameServer.Core.ClientTables.TableOrNull(table) is not { } t || !t.HasColumn(column)) return;
            foreach (var row in t)
                if (row.IntOrNull(column) is int v and >= 0) rows.Add(v);
        }
        foreach (string table in (string[])["CurrencyStashTabLayout", "BlightStashTabLayout", "DeliriumStashTabLayout",
                     "DelveStashTabLayout", "EssenceStashTabLayout", "MetamorphosisStashTabLayout", "ExpeditionStorageLayout",
                     "HeistStorageLayout", "DivinationCardStashTabLayout"])
            Column(table, "StoredItem");
        Column("DeepwaterLockerLayout", "BaseItemType");
        if (GameServer.Core.ClientTables.TableOrNull("FragmentStashTabLayout") is { } frag && frag.HasColumn("StoredItems"))
            foreach (var row in frag)
                foreach (int v in row.Ints("StoredItems"))
                    if (v >= 0) rows.Add(v);
        return rows;
    }

    static HashSet<int> GoldRows()
    {
        var rows = new HashSet<int>();
        if (GameServer.Core.ClientTables.TableOrNull("CurrencyItems") is { } t)
            foreach (var row in t)
                if ((row.IntOrNull("IsGold") ?? 0) != 0 && row.IntOrNull("BaseItemTypesKey") is int b and >= 0) rows.Add(b);
        return rows;
    }
}
