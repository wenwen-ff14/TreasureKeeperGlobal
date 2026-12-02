using System.Numerics;
using Dalamud.Bindings.ImGui;
using TreasureKeeperGlobal.Core;
using static TreasureKeeperGlobal.Ui.Kit;

namespace TreasureKeeperGlobal.Ui;

public sealed record MapViewState(IReadOnlyList<TreasureMapItem> Maps, IReadOnlyList<BagSlot> Slots,
    bool Enabled, bool AutoConfirm, bool Available, bool Busy, string Status);
public sealed record MapActions(Action<bool> Enable, Action<bool> AutoConfirm, Action<uint, int, int> Place,
    Action<uint> Decipher, Action Cancel);

public sealed class MapView
{
    public string Search = "";
    public int Bar;
    public int Slot;
    public bool InBagOnly;
    private readonly InventoryCountCache inventoryCounts = new();
    private readonly List<TreasureMapItem> rows = new(40);
    private static readonly string Bars = string.Join('\0', Enumerable.Range(1, 10).Select(i => $"快捷欄 {i}")
        .Concat(Enumerable.Range(1, 8).Select(i => $"十字快捷欄 {i}"))) + '\0';
    private static readonly string StandardSlots = string.Join('\0', Enumerable.Range(1, 12).Select(i => $"第 {i} 格")) + '\0';
    private static readonly string CrossSlots = string.Join('\0', Enumerable.Range(1, 16).Select(i => $"第 {i} 格")) + '\0';

