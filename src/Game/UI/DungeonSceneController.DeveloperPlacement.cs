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
    private void OpenDeveloperSelection(ItemInstance item)
    {
        if (_renderer.IsVisualTimelineBusy || _session.ResolveDeveloperTool(item.Id) is not { } kind) return;
        _input.CancelAutoWalk();
        _input.ClearHeldInputs();
        CloseAllModalsExcept();
        OpenDeveloperDialog(item, kind);
    }

    /// <summary>按可用宽度分列。网格只绘制精灵，透明区域仍保留完整点击范围。</summary>
    /// <param name="content">独立于网格最小宽度的滚动区内容。</param>
    /// <returns>居中的精灵网格。</returns>
    private GridContainer SpriteGrid(VBoxContainer content)
    {
        var grid = new GridContainer { SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        grid.AddThemeConstantOverride("h_separation", 6);
        grid.AddThemeConstantOverride("v_separation", 6);
        content.AddChild(grid);
        int cellSide = GridCellSize;
        void Reflow() => grid.Columns = Math.Max(1, (int)((content.Size.X + 6) / (cellSide + 6)));
        content.Resized += Reflow;
        Reflow();
        return grid;
    }

    private int GridIconScale => Math.Clamp(_uiScale, 2, 2);
    private int GridCellSize => 16 * GridIconScale + 8;

    private static readonly Color GridSlotBg = new(0x47 / 255f, 0x47 / 255f, 0x47 / 255f, 0x99 / 255f);

    private (Button Button, ColorRect Bg) CreateGridCellButton(string tooltip, Action inspect)
    {
        var size = Vector2.One * GridCellSize;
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

        var bg = new ColorRect
        {
            Color = GridSlotBg,
            MouseFilter = MouseFilterEnum.Ignore
        };
        bg.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        button.AddChild(bg);

        button.MouseEntered += () => bg.Modulate = new Color(1.35f, 1.35f, 1.35f, 1f);
        button.MouseExited += () => bg.Modulate = Colors.White;
        button.Pressed += inspect;
        return (button, bg);
    }

    private void AddSprite(GridContainer grid, Texture2D? icon, string name, Action inspect, bool hidden = false)
    {
        var (button, _) = CreateGridCellButton(name, inspect);
        var tint = hidden ? new Color(0.62f, 0.76f, 1f, 0.75f) : Colors.White;
        var sprite = new ItemSpriteControl
        {
            Size = Vector2.One * GridCellSize,
            ScaleMode = ItemSpriteScaleMode.IntegerScale,
            IconScale = GridIconScale,
            Padding = 2f,
            AllowSwing = false,
            AllowTwinkle = false
        };
        sprite.BindPlainTexture(icon, tint);
        button.AddChild(sprite);
        grid.AddChild(button);
    }

    private void AddItemSprite(GridContainer grid, ItemDef def, Texture2D? icon, string tooltip, Action inspect)
    {
        var (button, _) = CreateGridCellButton(tooltip, inspect);
        var sprite = new ItemSpriteControl
        {
            Size = Vector2.One * GridCellSize,
            ScaleMode = ItemSpriteScaleMode.IntegerScale,
            IconScale = GridIconScale,
            Padding = 2f
        };
        sprite.BindPreview(icon, def.Id);
        button.AddChild(sprite);
        grid.AddChild(button);
    }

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
    /// <param name="filters">搜索框所在筛选栏。</param>
    /// <param name="content">滚动区。</param>
    /// <param name="error">空列表提示。</param>
    /// <param name="place">确认后是否立即放置。</param>
    private void BuildPlacementGrid(ItemInstance item, DeveloperTool kind, VBoxContainer filters, VBoxContainer content, Label error, bool place)
    {
        var search = new LineEdit
        {
            PlaceholderText = _app.Text(DeveloperUi.SearchPlaceholder),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        StylePixelLineEdit(search);
        filters.AddChild(search);

        var grid = SpriteGrid(content);
        void Select(bool accepted)
        {
            if (!accepted) return;
            FinishDeveloperAction();
            if (place) BeginTargeting(item, TargetingActionKind.DeveloperPlacement);
        }

        var allMobs = kind == DeveloperTool.MobSpawner
            ? _session.Database.Mobs.OrderBy(m => m.Id).ToArray()
            : Array.Empty<MobDef>();
        var allTiles = kind == DeveloperTool.TerrainEditor
            ? Enum.GetValues<TerrainType>()
            : Array.Empty<TerrainType>();

        void Populate()
        {
            foreach (var child in grid.GetChildren())
            {
                grid.RemoveChild(child);
                child.QueueFree();
            }

            string query = search.Text.Trim();
            if (kind == DeveloperTool.MobSpawner)
            {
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
                    AddSprite(grid, icon, tooltip + "\n" + mob.Id, () =>
                        NewSelectionInfo().Open(icon, name, "$" + mob.DescriptionKey,
                            () => Select(_session.SelectDeveloperMob(item.Id, mob.Id))));
                }
            }
            else
            {
                foreach (var tile in allTiles)
                {
                    var name = _app.Text(DeveloperUi.TerrainName(tile));
                    if (!string.IsNullOrEmpty(query)
                        && !name.Contains(query, StringComparison.OrdinalIgnoreCase)
                        && !tile.ToString().Contains(query, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var icon = InfoSprites.Terrain(_app, tile, _session.Map.IsExitLocked);
                    AddSprite(grid, icon, name, () =>
                        NewSelectionInfo().Open(icon, name, "$" + DeveloperUi.TerrainDescription(tile),
                            () => Select(_session.SelectDeveloperTerrain(item.Id, tile))),
                        hidden: tile is TerrainType.SecretDoor or TerrainType.TrapHidden);
                }
            }

            error.Visible = grid.GetChildCount() == 0;
            if (error.Visible) error.Text = _app.Text(DeveloperUi.Empty);
        }

        search.TextChanged += _ => Populate();
        Populate();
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

    private void BuildItemSpawner(ItemInstance item, VBoxContainer filters, VBoxContainer content, Label error)
    {
        var allItems = _session.Database.Items.Where(GameSession.CanGenerate).OrderBy(d => d.Id).ToArray();
        if (allItems.Length == 0)
        {
            ShowDeveloperError(error, DeveloperUi.Empty);
            return;
        }

        var groups = allItems.GroupBy(d => d.Category).OrderBy(g => g.Key).ToArray();
        string? selectedCategory = null;

        var topBar = new HBoxContainer();
        topBar.AddThemeConstantOverride("separation", 6);
        filters.AddChild(topBar);

        var search = new LineEdit
        {
            PlaceholderText = _app.Text(DeveloperUi.SearchPlaceholder),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        StylePixelLineEdit(search);
        topBar.AddChild(search);

        var keepOpen = PixelUiFactory.CreatePixelCheckBox(
            _app.Text(DeveloperUi.KeepOpen),
            _devKeepSpawnerOpen,
            2,
            value => _devKeepSpawnerOpen = value);
        keepOpen.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        keepOpen.CustomMinimumSize = new Vector2(116f, 32f);
        topBar.AddChild(keepOpen);

        var categoryFlow = new HFlowContainer();
        categoryFlow.AddThemeConstantOverride("h_separation", 4);
        categoryFlow.AddThemeConstantOverride("v_separation", 4);
        filters.AddChild(categoryFlow);

        var categoryButtons = new List<(string? Category, Button Button)>();
        Button MakeCategoryButton(string label, string? catKey)
        {
            var btn = new Button
            {
                Text = label,
                FocusMode = FocusModeEnum.None
            };
            btn.AddThemeFontSizeOverride("font_size", 13);
            categoryButtons.Add((catKey, btn));
            categoryFlow.AddChild(btn);
            return btn;
        }

        void RefreshCategoryStyles()
        {
            foreach (var (catKey, btn) in categoryButtons)
            {
                bool active = string.Equals(catKey, selectedCategory, StringComparison.Ordinal);
                PixelUiFactory.ApplyButtonChrome(btn, active ? ChromeType.RedButton : ChromeType.GreyButton, 2, 6, 3);
                btn.AddThemeColorOverride("font_color", active ? new Color(1f, 0.94f, 0.45f) : Colors.White);
            }
        }

        var grid = SpriteGrid(content);
        void Populate()
        {
            foreach (var child in grid.GetChildren())
            {
                grid.RemoveChild(child);
                child.QueueFree();
            }

            string query = search.Text.Trim();
            foreach (var def in allItems)
            {
                if (selectedCategory != null && def.Category != selectedCategory) continue;
                string name = _app.Text(def.NameKey);
                if (!string.IsNullOrEmpty(query)
                    && !name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    && !def.Id.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;

                var icon = PixelUiFactory.GetTrimmedTexture(ItemDisplayHelper.ResolveDefIcon(
                    _app, def, _session.IdentificationState.ResolveIconKey(def)));
                AddItemSprite(grid, def, icon, name + "\n" + def.Id, () => InspectSpawnItem(item, def, icon, name));
            }
            error.Visible = grid.GetChildCount() == 0;
            if (error.Visible) error.Text = _app.Text(DeveloperUi.Empty);
        }

        MakeCategoryButton(_app.Text(DeveloperUi.AllCategories), null).Pressed += () =>
        {
            selectedCategory = null;
            RefreshCategoryStyles();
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
                RefreshCategoryStyles();
                Populate();
            };
        }

        search.TextChanged += _ => Populate();
        RefreshCategoryStyles();
        Populate();
    }

    /// <summary>按定义初始化本次预览的独立参数，只有确认后才创建实例和写入存档。</summary>
    /// <param name="item">生成器实例。</param>
    /// <param name="def">待生成的物品定义。</param>
    /// <param name="icon">网格精灵。</param>
    /// <param name="name">本地化物品名称。</param>
    private void InspectSpawnItem(ItemInstance item, ItemDef def, Texture2D? icon, string name)
    {
        var info = NewSelectionInfo();
        var fields = new VBoxContainer();
        fields.AddThemeConstantOverride("separation", 6);

        LineEdit Number(string key, string value)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            fields.AddChild(row);
            row.AddChild(new Label { Text = _app.Text(key), SizeFlagsHorizontal = SizeFlags.ExpandFill });
            var input = new LineEdit { Text = value, SelectAllOnFocus = true, CustomMinimumSize = new Vector2(88, 0) };
            StylePixelLineEdit(input);
            row.AddChild(input);
            return input;
        }

        var count = def.Stackable ? Number(DeveloperUi.Count, "1") : null;
        var level = def.CanUpgrade ? Number(DeveloperUi.Upgrade, "0") : null;

        bool knownValue = def.Identified || _session.IdentificationState.IsTypeIdentified(def.Id);
        var knownCheck = PixelUiFactory.CreatePixelCheckBox(
            _app.Text(DeveloperUi.Identified),
            knownValue,
            2,
            value => knownValue = value);
        knownCheck.Disabled = !_session.CanChooseIdentification(def);
        fields.AddChild(knownCheck);

        var selectedBlessing = BlessedType.Normal;
        if (def.CanBeCursed)
        {
            fields.AddChild(new Label { Text = _app.Text(DeveloperUi.Blessing) });
            var blessingFlow = new HFlowContainer();
            blessingFlow.AddThemeConstantOverride("h_separation", 4);
            blessingFlow.AddThemeConstantOverride("v_separation", 4);
            fields.AddChild(blessingFlow);

            var blessingButtons = new List<(BlessedType Type, Button Button)>();
            void RefreshBlessings()
            {
                foreach (var (type, btn) in blessingButtons)
                {
                    bool active = type == selectedBlessing;
                    PixelUiFactory.ApplyButtonChrome(btn, active ? ChromeType.RedButton : ChromeType.GreyButton, 2, 6, 3);
                    Color col = type switch
                    {
                        BlessedType.Cursed => ItemDisplayHelper.ColorCursed,
                        BlessedType.Blessed => ItemDisplayHelper.ColorBlessed,
                        BlessedType.Divine => ItemDisplayHelper.ColorDivine,
                        _ => Colors.White
                    };
                    btn.AddThemeColorOverride("font_color", col);
                }
            }

            foreach (var type in Enum.GetValues<BlessedType>())
            {
                var btn = new Button
                {
                    Text = ItemDisplayHelper.FormatBlessing(_app, type),
                    FocusMode = FocusModeEnum.None
                };
                btn.AddThemeFontSizeOverride("font_size", 13);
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
            fields.AddChild(new Label { Text = _app.Text(DeveloperUi.Enchantment) });
            var enchantFlow = new HFlowContainer();
            enchantFlow.AddThemeConstantOverride("h_separation", 4);
            enchantFlow.AddThemeConstantOverride("v_separation", 4);
            fields.AddChild(enchantFlow);

            var enchantButtons = new List<(EnchantmentDef? Enchant, Button Button)>();
            void RefreshEnchants()
            {
                foreach (var (ench, btn) in enchantButtons)
                {
                    bool active = ench?.Id == selectedEnchant?.Id;
                    PixelUiFactory.ApplyButtonChrome(btn, active ? ChromeType.RedButton : ChromeType.GreyButton, 2, 6, 3);
                    Color textCol = ench != null
                        ? Color.FromString(ench.ColorHex, Colors.White)
                        : Colors.White;
                    btn.AddThemeColorOverride("font_color", textCol);
                }
            }

            Button AddEnchantOption(EnchantmentDef? ench, string text)
            {
                var btn = new Button { Text = text, FocusMode = FocusModeEnum.None };
                btn.AddThemeFontSizeOverride("font_size", 13);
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
