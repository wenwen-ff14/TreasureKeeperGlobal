using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using TreasureKeeperGlobal.Ui;

namespace TreasureKeeperGlobal;

internal sealed class MainWindow : Window
{
    private readonly Plugin plugin;
    private readonly TreasureView view = new();
    private readonly TreasureActions actions;
    private Kit.ThemeScope? theme;

    public MainWindow(Plugin plugin) : base("寶物庫整理助手###TreasureKeeperGlobal")
    {
        this.plugin = plugin;
        Size = new Vector2(1120, 860);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(860, 680), MaximumSize = new Vector2(2200, 1800) };
        actions = new(plugin.SetArmed, plugin.SetSelected, plugin.SetHighQuality, plugin.SearchItems, plugin.AddCustom,
            plugin.OpenMaps, plugin.Discovery.SetEnabled, plugin.SetDiscoveryDefault,
            new ProfileActions(plugin.SelectProfile, plugin.CopyProfile, plugin.RenameProfile, plugin.BindProfile));
    }

    public override void PreDraw() => theme = Kit.PushTheme();
    public override void PostDraw() { theme?.Dispose(); theme = null; }
    public override void OnClose() => plugin.ReleaseSearchIndex();

    public override void Draw()
    {
        var profile = plugin.ActiveProfile;
        var character = plugin.CurrentCharacter;
        var bound = character != 0 && plugin.Config.Profiles.CharacterProfiles.ContainsKey(character);
        view.Draw(new(plugin.Catalog, plugin.SelectedItems, plugin.Slots,
            Plugin.Client.TerritoryType, plugin.Armed, plugin.Status, profile.IncludeHighQuality, plugin.HistorySnapshot,
            new(plugin.Config.AutoDiscoverLoot, plugin.Discovery.Status, plugin.Config.DiscoveredByVault, profile.DiscardNewByVault),
            Plugin.Version, new(plugin.ProfileEntries, plugin.ActiveProfileId, bound, character != 0, plugin.ProfileChangePending)), actions);
    }
}
