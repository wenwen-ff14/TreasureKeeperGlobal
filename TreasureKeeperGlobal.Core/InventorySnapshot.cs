namespace TreasureKeeperGlobal.Core;

// Builds the normal-bag snapshot read every 750 ms while cleanup is armed or a window is open.
// Unchanged slots reuse their previous BagSlot object, so an unchanged bag allocates nothing and is
// detected by reference; any change publishes a new immutable array so reference-based UI caches
// (InventoryCountCache, preview labels) still see a new snapshot.
public sealed class InventorySnapshotBuilder
{
    public const int Bags = 4;
    public const int SlotsPerBag = 35;
    private readonly BagSlot?[] rows = new BagSlot?[Bags * SlotsPerBag];
    private readonly List<BagSlot> scratch = new(Bags * SlotsPerBag);

    // Rows of the scan in progress; valid until the next Begin.
    public IReadOnlyList<BagSlot> Current => scratch;

    public void Begin() => scratch.Clear();

    public void Add(int bag, int slot, uint itemId, int quantity, DiscardBlockReason protection, byte flags)
    {
        var index = Index(bag, slot);
        var row = rows[index];
        var isProtected = protection != DiscardBlockReason.None;
        if (row is null || row.ItemId != itemId || row.Quantity != quantity || row.ProtectionReason != protection ||
            row.RawFlags != flags || row.Protected != isProtected)
            rows[index] = row = new BagSlot(bag, slot, itemId, quantity, isProtected, protection, flags);
        scratch.Add(row);
    }

    // An empty slot forgets its row; a later item there is always a fresh object.
    public void Empty(int bag, int slot) => rows[Index(bag, slot)] = null;

    // Returns `previous` itself when every row is the same object in the same order.
    public IReadOnlyList<BagSlot> Publish(IReadOnlyList<BagSlot> previous)
    {
        if (previous.Count == scratch.Count)
        {
            var same = true;
            for (var i = 0; i < scratch.Count && same; i++) same = ReferenceEquals(previous[i], scratch[i]);
            if (same) return previous;
        }
        return scratch.ToArray();
    }

    private static int Index(int bag, int slot)
    {
        if (bag is < 0 or >= Bags || slot is < 0 or >= SlotsPerBag) throw new ArgumentOutOfRangeException(nameof(slot));
        return bag * SlotsPerBag + slot;
    }
}
