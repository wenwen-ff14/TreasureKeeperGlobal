using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using HexaGen.Runtime;
using TreasureKeeperGlobal.Core;
using TreasureKeeperGlobal.Ui;

unsafe
{
    var performance = args.FirstOrDefault() == "--performance";
    var output = Path.GetFullPath((performance ? args.ElementAtOrDefault(1) : args.FirstOrDefault()) ?? "artifacts/ui-preview");
    Directory.CreateDirectory(output);
    using var native = new NativeLibraryContext(Path.Combine(AppContext.BaseDirectory, "cimgui.dll"));
    ImGui.InitApi(native);
    var context = ImGui.CreateContext();
    try
    {
        var io = ImGui.GetIO();
        io.IniFilename = null; io.LogFilename = null; io.DeltaTime = 1 / 60f;
        var font = ImGui.ImFontConfig();
        ushort[] ranges = [0x20, 0xFF, 0x2000, 0x206F, 0x3000, 0x30FF, 0x4E00, 0x9FFF, 0xFF00, 0xFFEF, 0];
        ushort[] iconRanges = [0xE000, 0xF8FF, 0];
        IconFontScope? icons = null;
        fixed (ushort* glyphs = ranges)
        fixed (ushort* iconGlyphs = iconRanges)
        {
            io.Fonts.AddFontFromFileTTF("C:/Windows/Fonts/msjh.ttc", 17, font, glyphs);
            // Dalamud's own FontAwesome asset, so offline renders show the same icons as the game.
            if (FindFontAwesome() is { } fa)
            {
                var iconConfig = ImGui.ImFontConfig();
                icons = new(io.Fonts.AddFontFromFileTTF(fa, 15, iconConfig, iconGlyphs));
                ImGui.Destroy(iconConfig);
                Console.WriteLine($"Icon font: {fa}");
            }
            if (!io.Fonts.Build()) throw new Exception("Font atlas failed");
        }
        ImGui.Destroy(font);
        if (icons is not null) Kit.IconFont = icons.Push;
        var textures = new Dictionary<ulong, Texture>();
        for (var i = 0; i < io.Fonts.Textures.Size; i++)
        {
            byte* pixels; int w, h;
            io.Fonts.GetTexDataAsRGBA32(i, &pixels, &w, &h);
            var data = new byte[w * h * 4];
            Marshal.Copy((nint)pixels, data, 0, data.Length);
            io.Fonts.SetTexID(i, new ImTextureID((ulong)i + 1));
            textures[(ulong)i + 1] = new(w, h, data);
        }
        using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "catalog.json"));
        var catalog = TreasureCatalog.Load(file);
        if (catalog.Vaults.SelectMany(v => v.Items).Any(i => i.IconId != 0)) throw new Exception("catalog.json must not carry runtime icon IDs");
        // Stand-in for Dalamud's shared game-icon textures: patterned tiles plus a request counter.
        // Icon IDs are runtime-only (resolved from the client), so the fixture assigns fake ones to local items.
        for (var tile = 0; tile < IconTiles.Count; tile++) textures[IconTiles.FirstId + (ulong)tile] = IconTiles.Create(tile);
        var iconRequests = 0;
        Kit.ItemIconTexture = icon => { iconRequests++; return new ImTextureID(IconTiles.FirstId + icon % IconTiles.Count); };
        catalog = catalog with { Vaults = catalog.Vaults.Select(v => v with
            { Items = v.Items.Select(i => i with { IconId = i.Available ? 20000 + i.Id % 97 : 0 }).ToArray() }).ToArray() };
        if (performance) { PerformanceAudit.Run(catalog, output); return; }
        Kit.Probe = [];
        // 0.1.11 discard profiles: the fixture drives the real Core store, as the plugin does.
        var profileStore = new DiscardProfiles();
        profileStore.Initialize(new DiscardProfile(), catalog.Vaults.SelectMany(v => v.Items).DistinctBy(i => i.Id));
        var activeProfile = profileStore.DefaultProfileId;
        ulong character = 1001;
        var profileLocked = false;
        var selections = profileStore.Profiles[activeProfile].DiscardItems;
        var active = false;
        uint territory = 129; // City: all catalogs must work without duty or outdoor-session gating.
        var selectedCalls = 0;
        var discoverEnabled = true;
        var discovered = new Dictionary<uint, Dictionary<uint, DiscoveredLoot>>();
        var discoveryDefaults = new Dictionary<uint, bool>();
        var configured = profileStore.Profiles[activeProfile].ConfiguredItems;
        void UseProfile(string id)
        {
            // Mirrors Plugin.ApplyProfile: switching stops cleanup and swaps every per-profile set.
            activeProfile = id;
            selections = profileStore.Profiles[id].DiscardItems;
            configured = profileStore.Profiles[id].ConfiguredItems;
            active = false;
        }
        var profileActions = new ProfileActions(
            id => { if (!profileLocked && profileStore.Select(id, character)) UseProfile(id); },
            name => { if (profileLocked) return; var id = profileStore.Duplicate(activeProfile, name); profileStore.Select(id, character); UseProfile(id); },
            name => profileStore.Profiles[activeProfile].Name = name.Trim(),
            bind =>
            {
                if (character == 0 || profileLocked) return;
                if (bind) profileStore.CharacterProfiles[character] = activeProfile; else profileStore.CharacterProfiles.Remove(character);
                UseProfile(profileStore.Resolve(character));
            });
        var added = new List<(uint Vault, uint Item)>();
        string[] history = ["03:40:12  已啟動全域自動丟棄：所有地點依勾選清單處理整疊。", "03:40:14  全域 / 已送出：剛柔魔晶石肆型 × 3；等待背包更新。 (native=True)",
            "03:40:15  背包數量已減少：物品 ID 5697 × 3。"];
        var actions = new TreasureActions(v => active = v, (id, rows, discard) =>
        {
            selectedCalls++;
            CleanupPolicy.SetSelection(selections, rows, discard, configured);
        }, _ => active = false, query => catalog.Vaults.SelectMany(v => v.Items).Where(i => i.Available && i.Name.Contains(query)).DistinctBy(i => i.Id).Take(6).ToArray(),
            (vault, item) => added.Add((vault, item)), () => { }, enabled => discoverEnabled = enabled,
            (id, discard) => discoveryDefaults[id] = discard, profileActions);
        var view = new TreasureView();
        var canals = catalog.Vaults.Single(v => v.Id == 55002);
        var materia = canals.Items.First(i => i.Category == "魔晶石");
        BagSlot[] slots = [new(0, 0, materia.Id, 5, false), new(0, 1, 19770, 2, false)];
        var maps = JsonSerializer.Deserialize<TreasureMapItem[]>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "map-items.json")))!
            .Select(m => m with { IconId = 60000 + m.Rank }).ToArray();
        var mapView = new MapView();
        var mapEnabled = true;
        var autoConfirm = true;
        var mapBusy = false;
        var placed = new List<(uint Item, int Bar, int Slot)>();
        var decoded = new List<uint>();
        var mapActions = new MapActions(value => mapEnabled = value, value => autoConfirm = value,
            (id, bar, index) => placed.Add((id, bar, index)), id => decoded.Add(id), () => { });
        BagSlot[] mapSlots = [new(0, 1, 17836, 1, false), new(0, 2, 19770, 2, false), new(0, 3, 46185, 3, false)];
        var size = (Width: 1120, Height: 860);
        foreach (var scenario in new[] { ("standard", 1120, 860, 1f), ("narrow", 860, 760, 1f), ("large-font", 1560, 1240, 1.5f) })
        {
            var (name, width, height, scale) = scenario;
            size = (width, height); io.DisplaySize = new(width, height); io.FontGlobalScale = scale;
            for (var frame = 0; frame < 3; frame++) Frame();
            Save(name);
        }
        // Global selections are shared across source catalogs, including while the character is in a city.
        size = (1120, 860); io.DisplaySize = new(1120, 860); io.FontGlobalScale = 1;
        for (var i = 0; i < 3; i++) Frame();
        iconRequests = 0;
        Frame();
        var visibleRows = Kit.Probe.Keys.Count(k => k.StartsWith("item."));
        if (iconRequests == 0 || iconRequests > visibleRows + 2 || visibleRows >= canals.Items.Length)
            throw new Exception($"Icons must load only for on-screen rows: requests={iconRequests}, visible={visibleRows}, rows={canals.Items.Length}");
        Console.WriteLine($"PASS item icons: {iconRequests} icon lookups for {visibleRows} visible of {canals.Items.Length} rows per frame");
        ClickOn("items.select");
        if (selectedCalls != 1 || selections.Count == 0 || selections.Contains(19770))
            throw new Exception($"UI bulk select failed: calls={selectedCalls}, selected={selections.Count}");
        Console.WriteLine("PASS actual ImGui global bulk selection in a city and deep-map exclusion");
        ClickOn("item.19770");
        if (selections.Contains(19770) || selectedCalls != 1) throw new Exception("Fixed-keep checkbox was editable");
        var beforeCategory = selections.Count;
        ClickOn("category." + Array.IndexOf(Categories.All, "魔晶石"));
        if (view.Category != Array.IndexOf(Categories.All, "魔晶石")) throw new Exception("Category chip did not filter");
        ClickOn("items.clear");
        if (selections.Count != beforeCategory - canals.Items.Count(i => i.Category == "魔晶石" && CleanupPolicy.CanSelect(i)))
            throw new Exception("Category deselection affected wrong items");
        Console.WriteLine("PASS actual disabled deep-map checkbox, category chip and category-scoped deselection");
        // 只看未勾選: only unticked rows that can still be ticked; exclusive with 只看已勾選.
        ClickOn("filter.selected");
        if (!view.SelectedOnly) throw new Exception("Selected-only filter did not enable");
        ClickOn("filter.unselected");
        if (!view.UnselectedOnly || view.SelectedOnly) throw new Exception("Selected-only and unselected-only filters must be exclusive");
        var tickable = canals.Items.Where(i => i.Category == "魔晶石" && CleanupPolicy.CanSelect(i) && !selections.Contains(i.Id)).Select(i => i.Id).ToHashSet();
        var shown = Kit.Probe.Keys.Where(k => k.StartsWith("item.")).Select(k => uint.Parse(k[5..])).ToHashSet();
        if (shown.Count == 0 || !shown.IsSubsetOf(tickable)) throw new Exception("Unselected-only filter showed ticked or protected rows");
        Save("unselected");
        var ticked = shown.Min();
        ClickOn("item." + ticked);
        Frame();
        if (!selections.Contains(ticked) || Kit.Probe.ContainsKey("item." + ticked)) throw new Exception("Ticked row did not leave the unselected-only view");
        ClickOn("filter.unselected");
        if (view.UnselectedOnly || view.SelectedOnly) throw new Exception("Unselected-only filter did not turn off");
        Console.WriteLine("PASS unselected-only filter: exclusive with selected-only, hides ticked/protected rows, ticking removes the row");
        ClickOn("category.0");
        ClickOn("items.select");
        Save("selected");
        ClickOn("arm");
        if (!active) throw new Exception("Global start failed in a city");
        var sharedItem = catalog.Vaults.Single(v => v.Id == 17836).Items.Single(i => i.Id == 19994);
        if (!selections.Contains(sharedItem.Id)) throw new Exception("Missing shared item from canals bulk selection");
        ClickOn("vault.17836");
        if (view.VaultId != 17836) throw new Exception("Sidebar vault card did not switch lists");
        view.Search = sharedItem.Id.ToString();
        ClickOn("items.clear");
        if (selections.Contains(sharedItem.Id) || !active) throw new Exception("Shared deselection did not apply live");
        ClickOn("item." + sharedItem.Id);
        if (!selections.Contains(sharedItem.Id) || !active) throw new Exception("Shared row checkbox did not apply live");
        view.Search = "";
        ClickOn("items.select");
        if (catalog.Vaults.Single(v => v.Id == 17836).Items.Where(CleanupPolicy.CanSelect).Any(i => !selections.Contains(i.Id)))
            throw new Exception("Outdoor source bulk selection failed in city");
        Console.WriteLine("PASS live shared selection/deselection, outdoor source in a city, and global start");
        Save("outdoor");
        // The currently displayed outdoor source has no materia: preview must still show the selected canal materia.
        if (catalog.Vaults.Single(v => v.Id == 17836).Items.Any(i => i.Id == materia.Id))
            throw new Exception("Preview fixture must span different source catalogs");
        ClickOn("tab.1");
        Save("global-preview");
        Console.WriteLine("Rendered global preview in a city, with selected inventory from another source catalog");

        var previousSlots = slots;
        var hqMaterial = canals.Items.First(i => i.Category == "素材" && selections.Contains(i.Id));
        slots = [new(0, 0, materia.Id, 3, false), new(0, 1, hqMaterial.Id, 2, true, DiscardBlockReason.HighQuality, 1)];
        Frame();
        Save("blocked-preview");
        Console.WriteLine("Rendered eligible loose materia alongside selected-but-kept HQ with its reason");
        slots = previousSlots;

        // G18: Vault Oneiron is a real local duty now, and the Living Memory outdoor coffers have their own list.
        ClickOn("tab.0");
        view.VaultId = 55013;
        Frame(); Frame();
        if (!Kit.Probe.TryGetValue("vault.55013", out var g18Card) || g18Card.Min.Y < 0 || g18Card.Max.Y > size.Height - 8)
            throw new Exception("Sidebar did not scroll the selected G18 list into view");
        var oneiron = catalog.Vaults.Single(v => v.Id == 55013);
        ClickOn("items.select");
        if (!oneiron.Items.Where(CleanupPolicy.CanSelect).All(i => selections.Contains(i.Id)) ||
            oneiron.Items.Where(i => !i.Available).Any(i => selections.Contains(i.Id)))
            throw new Exception("G18 bulk selection must cover local rewards and skip items missing from the client");
        Save("g18");
        ClickOn("vault.46185");
        Save("g18-outdoor");
        territory = 1279; Frame();
        if (view.VaultId != 55013) throw new Exception("Entering Vault Oneiron did not show its list");
        territory = 1192; Frame();
        if (view.VaultId != 46185) throw new Exception("Entering Living Memory did not show the G18 outdoor list");
        territory = 1279; Frame();
        Save("g18-here");
        territory = 129; Frame();
        Console.WriteLine("PASS G18 vault and outdoor lists: bulk selection, protected unreleased rows, follow current zone");

        view.VaultId = canals.Id;
        var observed = canals.Items.First(i => i.Category == "素材" && CleanupPolicy.CanSelect(i));
        catalog.Vaults[Array.FindIndex(catalog.Vaults, v => v.Id == canals.Id)] = LootDiscoveryCatalog.Merge(canals, observed);
        var stamp = new DateTimeOffset(2026, 12, 2, 3, 40, 0, TimeSpan.FromHours(8));
        discovered[canals.Id] = new() { [observed.Id] = new(observed.Id, stamp, stamp) };
        ClickOn("filter.discovered");
        if (!view.DiscoveredOnly) throw new Exception("Observed-only inventory filter did not enable");
        var oldCount = selections.Count;
        var wasSelected = selections.Contains(observed.Id);
        ClickOn("items.clear");
        if (selections.Contains(observed.Id) || selections.Count != oldCount - (wasSelected ? 1 : 0))
            throw new Exception("Observed-only bulk action affected unrelated inventory rules");
        Save("discovered-items");
        ClickOn("tab.3");
        Save("discovery");
        ClickOn("discovery.enabled");
        if (discoverEnabled) throw new Exception("Automatic discovery toggle did not disable");
        ClickOn("discovery.enabled");
        if (!discoverEnabled || discovered[canals.Id].Count != 1) throw new Exception("Toggling discovery lost persisted observations");
        Console.WriteLine("PASS actual ImGui discovery toggle, learned-only filter and scoped bulk selection");
        var selectionsBeforeDefault = selections.ToHashSet();
        ClickOn("discovery.default.1");
        if (!discoveryDefaults.GetValueOrDefault(canals.Id) || !selections.SetEquals(selectionsBeforeDefault))
            throw new Exception("Vault default failed or retroactively changed existing selections");
        view.VaultId = 55004;
        Frame();
        if (discoveryDefaults.GetValueOrDefault(55004u)) throw new Exception("Canal default leaked into altars");
        ClickOn("discovery.default.1");
        if (!discoveryDefaults.GetValueOrDefault(55004u)) throw new Exception("Altars default targeted the wrong vault");
        ClickOn("discovery.default.0");
        if (discoveryDefaults.GetValueOrDefault(55004u) || !discoveryDefaults.GetValueOrDefault(canals.Id))
            throw new Exception("Changing altars default also changed canals");
        view.VaultId = canals.Id;
        Frame();
        var beforeDisposition = selectedCalls;
        ClickOn($"discovery.row.{observed.Id}.1");
        if (selectedCalls != beforeDisposition + 1 || !selections.Contains(observed.Id) || !active)
            throw new Exception("Discovery per-item discard did not update the live global selection");
        ClickOn($"discovery.row.{observed.Id}.0");
        if (selectedCalls != beforeDisposition + 2 || selections.Contains(observed.Id) || !configured.Contains(observed.Id))
            throw new Exception("Discovery per-item keep was not saved as an explicit decision");
        DiscoverySelectionPolicy.ApplyDefault(canals.Id, observed, discoveryDefaults, configured, selections);
        if (selections.Contains(observed.Id)) throw new Exception("Discovery default overwrote the UI keep decision");
        ClickOn("tab.0"); ClickOn("items.select"); ClickOn("tab.3");
        if (!selections.Contains(observed.Id)) throw new Exception("Item-list changes failed to share the discovery selection");
        var crystal = canals.Items.First(i => i.Category == "水晶");
        discovered[canals.Id][19770] = new(19770, stamp.AddMinutes(-1), stamp.AddMinutes(-1));
        discovered[canals.Id][crystal.Id] = new(crystal.Id, stamp.AddMinutes(-2), stamp.AddMinutes(-2));
        Frame();
        if (Kit.Probe.Keys.Any(k => k.StartsWith("discovery.row.19770.") || k.StartsWith($"discovery.row.{crystal.Id}.")))
            throw new Exception("Protected discovery rows were editable");
        Save("discovery");
        Console.WriteLine("PASS actual ImGui independent vault defaults, live per-item discard/keep, global sync and protected discovery rows");
        foreach (var scenario in new[] { ("discovery-narrow", 860, 760, 1f), ("discovery-large-font", 1560, 1240, 1.5f) })
        {
            var (name, width, height, scale) = scenario;
            size = (width, height); io.DisplaySize = new(width, height); io.FontGlobalScale = scale;
            for (var i = 0; i < 3; i++) Frame();
            Save(name);
        }
        size = (1120, 860); io.DisplaySize = new(1120, 860); io.FontGlobalScale = 1;
        ClickOn("tab.2");
        view.CustomSearch = "Materia"; // Global catalog names are the client's English rows.
        ClickOn("custom.search");
        var addTarget = Kit.Probe.Keys.FirstOrDefault(k => k.StartsWith("custom.add.")) ?? throw new Exception("Custom search rendered no rows");
        ClickOn(addTarget);
        if (added.Count != 1 || added[0].Vault != canals.Id) throw new Exception("Custom add did not target the selected vault");
        Save("custom");
        ClickOn("tab.4");
        Save("details");
        Console.WriteLine("PASS custom search/add and details page");

        // 0.1.11 discard profiles in the app-style sidebar card (combo + fold-out copy / rename / bind).
        ClickOn("tab.0");
        view.VaultId = canals.Id; view.Search = ""; view.Category = 0; view.SelectedOnly = view.UnselectedOnly = view.DiscoveredOnly = false;
        Frame();
        var firstProfile = activeProfile;
        var firstSelections = selections.ToHashSet();
        var canalMateria = canals.Items.Where(i => i.Category == "魔晶石" && CleanupPolicy.CanSelect(i)).Select(i => i.Id).ToHashSet();
        if (!canalMateria.IsSubsetOf(firstSelections)) throw new Exception("Profile fixture expects the canal materia ticked in the first profile");
        if (Kit.Probe.ContainsKey("profile.copy") || !Kit.Probe.ContainsKey("profile.combo")) throw new Exception("Profile card must show the selector with management folded");
        ClickOn("profile.manage");
        if (!view.ProfileManage || !Kit.Probe.ContainsKey("profile.copy")) throw new Exception("Profile management did not fold out");
        ClickOn("profile.copy");
        if (profileStore.Profiles.Count != 1) throw new Exception("Copy without a name must stay disabled");
        view.ProfileName = "魔晶石保留";
        active = true;
        ClickOn("profile.copy");
        if (profileStore.Profiles.Count != 2 || activeProfile == firstProfile || profileStore.Profiles[activeProfile].Name != "魔晶石保留" ||
            !selections.SetEquals(firstSelections) || view.ProfileName.Length != 0 || active)
            throw new Exception("Copy must create an identical profile, switch to it, clear the name and stop cleanup");
        var secondProfile = activeProfile;
        ClickOn("category." + Array.IndexOf(Categories.All, "魔晶石"));
        ClickOn("items.clear");
        if (selections.Overlaps(canalMateria) || !profileStore.Profiles[firstProfile].DiscardItems.SetEquals(firstSelections))
            throw new Exception("Editing the copied profile changed the original profile");
        ClickOn("category.0");
        Save("profiles");
        ClickOn("profile.combo");
        Frame(); Frame(); // a new combo popup sizes itself before it is shown
        ClickOn("profile.option." + firstProfile);
        if (activeProfile != firstProfile || !selections.SetEquals(firstSelections) || profileStore.DefaultProfileId != firstProfile)
            throw new Exception("Combo did not switch back to the first profile");
        view.ProfileName = "A 組";
        ClickOn("profile.rename");
        if (profileStore.Profiles[firstProfile].Name != "A 組" || profileStore.Profiles.Count != 2) throw new Exception("Rename did not apply to the active profile only");
        ClickOn("profile.bind");
        if (profileStore.CharacterProfiles.GetValueOrDefault(character) != firstProfile) throw new Exception("Binding did not attach the active profile to the character");
        ClickOn("profile.combo"); Frame(); Frame();
        ClickOn("profile.option." + secondProfile);
        if (activeProfile != secondProfile || profileStore.CharacterProfiles[character] != secondProfile || profileStore.DefaultProfileId != firstProfile)
            throw new Exception("A bound character's switch must move its binding, not the default profile");
        Save("profiles-bound");
        ClickOn("profile.bind");
        if (profileStore.CharacterProfiles.ContainsKey(character) || activeProfile != firstProfile) throw new Exception("Unbinding must fall back to the default profile");
        character = 0;
        ClickOn("profile.bind");
        if (profileStore.CharacterProfiles.Count != 0) throw new Exception("Binding must be disabled without a logged-in character");
        character = 1001;
        profileLocked = true;
        view.ProfileName = "鎖定中";
        ClickOn("profile.combo"); Frame(); Frame();
        ClickOn("profile.copy");
        if (Kit.Probe.Keys.Any(k => k.StartsWith("profile.option.")) || profileStore.Profiles.Count != 2)
            throw new Exception("Profiles must not switch or copy while a discard request is pending");
        profileLocked = false; view.ProfileName = ""; ClickOn("profile.manage");
        Console.WriteLine("PASS discard profiles in the new UI: fold-out copy/rename, combo switch, independent sets, character binding, lock while pending");

        // 0.1.11 bilingual names: the Chinese name shows beside the game name and is searchable in the list.
        var zhItem = canals.Items.First(i => i.ChineseName.Length > 0 && CleanupPolicy.CanSelect(i));
        view.Search = zhItem.ChineseName[..Math.Min(4, zhItem.ChineseName.Length)];
        Frame();
        if (!Kit.Probe.ContainsKey("item." + zhItem.Id)) throw new Exception($"Chinese search did not find {zhItem.Id} {zhItem.ChineseName}");
        Save("bilingual");
        view.Search = "";
        Console.WriteLine($"PASS bilingual names: Chinese search finds {zhItem.EnglishName} / {zhItem.ChineseName}");

        if (!maps.Any(m => m.Id == 46185)) throw new Exception("Map fixture lacks the G18 map");
        foreach (var scenario in new[] { ("maps", 1080, 860, 1f), ("maps-narrow", 860, 760, 1f), ("maps-large-font", 1500, 1240, 1.5f) })
        {
            var (name, width, height, scale) = scenario;
            size = (width, height); io.DisplaySize = new(width, height); io.FontGlobalScale = scale;
            for (var i = 0; i < 3; i++) MapFrame();
            Save(name, map: true);
        }
        size = (860, 760); io.DisplaySize = new(860, 760); io.FontGlobalScale = 1;
        for (var i = 0; i < 3; i++) MapFrame();
        MapClickOn("map.place.6688");
        if (placed.Count != 1 || placed[0] != (6688u, 0, 0)) throw new Exception("Map placement did not target the selected empty-slot request");
        MapClickOn("map.decipher.6688");
        if (decoded.Count != 0) throw new Exception("Map without inventory was clickable for decipher");
        mapView.Search = "Gazelleskin"; // G10 map on the global client.
        MapClickOn("map.decipher.17836");
        if (decoded.Count != 1 || decoded[0] != 17836) throw new Exception("Filtered G10 decipher action failed");
        mapView.Bar = 17; mapView.Slot = 15;
        MapClickOn("map.place.17836");
        if (placed[^1] != (17836u, 17, 15)) throw new Exception("Cross-hotbar placement did not preserve requested map and slot");
        MapClickOn("map.confirm");
        if (autoConfirm) throw new Exception("Map automatic confirmation setting did not change");
        MapClickOn("map.enable");
        if (mapEnabled) throw new Exception("Map hotbar enable setting did not change");
        MapClickOn("map.decipher.17836");
        if (decoded.Count != 1) throw new Exception("Disabled map feature still accepted decipher clicks");
        MapClickOn("map.enable"); MapClickOn("map.confirm");
        mapView.Search = "";
        MapClickOn("map.inbag");
        MapClickOn("map.decipher.19770");
        if (!mapView.InBagOnly || decoded.Count != 2 || decoded[^1] != 19770)
            throw new Exception("Inventory filter or explicit deep-map decipher action failed");
        MapClickOn("map.decipher.46185");
        if (decoded[^1] != 46185) throw new Exception("G18 map decipher action failed");
        MapFrame();
        Save("maps-inventory", map: true);
        Console.WriteLine("PASS actual ImGui map search, inventory filter, standard/cross-hotbar placement, decipher (incl. G18), deep map and settings");
        mapBusy = true;
        var beforeRetry = decoded.Count;
        var beforePlacement = placed.Count;
        MapClickOn("map.decipher.17836");
        MapClickOn("map.place.17836");
        if (decoded.Count != beforeRetry + 1 || placed.Count != beforePlacement)
            throw new Exception("Busy map must allow an explicit retry while still blocking hotbar edits");
        Console.WriteLine("PASS actual ImGui retry remains clickable during a pending map attempt");

        void Save(string name, bool map = false)
        {
            if (map) MapFrame(); else Frame();
            SoftwareRenderer.Render(ImGui.GetDrawData(), textures, size.Width, size.Height, Path.Combine(output, name + ".png"));
            Console.WriteLine($"Rendered {name}: {size.Width}x{size.Height}");
        }

        void ClickOn(string id) => Click(id, Frame);
        void MapClickOn(string id) => Click(id, MapFrame);
        void Click(string id, Action frame)
        {
            frame();
            if (!Kit.Probe!.TryGetValue(id, out var rect)) throw new Exception($"Widget not rendered: {id}");
            var center = (rect.Min + rect.Max) / 2;
            if (center.X < 0 || center.Y < 0 || center.X > size.Width || center.Y > size.Height)
                throw new Exception($"Widget off-screen: {id} at {center}");
            io.AddMousePosEvent(center.X, center.Y); frame();
            io.AddMouseButtonEvent(0, true); frame();
            io.AddMouseButtonEvent(0, false); frame();
        }

        void MapFrame()
        {
            Kit.Probe!.Clear();
            ImGui.NewFrame();
            using (Kit.PushTheme())
            {
                ImGui.SetNextWindowPos(new(8, 8), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new(size.Width - 16, size.Height - 16), ImGuiCond.Always);
                if (ImGui.Begin("地圖快捷解讀 · 離線示範##maps", ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse))
                    mapView.Draw(new(maps, mapSlots, mapEnabled, autoConfirm, true, mapBusy, mapBusy ? "解讀中：等待確認視窗（離線示範）。" : "離線示範：按下快捷鍵即可解讀；此預覽不會操作遊戲。"), mapActions);
                ImGui.End();
            }
            ImGui.Render();
        }

        void Frame()
        {
            Kit.Probe!.Clear();
            ImGui.NewFrame();
            using (Kit.PushTheme())
            {
                ImGui.SetNextWindowPos(new(8, 8), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new(size.Width - 16, size.Height - 16), ImGuiCond.Always);
                if (ImGui.Begin("寶物庫整理助手 · 離線示範##main", ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse))
                    view.Draw(new(catalog, selections, slots, territory, active,
                        active ? "已啟動全域自動丟棄：所有地點依勾選清單處理整疊。" : "離線示範：目前在主城，勾選全域生效；此預覽不會操作遊戲。", false, history,
                        new(discoverEnabled, discoverEnabled ? "正在記錄：運河寶物庫。進場前持有的物品不補入。" : "自動補錄已關閉。", discovered, discoveryDefaults), "0.2.0",
                        new(profileStore.Profiles.Select(p => (p.Key, p.Value.Name)).ToArray(), activeProfile,
                            character != 0 && profileStore.CharacterProfiles.ContainsKey(character), character != 0, profileLocked)), actions);
                ImGui.End();
            }
            ImGui.Render();
        }
    }
    finally { Kit.Probe = null; Kit.IconFont = null; ImGui.DestroyContext(context); }
}

