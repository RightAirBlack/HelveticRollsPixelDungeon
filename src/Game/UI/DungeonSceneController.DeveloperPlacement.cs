using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.World;
using HelveticRollsPixelDungeon.Rendering;

namespace HelveticRollsPixelDungeon.UI;

public partial class DungeonSceneController
{
    private enum TerrainFilterCategory { All, Ground, Structure, Special, Traps }

    private void OpenDeveloperSelection(ItemInstance item)
    {
        if (_renderer.IsVisualTimelineBusy || _session.ResolveDeveloperTool(item.Id) is not { } kind) return;
        _input.CancelAutoWalk();
        _input.ClearHeldInputs();
        CloseAllModalsExcept();
        OpenDeveloperDialog(item, kind);
    }

    private static readonly Color GridSlotBg = new(0x47 / 255f, 0x47 / 255f, 0x47 / 255f, 0x99 / 255f);
    private static readonly Color GridSlotSelectedBg = new(0.45f, 0.38f, 0.14f, 0.92f);
    private static readonly Color GridSlotSelectedBorder = new(1f, 0.86f, 0.28f, 1f);

    /// <summary>挂载已创建的网格容器并绑定视口重排回调，确保首次打开及横竖屏切换时均立即按合适列数渲染。</summary>
    /// <param name="content">可滚动的内容容器。</param>
    /// <param name="grid">调用方已初始化完成的网格容器，避免首次同步重排时引用为空。</param>
    /// <param name="kind">当前工具类型，用于在容器尚未测量完成时计算准确的回退宽度。</param>
    /// <param name="m">当前开发者面板缩放指标。</param>
    /// <param name="onCellMetricsChanged">格尺寸或缩放变更时重建格子的回调。</param>
    private void AttachResponsiveSpriteGrid(
        VBoxContainer content,
        GridContainer grid,
        DeveloperTool kind,
        DevUiMetrics m,
        Action<int, int> onCellMetricsChanged)
    {
        int sep = Math.Max(4, m.Scale * 2);
        grid.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        grid.AddThemeConstantOverride("h_separation", sep);
        grid.AddThemeConstantOverride("v_separation", sep);
        content.AddChild(grid);

        int lastCell = 0;
        int lastIcon = 0;
        void Reflow()
        {
            if (!IsInstanceValid(content) || !IsInstanceValid(grid)) return;
            var cur = IsInstanceValid(_developerDialog) ? ComputeDevUiMetrics(_developerDialog!) : m;
            var (leftPad, _, rightPad, _) = PixelUiFactory.GetChromeMargins(ChromeType.Window, cur.ChromeScale);
            float fallbackAvail = MathF.Max(140f, ComputeDevPanelWidth(kind, cur) - leftPad - rightPad - 16f);
            float avail = content.Size.X > 1f ? content.Size.X : fallbackAvail;
            var (cols, cellSize, iconScale) = ComputeGridLayout(avail, cur, sep);
            if (grid.Columns != cols) grid.Columns = cols;
            if (cellSize != lastCell || iconScale != lastIcon)
            {
                lastCell = cellSize;
                lastIcon = iconScale;
                onCellMetricsChanged(cellSize, iconScale);
            }
        }

        content.Resized += Reflow;
        Reflow();
    }

