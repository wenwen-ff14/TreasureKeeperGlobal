namespace TreasureKeeperGlobal.Core;

// Item names copied out of the game sheet once. A plain sheet scan decodes ~49k SeStrings per search
// (22–28 ms on the UI thread with the 2026.11.05 TW client); the index searches the same rows in ~2 ms.
// The host builds it on first search and drops it when the window closes, so the ~4 MB is only held while in use.
public sealed class ItemNameIndex
{
    private readonly uint[] ids;
    private readonly string[] names;

    public ItemNameIndex(IEnumerable<(uint Id, string Name)> rows)
    {
        var kept = rows.Where(r => r.Id != 0 && !string.IsNullOrWhiteSpace(r.Name)).ToArray();
        ids = new uint[kept.Length];
        names = new string[kept.Length];
        for (var i = 0; i < kept.Length; i++) (ids[i], names[i]) = kept[i];
    }

    public int Count => ids.Length;

    // Same semantics as the old scan: case-insensitive substring, sheet order, first `limit` matches.
    public uint[] Search(string query, int limit)
    {
        query = query.Trim();
        if (query.Length == 0 || limit <= 0) return [];
        var found = new List<uint>(Math.Min(limit, 16));
        for (var i = 0; i < names.Length && found.Count < limit; i++)
            if (names[i].Contains(query, StringComparison.OrdinalIgnoreCase)) found.Add(ids[i]);
        return found.ToArray();
    }
}
