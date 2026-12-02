using System.Text.Json;
using TreasureKeeperGlobal.Core;

internal static class SharedCatalogChecks
{
    internal static void Run(Action<bool, string> check, TreasureCatalog catalog)
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "g10-observed.json")));
        var source = file.RootElement.GetProperty("SourceKey").GetString()!;
        var scopes = file.RootElement.GetProperty("Scopes").EnumerateArray().ToArray();
        check(scopes.Select(s => s.GetProperty("VaultId").GetUInt32()).ToHashSet().SetEquals(new uint[] { 17836, 55002, 55003, 55004 }),
            "Shared snapshot keeps the four G10 scopes separate");
        foreach (var scope in scopes)
        {
            var vault = catalog.Vaults.Single(v => v.Id == scope.GetProperty("VaultId").GetUInt32());
            var ids = scope.GetProperty("ItemIds").EnumerateArray().Select(i => i.GetUInt32()).ToArray();
            var added = scope.GetProperty("NewItemIds").EnumerateArray().Select(i => i.GetUInt32()).ToArray();
            check(vault.TerritoryId == scope.GetProperty("TerritoryId").GetUInt32(), "Shared source territory matches the catalog");
            check(ids.Distinct().Count() == ids.Length && added.All(ids.Contains), "Shared observations are unique and contain all additions");
            check(vault.Items.Where(i => i.Sources.Contains(source)).Select(i => i.Id).ToHashSet().SetEquals(ids),
                "Shared provenance appears only in its actual vault and never leaks to other G10 lists");
            foreach (var id in ids)
            {
                var item = vault.Items.Single(i => i.Id == id);
                check(item.Available && Categories.All.Contains(item.Category) && !string.IsNullOrWhiteSpace(item.EnglishName),
                    $"Observed item has verified local name, category and English name: {id}");
                check(!item.Sources.Contains(LootDiscoveryCatalog.Source), "Shared evidence is not mistaken for this player's personal observation");
            }
            if (vault.Id != 55004) { check(ids.Length == 0 && added.Length == 0, "No unobserved source scope receives additions"); continue; }
            check(ids.Length == 53 && added.Length == 19, "Pinned 2026-10-15 altars snapshot: 53 observations and 19 additions");
            var newItems = vault.Items.Where(i => added.Contains(i.Id)).ToArray();
            check(newItems.Count(i => i.Category == "素材") == 14 && newItems.Count(i => i.Category == "魔晶石") == 4 &&
                newItems.Count(i => i.Category == "消耗品") == 1, "New altars rows are classified as 14 materials, 4 materia and 1 consumable");
            check(!CleanupPolicy.CanSelect(vault.Items.Single(i => i.Id == 19770)) &&
                vault.Items.Where(i => i.Category == "水晶").All(i => !CleanupPolicy.CanSelect(i)), "Shared observations preserve deep-map and crystal protection");
        }
        check(catalog.Vaults.Where(v => v.Id is not (17836 or 55002 or 55003 or 55004)).All(v => v.Items.All(i => !i.Sources.Contains(source))),
            "G10 observations do not change other map families");
        RunSnapshot(check, catalog, "observed-2026-12-02.json",
            new Dictionary<uint, (int Ids, int Added, int Total)> { [55002] = (2, 0, 142), [55004] = (65, 4, 121), [55006] = (88, 30, 113), [55008] = (106, 29, 120) });
    }

    // 2026-12-02: the user's own auto-discovery records merged into the built-in lists.
    private static void RunSnapshot(Action<bool, string> check, TreasureCatalog catalog, string name,
        IReadOnlyDictionary<uint, (int Ids, int Added, int Total)> expected)
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name)));
        var source = file.RootElement.GetProperty("SourceKey").GetString()!;
        var scopes = file.RootElement.GetProperty("Scopes").EnumerateArray().ToArray();
        check(source.StartsWith("Community-observed-") &&
            scopes.Select(s => s.GetProperty("VaultId").GetUInt32()).ToHashSet().SetEquals(expected.Keys), $"{name}: expected vault scopes");
        foreach (var scope in scopes)
        {
            var vault = catalog.Vaults.Single(v => v.Id == scope.GetProperty("VaultId").GetUInt32());
            var ids = scope.GetProperty("ItemIds").EnumerateArray().Select(i => i.GetUInt32()).ToArray();
            var added = scope.GetProperty("NewItemIds").EnumerateArray().Select(i => i.GetUInt32()).ToArray();
            var counts = expected[vault.Id];
            check(!vault.IsOutdoor && vault.Available && vault.TerritoryId == scope.GetProperty("TerritoryId").GetUInt32(),
                $"{name}: observations come from a real local duty: {vault.Id}");
            check(ids.Length == counts.Ids && added.Length == counts.Added && vault.Items.Length == counts.Total && added.All(ids.Contains),
                $"{name}: pinned counts for {vault.Name}");
            check(vault.Items.Where(i => i.Sources.Contains(source)).Select(i => i.Id).ToHashSet().SetEquals(ids),
                $"{name}: provenance stays in its own vault: {vault.Id}");
            foreach (var id in ids)
            {
                var item = vault.Items.Single(i => i.Id == id);
                check(item.Available && Categories.All.Contains(item.Category) && !item.Sources.Contains(LootDiscoveryCatalog.Source),
                    $"{name}: verified local row without personal provenance: {id}");
            }
        }
        check(catalog.Vaults.Where(v => !expected.ContainsKey(v.Id)).All(v => v.Items.All(i => !i.Sources.Contains(source))),
            $"{name}: no leakage into unobserved lists");
    }
}