    private static (Button Button, Panel Border) CreateGridCellButton(
        string tooltip,
        int cellSize,
        int chromeScale,
        Action inspect,
        bool selected = false)
    {
        var size = Vector2.One * cellSize;
        var button = new Button
        {
            CustomMinimumSize = size,
            TooltipText = tooltip,
            MouseDefaultCursorShape = CursorShape.PointingHand,
            FocusMode = FocusModeEnum.None,
            Flat = true
        };
        var empty = new StyleBoxEmpty();
        button.AddThemeStyleboxOverride("normal", empty);
        button.AddThemeStyleboxOverride("hover", empty);
        button.AddThemeStyleboxOverride("pressed", empty);
        button.AddThemeStyleboxOverride("focus", empty);

        var slotStyle = new StyleBoxFlat
        {
            BgColor = selected ? GridSlotSelectedBg : GridSlotBg,
            BorderColor = selected ? GridSlotSelectedBorder : Colors.Transparent,
            BorderWidthLeft = selected ? Math.Max(2, chromeScale) : 0,
            BorderWidthTop = selected ? Math.Max(2, chromeScale) : 0,
            BorderWidthRight = selected ? Math.Max(2, chromeScale) : 0,
            BorderWidthBottom = selected ? Math.Max(2, chromeScale) : 0
        };
        var bg = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        bg.AddThemeStyleboxOverride("panel", slotStyle);
        bg.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        button.AddChild(bg);

        button.MouseEntered += () => bg.Modulate = new Color(1.28f, 1.28f, 1.28f, 1f);
        button.MouseExited += () => bg.Modulate = Colors.White;
        button.Pressed += inspect;
        return (button, bg);
    }

    private void AddSprite(
        GridContainer grid,
        Texture2D? icon,
        string tooltip,
        int cellSize,
        int iconScale,
        int chromeScale,
        Action inspect,
        bool hidden = false,
        bool selected = false)
    {
        var (button, _) = CreateGridCellButton(tooltip, cellSize, chromeScale, inspect, selected);
        var tint = hidden ? new Color(0.62f, 0.76f, 1f, 0.75f) : Colors.White;
        var sprite = new ItemSpriteControl
        {
            Size = Vector2.One * cellSize,
            ScaleMode = ItemSpriteScaleMode.IntegerScale,
            IconScale = iconScale,
            Padding = Math.Max(2f, iconScale),
            AllowSwing = false,
            AllowTwinkle = false
        };
        sprite.BindPlainTexture(icon, tint);
        button.AddChild(sprite);
        grid.AddChild(button);
    }

    private void AddItemSprite(
        GridContainer grid,
        ItemDef def,
        Texture2D? icon,
        string tooltip,
        int cellSize,
        int iconScale,
        int chromeScale,
        Action inspect)
    {
        var (button, _) = CreateGridCellButton(tooltip, cellSize, chromeScale, inspect);
        var sprite = new ItemSpriteControl
        {
            Size = Vector2.One * cellSize,
            ScaleMode = ItemSpriteScaleMode.IntegerScale,
            IconScale = iconScale,
            Padding = Math.Max(2f, iconScale)
        };
        sprite.BindPreview(icon, def.Id);
        button.AddChild(sprite);
        grid.AddChild(button);
    }

