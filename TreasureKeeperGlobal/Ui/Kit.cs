using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace TreasureKeeperGlobal.Ui;

// 0.2.0 app-style design kit (user request: 參考現代美術設計). Dark layered surfaces, rounded cards,
// pill badges, filter chips, segmented controls and toggles drawn on the ImGui draw list.
// Shared by the in-game windows and the offline UiPreview renderer, so it only depends on ImGui.
public static class Kit
{
    // ---------- palette ----------
    public static readonly Vector4 Bg = Rgb(0x0F1217), Surface = Rgb(0x171B23), Surface2 = Rgb(0x1F2431), Surface3 = Rgb(0x283042),
        Border = Rgb(0x2B3243), Text = Rgb(0xE8EAF2), Muted = Rgb(0x8E95A8), Accent = Rgb(0x34D3A6), Accent2 = Rgb(0x2BA8D9),
        Gold = Rgb(0xF4C152), Warn = Rgb(0xFBBF24), Bad = Rgb(0xF87171), Violet = Rgb(0xA78BFA), Sky = Rgb(0x60A5FA),
        Pink = Rgb(0xF472B6), Lime = Rgb(0x4ADE80), Cyan = Rgb(0x22D3EE), White = new(1, 1, 1, 1), Ink = Rgb(0x07130F);

    public static Vector4 Rgb(int hex, float a = 1) => new(((hex >> 16) & 255) / 255f, ((hex >> 8) & 255) / 255f, (hex & 255) / 255f, a);
    public static Vector4 Alpha(Vector4 c, float a) => c with { W = a };
    public static uint U32(Vector4 c) => ImGui.GetColorU32(c);
    public static float S => ImGui.GetFontSize() / 17f;
    public static float U(float size) => size * S;
    private static ImDrawListPtr DL => ImGui.GetWindowDrawList();

    // Each map family keeps one colour across the sidebar, headers and chips.
    public static Vector4 GradeColor(string map) => map switch
    {
        _ when map.StartsWith("G18") => Gold,
        _ when map.StartsWith("G17") => Lime,
        _ when map.StartsWith("G15") => Cyan,
        _ when map.StartsWith("G14") => Warn,
        _ when map.StartsWith("G12") => Pink,
        _ when map.StartsWith("G10") => Accent,
        _ when map.StartsWith("深層") => Violet,
        _ => Sky,
    };

    // ---------- icons (FontAwesome solid code points; drawn only when the host provides the icon font) ----------
    public static Func<IDisposable>? IconFont { get; set; }
    public const string IconGem = "", IconPlay = "", IconStop = "", IconMap = "", IconTrash = "",
        IconCheck = "", IconCheckCircle = "", IconWarn = "", IconInfo = "", IconSearch = "",
        IconList = "", IconEye = "", IconPlus = "", IconDatabase = "", IconHistory = "",
        IconPin = "", IconBox = "", IconBolt = "", IconLayers = "", IconKeyboard = "",
        IconMagic = "", IconTimes = "", IconFilter = "", IconShield = "", IconStar = "", IconSquare = "",
        // 0.1.11 discard profiles (Global): copy / rename.
        IconCopy = "\uf0c5", IconPen = "\uf304";

    public static Vector2 IconSize(string icon)
    {
        if (IconFont is null) return new(ImGui.GetFontSize() * 0.9f, ImGui.GetFontSize());
        using (IconFont()) return ImGui.CalcTextSize(icon);
    }

    public static void IconAt(Vector2 pos, string icon, Vector4 color)
    {
        if (IconFont is null) { DL.AddCircleFilled(pos + new Vector2(U(7), U(9)), U(3), U32(color)); return; }
        using (IconFont()) DL.AddText(pos, U32(color), icon);
    }

    public static void Icon(string icon, Vector4 color)
    {
        var pos = ImGui.GetCursorScreenPos();
        var size = IconSize(icon);
        IconAt(pos + new Vector2(0, (ImGui.GetTextLineHeight() - size.Y) / 2), icon, color);
        ImGui.Dummy(new(size.X, ImGui.GetTextLineHeight()));
    }

    // ---------- game item icons ----------
    // In game: Dalamud's shared texture cache (ITextureProvider.GetFromGameIcon(...).GetWrapOrEmpty()).
    // Textures are shared across plugins, loaded off the main thread and released after going unused;
    // nothing is created or disposed here. Item icons are 40×40 DXT1 (~0.9 KB each in the TW client),
    // and callers only draw them for rows the list clipper keeps on screen.
    public static Func<uint, ImTextureID>? ItemIconTexture { get; set; }

