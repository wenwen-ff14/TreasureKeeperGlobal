using System.Numerics;
using Dalamud.Bindings.ImGui;
using TreasureKeeperGlobal.Core;
using static TreasureKeeperGlobal.Ui.Kit;

namespace TreasureKeeperGlobal.Ui;

public sealed record TreasureViewState(TreasureCatalog Catalog, IReadOnlySet<uint> Selections,
    IReadOnlyList<BagSlot> Slots, uint Territory, bool Armed, string Status, bool IncludeHighQuality, string[] History,
    DiscoveryViewState? Discovery = null, string? Version = null, ProfileViewState? Profiles = null);
public sealed record DiscoveryViewState(bool Enabled, string Status, IReadOnlyDictionary<uint, Dictionary<uint, DiscoveredLoot>> Records,
    IReadOnlyDictionary<uint, bool>? DiscardNewByVault = null);
// Independent discard profiles (0.1.11): each keeps its own discard/keep set, HQ switch and new-discovery defaults.
// Locked while a discard request is pending; CanBind needs a logged-in character.
public sealed record ProfileViewState(IReadOnlyList<(string Id, string Name)> Entries, string ActiveId, bool Bound, bool CanBind, bool Locked);
public sealed record ProfileActions(Action<string> Select, Action<string> Copy, Action<string> Rename, Action<bool> Bind);
public sealed record TreasureActions(Action<bool> Arm, Action<uint, IEnumerable<TreasureItem>, bool> Select,
    Action<bool> SetHighQuality, Func<string, TreasureItem[]> Search, Action<uint, uint> AddCustom, Action? OpenMaps = null,
    Action<bool>? SetDiscovery = null, Action<uint, bool>? SetDiscoveryDefault = null, ProfileActions? Profiles = null);

public sealed class TreasureView
{
    public uint VaultId { get; set; } = 55002;
    public string Search = "";
    public int Category;
    public bool DiscoveredOnly;
    public int Page;
    public bool SelectedOnly;
    public bool UnselectedOnly;
    private bool inBagOnly;
    public string CustomSearch = "";
    public string ProfileName = "";
    public bool ProfileManage;
    private TreasureItem[] customResults = [];
    private uint lastTerritory = uint.MaxValue;
    private readonly InventoryCountCache inventoryCounts = new();
    private readonly CatalogIndexCache catalogIndex = new();
    private readonly ObservationOrderCache observationOrder = new();
    private readonly List<TreasureItem> rows = new(200);
    private readonly List<Badge> rowBadges = new(200);
    private TreasureVault? hereVault;
    private uint scrolledVault;
    private IReadOnlyList<BagSlot>? previewSlots;
    private readonly Dictionary<(int Bag, int Slot), (string Position, string Quantity, string Name, uint Icon, string? Chinese)> previewLabels = [];
    private readonly List<BagSlot> eligible = new(140);
    private readonly List<BagSlot> blocked = new(140);
    private readonly Dictionary<uint, (int Count, int Total, string Text)> vaultLabels = [];
    private TreasureItem[]? sortedSnapshot;
    private TreasureItem[] sortedItems = [];
    private Badge[] sortedBadges = [];
    private readonly string[] categoryLabels = new string[Categories.All.Length];
    private readonly int[] categoryCounts = new int[Categories.All.Length];
    private DiscoveredLoot[]? datedSnapshot;
    private string[] datedLabels = [];

    private static readonly string[] CategoryIds = Categories.All.Select((_, i) => "category." + i).ToArray();
    private static readonly string[] PageLabels = ["物品清單", "待丟棄預覽", "補充物品", "自動補錄", "記錄與資料"];
    private static readonly string[] PageIcons = [IconList, IconTrash, IconPlus, IconDatabase, IconHistory];
    private static readonly string[] KeepDiscard = ["保留", "自動丟棄"];
    private static readonly Vector4[] KeepDiscardColors = [Accent, Bad];
    private readonly string?[] pageBadges = new string?[5];
    private int previewBadgeCount = -1;

    [Flags]
    private enum Badge { None = 0, DeepMap = 1, Missing = 2, Indisposable = 4, Historical = 8, Manual = 16, Discovered = 32, Community = 64 }

    public void Draw(TreasureViewState state, TreasureActions actions)
    {
        FollowTerritory(state);
        var byId = catalogIndex.Get(state.Catalog);
        CountPreview(state, byId);
        var width = ImGui.GetContentRegionAvail().X;
        DrawHeader(state, actions, width);
        DrawStats(state, width);
        var height = Math.Max(U(260), ImGui.GetContentRegionAvail().Y);
        var side = Math.Clamp(width * .27f, U(210), U(270));
        DrawSidebar(state, actions, side, height);
        ImGui.SameLine(0, U(12));
        ImGui.BeginChild("content", new Vector2(0, height), false);
        var vault = state.Catalog.Vaults.FirstOrDefault(v => v.Id == VaultId) ?? state.Catalog.Vaults[0];
        VaultId = vault.Id;
        DrawVaultHeader(state, vault);
        if (previewBadgeCount != eligible.Count) { previewBadgeCount = eligible.Count; pageBadges[1] = eligible.Count > 0 ? eligible.Count.ToString() : null; }
        NavTabs("tab", ref Page, PageLabels, PageIcons, pageBadges);
        ImGui.Dummy(new(0, U(2)));
        switch (Page)
        {
            case 0: DrawItems(state, actions, vault); break;
            case 1: DrawPreview(state, byId); break;
            case 2: DrawCustom(actions, vault); break;
            case 3: DrawDiscovery(state, actions, vault, byId); break;
            default: DrawDetails(state); break;
        }
        ImGui.EndChild();
    }