    public void Draw(MapViewState state, MapActions actions)
    {
        var width = ImGui.GetContentRegionAvail().X;
        var counts = inventoryCounts.Get(state.Slots);
        DrawHeader(state, actions, width);

        var owned = 0L;
        foreach (var map in state.Maps) owned += counts.GetValueOrDefault(map.Id);
        var gap = U(10);
        var tile = (width - gap * 2) / 3;
        StatTile(IconLayers, "本機可辨識寶圖", state.Maps.Count + " 種", "FilterGroup 18", Gold, tile);
        ImGui.SameLine(0, gap);
        StatTile(IconBox, "背包持有", owned + " 張", null, Sky, tile);
        ImGui.SameLine(0, gap);
        StatTile(IconKeyboard, "目標格子", Bar < 10 ? $"快捷欄 {Bar + 1}" : $"十字 {Bar - 9}", $"第 {Slot + 1} 格", Accent, tile);
        ImGui.Dummy(new(0, U(2)));

        CardBegin(width);
        Eyebrow("放入快捷欄", Gold);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("目標快捷欄");
        ImGui.SameLine(0, U(8));
        ImGui.SetNextItemWidth(U(170));
        if (ImGui.Combo("##bar", ref Bar, Bars)) Slot = Math.Min(Slot, Bar < 10 ? 11 : 15);
        Mark("map.bar");
        ImGui.SameLine(0, U(20));
        ImGui.TextUnformatted("格子");
        ImGui.SameLine(0, U(8));
        ImGui.SetNextItemWidth(U(110));
        ImGui.Combo("##slot", ref Slot, Bar < 10 ? StandardSlots : CrossSlots);
        Mark("map.slot");
        MutedWrapped(SlotNote);
        CardEnd();

        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(12, 8) * S);
        ImGui.SetNextItemWidth(width - ChipWidth("只看背包持有", IconBox) - U(10));
        ImGui.InputTextWithHint("##mapSearch", "搜尋地圖名稱 / 物品 ID", ref Search, 128);
        ImGui.PopStyleVar();
        ImGui.SameLine(0, U(10));
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + U(3));
        if (Chip("map.inbag", "只看背包持有", InBagOnly, Sky, IconBox)) InBagOnly = !InBagOnly;

        var query = Search.Trim();
        rows.Clear();
        foreach (var map in state.Maps)
            if ((!InBagOnly || counts.GetValueOrDefault(map.Id) > 0) &&
                (query.Length == 0 || map.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || map.Id.ToString().Contains(query)))
                rows.Add(map);
        MutedText($"顯示 {rows.Count} 種 · 未持有的地圖也可先放入快捷欄 · /tmapglobal 開啟此視窗");
        if (!ImGui.BeginTable("maps", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX,
            new Vector2(0, Math.Max(U(120), ImGui.GetContentRegionAvail().Y)))) return;
        ImGui.TableSetupColumn("地圖", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("背包", ImGuiTableColumnFlags.WidthFixed, U(46));
        ImGui.TableSetupColumn("快捷欄", ImGuiTableColumnFlags.WidthFixed, U(112));
        ImGui.TableSetupColumn("解讀", ImGuiTableColumnFlags.WidthFixed, U(84));
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();
        var buttonHeight = ImGui.GetFrameHeight() * .9f;
        var rowHeight = buttonHeight + U(6);
        var iconSize = rowHeight - U(8);
        foreach (var map in rows)
        {
            ImGui.PushID((int)map.Id);
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowHeight); ImGui.TableNextColumn();
            var y = ImGui.GetCursorPosY();
            ImGui.SetCursorPosY(y + (rowHeight - iconSize) / 2);
            ItemIcon(map.IconId, iconSize);
            var iconHovered = ImGui.IsItemHovered();
            ImGui.SameLine(0, U(8));
            ImGui.SetCursorPosY(y + U(3));
            ImGui.AlignTextToFramePadding();
            var count = counts.GetValueOrDefault(map.Id);
            ImGui.TextColored(count > 0 ? Text : Vector4.Lerp(Text, Muted, .3f), map.Name);
            if (iconHovered || ImGui.IsItemHovered()) ImGui.SetTooltip($"物品 ID {map.Id}\n也可使用指令 /tmapglobal {map.Id}");
            if (map.Id == CleanupPolicy.DeepMapId) { ImGui.SameLine(0, U(6)); Pill("固定保留", Accent); }
            ImGui.TableNextColumn();
            ImGui.SetCursorPosY(y + U(3));
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(count > 0 ? Gold : Alpha(Muted, .6f), count.ToString());
            ImGui.TableNextColumn();
            ImGui.SetCursorPosY(y + U(3));
            if (ActionButton("##place", IconKeyboard, "放入空格", new(U(104), buttonHeight), Sky, false, !state.Busy))
                actions.Place(map.Id, Bar, Slot);
            Mark("map.place.", map.Id);
            ImGui.TableNextColumn();
            ImGui.SetCursorPosY(y + U(3));
            var canDecipher = state.Enabled && state.Available && count > 0;
            if (ActionButton("##decipher", IconMagic, state.Busy ? "重試" : "解讀", new(U(76), buttonHeight), Gold, true, canDecipher))
                actions.Decipher(map.Id);
            Mark("map.decipher.", map.Id);
            ImGui.PopID();
        }
        ImGui.EndTable();
    }

    private static void DrawHeader(MapViewState state, MapActions actions, float width)
    {
        CardBegin(width, Surface);
        var top = ImGui.GetCursorScreenPos();
        var logo = U(46);
        Logo(IconMap, logo, Gold, Accent);
        ImGui.SameLine(0, U(12));
        ImGui.BeginGroup();
        Eyebrow("MAP TOOLS", Gold);
        Big("地圖快捷解讀", 1.3f);
        ImGui.EndGroup();
        var after = ImGui.GetCursorScreenPos();
        var (label, color) = state.Busy ? ("解讀中", Warn) : !state.Available ? ("暫不可用", Bad) : state.Enabled ? ("待命", Accent) : ("已關閉", Muted);
        var buttonHeight = ImGui.GetFrameHeight() * 1.1f;
        var cancelWidth = ButtonWidth(IconTimes, "取消本次操作");
        var pill = PillSize(label, true);
        var right = top.X + CardInner;
        PillAt(new(right - cancelWidth - U(10) - pill.X, top.Y + (logo - pill.Y) / 2), label, color, true);
        ImGui.SetCursorScreenPos(new(right - cancelWidth, top.Y + (logo - buttonHeight) / 2));
        if (ActionButton("map.cancel", IconTimes, "取消本次操作", new(cancelWidth, buttonHeight), Bad, false, state.Busy)) actions.Cancel();
        ImGui.SetCursorScreenPos(after + new Vector2(0, U(4)));
        ImGui.PushStyleColor(ImGuiCol.Text, state.Busy ? Warn : Text);
        ImGui.TextWrapped(state.Status);
        ImGui.PopStyleColor();
        var enabled = state.Enabled;
        if (ToggleLabel("map.enable", "啟用快捷解讀", ref enabled, state.Available)) actions.Enable(enabled);
        ImGui.SameLine(0, U(24));
        var confirm = state.AutoConfirm;
        if (ToggleLabel("map.confirm", "自動確認本次解讀", ref confirm, state.Available)) actions.AutoConfirm(confirm);
        var line = ImGui.GetCursorScreenPos() + new Vector2(0, U(4));
        ImGui.GetWindowDrawList().AddLine(line, line + new Vector2(CardInner, 0), U32(Border));
        ImGui.SetCursorScreenPos(line + new Vector2(0, U(8)));
        Icon(IconInfo, Sky);
        ImGui.SameLine(0, U(8));
        ImGui.PushStyleColor(ImGuiCol.Text, Vector4.Lerp(Text, Sky, .35f));
        ImGui.TextWrapped(HowTo);
        ImGui.PopStyleColor();
        CardEnd(U(8));
    }

    private static readonly string SlotNote = NoBreak("只寫入所選空格；已有內容的格子不會覆蓋。沿用遊戲的共用／職業快捷欄設定，不寫入PvP快捷欄。");
    private static readonly string HowTo =NoBreak("選擇快捷欄空格並放入地圖，之後按該快捷鍵即可解讀並自動確認。地圖需在一般背包、角色停止移動且非戰鬥；已有解讀中的寶圖時會停止，每次按鍵只解讀一張。卡住可再按同一快捷鍵立即重試；深層地圖仍固定保留，但可按鍵解讀。");
}