    private Label CreateMatchCountLabel(DevUiMetrics m)
    {
        var label = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Modulate = new Color(0.78f, 0.80f, 0.85f)
        };
        label.AddThemeFontSizeOverride("font_size", m.ChipFontSize);
        return label;
    }

    private void UpdateMatchCount(Label label, int shown, int total)
    {
        label.Text = _app.Text(DeveloperUi.MatchCount, new Dictionary<string, object?>
        {
            ["shown"] = shown,
            ["total"] = total
        });
    }

    private static TerrainFilterCategory ClassifyTerrain(TerrainType tile) => tile switch
    {
        TerrainType.Floor or TerrainType.Grass or TerrainType.HighGrass or TerrainType.Water
            or TerrainType.DeepWater or TerrainType.WoodenBridge or TerrainType.Chasm => TerrainFilterCategory.Ground,
        TerrainType.Entrance or TerrainType.Exit => TerrainFilterCategory.Special,
        _ => TerrainFilterCategory.Structure
    };

    /// <summary>详情覆盖在原工具窗上，取消只释放详情，保留分类和滚动位置。</summary>
    /// <returns>本次点击独占的确认窗。</returns>
    private WndInfoSelection NewSelectionInfo()
    {
        var info = new WndInfoSelection();
        _selectionInfo = info;
        _developerCenter.Hide();
        _developerDialog!.AddChild(info);
        info.Closed += () =>
        {
            _selectionInfo = null;
            _developerCenter.Show();
            info.QueueFree();
        };
        return info;
    }

    /// <summary>显式设置只记住选择，首次从快捷栏进入则在确认后接续选格。</summary>
    /// <param name="item">工具实例。</param>
    /// <param name="kind">工具类型。</param>
    /// <param name="filters">搜索框与分类筛选所在筛选栏。</param>
    /// <param name="content">滚动区。</param>
    /// <param name="error">空列表提示。</param>
    /// <param name="place">确认后是否立即放置。</param>
    /// <param name="m">统一后的缩放布局指标。</param>
    /// <param name="resetScroll">筛选或搜索变更时将外层滚动区归零的回调。</param>
    private void BuildPlacementGrid(
        ItemInstance item,
        DeveloperTool kind,
        VBoxContainer filters,
        VBoxContainer content,
        Label error,
        bool place,
        DevUiMetrics m,
        Action resetScroll)
    {
        var searchRow = new HBoxContainer();
        searchRow.AddThemeConstantOverride("separation", m.Spacing);
        filters.AddChild(searchRow);

        var search = new LineEdit
        {
            PlaceholderText = _app.Text(DeveloperUi.SearchPlaceholder),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        StylePixelLineEdit(search, m);
        searchRow.AddChild(search);

        var matchCount = CreateMatchCountLabel(m);
        searchRow.AddChild(matchCount);

        var allMobs = kind == DeveloperTool.MobSpawner
            ? _session.Database.Mobs.OrderBy(mob => mob.Id).ToArray()
            : Array.Empty<MobDef>();
        var allTiles = kind == DeveloperTool.TerrainEditor
            ? Enum.GetValues<TerrainType>().Where(t => !t.IsTrap()).ToArray()
            : Array.Empty<TerrainType>();
        var allTraps = kind == DeveloperTool.TerrainEditor
            ? _session.Database.Traps.OrderBy(t => t.Id, StringComparer.Ordinal).ToArray()
            : Array.Empty<TrapDef>();

        int curCellSize = 0;
        int curIconScale = 0;
        var grid = new GridContainer();
        var selectedTerrainCat = _devTerrainCategory
            ?? (_session.DeveloperTrapId != null ? TerrainFilterCategory.Traps : TerrainFilterCategory.All);
        bool trapHiddenMode = _session.DeveloperTrapHidden;
        var terrainCatButtons = new List<(TerrainFilterCategory Cat, Button Btn)>();
        Button? trapModeBtn = null;

        void RefreshTerrainCatStyles()
        {
            foreach (var (cat, btn) in terrainCatButtons)
                StyleDevChipButton(btn, m, cat == selectedTerrainCat);
            if (trapModeBtn != null)
            {
                trapModeBtn.Visible = selectedTerrainCat == TerrainFilterCategory.Traps;
                trapModeBtn.Text = _app.Text(trapHiddenMode ? DeveloperUi.TrapModeHidden : DeveloperUi.TrapModeVisible);
                StyleDevChipButton(trapModeBtn, m, trapHiddenMode);
            }
        }

        if (kind == DeveloperTool.TerrainEditor)
        {
            var catFlow = new HFlowContainer();
            catFlow.AddThemeConstantOverride("h_separation", Math.Max(4, m.Scale));
            catFlow.AddThemeConstantOverride("v_separation", Math.Max(4, m.Scale));
            filters.AddChild(catFlow);

            (TerrainFilterCategory Cat, string Key)[] cats =
            [
                (TerrainFilterCategory.All, DeveloperUi.TerrainCatAll),
                (TerrainFilterCategory.Ground, DeveloperUi.TerrainCatGround),
                (TerrainFilterCategory.Structure, DeveloperUi.TerrainCatStructure),
                (TerrainFilterCategory.Special, DeveloperUi.TerrainCatSpecial),
                (TerrainFilterCategory.Traps, DeveloperUi.TerrainCatTraps)
            ];

            foreach (var (cat, key) in cats)
            {
                var btn = new Button { Text = _app.Text(key), FocusMode = FocusModeEnum.None };
                terrainCatButtons.Add((cat, btn));
                catFlow.AddChild(btn);
            }

            trapModeBtn = new Button { FocusMode = FocusModeEnum.None };
            catFlow.AddChild(trapModeBtn);
            RefreshTerrainCatStyles();
        }

        void Select(bool accepted)
        {
            if (!accepted) return;
            FinishDeveloperAction();
            if (place) BeginTargeting(item, TargetingActionKind.DeveloperPlacement);
        }

        void PopulateGrid()
        {
            if (curCellSize <= 0) return;
            foreach (var child in grid.GetChildren())
            {
                grid.RemoveChild(child);
                child.QueueFree();
            }

            string query = search.Text.Trim();
            int shown = 0;
            int total = kind == DeveloperTool.MobSpawner
                ? allMobs.Length
                : selectedTerrainCat == TerrainFilterCategory.Traps ? allTraps.Length : allTiles.Length;

            if (kind == DeveloperTool.MobSpawner)
            {
                string? activeMobId = _session.DeveloperMobId;
                foreach (var mob in allMobs)
                {
                    var name = _app.Text(mob.NameKey);
                    if (!string.IsNullOrEmpty(query)
                        && !name.Contains(query, StringComparison.OrdinalIgnoreCase)
                        && !mob.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
                        && !mob.Tags.Any(t => t.Contains(query, StringComparison.OrdinalIgnoreCase)))
                        continue;

                    var icon = InfoSprites.Mob(_app, mob);
                    var tooltip = mob.Tags.Count == 0 ? name : name + " · " + string.Join(", ", mob.Tags);
                    AddSprite(grid, icon, tooltip + "\n" + mob.Id, curCellSize, curIconScale, m.ChromeScale, () =>
                        NewSelectionInfo().Open(icon, name, "$" + mob.DescriptionKey,
                            () => Select(_session.SelectDeveloperMob(item.Id, mob.Id))),
                        selected: mob.Id == activeMobId);
                    shown++;
                }
            }
            else if (selectedTerrainCat == TerrainFilterCategory.Traps)
            {
                string? activeTrapId = _session.DeveloperTrapId;
                foreach (var trap in allTraps)
                {
                    var name = _app.Text(trap.NameKey);
                    if (!string.IsNullOrEmpty(query)
                        && !name.Contains(query, StringComparison.OrdinalIgnoreCase)
                        && !trap.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
                        && !trap.Tags.Any(t => t.Contains(query, StringComparison.OrdinalIgnoreCase)))
                        continue;

                    var icon = InfoSprites.Trap(_app, trap, !trap.IsHazard);
                    bool previewHidden = trapHiddenMode && trap.CanBeHidden;
                    AddSprite(grid, icon, name + "\n" + trap.Id, curCellSize, curIconScale, m.ChromeScale, () =>
                        NewSelectionInfo().Open(icon, name, "$" + trap.DescriptionKey,
                            () => Select(_session.SelectDeveloperTrap(item.Id, trap.Id, trapHiddenMode))),
                        hidden: previewHidden,
                        selected: trap.Id == activeTrapId);
                    shown++;
                }
            }
            else
            {
                var activeTerrain = _session.DeveloperTerrain;
                foreach (var tile in allTiles)
                {
                    if (selectedTerrainCat != TerrainFilterCategory.All && ClassifyTerrain(tile) != selectedTerrainCat)
                        continue;
                    var name = _app.Text(DeveloperUi.TerrainName(tile));
                    if (!string.IsNullOrEmpty(query)
                        && !name.Contains(query, StringComparison.OrdinalIgnoreCase)
                        && !tile.ToString().Contains(query, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var icon = InfoSprites.Terrain(_app, tile, _session.Map.IsExitLocked);
                    AddSprite(grid, icon, name, curCellSize, curIconScale, m.ChromeScale, () =>
                        NewSelectionInfo().Open(icon, name, "$" + DeveloperUi.TerrainDescription(tile),
                            () => Select(_session.SelectDeveloperTerrain(item.Id, tile))),
                        hidden: tile == TerrainType.SecretDoor,
                        selected: activeTerrain == tile);
                    shown++;
                }
            }

            UpdateMatchCount(matchCount, shown, total);
            error.Visible = shown == 0;
            if (error.Visible) error.Text = _app.Text(DeveloperUi.Empty);
        }

        foreach (var (cat, btn) in terrainCatButtons)
        {
            var captured = cat;
            btn.Pressed += () =>
            {
                selectedTerrainCat = captured;
                _devTerrainCategory = captured;
                RefreshTerrainCatStyles();
                resetScroll();
                PopulateGrid();
            };
        }

        if (trapModeBtn != null)
        {
            trapModeBtn.Pressed += () =>
            {
                trapHiddenMode = !trapHiddenMode;
                RefreshTerrainCatStyles();
                resetScroll();
                PopulateGrid();
            };
        }

        search.TextChanged += _ =>
        {
            resetScroll();
            PopulateGrid();
        };

        AttachResponsiveSpriteGrid(content, grid, kind, m, (cellSize, iconScale) =>
        {
            curCellSize = cellSize;
            curIconScale = iconScale;
            PopulateGrid();
        });
    }

    /// <summary>保留选格模式直到主动取消。整层重建会同时更新相邻墙面、水岸和 16×32 设施上下层，并同步迷雾和角色。</summary>
    /// <param name="item">正在使用的工具。</param>
    /// <param name="cell">本次点击的格子。</param>
    private void PlaceDeveloperSelection(ItemInstance item, GridPoint cell)
    {
        if (_renderer.IsVisualTimelineBusy) return;
        var kind = _session.ResolveDeveloperTool(item.Id);
        if (kind is not (DeveloperTool.MobSpawner or DeveloperTool.TerrainEditor))
        {
            CancelCellSelection();
            return;
        }
        bool paint = kind == DeveloperTool.TerrainEditor;
        if (!(paint ? _session.PaintDeveloperTerrain(item.Id, cell) : _session.SpawnDeveloperMob(item.Id, cell)))
        {
            _examineLabel.Text = _app.Text(paint ? DeveloperUi.InvalidTerrain : DeveloperUi.InvalidMob);
            return;
        }

        if (paint) _renderer.RebuildFloor();
        else _renderer.RefreshDynamicState();
        RefreshHud();
        _app.SaveCurrentSlot();
        ShowPlacementPrompt(kind.Value);
    }

    private void ShowPlacementPrompt(DeveloperTool tool)
    {
        var prompt = tool == DeveloperTool.MobSpawner ? DeveloperUi.TargetMob : DeveloperUi.TargetTerrain;
        _examineLabel.Text = _app.Text(prompt);
        if (_session.DeveloperSelectionKey(tool) is { } key) _examineLabel.Text += " · " + _app.Text(key);
        _examineSwitchBtn.Visible = true;
        _examineBanner.Visible = true;
    }

    private void BuildItemSpawner(
        ItemInstance item,
        VBoxContainer filters,
        VBoxContainer content,
        Label error,
        DevUiMetrics m,
        Action resetScroll)
    {
        var allItems = _session.Database.Items.Where(GameSession.CanGenerate).OrderBy(d => d.Id).ToArray();
        if (allItems.Length == 0)
        {
            ShowDeveloperError(error, DeveloperUi.Empty);
            return;
        }

        var groups = allItems.GroupBy(d => d.Category).OrderBy(g => g.Key).ToArray();
        string? selectedCategory = _devItemCategory != null
            && groups.Any(g => string.Equals(g.Key, _devItemCategory, StringComparison.Ordinal))
            ? _devItemCategory
            : null;

        var topBar = new HBoxContainer();
        topBar.AddThemeConstantOverride("separation", m.Spacing);
        filters.AddChild(topBar);

        var search = new LineEdit
        {
            PlaceholderText = _app.Text(DeveloperUi.SearchPlaceholder),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        StylePixelLineEdit(search, m);
        topBar.AddChild(search);

        var matchCount = CreateMatchCountLabel(m);
        topBar.AddChild(matchCount);

        var keepOpen = PixelUiFactory.CreatePixelCheckBox(
            _app.Text(DeveloperUi.KeepOpen),
            _devKeepSpawnerOpen,
            m.CheckScale,
            value => _devKeepSpawnerOpen = value);
        keepOpen.AddThemeFontSizeOverride("font_size", m.ChipFontSize);
        keepOpen.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        keepOpen.CustomMinimumSize = new Vector2(0f, m.MinInputHeight);
        topBar.AddChild(keepOpen);

        var categoryFlow = new HFlowContainer();
        categoryFlow.AddThemeConstantOverride("h_separation", Math.Max(4, m.Scale));
        categoryFlow.AddThemeConstantOverride("v_separation", Math.Max(4, m.Scale));
        filters.AddChild(categoryFlow);

        var categoryButtons = new List<(string? Category, Button Button)>();
        Button MakeCategoryButton(string label, string? catKey)
        {
            var btn = new Button
            {
                Text = label,
                FocusMode = FocusModeEnum.None
            };
            categoryButtons.Add((catKey, btn));
            categoryFlow.AddChild(btn);
            return btn;
        }

        void RefreshCategoryStyles()
        {
            foreach (var (catKey, btn) in categoryButtons)
            {
                bool active = string.Equals(catKey, selectedCategory, StringComparison.Ordinal);
                StyleDevChipButton(btn, m, active);
            }
        }

        int curCellSize = 0;
        int curIconScale = 0;
        var grid = new GridContainer();

        void Populate()
        {
            if (curCellSize <= 0) return;
            foreach (var child in grid.GetChildren())
            {
                grid.RemoveChild(child);
                child.QueueFree();
            }

            string query = search.Text.Trim();
            int shown = 0;
            foreach (var def in allItems)
            {
                if (selectedCategory != null && def.Category != selectedCategory) continue;
                string name = _app.Text(def.NameKey);
                if (!string.IsNullOrEmpty(query)
                    && !name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    && !def.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
                    && !def.Tags.Any(t => t.Contains(query, StringComparison.OrdinalIgnoreCase)))
                    continue;

                var icon = PixelUiFactory.GetTrimmedTexture(ItemDisplayHelper.ResolveDefIcon(
                    _app, def, _session.IdentificationState.ResolveIconKey(def)));
                string tip = def.Tags.Count == 0
                    ? name + "\n" + def.Id
                    : name + " · " + string.Join(", ", def.Tags) + "\n" + def.Id;
                AddItemSprite(grid, def, icon, tip, curCellSize, curIconScale, m.ChromeScale,
                    () => InspectSpawnItem(item, def, icon, name));
                shown++;
            }
            UpdateMatchCount(matchCount, shown, allItems.Length);
            error.Visible = shown == 0;
            if (error.Visible) error.Text = _app.Text(DeveloperUi.Empty);
        }

        MakeCategoryButton(_app.Text(DeveloperUi.AllCategories), null).Pressed += () =>
        {
            selectedCategory = null;
            _devItemCategory = null;
            RefreshCategoryStyles();
            resetScroll();
            Populate();
        };
        foreach (var group in groups)
        {
            string key = DeveloperUi.CategoryPrefix + group.Key;
            string loc = _app.Text(key);
            string label = loc == key ? group.Key : loc;
            string catId = group.Key;
            MakeCategoryButton(label, catId).Pressed += () =>
            {
                selectedCategory = catId;
                _devItemCategory = catId;
                RefreshCategoryStyles();
                resetScroll();
                Populate();
            };
        }

        search.TextChanged += _ =>
        {
            resetScroll();
            Populate();
        };
        RefreshCategoryStyles();

        AttachResponsiveSpriteGrid(content, grid, DeveloperTool.ItemSpawner, m, (cellSize, iconScale) =>
        {
            curCellSize = cellSize;
            curIconScale = iconScale;
            Populate();
        });
    }

    /// <summary>按定义初始化本次预览的独立参数，只有确认后才创建实例和写入存档。</summary>
    /// <param name="item">生成器实例。</param>
    /// <param name="def">待生成的物品定义。</param>
    /// <param name="icon">网格精灵。</param>
    /// <param name="name">本地化物品名称。</param>
    private void InspectSpawnItem(ItemInstance item, ItemDef def, Texture2D? icon, string name)
    {
        var info = NewSelectionInfo();
        var m = ComputeDevUiMetrics(info);
        var fields = new VBoxContainer();
        fields.AddThemeConstantOverride("separation", m.Spacing);

        LineEdit StepperNumber(string key, int initial, int minVal, int maxVal)
        {
            var block = new VBoxContainer();
            block.AddThemeConstantOverride("separation", Math.Max(4, m.Scale));
            fields.AddChild(block);

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", Math.Max(8, m.Spacing));
            block.AddChild(row);

            var lbl = new Label
            {
                Text = _app.Text(key),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                VerticalAlignment = VerticalAlignment.Center
            };
            lbl.AddThemeFontSizeOverride("font_size", m.BodyFontSize);
            row.AddChild(lbl);

            var input = new LineEdit
            {
                Text = initial.ToString(),
                SelectAllOnFocus = true,
                CustomMinimumSize = new Vector2(MathF.Max(88f, m.Scale * 28f), 0f)
            };
            StylePixelLineEdit(input, m);
            row.AddChild(input);

            var stepRow = new HBoxContainer();
            stepRow.AddThemeConstantOverride("separation", Math.Max(4, m.Scale));
            block.AddChild(stepRow);

            foreach (int delta in new[] { -5, -1, 1, 5 })
            {
                string sign = delta > 0 ? $"+{delta}" : delta.ToString();
                var stepBtn = new Button
                {
                    Text = sign,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    FocusMode = FocusModeEnum.None
                };
                StyleDevChipButton(stepBtn, m, active: false);
                stepBtn.Pressed += () =>
                {
                    int cur = int.TryParse(input.Text, out int v) ? v : initial;
                    int next = Math.Clamp(cur + delta, minVal, maxVal);
                    input.Text = next.ToString();
                };
                stepRow.AddChild(stepBtn);
            }
            return input;
        }

        var count = def.Stackable ? StepperNumber(DeveloperUi.Count, 1, 1, 9999) : null;
        var level = def.CanUpgrade ? StepperNumber(DeveloperUi.Upgrade, 0, 0, 30) : null;

        bool knownValue = def.Identified || _session.IdentificationState.IsTypeIdentified(def.Id);
        var knownCheck = PixelUiFactory.CreatePixelCheckBox(
            _app.Text(DeveloperUi.Identified),
            knownValue,
            m.CheckScale,
            value => knownValue = value);
        knownCheck.AddThemeFontSizeOverride("font_size", m.BodyFontSize);
        knownCheck.CustomMinimumSize = new Vector2(0f, m.MinChipHeight);
        knownCheck.Disabled = !_session.CanChooseIdentification(def);
        fields.AddChild(knownCheck);

        var selectedBlessing = BlessedType.Normal;
        if (def.CanBeCursed)
        {
            var blessLbl = new Label { Text = _app.Text(DeveloperUi.Blessing) };
            blessLbl.AddThemeFontSizeOverride("font_size", m.BodyFontSize);
            fields.AddChild(blessLbl);

            var blessingFlow = new HFlowContainer();
            blessingFlow.AddThemeConstantOverride("h_separation", Math.Max(4, m.Scale));
            blessingFlow.AddThemeConstantOverride("v_separation", Math.Max(4, m.Scale));
            fields.AddChild(blessingFlow);

            var blessingButtons = new List<(BlessedType Type, Button Button)>();
            void RefreshBlessings()
            {
                foreach (var (type, btn) in blessingButtons)
                {
                    bool active = type == selectedBlessing;
                    Color col = type switch
                    {
                        BlessedType.Cursed => ItemDisplayHelper.ColorCursed,
                        BlessedType.Blessed => ItemDisplayHelper.ColorBlessed,
                        BlessedType.Divine => ItemDisplayHelper.ColorDivine,
                        _ => Colors.White
                    };
                    StyleDevChipButton(btn, m, active, activeText: col, normalText: col);
                }
            }

            foreach (var type in Enum.GetValues<BlessedType>())
            {
                var btn = new Button
                {
                    Text = ItemDisplayHelper.FormatBlessing(_app, type),
                    FocusMode = FocusModeEnum.None
                };
                btn.Pressed += () =>
                {
                    selectedBlessing = type;
                    RefreshBlessings();
                };
                blessingButtons.Add((type, btn));
                blessingFlow.AddChild(btn);
            }
            RefreshBlessings();
        }

        var compatibleEnchants = _session.GetCompatibleEnchantments(def);
        EnchantmentDef? selectedEnchant = !string.IsNullOrWhiteSpace(def.DefaultEnchantmentId)
            ? compatibleEnchants.FirstOrDefault(e => e.Id == def.DefaultEnchantmentId)
            : null;

        if (compatibleEnchants.Count > 0)
        {
            var enchLbl = new Label { Text = _app.Text(DeveloperUi.Enchantment) };
            enchLbl.AddThemeFontSizeOverride("font_size", m.BodyFontSize);
            fields.AddChild(enchLbl);

            var enchantFlow = new HFlowContainer();
            enchantFlow.AddThemeConstantOverride("h_separation", Math.Max(4, m.Scale));
            enchantFlow.AddThemeConstantOverride("v_separation", Math.Max(4, m.Scale));
            fields.AddChild(enchantFlow);

            var enchantButtons = new List<(EnchantmentDef? Enchant, Button Button)>();
            void RefreshEnchants()
            {
                foreach (var (ench, btn) in enchantButtons)
                {
                    bool active = ench?.Id == selectedEnchant?.Id;
                    Color textCol = ench != null
                        ? Color.FromString(ench.ColorHex, Colors.White)
                        : Colors.White;
                    StyleDevChipButton(btn, m, active, activeText: textCol, normalText: textCol);
                }
            }

            Button AddEnchantOption(EnchantmentDef? ench, string text)
            {
                var btn = new Button { Text = text, FocusMode = FocusModeEnum.None };
                btn.Pressed += () =>
                {
                    selectedEnchant = ench;
                    RefreshEnchants();
                    info.UpdatePreview(icon, def.Id, selectedEnchant);
                };
                enchantButtons.Add((ench, btn));
                enchantFlow.AddChild(btn);
                return btn;
            }

            AddEnchantOption(null, _app.Text(DeveloperUi.EnchantmentNone));
            foreach (var ench in compatibleEnchants)
                AddEnchantOption(ench, _app.Text(ench.NameKey));
            RefreshEnchants();
        }

        info.OpenPreview(icon, def.Id, selectedEnchant, name, "$" + def.DescriptionKey, () =>
        {
            if (!int.TryParse(count?.Text ?? "1", out int quantity) || !int.TryParse(level?.Text ?? "0", out int upgrade)
                || !_session.GenerateDeveloperItem(item.Id, def.Id, quantity, upgrade, knownValue,
                    selectedBlessing, selectedEnchant?.Id, out bool dropped))
            {
                info.ShowError(DeveloperUi.InvalidItem);
                return;
            }
            AppendLog("$" + (dropped ? DeveloperUi.Dropped : DeveloperUi.Packed),
                new { item = $"${def.NameKey}", count = quantity });
            if (_devKeepSpawnerOpen)
            {
                info.Close();
                RefreshAfterDeveloperAction(closeDialog: false);
            }
            else
            {
                FinishDeveloperAction();
            }
        }, fields);
    }
}