    public static void ItemIcon(uint iconId, float size)
    {
        var pos = ImGui.GetCursorScreenPos();
        var max = pos + new Vector2(size, size);
        var rounding = U(5);
        if (iconId != 0 && ItemIconTexture is { } texture)
        {
            DL.AddImageRounded(texture(iconId), pos, max, Vector2.Zero, Vector2.One, U32(White), rounding);
            DL.AddRect(pos, max, U32(Alpha(Border, .9f)), rounding);
        }
        else DL.AddRectFilled(pos, max, U32(Surface3), rounding);
        ImGui.Dummy(new(size, size));
    }

    // ---------- test probe: the offline renderer clicks widgets by name, never by fixed pixels ----------
    public static Dictionary<string, (Vector2 Min, Vector2 Max)>? Probe { get; set; }
    public static void Mark(string id) { if (Probe is not null) Probe[id] = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax()); }
    public static void Mark(string prefix, uint id) { if (Probe is not null) Probe[prefix + id] = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax()); }

    // ---------- theme ----------
    public readonly struct ThemeScope(int colors, int vars) : IDisposable
    {
        public void Dispose() { ImGui.PopStyleVar(vars); ImGui.PopStyleColor(colors); }
    }

    public static ThemeScope PushTheme()
    {
        var s = S;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(16, 14) * s);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 12 * s);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1f);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(10, 6) * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(10, 8) * s);
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(8, 7) * s);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 8 * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 12 * s);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 10 * s);
        ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, 8 * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarRounding, 8 * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 10 * s);
        var colors = 0;
        void C(ImGuiCol col, Vector4 value) { ImGui.PushStyleColor(col, value); colors++; }
        C(ImGuiCol.WindowBg, Bg); C(ImGuiCol.ChildBg, Alpha(Bg, 0)); C(ImGuiCol.PopupBg, Surface2); C(ImGuiCol.Border, Border);
        C(ImGuiCol.TitleBg, Surface); C(ImGuiCol.TitleBgActive, Surface); C(ImGuiCol.TitleBgCollapsed, Surface);
        C(ImGuiCol.Text, Text); C(ImGuiCol.TextDisabled, Muted);
        C(ImGuiCol.FrameBg, Surface2); C(ImGuiCol.FrameBgHovered, Surface3); C(ImGuiCol.FrameBgActive, Surface3);
        C(ImGuiCol.Button, Surface2); C(ImGuiCol.ButtonHovered, Surface3); C(ImGuiCol.ButtonActive, Alpha(Accent, .45f));
        C(ImGuiCol.Header, Alpha(Accent, .18f)); C(ImGuiCol.HeaderHovered, Alpha(Accent, .26f)); C(ImGuiCol.HeaderActive, Alpha(Accent, .36f));
        C(ImGuiCol.CheckMark, Accent); C(ImGuiCol.SliderGrab, Accent); C(ImGuiCol.SliderGrabActive, Accent2);
        C(ImGuiCol.Separator, Border); C(ImGuiCol.ScrollbarBg, Alpha(Bg, 0)); C(ImGuiCol.ScrollbarGrab, Surface3);
        C(ImGuiCol.ScrollbarGrabHovered, Alpha(Accent, .5f)); C(ImGuiCol.ScrollbarGrabActive, Accent);
        C(ImGuiCol.TableHeaderBg, Surface2); C(ImGuiCol.TableBorderLight, Alpha(Border, .7f)); C(ImGuiCol.TableBorderStrong, Border);
        C(ImGuiCol.TableRowBg, Alpha(Bg, 0)); C(ImGuiCol.TableRowBgAlt, Alpha(Surface2, .45f));
        C(ImGuiCol.TextSelectedBg, Alpha(Accent, .35f)); C(ImGuiCol.PlotHistogram, Accent);
        C(ImGuiCol.ResizeGrip, Alpha(Accent, .15f)); C(ImGuiCol.ResizeGripHovered, Alpha(Accent, .5f)); C(ImGuiCol.ResizeGripActive, Accent);
        C(ImGuiCol.NavHighlight, Accent);
        return new(colors, 12);
    }

    // ---------- text ----------
    public static void Big(string text, float scale, Vector4? color = null)
    {
        ImGui.SetWindowFontScale(scale);
        ImGui.TextColored(color ?? Text, text);
        ImGui.SetWindowFontScale(1f);
    }

    public static void MutedText(string text) => ImGui.TextColored(Muted, text);

    // ImGui wraps only at ASCII spaces, so a space inside a CJK sentence forces an early break.
    // Constant paragraphs use no-break spaces and wrap at the column edge instead.
    public static string NoBreak(string text) => text.Replace(' ', ' ');

    public static float ToggleWidth(string label) => ImGui.GetFrameHeight() * .82f * 1.85f + U(8) + ImGui.CalcTextSize(label).X;

    public static string GradeLabel(string map) => map == "深層地圖" ? "深層" : map;

    public static void MutedWrapped(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Muted);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    // Section label. Kept at the native font size: scaled-down bitmap glyphs look blurry in game.
    public static void Eyebrow(string text, Vector4? color = null) => ImGui.TextColored(color ?? Muted, text);

    // ---------- badges ----------
    public static Vector2 PillSize(string text, bool dot = false)
    {
        var size = ImGui.CalcTextSize(text);
        return new(size.X + U(16) + (dot ? U(13) : 0), size.Y + U(4));
    }

    public static void PillAt(Vector2 pos, string text, Vector4 color, bool dot = false)
    {
        var size = PillSize(text, dot);
        DL.AddRectFilled(pos, pos + size, U32(Alpha(color, .15f)), size.Y / 2);
        var x = pos.X + U(8);
        if (dot) { DL.AddCircleFilled(new(x + U(3.5f), pos.Y + size.Y / 2), U(3.5f), U32(color)); x += U(13); }
        DL.AddText(new(x, pos.Y + U(2)), U32(color), text);
    }

    public static void Pill(string text, Vector4 color, bool dot = false)
    {
        var pos = ImGui.GetCursorScreenPos();
        PillAt(pos, text, color, dot);
        ImGui.Dummy(PillSize(text, dot));
    }

    public static void ProgressLine(float fraction, float width, float height, Vector4 color)
    {
        var pos = ImGui.GetCursorScreenPos();
        ProgressAt(pos, fraction, width, height, color);
        ImGui.Dummy(new(width, height));
    }

    public static void ProgressAt(Vector2 pos, float fraction, float width, float height, Vector4 color)
    {
        DL.AddRectFilled(pos, pos + new Vector2(width, height), U32(Surface3), height / 2);
        var w = Math.Clamp(fraction, 0, 1) * width;
        if (w > 0.5f) DL.AddRectFilled(pos, pos + new Vector2(Math.Max(w, height), height), U32(color), height / 2);
    }

    // ---------- cards: content on channel 1, rounded surface behind it on channel 0 ----------
    private static readonly Stack<(Vector2 Start, float Width, Vector4 Fill, Vector4 Edge, Vector4? Bar)> Cards = new();
    public static float CardPad => U(14);
    public static float CardInner => Cards.Peek().Width - CardPad * 2 - (Cards.Peek().Bar is null ? 0 : U(4));

    public static void CardBegin(float width, Vector4? fill = null, Vector4? edge = null, Vector4? bar = null)
    {
        DL.ChannelsSplit(2); DL.ChannelsSetCurrent(1);
        var start = ImGui.GetCursorScreenPos();
        Cards.Push((start, width, fill ?? Surface, edge ?? Border, bar));
        ImGui.SetCursorScreenPos(start + new Vector2(CardPad + (bar is null ? 0 : U(4)), CardPad));
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + CardInner);
    }

    public static void CardEnd(float gap = -1)
    {
        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        var (start, width, fill, edge, bar) = Cards.Pop();
        var max = new Vector2(start.X + width, ImGui.GetItemRectMax().Y + CardPad);
        DL.ChannelsSetCurrent(0);
        DL.AddRectFilled(start, max, U32(fill), U(12));
        DL.AddRect(start, max, U32(edge), U(12));
        if (bar is { } accent) DL.AddRectFilled(start + new Vector2(0, U(10)), new(start.X + U(4), max.Y - U(10)), U32(accent), U(2));
        DL.ChannelsMerge();
        ImGui.SetCursorScreenPos(new(start.X, max.Y));
        ImGui.Dummy(new(width, gap < 0 ? U(10) : gap));
    }

    // Tinted note with an icon and wrapped text.
    public static void Callout(string icon, string text, Vector4 color, float width)
    {
        CardBegin(width, Alpha(color, .08f), Alpha(color, .30f), color);
        Icon(icon, color);
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Text, Vector4.Lerp(Text, color, .25f));
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
        CardEnd(U(8));
    }

    // ---------- interactive widgets ----------
    public static bool ActionButton(string id, string? icon, string label, Vector2 size, Vector4 color, bool filled, bool enabled = true)
    {
        var pos = ImGui.GetCursorScreenPos();
        ImGui.BeginDisabled(!enabled);
        var clicked = ImGui.InvisibleButton(id, size);
        ImGui.EndDisabled();
        Mark(id);
        var hover = enabled && ImGui.IsItemHovered();
        var active = enabled && ImGui.IsItemActive();
        var r = Math.Min(U(10), size.Y / 2);
        if (filled && enabled)
        {
            // Opaque horizontal gradient with matching rounded caps (no alpha overlap bands).
            var start = active ? Vector4.Lerp(color, Ink, .18f) : hover ? Vector4.Lerp(color, White, .12f) : color;
            var end = Vector4.Lerp(start, Ink, .14f) with { W = 1 };
            DL.AddRectFilled(pos, pos + new Vector2(r * 2, size.Y), U32(start), r);
            DL.AddRectFilled(pos + new Vector2(size.X - r * 2, 0), pos + size, U32(end), r);
            DL.AddRectFilledMultiColor(pos + new Vector2(r, 0), pos + new Vector2(size.X - r, size.Y), U32(start), U32(end), U32(end), U32(start));
        }
        else
        {
            DL.AddRectFilled(pos, pos + size, U32(hover ? Surface3 : Surface2), r);
            DL.AddRect(pos, pos + size, U32(hover ? Alpha(color, .7f) : Border), r);
        }
        var fg = !enabled ? Alpha(Muted, .55f) : filled ? Ink : Text;
        var iconSize = icon is null ? Vector2.Zero : IconSize(icon);
        var textSize = label.Length > 0 ? ImGui.CalcTextSize(label) : Vector2.Zero;
        var gap = icon is not null && label.Length > 0 ? U(7) : 0;
        var x = pos.X + (size.X - iconSize.X - gap - textSize.X) / 2;
        if (icon is not null) IconAt(new(x, pos.Y + (size.Y - iconSize.Y) / 2), icon, filled || !enabled ? fg : color);
        if (label.Length > 0) DL.AddText(new(x + iconSize.X + gap, pos.Y + (size.Y - textSize.Y) / 2), U32(fg), label);
        return clicked && enabled;
    }

    public static float ButtonWidth(string? icon, string label) =>
        ImGui.CalcTextSize(label).X + (icon is null ? 0 : IconSize(icon).X + U(7)) + U(28);

    public static bool Toggle(string id, ref bool value, bool enabled = true)
    {
        var h = ImGui.GetFrameHeight() * .82f;
        var w = h * 1.85f;
        var pos = ImGui.GetCursorScreenPos();
        ImGui.BeginDisabled(!enabled);
        var clicked = ImGui.InvisibleButton(id, new(w, h));
        ImGui.EndDisabled();
        Mark(id);
        clicked &= enabled;
        if (clicked) value = !value;
        var hover = enabled && ImGui.IsItemHovered();
        var track = !enabled ? Surface2 : value ? (hover ? Vector4.Lerp(Accent, White, .12f) : Accent) : hover ? Surface3 : Surface2;
        DL.AddRectFilled(pos, pos + new Vector2(w, h), U32(track), h / 2);
        if (!value) DL.AddRect(pos, pos + new Vector2(w, h), U32(Border), h / 2);
        var knob = h / 2 - U(2.5f);
        DL.AddCircleFilled(new(value ? pos.X + w - h / 2 : pos.X + h / 2, pos.Y + h / 2), knob, U32(enabled ? White : Muted));
        return clicked;
    }

    // Toggle followed by a label on the same line; the label is part of the click target.
    public static bool ToggleLabel(string id, string label, ref bool value, bool enabled = true)
    {
        var changed = Toggle(id, ref value, enabled);
        ImGui.SameLine(0, U(8));
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(enabled ? Text : Muted, label);
        if (enabled && ImGui.IsItemClicked()) { value = !value; changed = true; }
        return changed;
    }

    // Rounded checkbox: filled accent with an ink tick when checked.
    public static bool Check(string id, ref bool value, bool enabled = true, string? probe = null, uint probeId = 0)
    {
        var size = ImGui.GetFrameHeight() * .78f;
        var pos = ImGui.GetCursorScreenPos();
        ImGui.BeginDisabled(!enabled);
        var clicked = ImGui.InvisibleButton(id, new(size, size)) && enabled;
        ImGui.EndDisabled();
        if (probe is not null) Mark(probe, probeId);
        if (clicked) value = !value;
        var hover = enabled && ImGui.IsItemHovered();
        var r = U(5);
        var fill = !enabled ? Alpha(value ? Accent : Surface3, .35f) : value ? (hover ? Vector4.Lerp(Accent, White, .12f) : Accent) : hover ? Surface3 : Surface2;
        DL.AddRectFilled(pos, pos + new Vector2(size, size), U32(fill), r);
        if (!value) DL.AddRect(pos, pos + new Vector2(size, size), U32(enabled ? (hover ? Alpha(Accent, .7f) : Border) : Alpha(Border, .5f)), r, ImDrawFlags.None, U(1.2f));
        if (value)
        {
            var t = U(2.1f);
            var a = pos + new Vector2(size * .24f, size * .52f);
            var b = pos + new Vector2(size * .43f, size * .70f);
            var c = pos + new Vector2(size * .76f, size * .32f);
            DL.AddLine(a, b, U32(enabled ? Ink : Alpha(Ink, .6f)), t);
            DL.AddLine(b, c, U32(enabled ? Ink : Alpha(Ink, .6f)), t);
        }
        return clicked;
    }

    public static float ChipWidth(string label, string? icon = null) =>
        ImGui.CalcTextSize(label).X + U(22) + (icon is null ? 0 : IconSize(icon).X + U(6));

    public static bool Chip(string id, string label, bool active, Vector4? tint = null, string? icon = null)
    {
        var color = tint ?? Accent;
        var size = new Vector2(ChipWidth(label, icon), ImGui.GetFrameHeight() * .88f);
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        Mark(id);
        var hover = ImGui.IsItemHovered();
        DL.AddRectFilled(pos, pos + size, U32(active ? Alpha(color, hover ? .26f : .18f) : hover ? Surface3 : Surface2), size.Y / 2);
        DL.AddRect(pos, pos + size, U32(active ? Alpha(color, .65f) : Border), size.Y / 2);
        var fg = active ? color : hover ? Text : Muted;
        var x = pos.X + U(11);
        var textY = pos.Y + (size.Y - ImGui.GetTextLineHeight()) / 2;
        if (icon is not null) { IconAt(new(x, textY), icon, fg); x += IconSize(icon).X + U(6); }
        DL.AddText(new(x, textY), U32(fg), label);
        return clicked;
    }

    // Wraps chips onto new lines inside the current width.
    public static void ChipFlow(ref float x, float width, float chipWidth, float spacing)
    {
        if (x > 0 && x + chipWidth > width) x = 0;
        else if (x > 0) ImGui.SameLine(0, spacing);
        x += chipWidth + spacing;
    }

    // Segmented control; colours per segment so "keep" and "discard" read at a glance.
    public static bool Segmented(string id, ref int value, string[] labels, Vector4[] colors, float width, bool enabled = true, uint probeId = 0)
    {
        var h = ImGui.GetFrameHeight() * .9f;
        var pos = ImGui.GetCursorScreenPos();
        var segment = width / labels.Length;
        DL.AddRectFilled(pos, pos + new Vector2(width, h), U32(Surface2), h / 2);
        DL.AddRect(pos, pos + new Vector2(width, h), U32(Border), h / 2);
        var changed = false;
        for (var i = 0; i < labels.Length; i++)
        {
            ImGui.SetCursorScreenPos(pos + new Vector2(segment * i, 0));
            ImGui.PushID(i);
            ImGui.BeginDisabled(!enabled);
            var clicked = ImGui.InvisibleButton(id, new(segment, h)) && enabled;
            ImGui.EndDisabled();
            ImGui.PopID();
            if (Probe is not null) Probe[id + (probeId == 0 ? "" : "." + probeId) + "." + i] = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            var hover = enabled && ImGui.IsItemHovered();
            var min = pos + new Vector2(segment * i + U(2), U(2));
            var max = pos + new Vector2(segment * (i + 1) - U(2), h - U(2));
            if (value == i) DL.AddRectFilled(min, max, U32(enabled ? colors[i] : Surface3), (h - U(4)) / 2);
            else if (hover) DL.AddRectFilled(min, max, U32(Surface3), (h - U(4)) / 2);
            var text = ImGui.CalcTextSize(labels[i]);
            DL.AddText(new(pos.X + segment * i + (segment - text.X) / 2, pos.Y + (h - text.Y) / 2),
                U32(value == i ? (enabled ? Ink : Muted) : hover ? Text : Muted), labels[i]);
            if (clicked && value != i) { value = i; changed = true; }
        }
        ImGui.SetCursorScreenPos(pos);
        ImGui.Dummy(new(width, h));
        return changed;
    }

    // Pill-shaped navigation tabs that wrap when the content column is narrow.
    public static bool NavTabs(string id, ref int value, string[] labels, string[] icons, string?[]? badges = null)
    {
        var width = ImGui.GetContentRegionAvail().X;
        var h = ImGui.GetFrameHeight() * 1.05f;
        var spacing = U(6);
        var x = 0f;
        var changed = false;
        for (var i = 0; i < labels.Length; i++)
        {
            var badge = badges?[i];
            var badgeWidth = badge is null ? 0 : PillSize(badge).X + U(6);
            var w = ImGui.CalcTextSize(labels[i]).X + IconSize(icons[i]).X + U(32) + badgeWidth;
            ChipFlow(ref x, width, w, spacing);
            var pos = ImGui.GetCursorScreenPos();
            ImGui.PushID(i);
            var clicked = ImGui.InvisibleButton(id, new(w, h));
            ImGui.PopID();
            if (Probe is not null) Probe[id + "." + i] = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            var hover = ImGui.IsItemHovered();
            var selected = value == i;
            if (selected) DL.AddRectFilled(pos, pos + new Vector2(w, h), U32(Alpha(Accent, .16f)), h / 2);
            else if (hover) DL.AddRectFilled(pos, pos + new Vector2(w, h), U32(Surface2), h / 2);
            var fg = selected ? Accent : hover ? Text : Muted;
            var iconSize = IconSize(icons[i]);
            IconAt(new(pos.X + U(12), pos.Y + (h - iconSize.Y) / 2), icons[i], fg);
            var text = ImGui.CalcTextSize(labels[i]);
            var tx = pos.X + U(18) + iconSize.X;
            DL.AddText(new(tx, pos.Y + (h - text.Y) / 2), U32(selected ? Text : fg), labels[i]);
            if (badge is not null)
                PillAt(new(tx + text.X + U(6), pos.Y + (h - PillSize(badge).Y) / 2), badge, selected ? Accent : Muted);
            if (clicked && !selected) { value = i; changed = true; }
        }
        return changed;
    }

    // Small stat tile: tinted icon, value, caption.
    public static void StatTile(string icon, string caption, string value, string? sub, Vector4 color, float width)
    {
        var pos = ImGui.GetCursorScreenPos();
        var line = ImGui.GetTextLineHeight();
        var h = line * 2 + U(16);
        DL.AddRectFilled(pos, pos + new Vector2(width, h), U32(Surface), U(12));
        DL.AddRect(pos, pos + new Vector2(width, h), U32(Border), U(12));
        var circle = Math.Min(U(32), h - U(14));
        var c = pos + new Vector2(U(11) + circle / 2, h / 2);
        DL.AddCircleFilled(c, circle / 2, U32(Alpha(color, .16f)));
        var iconSize = IconSize(icon);
        IconAt(c - iconSize / 2, icon, color);
        var tx = pos.X + U(11) + circle + U(10);
        DL.PushClipRect(pos, pos + new Vector2(width - U(8), h), true);
        DL.AddText(new(tx, pos.Y + U(7)), U32(Muted), caption);
        DL.AddText(new(tx, pos.Y + U(9) + line), U32(Text), value);
        if (sub is not null)
            DL.AddText(new(tx + ImGui.CalcTextSize(value).X + U(6), pos.Y + U(9) + line), U32(Muted), sub);
        DL.PopClipRect();
        ImGui.Dummy(new(width, h));
    }

    // Square brand tile with a gradient and an icon.
    public static void Logo(string icon, float size, Vector4 from, Vector4 to)
    {
        var pos = ImGui.GetCursorScreenPos();
        var r = U(9);
        DL.AddRectFilledMultiColor(pos + new Vector2(r, 0), pos + new Vector2(size - r, size), U32(from), U32(to), U32(to), U32(from));
        DL.AddRectFilled(pos, pos + new Vector2(r * 2, size), U32(from), r);
        DL.AddRectFilled(pos + new Vector2(size - r * 2, 0), pos + new Vector2(size, size), U32(to), r);
        var iconSize = IconSize(icon);
        IconAt(pos + (new Vector2(size, size) - iconSize) / 2, icon, Ink);
        ImGui.Dummy(new(size, size));
    }
}
