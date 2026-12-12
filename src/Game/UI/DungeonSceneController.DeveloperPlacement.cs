using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.World;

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
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 10);
        content.AddChild(grid);
        void Reflow() => grid.Columns = Math.Max(1, (int)((content.Size.X + 10) / (SpriteSize + 10)));
        content.Resized += Reflow;
        Reflow();
        return grid;
    }

    private int SpriteSize => 16 * Math.Clamp(_uiScale, 2, 3);

    private void AddSprite(GridContainer grid, Texture2D? icon, string name, Action inspect, bool hidden = false)
    {
        var button = new TextureButton
        {
            TextureNormal = icon, TextureFilter = TextureFilterEnum.Nearest,
            IgnoreTextureSize = true, StretchMode = TextureButton.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = Vector2.One * SpriteSize, TooltipText = name,
            MouseDefaultCursorShape = CursorShape.PointingHand
        };
        var tint = hidden ? new Color(0.62f, 0.76f, 1f, 0.75f) : Colors.White;
        button.Modulate = tint;
        button.MouseEntered += () => button.Modulate = tint * 1.35f;
        button.MouseExited += () => button.Modulate = tint;
        button.Pressed += inspect;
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
    /// <param name="content">滚动区。</param>
    /// <param name="error">空列表提示。</param>
    /// <param name="place">确认后是否立即放置。</param>
    private void BuildPlacementGrid(ItemInstance item, DeveloperTool kind, VBoxContainer content, Label error, bool place)
    {
        var grid = SpriteGrid(content);
        void Select(bool accepted)
        {
            if (!accepted) return;
            FinishDeveloperAction();
            if (place) BeginTargeting(item, TargetingActionKind.DeveloperPlacement);
        }

        if (kind == DeveloperTool.MobSpawner)
        {
            foreach (var mob in _session.Database.Mobs.OrderBy(m => m.Id))
            {
                var icon = InfoSprites.Mob(_app, mob);
                var name = _app.Text(mob.NameKey);
                var tooltip = mob.Tags.Count == 0 ? name : name + " · " + string.Join(", ", mob.Tags);
                AddSprite(grid, icon, tooltip + "\n" + mob.Id, () =>
                    NewSelectionInfo().Open(icon, name, "$" + mob.DescriptionKey,
                        () => Select(_session.SelectDeveloperMob(item.Id, mob.Id))));
            }
        }
        else
        {
            foreach (var tile in Enum.GetValues<TerrainType>())
            {
                var icon = InfoSprites.Terrain(_app, tile, _session.Map.IsExitLocked);
                var name = _app.Text(DeveloperUi.TerrainName(tile));
                AddSprite(grid, icon, name, () =>
                    NewSelectionInfo().Open(icon, name, "$" + DeveloperUi.TerrainDescription(tile),
                        () => Select(_session.SelectDeveloperTerrain(item.Id, tile))),
                    hidden: tile is TerrainType.SecretDoor or TerrainType.TrapHidden);
            }
        }
        if (grid.GetChildCount() == 0) ShowDeveloperError(error, DeveloperUi.Empty);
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
        _examineBanner.Visible = true;
    }

    private void BuildItemSpawner(ItemInstance item, VBoxContainer filters, VBoxContainer content, Label error)
    {
        var groups = _session.Database.Items.Where(GameSession.CanGenerate).OrderBy(d => d.Id)
            .GroupBy(d => d.Category).OrderBy(g => g.Key).ToArray();
        if (groups.Length == 0)
        {
            ShowDeveloperError(error, DeveloperUi.Empty);
            return;
        }

        var category = new OptionButton { FitToLongestItem = false, ClipText = true };
        filters.AddChild(category);
        category.TooltipText = _app.Text(DeveloperUi.Category);
        foreach (var group in groups)
        {
            string key = DeveloperUi.CategoryPrefix + group.Key;
            string label = _app.Text(key);
            category.AddItem(label == key ? group.Key : label);
        }
        var grid = SpriteGrid(content);
        void Populate()
        {
            foreach (var child in grid.GetChildren())
            {
                grid.RemoveChild(child);
                child.QueueFree();
            }
            foreach (var def in groups[category.Selected])
            {
                var icon = InfoSprites.Item(_app, def);
                var name = _app.Text(def.NameKey);
                AddSprite(grid, icon, name + "\n" + def.Id, () => InspectSpawnItem(item, def, icon, name));
            }
        }
        category.ItemSelected += _ => Populate();
        category.Select(0);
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
        LineEdit Number(string key, string value)
        {
            var row = new HBoxContainer();
            fields.AddChild(row);
            row.AddChild(new Label { Text = _app.Text(key), SizeFlagsHorizontal = SizeFlags.ExpandFill });
            var input = new LineEdit { Text = value, SelectAllOnFocus = true, CustomMinimumSize = new Vector2(80, 0) };
            row.AddChild(input);
            return input;
        }
        var count = def.Stackable ? Number(DeveloperUi.Count, "1") : null;
        var level = def.CanUpgrade ? Number(DeveloperUi.Upgrade, "0") : null;
        var known = new CheckBox
        {
            Text = _app.Text(DeveloperUi.Identified),
            Disabled = !_session.CanChooseIdentification(def),
            ButtonPressed = def.Identified || _session.IdentificationState.IsTypeIdentified(def.Id)
        };
        fields.AddChild(known);
        var cursed = new CheckBox { Text = _app.Text(DeveloperUi.Cursed), Visible = def.CanBeCursed };
        fields.AddChild(cursed);
        info.Open(icon, name, "$" + def.DescriptionKey, () =>
        {
            if (!int.TryParse(count?.Text ?? "1", out int quantity) || !int.TryParse(level?.Text ?? "0", out int upgrade)
                || !_session.GenerateDeveloperItem(item.Id, def.Id, quantity, upgrade, known.ButtonPressed,
                    cursed.ButtonPressed, out bool dropped))
            {
                info.ShowError(DeveloperUi.InvalidItem);
                return;
            }
            AppendLog("$" + (dropped ? DeveloperUi.Dropped : DeveloperUi.Packed),
                new { item = $"${def.NameKey}", count = quantity });
            FinishDeveloperAction();
        }, fields);
    }
}