static string? FindFontAwesome()
{
    var configured = Environment.GetEnvironmentVariable("TREASUREKEEPERGLOBAL_FONTAWESOME");
    if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;
    // Global Dalamud (goatcorp) asset folders first, newest asset version wins; then other local launchers.
    var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    foreach (var assets in new[] { Path.Combine(appData, "xiv-launch-manager", "assets", "goatcorp"), Path.Combine(appData, "XIVLauncher", "dalamudAssets"),
        Path.Combine(appData, "FFXIVSimpleLauncher", "Dalamud", "Assets") })
    {
        if (!Directory.Exists(assets)) continue;
        var found = Directory.EnumerateFiles(assets, "FontAwesomeFreeSolid.otf", SearchOption.AllDirectories)
            .OrderByDescending(path => int.TryParse(Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(path))), out var version) ? version : -1)
            .FirstOrDefault();
        if (found is not null) return found;
    }
    return null;
}

// Offline stand-ins for game item icons: 40×40 tiles with a soft gradient and an inner glyph-like mark.
internal static class IconTiles
{
    internal const ulong FirstId = 1000;
    internal const int Count = 6;
    private static readonly (byte R, byte G, byte B)[] Colors =
        [(0x34, 0xD3, 0xA6), (0x60, 0xA5, 0xFA), (0xF4, 0xC1, 0x52), (0xA7, 0x8B, 0xFA), (0xF4, 0x72, 0xB6), (0xF8, 0x71, 0x71)];

    internal static Texture Create(int index)
    {
        const int size = 40;
        var (r, g, b) = Colors[index % Colors.Length];
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var shade = 0.45f + 0.55f * (1 - (x + y) / (2f * size));
            var dx = x - size / 2 + .5f; var dy = y - size / 2 + .5f;
            var mark = MathF.Abs(dx) + MathF.Abs(dy) < 11 ? 1.35f : 1f;
            var p = (y * size + x) * 4;
            pixels[p] = (byte)Math.Min(255, r * shade * mark);
            pixels[p + 1] = (byte)Math.Min(255, g * shade * mark);
            pixels[p + 2] = (byte)Math.Min(255, b * shade * mark);
            pixels[p + 3] = 255;
        }
        return new(size, size, pixels);
    }
}

internal sealed class IconFontScope(ImFontPtr font) : IDisposable
{
    public IDisposable Push() { ImGui.PushFont(font); return this; }
    public void Dispose() => ImGui.PopFont();
}