    // Entering a vault or an outdoor coffer zone shows that list; browsing elsewhere is left alone.
    private void FollowTerritory(TreasureViewState state)
    {
        if (state.Territory == lastTerritory) return;
        lastTerritory = state.Territory;
        hereVault = LootDiscoveryCatalog.ResolveVault(state.Catalog.Vaults, state.Territory) ??
            state.Catalog.Vaults.FirstOrDefault(v => v.IsOutdoor && v.ContainsTerritory(state.Territory));
        if (hereVault is not null) VaultId = hereVault.Id;
    }

    private void CountPreview(TreasureViewState state, IReadOnlyDictionary<uint, TreasureItem> byId)
    {
        eligible.Clear(); blocked.Clear();
        for (var i = 0; i < state.Slots.Count; i++)
        {
            var slot = state.Slots[i];
            if (!state.Selections.Contains(slot.ItemId)) continue;
            if (CleanupPolicy.Eligible(slot, byId.GetValueOrDefault(slot.ItemId), state.Selections)) eligible.Add(slot);
            else blocked.Add(slot);
        }
    }

    // ---------- header ----------
    private static readonly string WarningText = NoBreak("丟棄無法復原：會移除一般背包1～4的整疊數量（含進場前持有）。勾選立即生效；戰鬥、轉場、過場與確認視窗會暫停，重新登入或載入插件後需手動啟動。");
    private static readonly string PreviewText = NoBreak("列出全部清單已勾選、目前背包可處理的整疊，不限所在地或正在瀏覽的寶物庫。HQ依上方開關處理；收藏品、染色、投影、鑲嵌及已有精煉度的裝備保留。只處理一般背包1～4。");
    private static readonly string DiscoveryText = NoBreak("記錄自己一般背包與水晶的新增物品，依當時所在寶物庫歸類，不需啟動自動丟棄。同一物品共用全域設定；搬移、分堆、合併及進場前持有的物品不補入。紀錄是庫內取得，並非完整伺服器掉落表。");
    private const string HqLabel = "包含 HQ";
    private const string BulkHint = "一鍵操作只影響目前的搜尋與篩選結果。\n深層地圖、水晶及無法丟棄的物品不會被勾選。";

    private static void DrawHeader(TreasureViewState state, TreasureActions actions, float width)
    {
        CardBegin(width, Surface);
        var top = ImGui.GetCursorScreenPos();
        var logo = U(42);
        Logo(IconGem, logo, Accent, Accent2);
        ImGui.SameLine(0, U(12));
        ImGui.BeginGroup();
        Eyebrow(state.Version is null ? "TREASURE KEEPER GLOBAL" : "TREASURE KEEPER GLOBAL  ·  v" + state.Version, Accent);
        Big("寶物庫整理助手", 1.3f);
        ImGui.EndGroup();
        var after = ImGui.GetCursorScreenPos();

        var buttonHeight = ImGui.GetFrameHeight() * 1.15f;
        var armLabel = state.Armed ? "停止自動丟棄" : "啟動全域自動丟棄";
        var armWidth = ButtonWidth(IconPlay, armLabel) + U(8);
        var mapWidth = actions.OpenMaps is null ? 0 : ButtonWidth(IconMap, "地圖快捷解讀");
        var right = top.X + CardInner;
        var y = top.Y + (logo - buttonHeight) / 2;
        if (actions.OpenMaps is not null)
        {
            ImGui.SetCursorScreenPos(new(right - armWidth - U(8) - mapWidth, y));
            if (ActionButton("openMaps", IconMap, "地圖快捷解讀", new(mapWidth, buttonHeight), Sky, false)) actions.OpenMaps();
        }
        ImGui.SetCursorScreenPos(new(right - armWidth, y));
        if (ActionButton("arm", state.Armed ? IconStop : IconPlay, armLabel, new(armWidth, buttonHeight), state.Armed ? Bad : Accent, true))
            actions.Arm(!state.Armed);

        // Status row: pill + live status, HQ switch pinned to the right edge.
        ImGui.SetCursorScreenPos(after + new Vector2(0, U(2)));
        var rowY = ImGui.GetCursorScreenPos().Y;
        var hqWidth = ToggleWidth(HqLabel);
        Pill(state.Armed ? "執行中" : "已停止", state.Armed ? Accent : Muted, true);
        ImGui.SameLine(0, U(10));
        var cursor = ImGui.GetCursorScreenPos();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + (top.X + CardInner - cursor.X) - hqWidth - U(16));
        ImGui.PushStyleColor(ImGuiCol.Text, state.Armed ? Text : Muted);
        ImGui.TextWrapped(state.Status);
        ImGui.PopStyleColor();
        ImGui.PopTextWrapPos();
        var statusBottom = ImGui.GetItemRectMax().Y;
        ImGui.SetCursorScreenPos(new(top.X + CardInner - hqWidth, rowY));
        var hq = state.IncludeHighQuality;
        if (ToggleLabel("hq", HqLabel, ref hq)) actions.SetHighQuality(hq);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("已勾選物品的 HQ 也一併丟棄。\n修改此設定會停止自動丟棄。");
        ImGui.SetCursorScreenPos(new(top.X, Math.Max(statusBottom, ImGui.GetItemRectMax().Y) + U(8)));
        var line = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(line - new Vector2(0, U(4)), line + new Vector2(CardInner, -U(4)), U32(Border));
        Icon(IconWarn, Warn);
        ImGui.SameLine(0, U(8));
        ImGui.PushStyleColor(ImGuiCol.Text, Vector4.Lerp(Text, Warn, .45f));
        ImGui.TextWrapped(WarningText);
        ImGui.PopStyleColor();
        CardEnd(U(8));
    }

    private void DrawStats(TreasureViewState state, float width)
    {
        var gap = U(10);
        var tile = (width - gap * 3) / 4;
        var quantity = 0L;
        foreach (var slot in eligible) quantity += slot.Quantity;
        var records = 0;
        if (state.Discovery is { } discovery) foreach (var pair in discovery.Records) records += pair.Value?.Count ?? 0;
        var here = hereVault;
        StatTile(IconCheckCircle, "全域勾選", state.Selections.Count.ToString(), "項", Accent, tile);
        ImGui.SameLine(0, gap);
        StatTile(IconTrash, "背包待丟棄", eligible.Count + " 疊", quantity + " 個", Bad, tile);
        ImGui.SameLine(0, gap);
        StatTile(IconDatabase, "自動補錄", state.Discovery?.Enabled == true ? "開啟" : "關閉", records + " 種紀錄", Violet, tile);
        ImGui.SameLine(0, gap);
        StatTile(IconPin, "目前位置", here?.Name ?? "不在寶物庫", here?.Map, Gold, tile);
        ImGui.Dummy(new(0, U(4)));
    }

    // ---------- sidebar ----------
    private void DrawSidebar(TreasureViewState state, TreasureActions actions, float width, float height)
    {
        // The profile card stays above the scrolling vault list, so switching sets never scrolls away.
        ImGui.BeginGroup();
        var top = ImGui.GetCursorPosY();
        if (state.Profiles is { } profiles && actions.Profiles is { } profileActions) DrawProfiles(profiles, profileActions, width);
        var listHeight = Math.Max(U(140), height - (ImGui.GetCursorPosY() - top));
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Surface);
        ImGui.BeginChild("vaults", new Vector2(width, listHeight), true, ImGuiWindowFlags.AlwaysUseWindowPadding);
        Eyebrow("掉落來源  ·  同一物品全域共用勾選");
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 4) * S);
        foreach (var vault in state.Catalog.Vaults)
        {
            ImGui.PushID((int)vault.Id);
            if (VaultCard(state, vault)) { VaultId = scrolledVault = vault.Id; Search = ""; Category = 0; }
            ImGui.PopID();
        }
        ImGui.PopStyleVar();
        ImGui.EndChild();
        ImGui.PopStyleColor();
        ImGui.EndGroup();
    }

    private static readonly string ProfileNote = NoBreak("各設定集獨立保存丟棄／保留、HQ與新補錄預設，修改自動儲存；切換後需手動啟動。不同角色要分開設定時，先複製再綁定。");

    // Profile selector card: a themed combo plus an edit button; copy / rename / character binding fold out below.
    private void DrawProfiles(ProfileViewState profiles, ProfileActions actions, float width)
    {
        var activeName = "";
        foreach (var (id, name) in profiles.Entries) if (id == profiles.ActiveId) { activeName = name; break; }
        CardBegin(width, Surface);
        Eyebrow("設定集", Violet);
        if (profiles.Bound) { ImGui.SameLine(0, U(8)); Pill("角色綁定", Gold, true); }
        var editSize = ImGui.GetFrameHeight();
        ImGui.BeginDisabled(profiles.Locked);
        ImGui.SetNextItemWidth(CardInner - editSize - U(6));
        var open = ImGui.BeginCombo("##profile", activeName);
        Mark("profile.combo");
        if (open)
        {
            foreach (var (id, name) in profiles.Entries)
            {
                if (ImGui.Selectable(name + "###" + id, id == profiles.ActiveId) && id != profiles.ActiveId) actions.Select(id);
                Mark("profile.option." + id);
            }
            ImGui.EndCombo();
        }
        ImGui.EndDisabled();
        if (profiles.Locked && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("等待丟棄請求完成後才能切換設定集。");
        ImGui.SameLine(0, U(6));
        if (ActionButton("profile.manage", IconPen, "", new(editSize, editSize), Violet, ProfileManage)) ProfileManage = !ProfileManage;
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(ProfileManage ? "收合設定集管理" : "複製、重新命名或綁定角色");
        if (ProfileManage)
        {
            ImGui.SetNextItemWidth(CardInner);
            ImGui.InputTextWithHint("##profileName", "新的設定集名稱", ref ProfileName, 80);
            var name = ProfileName.Trim();
            var canEdit = name.Length > 0 && !profiles.Locked;
            var gap = U(6);
            var buttonWidth = (CardInner - gap) / 2;
            if (ActionButton("profile.copy", IconCopy, "複製", new(buttonWidth, ImGui.GetFrameHeight()), Violet, true, canEdit))
            { actions.Copy(name); ProfileName = ""; }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("以目前設定集為底，建立同內容的新設定集並切換過去。");
            ImGui.SameLine(0, gap);
            if (ActionButton("profile.rename", IconPen, "改名", new(buttonWidth, ImGui.GetFrameHeight()), Violet, false, canEdit))
            { actions.Rename(name); ProfileName = ""; }
            var bound = profiles.Bound;
            if (ToggleLabel("profile.bind", "登入此角色時套用", ref bound, profiles.CanBind && !profiles.Locked)) actions.Bind(bound);
            if (!profiles.CanBind && ImGui.IsItemHovered()) ImGui.SetTooltip("登入角色後才能綁定。");
            MutedWrapped(ProfileNote);
        }
        CardEnd(U(8));
    }

    private bool VaultCard(TreasureViewState state, TreasureVault vault)
    {
        var count = 0;
        foreach (var item in vault.Items) if (state.Selections.Contains(item.Id)) count++;
        if (!vaultLabels.TryGetValue(vault.Id, out var label) || label.Count != count || label.Total != vault.Items.Length)
            vaultLabels[vault.Id] = label = (count, vault.Items.Length, $"{vault.Items.Length} 項 · 勾選 {count}");
        var pos = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var line = ImGui.GetTextLineHeight();
        var h = line * 2 + U(20);
        var clicked = ImGui.InvisibleButton("##vault", new(w, h));
        Mark("vault.", vault.Id);
        var hover = ImGui.IsItemHovered();
        var selected = vault.Id == VaultId;
        // Lists chosen elsewhere (zone change, tests) scroll into view once.
        if (selected && scrolledVault != vault.Id)
        {
            scrolledVault = vault.Id;
            var windowTop = ImGui.GetWindowPos().Y;
            if (pos.Y < windowTop || pos.Y + h > windowTop + ImGui.GetWindowHeight()) ImGui.SetScrollHereY(0.5f);
        }
        var color = GradeColor(vault.Map);
        var grade = GradeLabel(vault.Map);
        var dl = ImGui.GetWindowDrawList();
        if (selected) dl.AddRectFilled(pos, pos + new Vector2(w, h), U32(Alpha(color, .13f)), U(10));
        else if (hover) dl.AddRectFilled(pos, pos + new Vector2(w, h), U32(Surface2), U(10));
        if (selected) dl.AddRectFilled(pos + new Vector2(0, U(9)), pos + new Vector2(U(3), h - U(9)), U32(color), U(2));
        var chip = PillSize(grade);
        PillAt(new(pos.X + w - chip.X - U(8), pos.Y + U(5)), grade, color);
        dl.PushClipRect(pos, new(pos.X + w - chip.X - U(12), pos.Y + h), true);
        dl.AddText(new(pos.X + U(12), pos.Y + U(6)), U32(selected ? Text : Vector4.Lerp(Text, Muted, .25f)), vault.Name);
        dl.PopClipRect();
        // Global clients show long English duty names; reveal a clipped name on hover.
        if (hover && ImGui.CalcTextSize(vault.Name).X > w - chip.X - U(24)) ImGui.SetTooltip(vault.Name);
        dl.AddText(new(pos.X + U(12), pos.Y + U(7) + line), U32(Muted), label.Text);
        string? status = vault.ContainsTerritory(state.Territory) ? "所在地" : !vault.Available ? "未開放" : null;
        if (status is not null)
        {
            var size = PillSize(status, true);
            PillAt(new(pos.X + w - size.X - U(8), pos.Y + U(6) + line), status, status == "所在地" ? Accent : Warn, true);
        }
        ProgressAt(new(pos.X + U(12), pos.Y + h - U(7)), vault.Items.Length == 0 ? 0 : count / (float)vault.Items.Length, w - U(24), U(3), color);
        return clicked;
    }

    // ---------- content ----------
    private static void DrawVaultHeader(TreasureViewState state, TreasureVault vault)
    {
        var color = GradeColor(vault.Map);
        var y = ImGui.GetCursorPosY();
        var bigHeight = ImGui.GetTextLineHeight() * 1.22f;
        var pillHeight = PillSize(vault.Map).Y;
        Big(vault.Name, 1.22f);
        ImGui.SameLine(0, U(10));
        ImGui.SetCursorPosY(y + (bigHeight - pillHeight) / 2);
        Pill(vault.Map, color);
        if (vault.ContainsTerritory(state.Territory)) { ImGui.SameLine(0, U(6)); ImGui.SetCursorPosY(y + (bigHeight - pillHeight) / 2); Pill("所在地", Accent, true); }
        if (vault.IsOutdoor)
        {
            ImGui.SameLine(0, U(6)); ImGui.SetCursorPosY(y + (bigHeight - pillHeight) / 2); Pill("外場寶箱", Sky);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("外場寶箱的掉落可勾選全域丟棄；\n無法從背包變化確認來源，因此不自動補錄。");
        }
        // English name follows on the same line when it fits; on an English client it would just repeat the title.
        if (!string.Equals(vault.EnglishName, vault.Name, StringComparison.OrdinalIgnoreCase))
        {
            var english = ImGui.CalcTextSize(vault.EnglishName).X;
            ImGui.SameLine(0, U(10));
            if (ImGui.GetContentRegionAvail().X < english) ImGui.NewLine();
            else ImGui.SetCursorPosY(y + (bigHeight - ImGui.GetTextLineHeight()) / 2);
            MutedText(vault.EnglishName);
        }
        if (!vault.Available)
            Callout(IconInfo, "本機尚無此寶物庫區域；本機已存在的物品仍可勾選全域丟棄。", Warn, ImGui.GetContentRegionAvail().X);
    }

    private void RefreshSorted(TreasureVault vault)
    {
        if (ReferenceEquals(sortedSnapshot, vault.Items)) return;
        sortedSnapshot = vault.Items;
        sortedItems = vault.Items.OrderBy(i => i.Id == CleanupPolicy.DeepMapId ? 0 : CleanupPolicy.CanSelect(i) ? 1 : 2)
            .ThenBy(i => Array.IndexOf(Categories.All, i.Category)).ThenBy(i => i.Name).ToArray();
        sortedBadges = sortedItems.Select(BadgesOf).ToArray();
        Array.Clear(categoryCounts);
        categoryCounts[0] = sortedItems.Length;
        foreach (var item in sortedItems)
        {
            var index = Array.IndexOf(Categories.All, item.Category);
            if (index > 0) categoryCounts[index]++;
        }
        for (var i = 0; i < categoryLabels.Length; i++) categoryLabels[i] = $"{Categories.All[i]} {categoryCounts[i]}";
    }

    private static Badge BadgesOf(TreasureItem item)
    {
        var badges = Badge.None;
        if (item.Id == CleanupPolicy.DeepMapId) badges |= Badge.DeepMap;
        else if (!item.Available) badges |= Badge.Missing;
        else if (!item.Discardable) badges |= Badge.Indisposable;
        if (item.Sources.Length > 0 && item.Sources.All(s => s.StartsWith("FF14house-"))) badges |= Badge.Historical;
        if (item.Sources.Contains("手動新增")) badges |= Badge.Manual;
        if (item.Sources.Contains(LootDiscoveryCatalog.Source)) badges |= Badge.Discovered;
        if (item.Sources.Any(s => s.StartsWith("Community-observed-"))) badges |= Badge.Community;
        return badges;
    }

    private void DrawItems(TreasureViewState state, TreasureActions actions, TreasureVault vault)
    {
        RefreshSorted(vault);
        if (sortedItems.Length != vault.Items.Length) { sortedSnapshot = null; RefreshSorted(vault); }
        var width = ImGui.GetContentRegionAvail().X;
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(12, 8) * S);
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##search", "搜尋名稱 / 中文 / 英文 / 物品 ID", ref Search, 128);
        ImGui.PopStyleVar();

        var spacing = U(6);
        var x = 0f;
        for (var i = 0; i < Categories.All.Length; i++)
        {
            if (i > 0 && categoryCounts[i] == 0) continue;
            ChipFlow(ref x, width, ChipWidth(categoryLabels[i]), spacing);
            if (Chip(CategoryIds[i], categoryLabels[i], Category == i)) Category = i;
        }
        x += U(8); // small gap between categories and filters, same flow
        // 已勾選／未勾選 are mutually exclusive views of the same list.
        ChipFlow(ref x, width, ChipWidth("只看已勾選", IconCheck), spacing);
        if (Chip("filter.selected", "只看已勾選", SelectedOnly, Accent, IconCheck)) { SelectedOnly = !SelectedOnly; UnselectedOnly &= !SelectedOnly; }
        ChipFlow(ref x, width, ChipWidth("只看未勾選", IconSquare), spacing);
        if (Chip("filter.unselected", "只看未勾選", UnselectedOnly, Gold, IconSquare)) { UnselectedOnly = !UnselectedOnly; SelectedOnly &= !UnselectedOnly; }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("只列出還沒勾選、且可以勾選丟棄的物品。\n深層地圖、水晶與無法丟棄的物品不列入。");
        ChipFlow(ref x, width, ChipWidth("背包持有", IconBox), spacing);
        if (Chip("filter.inbag", "背包持有", inBagOnly, Sky, IconBox)) inBagOnly = !inBagOnly;
        ChipFlow(ref x, width, ChipWidth("只看自動補錄", IconDatabase), spacing);
        if (Chip("filter.discovered", "只看自動補錄", DiscoveredOnly, Violet, IconDatabase)) DiscoveredOnly = !DiscoveredOnly;

        var counts = inventoryCounts.Get(state.Slots);
        var query = Search.Trim();
        rows.Clear(); rowBadges.Clear();
        var category = Categories.All[Math.Clamp(Category, 0, Categories.All.Length - 1)];
        for (var i = 0; i < sortedItems.Length; i++)
        {
            var item = sortedItems[i];
            var selected = state.Selections.Contains(item.Id);
            if ((Category == 0 || item.Category == category) && (!SelectedOnly || selected) &&
                (!UnselectedOnly || !selected && CleanupPolicy.CanSelect(item)) &&
                (!inBagOnly || counts.GetValueOrDefault(item.Id) > 0) && (!DiscoveredOnly || (sortedBadges[i] & Badge.Discovered) != 0) &&
                (query.Length == 0 || item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                 item.EnglishName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                 item.ChineseName.Contains(query, StringComparison.OrdinalIgnoreCase) || item.Id.ToString().Contains(query)))
            { rows.Add(item); rowBadges.Add(sortedBadges[i]); }
        }

        var buttonHeight = ImGui.GetFrameHeight();
        var selectWidth = ButtonWidth(IconCheck, "勾選篩選結果");
        if (ActionButton("items.select", IconCheck, "勾選篩選結果", new(selectWidth, buttonHeight), Accent, true)) actions.Select(vault.Id, rows.ToArray(), true);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(BulkHint);
        ImGui.SameLine(0, U(8));
        var clearWidth = ButtonWidth(IconTimes, "取消篩選勾選");
        if (ActionButton("items.clear", IconTimes, "取消篩選勾選", new(clearWidth, buttonHeight), Bad, false)) actions.Select(vault.Id, rows.ToArray(), false);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(BulkHint);
        ImGui.SameLine(0, U(12));
        ImGui.AlignTextToFramePadding();
        MutedText($"顯示 {rows.Count} / {vault.Items.Length} 項 · 只影響篩選結果");

        if (!ImGui.BeginTable("items", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX,
            new Vector2(0, Math.Max(U(120), ImGui.GetContentRegionAvail().Y)))) return;
        ImGui.TableSetupColumn("丟棄", ImGuiTableColumnFlags.WidthFixed, U(44));
        ImGui.TableSetupColumn("物品", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("分類", ImGuiTableColumnFlags.WidthFixed, U(96));
        ImGui.TableSetupColumn("背包", ImGuiTableColumnFlags.WidthFixed, U(46));
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();
        // Uniform row height lets the clipper skip rows outside the scroll view.
        var rowHeight = ImGui.GetFrameHeight();
        var pillOffset = (rowHeight - PillSize("0").Y) / 2;
        var checkOffset = (rowHeight - rowHeight * .78f) / 2;
        var clipper = ImGui.ImGuiListClipper();
        clipper.Begin(rows.Count);
        while (clipper.Step())
            for (var row = clipper.DisplayStart; row < clipper.DisplayEnd; row++)
            {
                var item = rows[row];
                ImGui.PushID((int)item.Id);
                ImGui.TableNextRow(ImGuiTableRowFlags.None, rowHeight);
                ImGui.TableNextColumn();
                var y = ImGui.GetCursorPosY();
                ImGui.SetCursorPosY(y + checkOffset);
                var discard = state.Selections.Contains(item.Id);
                if (Check("##discard", ref discard, CleanupPolicy.CanSelect(item), "item.", item.Id)) actions.Select(vault.Id, [item], discard);
                ImGui.TableNextColumn();
                var chinese = Chinese(item);
                if (IconName(item.IconId, item.Name, discard ? Text : Vector4.Lerp(Text, Muted, .2f), y, rowHeight, chinese,
                    chinese is null ? 0 : BadgesWidth(rowBadges[row]))) ItemTooltip(item);
                DrawBadges(rowBadges[row], y + pillOffset);
                ImGui.TableNextColumn();
                ImGui.SetCursorPosY(y + pillOffset);
                Pill(item.Category, CategoryColor(item.Category));
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                var owned = counts.GetValueOrDefault(item.Id);
                ImGui.TextColored(owned > 0 ? Text : Alpha(Muted, .6f), owned.ToString());
                ImGui.PopID();
            }
        clipper.End();
        ImGui.Destroy(clipper);
        ImGui.EndTable();
    }

    // Badges sit on the name line so every row has the same height.
    private static readonly (Badge Flag, string Text, Vector4 Color)[] BadgeStyles =
    [
        (Badge.DeepMap, "固定保留", Accent), (Badge.Missing, "本機尚無此物品", Warn), (Badge.Indisposable, "不可丟棄 / 獨立物品欄", Muted),
        (Badge.Historical, "舊版實測；現版待核對", Muted), (Badge.Manual, "手動新增", Sky), (Badge.Community, "社群補錄", Gold),
        (Badge.Discovered, "庫內取得 · 已補錄", Violet),
    ];

    private static void DrawBadges(Badge badges, float y)
    {
        if (badges == Badge.None) return;
        foreach (var (flag, text, color) in BadgeStyles)
        {
            if ((badges & flag) == 0) continue;
            ImGui.SameLine(0, U(6));
            ImGui.SetCursorPosY(y);
            Pill(text, color);
        }
    }

    // Width the row's badges need after the name, so an optional Chinese name never pushes them out of the column.
    private static float BadgesWidth(Badge badges)
    {
        var width = 0f;
        if (badges != Badge.None)
            foreach (var (flag, text, _) in BadgeStyles)
                if ((badges & flag) != 0) width += PillSize(text).X + U(6);
        return width;
    }

    // Icon + name on one table row (uniform height for the clipper). Returns true when any part is hovered.
    // The Traditional Chinese name (0.1.11 bilingual names) follows in muted text when it fits with `reserve`
    // (the badges drawn after it); otherwise only the tooltip shows it.
    private static bool IconName(uint iconId, string name, Vector4 color, float rowY, float rowHeight, string? chinese = null, float reserve = 0)
    {
        var size = rowHeight - U(8);
        ImGui.SetCursorPosY(rowY + (rowHeight - size) / 2);
        ItemIcon(iconId, size);
        var hovered = ImGui.IsItemHovered();
        ImGui.SameLine(0, U(8));
        ImGui.SetCursorPosY(rowY);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(color, name);
        hovered |= ImGui.IsItemHovered();
        if (chinese is null) return hovered;
        ImGui.SameLine(0, U(8));
        if (ImGui.GetContentRegionAvail().X < ImGui.CalcTextSize(chinese).X + reserve) return hovered;
        ImGui.TextColored(Muted, chinese);
        return hovered || ImGui.IsItemHovered();
    }

    // Chinese name only when it adds something (an English/Japanese/... client shows a different name).
    private static string? Chinese(TreasureItem? item) =>
        item is { ChineseName.Length: > 0 } && item.ChineseName != item.Name ? item.ChineseName : null;

    private static void ItemTooltip(TreasureItem item)
    {
        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(U(360));
        ItemIcon(item.IconId, U(40));
        ImGui.SameLine(0, U(10));
        ImGui.BeginGroup();
        ImGui.TextColored(Accent, item.Name);
        if (Chinese(item) is { } chinese) ImGui.TextUnformatted(chinese);
        MutedText($"ID {item.Id}  ·  {item.EnglishName}");
        ImGui.EndGroup();
        ImGui.TextWrapped("來源：" + string.Join(" / ", item.Sources));
        if (item.Sources.Any(s => s.StartsWith("Community-observed-"))) ImGui.TextWrapped("社群補錄：經授權分享的庫內取得紀錄，按實際寶物庫歸類。");
        if (item.Sources.All(s => s.StartsWith("FF14house-"))) ImGui.TextWrapped("僅有 4.05 實測紀錄；現版掉落尚待實測核對。");
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    private static Vector4 CategoryColor(string category) => category switch
    {
        "素材" => Sky,
        "魔晶石" => Violet,
        "寵物" => Pink,
        "坐騎" => Gold,
        "樂譜" => Cyan,
        "家具" => Lime,
        "外觀／動作" => Pink,
        "裝備" => Warn,
        "消耗品" => Accent,
        "地圖" => Gold,
        "水晶" => Accent2,
        _ => Muted,
    };

    private void DrawPreview(TreasureViewState state, IReadOnlyDictionary<uint, TreasureItem> byId)
    {
        var width = ImGui.GetContentRegionAvail().X;
        var gap = U(10);
        var quantity = 0L;
        foreach (var slot in eligible) quantity += slot.Quantity;
        StatTile(IconTrash, "可丟棄", eligible.Count + " 疊", "共 " + quantity + " 個", Bad, (width - gap) / 2);
        ImGui.SameLine(0, gap);
        StatTile(IconShield, "已勾選但保留", blocked.Count + " 疊", "見下方原因", Warn, (width - gap) / 2);
        MutedWrapped(PreviewText);
        if (eligible.Count == 0) Callout(IconCheckCircle, "目前沒有符合條件的物品。", Accent, width);
        else if (ImGui.BeginTable("preview", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX))
        {
            ImGui.TableSetupColumn("位置", ImGuiTableColumnFlags.WidthFixed, U(130));
            ImGui.TableSetupColumn("物品", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("數量", ImGuiTableColumnFlags.WidthFixed, U(60));
            ImGui.TableHeadersRow();
            // Inventory snapshots are replaced on change, so labels are cached per snapshot.
            if (!ReferenceEquals(previewSlots, state.Slots)) { previewSlots = state.Slots; previewLabels.Clear(); }
            var rowHeight = ImGui.GetFrameHeight();
            var clipper = ImGui.ImGuiListClipper();
            clipper.Begin(eligible.Count);
            while (clipper.Step())
                for (var i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
                {
                    var slot = eligible[i];
                    if (!previewLabels.TryGetValue((slot.Bag, slot.Slot), out var label))
                    {
                        var item = byId.GetValueOrDefault(slot.ItemId);
                        previewLabels[(slot.Bag, slot.Slot)] = label = ($"背包 {slot.Bag + 1} / 格 {slot.Slot + 1}", "× " + slot.Quantity,
                            item?.Name ?? slot.ItemId.ToString(), item?.IconId ?? 0, Chinese(item));
                    }
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowHeight); ImGui.TableNextColumn();
                    var y = ImGui.GetCursorPosY();
                    ImGui.AlignTextToFramePadding();
                    MutedText(label.Position);
                    ImGui.TableNextColumn(); IconName(label.Icon, label.Name, Text, y, rowHeight, label.Chinese);
                    ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.TextColored(Bad, label.Quantity);
                }
            clipper.End();
            ImGui.Destroy(clipper);
            ImGui.EndTable();
        }
        if (blocked.Count == 0) return;
        ImGui.Dummy(new(0, U(4)));
        Eyebrow("已勾選但暫不丟棄", Warn);
        if (!ImGui.BeginTable("blocked", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX)) return;
        ImGui.TableSetupColumn("物品", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("數量", ImGuiTableColumnFlags.WidthFixed, U(60));
        ImGui.TableSetupColumn("原因", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableHeadersRow();
        var blockedHeight = ImGui.GetFrameHeight();
        foreach (var slot in blocked)
        {
            var item = byId.GetValueOrDefault(slot.ItemId);
            ImGui.TableNextRow(ImGuiTableRowFlags.None, blockedHeight); ImGui.TableNextColumn();
            IconName(item?.IconId ?? 0, item?.Name ?? slot.ItemId.ToString(), Text, ImGui.GetCursorPosY(), blockedHeight, Chinese(item));
            ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted("× " + slot.Quantity);
            ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.TextColored(Warn, CleanupPolicy.Describe(CleanupPolicy.BlockReason(slot, item, state.Selections)));
        }
        ImGui.EndTable();
    }

    private void DrawCustom(TreasureActions actions, TreasureVault vault)
    {
        var width = ImGui.GetContentRegionAvail().X;
        CardBegin(width);
        Eyebrow("補充物品到「" + vault.Name + "」");
        MutedWrapped("輸入至少兩個字的遊戲物品名稱，或完整物品 ID。全新物品預設保留；已在其他清單勾選的同一物品會共用勾選。");
        var buttonWidth = ButtonWidth(IconSearch, "搜尋");
        ImGui.SetNextItemWidth(CardInner - buttonWidth - U(8));
        var submit = ImGui.InputTextWithHint("##custom", "輸入遊戲名稱或 ID", ref CustomSearch, 128, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine(0, U(8));
        if (ActionButton("custom.search", IconSearch, "搜尋", new(buttonWidth, ImGui.GetFrameHeight()), Accent, true) || submit)
            customResults = actions.Search(CustomSearch);
        CardEnd();
        MutedText($"{customResults.Length} 筆結果（最多 80 筆）");
        if (customResults.Length == 0 || !ImGui.BeginTable("custom", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX)) return;
        ImGui.TableSetupColumn("物品", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("分類", ImGuiTableColumnFlags.WidthFixed, U(96));
        ImGui.TableSetupColumn("ID", ImGuiTableColumnFlags.WidthFixed, U(64));
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, U(92));
        ImGui.TableHeadersRow();
        foreach (var item in customResults)
        {
            ImGui.PushID((int)item.Id);
            var exists = vault.Items.Any(i => i.Id == item.Id);
            ImGui.TableNextRow(ImGuiTableRowFlags.None, ImGui.GetFrameHeight()); ImGui.TableNextColumn();
            if (IconName(item.IconId, item.Name, Text, ImGui.GetCursorPosY(), ImGui.GetFrameHeight(), Chinese(item))) ItemTooltip(item);
            ImGui.TableNextColumn(); ImGui.SetCursorPosY(ImGui.GetCursorPosY() + U(3)); Pill(item.Category, CategoryColor(item.Category));
            ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); MutedText(item.Id.ToString());
            ImGui.TableNextColumn();
            if (ActionButton("##add", exists ? IconCheck : IconPlus, exists ? "已加入" : "加入", new(U(84), ImGui.GetFrameHeight() * .9f), Accent, !exists, !exists))
                actions.AddCustom(vault.Id, item.Id);
            Mark("custom.add.", item.Id);
            ImGui.PopID();
        }
        ImGui.EndTable();
    }

    private void DrawDiscovery(TreasureViewState state, TreasureActions actions, TreasureVault vault, IReadOnlyDictionary<uint, TreasureItem> byId)
    {
        if (state.Discovery is not { } discovery) { MutedWrapped("自動補錄狀態尚未載入。"); return; }
        var width = ImGui.GetContentRegionAvail().X;
        CardBegin(width);
        var enabled = discovery.Enabled;
        if (ToggleLabel("discovery.enabled", "自動偵測庫內取得物品並補入清單", ref enabled)) actions.SetDiscovery?.Invoke(enabled);
        ImGui.PushStyleColor(ImGuiCol.Text, enabled ? Accent : Muted);
        ImGui.TextWrapped(discovery.Status);
        ImGui.PopStyleColor();
        ImGui.Separator();
        if (!vault.IsOutdoor)
        {
            var discardNew = discovery.DiscardNewByVault?.GetValueOrDefault(vault.Id) == true ? 1 : 0;
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("本庫新補錄預設");
            ImGui.SameLine(0, U(12));
            ImGui.PushID((int)vault.Id);
            if (Segmented("discovery.default", ref discardNew, KeepDiscard, KeepDiscardColors, U(190)))
                actions.SetDiscoveryDefault?.Invoke(vault.Id, discardNew == 1);
            ImGui.PopID();
            MutedWrapped("各庫獨立設定，只影響首次補錄且未設定過的物品；既有物品可在下方逐項調整。");
        }
        else MutedWrapped("外場寶箱無法從背包變化確認來源，不自動補錄；可在「補充物品」手動加入。");
        CardEnd();
        Callout(IconInfo, DiscoveryText, Sky, width);

        var records = discovery.Records.GetValueOrDefault(vault.Id);
        var observed = observationOrder.Get(records);
        if (!ReferenceEquals(datedSnapshot, observed))
        {
            datedSnapshot = observed;
            datedLabels = observed.Select(r => r.LastSeenUtc.ToLocalTime().ToString("MM-dd HH:mm:ss")).ToArray();
        }
        Eyebrow($"{vault.Name}  ·  已觀測 {records?.Count ?? 0} 種", Violet);
        if (records is null || records.Count == 0) { MutedWrapped("這份清單尚無補錄紀錄；進入對應寶物庫後開始取得物品即可。"); return; }
        if (!ImGui.BeginTable("discovery", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX,
            new Vector2(0, Math.Max(U(120), ImGui.GetContentRegionAvail().Y)))) return;
        ImGui.TableSetupColumn("物品", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("目前設定", ImGuiTableColumnFlags.WidthFixed, U(170));
        ImGui.TableSetupColumn("最近取得", ImGuiTableColumnFlags.WidthFixed, U(120));
        ImGui.TableSetupScrollFreeze(0, 1); ImGui.TableHeadersRow();
        var rowHeight = ImGui.GetFrameHeight();
        var pillOffset = (rowHeight - PillSize("0").Y) / 2;
        var clipper = ImGui.ImGuiListClipper();
        clipper.Begin(observed.Length);
        while (clipper.Step())
            for (var row = clipper.DisplayStart; row < clipper.DisplayEnd; row++)
            {
                var record = observed[row];
                var item = byId.GetValueOrDefault(record.ItemId);
                ImGui.PushID((int)record.ItemId);
                ImGui.TableNextRow(ImGuiTableRowFlags.None, rowHeight);
                ImGui.TableNextColumn();
                var y = ImGui.GetCursorPosY();
                if (IconName(item?.IconId ?? 0, item?.Name ?? record.ItemId.ToString(), Text, y, rowHeight, Chinese(item)) && item is not null) ItemTooltip(item);
                ImGui.TableNextColumn();
                if (item is not null && CleanupPolicy.CanSelect(item))
                {
                    var discard = state.Selections.Contains(item.Id) ? 1 : 0;
                    ImGui.SetCursorPosY(y + (rowHeight - ImGui.GetFrameHeight() * .9f) / 2);
                    if (Segmented("discovery.row", ref discard, KeepDiscard, KeepDiscardColors, U(160), probeId: item.Id))
                        actions.Select(vault.Id, [item], discard == 1);
                }
                else
                {
                    ImGui.SetCursorPosY(y + pillOffset);
                    Pill(item?.Id == CleanupPolicy.DeepMapId ? "固定保留" : item is null || !item.Available ? "本機無此物品" : "不可丟棄",
                        item?.Id == CleanupPolicy.DeepMapId ? Accent : Muted);
                }
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                MutedText(datedLabels[row]);
                ImGui.PopID();
            }
        clipper.End();
        ImGui.Destroy(clipper);
        ImGui.EndTable();
    }

    private static void DrawDetails(TreasureViewState state)
    {
        var width = ImGui.GetContentRegionAvail().X;
        CardBegin(width);
        Eyebrow("清單資訊");
        ImGui.TextWrapped($"清單更新：{state.Catalog.Updated}　·　國際服核對版本：{state.Catalog.ClientVersion}");
        MutedWrapped("來源：FFXIV Teamcraft、FFXIV Wiki、灰機維基與庫內取得補錄。名稱與 ID 使用本機遊戲資料核對；滑鼠停在物品上可看來源。清單無法保證涵蓋伺服器所有獎勵。");
        CardEnd();
        CardBegin(width);
        Eyebrow("執行規則");
        MutedWrapped("分庫清單只用於查找掉落；同一物品共用全域勾選，不限地點。每次只送出一筆丟棄，8 秒未確認背包數量減少便停止，不會自動重試。");
        CardEnd();
        Eyebrow("本次執行記錄（最新在上，最多 60 筆）", Accent);
        if (state.History.Length == 0) { MutedText("尚無執行記錄。"); return; }
        foreach (var line in state.History)
        {
            var split = line.IndexOf("  ", StringComparison.Ordinal);
            if (split > 0)
            {
                ImGui.TextColored(Muted, line[..split]);
                ImGui.SameLine(0, U(10));
                ImGui.TextWrapped(line[(split + 2)..]);
            }
            else ImGui.TextWrapped(line);
        }
    }
}
