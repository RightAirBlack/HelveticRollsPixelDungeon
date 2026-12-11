using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Items;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;

public enum TargetingActionKind
{
    ShootGun,
    ZapWand,
    ThrowItem,
    ActivateArtifact
}

/// <summary>
/// 严格复刻原版 WndBag + WndInfoItem + WndUseItem 的像素背包与物品使用窗：
/// - 主背包直接由 6 个原版装备槽与背包方槽构成统一网格（ItemSlotControl 纯色方槽，无独立装备卡片与多余分隔线）
/// - 尺寸完全按视口宽度/高度与有效 UI 缩放动态裁剪，绝不越界
/// - 标题栏仿原版展示背包名、金币像素图标与紧凑关闭按钮
/// - 点击物品打开原版 WndUseItem：IconTitle + 属性详情 + 每行最多 3 个等宽伸展 RedButton（默认动作亮黄高亮）
/// - 右键点击物品槽可直接绑定至空闲快捷栏
/// </summary>
public partial class InventoryDialog : Control
{
    private readonly GameApp _app = GameApp.Instance;
    private GameSession? _session;
    private ItemInstance? _pendingTargetSource;
    private int? _quickSlotSelectIndex;
    private string? _customSelectTitle;
    private Func<ItemInstance, bool>? _customSelectFilter;
    private Action<ItemInstance>? _customSelectCallback;

    private PanelContainer _panel = null!;
    private Label _titleLabel = null!;
    private Label _goldLabel = null!;
    private TextureRect _goldIcon = null!;
    private HBoxContainer _headerRow = null!;
    private CenterContainer _gridCenter = null!;
    private GridContainer _grid = null!;

    // 原版 WndUseItem 叠层子窗
    private Control _useOverlay = null!;
    private PanelContainer _usePanel = null!;
    private TextureRect _useIcon = null!;
    private Label _useTitle = null!;
    private RichTextLabel _useDesc = null!;
    private VBoxContainer _useActionsContainer = null!;
    private Control? _choiceModal;

    public event Action? Closed;
    public event Action? ActionExecuted;
    public event Action<string>? StatusMessage;
    public event Action<ItemInstance, TargetingActionKind>? TargetingRequested;

    public override void _Ready()
    {
        Theme = ThemeFactory.GetDefaultTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;

        var backdrop = new ColorRect { Color = new Color(0f, 0f, 0f, 0.65f) };
        AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        backdrop.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                Close();
        };

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _panel = new PanelContainer();
        center.AddChild(_panel);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 6);
        _panel.AddChild(root);

        _headerRow = new HBoxContainer();
        _headerRow.AddThemeConstantOverride("separation", 6);
        root.AddChild(_headerRow);

        _titleLabel = new Label
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipText = true
        };
        _titleLabel.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.35f));
        _headerRow.AddChild(_titleLabel);

        _goldLabel = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            Text = "0"
        };
        _goldLabel.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.35f));
        _headerRow.AddChild(_goldLabel);

        _goldIcon = new TextureRect
        {
            StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _headerRow.AddChild(_goldIcon);

        _gridCenter = new CenterContainer();
        root.AddChild(_gridCenter);

        _grid = new GridContainer { Columns = 7 };
        _gridCenter.AddChild(_grid);

        BuildUseItemOverlay();

        PixelUiFactory.ConfigureFullscreenModal(this);
        var vp = GetViewport();
        if (vp != null)
            vp.SizeChanged += () => { if (Visible) Refresh(); };
    }

    private void BuildUseItemOverlay()
    {
        _useOverlay = new ColorRect { Color = new Color(0f, 0f, 0f, 0.55f), Visible = false };
        AddChild(_useOverlay);
        _useOverlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _useOverlay.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                _useOverlay.Visible = false;
        };

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        _useOverlay.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PixelUiFactory.ConfigureFullscreenModal(_useOverlay);

        _usePanel = new PanelContainer();
        center.AddChild(_usePanel);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 6);
        _usePanel.AddChild(box);

        // 原版 IconTitle 头部
        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 8);
        box.AddChild(header);

        _useIcon = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.Nearest
        };
        header.AddChild(_useIcon);

        _useTitle = new Label
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        header.AddChild(_useTitle);

        _useDesc = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false
        };
        box.AddChild(_useDesc);

        _useActionsContainer = new VBoxContainer();
        _useActionsContainer.AddThemeConstantOverride("separation", 4);
        box.AddChild(_useActionsContainer);
    }

    public void Open(GameSession session)
    {
        _session = session;
        _pendingTargetSource = null;
        _quickSlotSelectIndex = null;
        _customSelectTitle = null;
        _customSelectFilter = null;
        _customSelectCallback = null;
        _useOverlay.Visible = false;
        Refresh();
        Visible = true;
    }

    public void OpenForQuickSlot(GameSession session, int slotIndex)
    {
        _session = session;
        _pendingTargetSource = null;
        _quickSlotSelectIndex = slotIndex;
        _customSelectTitle = null;
        _customSelectFilter = null;
        _customSelectCallback = null;
        _useOverlay.Visible = false;
        Refresh();
        Visible = true;
    }

    public void OpenForItemTarget(GameSession session, ItemInstance sourceItem)
    {
        _session = session;
        _pendingTargetSource = sourceItem;
        _quickSlotSelectIndex = null;
        _customSelectTitle = null;
        _customSelectFilter = null;
        _customSelectCallback = null;
        _useOverlay.Visible = false;
        Refresh();
        Visible = true;
    }

    public void OpenForItemSelect(GameSession session, string title, Func<ItemInstance, bool> filter, Action<ItemInstance> onPicked)
    {
        _session = session;
        _pendingTargetSource = null;
        _quickSlotSelectIndex = null;
        _customSelectTitle = title;
        _customSelectFilter = filter;
        _customSelectCallback = onPicked;
        _useOverlay.Visible = false;
        Refresh();
        Visible = true;
    }

    public void Close()
    {
        _pendingTargetSource = null;
        _quickSlotSelectIndex = null;
        _customSelectTitle = null;
        _customSelectFilter = null;
        _customSelectCallback = null;
        _useOverlay.Visible = false;
        DismissChoiceModal();
        if (!Visible) return;
        Visible = false;
        Closed?.Invoke();
    }

    public bool TryCloseSubModal()
    {
        if (IsInstanceValid(_choiceModal))
        {
            DismissChoiceModal();
            return true;
        }
        if (!_useOverlay.Visible) return false;
        _useOverlay.Visible = false;
        return true;
    }

    private void DismissChoiceModal()
    {
        if (IsInstanceValid(_choiceModal))
        {
            _choiceModal!.QueueFree();
            _choiceModal = null;
        }
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || !PixelUiFactory.IsEscapePressed(@event)) return;
        if (!TryCloseSubModal())
            Close();
        GetViewport().SetInputAsHandled();
    }

    public void Refresh()
    {
        if (_session == null) return;
        var inv = _session.Hero.Inventory;
        int heroStr = (int)_session.Hero.Stats.GetFinal("base:strength");

        Vector2 viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);

        int scale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        bool landscape = PixelUiFactory.IsLandscape(viewSize);

        // 按原版 WndBag：横屏 9 列（SLOT 25），竖屏/移动紧凑模式 6 列（SLOT 20），且保持首行 6 装备槽后换行。
        int nCols = landscape ? 9 : 6;
        int slotMargin = Math.Max(1, scale);
        int bagCapacity = Math.Max(20, inv.Capacity);
        int equipCellCount = landscape ? 9 : 6; // 横屏第一行末尾 3 格透明占位，让背包物品从第 2 行第 0 列齐整开始
        int totalCells = equipCellCount + bagCapacity;
        int nRows = (int)MathF.Ceiling(totalCells / (float)nCols);

        // 动态计算绝对不越界的 slotSize（对照 WndBag.java 自适应循环收缩）
        int chromeScale = Math.Clamp(scale, 2, 3);
        const int padX = 12;
        const int padY = 10;
        int headerH = Math.Max(28, 14 * scale);

        float slotSize = (landscape ? 25f : 20f) * scale;
        float maxW = viewSize.X * 0.92f;
        float maxH = viewSize.Y * 0.88f;

        while (slotSize > 32f)
        {
            float gridW = nCols * slotSize + (nCols - 1) * slotMargin;
            float gridH = nRows * slotSize + (nRows - 1) * slotMargin;
            float panelW = gridW + padX * 2 + 24f;
            float panelH = headerH + gridH + padY * 2 + 28f;
            if (panelW <= maxW && panelH <= maxH)
                break;
            slotSize -= 2f;
        }
        slotSize = MathF.Floor(MathF.Max(32f, slotSize));

        float finalGridW = nCols * slotSize + (nCols - 1) * slotMargin;
        float finalGridH = nRows * slotSize + (nRows - 1) * slotMargin;
        _panel.CustomMinimumSize = new Vector2(finalGridW + padX * 2 + 12f, headerH + finalGridH + padY * 2 + 16f);
        _panel.AddThemeStyleboxOverride("panel",
            PixelUiFactory.GetChromeStyle(ChromeType.Window, chromeScale, Colors.White, padX, padY));

        // 顶部标题与金币图标
        if (_customSelectTitle != null)
            _titleLabel.Text = _customSelectTitle;
        else if (_pendingTargetSource != null)
            _titleLabel.Text = _app.Text("ui.target_item");
        else if (_quickSlotSelectIndex is int qs)
            _titleLabel.Text = _app.Text("ui.bag.select_quickslot", new Dictionary<string, object?> { ["slot"] = qs + 1 });
        else
            _titleLabel.Text = _app.Text("ui.bag.title", new Dictionary<string, object?> { ["used"] = inv.Items.Count, ["cap"] = inv.Capacity });

        int titleFontSize = Math.Clamp(scale * 5 + 4, 15, 22);
        _titleLabel.AddThemeFontSizeOverride("font_size", titleFontSize);
        int goldAmount = inv.Items
            .Where(i => string.Equals(i.Definition.Category, "gold", StringComparison.OrdinalIgnoreCase)
                     || i.Definition.Id.EndsWith(":gold", StringComparison.OrdinalIgnoreCase))
            .Sum(i => i.Quantity);
        _goldLabel.Text = goldAmount.ToString();
        _goldLabel.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 4 + 4, 13, 20));
        _goldIcon.Texture = PixelUiFactory.GetItemSheetFrame(ItemSlotControl.FrameGold, Math.Max(1, scale - 1));

        // 重建统一像素格阵
        foreach (Node child in _grid.GetChildren()) child.QueueFree();
        _grid.Columns = nCols;
        _grid.AddThemeConstantOverride("h_separation", slotMargin);
        _grid.AddThemeConstantOverride("v_separation", slotMargin);

        var weapon = inv.Equipped(EquipmentSlot.Weapon);
        var secWeapon = inv.Equipped(EquipmentSlot.SecondaryWeapon);
        var armor = inv.Equipped(EquipmentSlot.Armor);
        var artifact = inv.Equipped(EquipmentSlot.Artifact);
        var misc = inv.Equipped(EquipmentSlot.Misc);
        var ring = inv.Equipped(EquipmentSlot.Ring);

        // 1. 接入全套 6 个原版装备槽：主武器、副手武器、护甲、神器、杂项、戒指
        AddEquipOrPlaceholderSlot(weapon, ItemSlotControl.FrameWeaponHolder, _app.Text("ui.bag.equip_weapon"), slotSize, scale, heroStr);
        AddEquipOrPlaceholderSlot(secWeapon, ItemSlotControl.FrameGunHolder, _app.Text("ui.bag.equip_sec_weapon"), slotSize, scale, heroStr);
        AddEquipOrPlaceholderSlot(armor, ItemSlotControl.FrameArmorHolder, _app.Text("ui.bag.equip_armor"), slotSize, scale, heroStr);
        AddEquipOrPlaceholderSlot(artifact, ItemSlotControl.FrameArtifactHolder, _app.Text("ui.bag.equip_artifact"), slotSize, scale, heroStr);
        AddEquipOrPlaceholderSlot(misc, ItemSlotControl.FrameSomething, _app.Text("ui.bag.equip_misc"), slotSize, scale, heroStr);
        AddEquipOrPlaceholderSlot(ring, ItemSlotControl.FrameRingHolder, _app.Text("ui.bag.equip_ring"), slotSize, scale, heroStr);

        // 原版 WndBag：若列数 > 6，装备行末尾自动换行，补齐 3 个透明空位对齐到第 2 行开头
        if (nCols > 6)
        {
            for (int pad = 6; pad < nCols; pad++)
            {
                var spacer = new ItemSlotControl(slotSize, scale);
                spacer.BindTransparentSpacer();
                _grid.AddChild(spacer);
            }
        }

        // 2. 背包物品槽（未装备物品依次排布，剩余容量补满暗槽）
        var unequipped = inv.Items.Where(i => inv.EquippedSlotOf(i) == null).ToList();
        for (int i = 0; i < bagCapacity; i++)
        {
            var slotCtrl = new ItemSlotControl(slotSize, scale);
            var item = i < unequipped.Count ? unequipped[i] : null;
            if (item == null)
            {
                slotCtrl.BindEmpty();
            }
            else
            {
                bool selectable = IsItemSelectableInCurrentMode(item);
                slotCtrl.BindItem(item, isEquipped: false, heroStrength: heroStr, selectable: selectable, tooltip: FormatItemName(item));
                slotCtrl.Clicked += OnSlotClicked;
                slotCtrl.RightClicked += OnSlotRightClicked;
            }
            _grid.AddChild(slotCtrl);
        }
    }

    private bool IsItemSelectableInCurrentMode(ItemInstance item)
    {
        if (_customSelectFilter != null)
            return _customSelectFilter(item);
        if (_pendingTargetSource != null)
            return _session != null && _session.CanSelectTargetItem(_pendingTargetSource, item);
        if (_quickSlotSelectIndex != null)
            return item.Definition.CanQuickSlot;
        return true;
    }

    private void AddEquipOrPlaceholderSlot(ItemInstance? equipped, int placeholderFrame, string hint, float slotSize, int uiScale, int heroStr)
    {
        var slot = new ItemSlotControl(slotSize, uiScale);
        if (equipped != null)
        {
            bool selectable = IsItemSelectableInCurrentMode(equipped);
            slot.BindItem(equipped, isEquipped: true, heroStrength: heroStr, selectable: selectable, tooltip: FormatItemName(equipped));
            slot.Clicked += OnSlotClicked;
            slot.RightClicked += OnSlotRightClicked;
        }
        else
        {
            slot.BindPlaceholder(placeholderFrame, hint);
        }
        _grid.AddChild(slot);
    }

    private void OnSlotClicked(ItemInstance item)
    {
        if (_session == null) return;

        // 0. 自定义物品选择模式（如炼金釜放料/分解充能）
        if (_customSelectCallback != null)
        {
            if (_customSelectFilter != null && !_customSelectFilter(item)) return;
            var cb = _customSelectCallback;
            Close();
            cb(item);
            return;
        }

        // 1. 卷轴/铁笔/符石等需要选择目标物品的模式
        if (_pendingTargetSource != null && _session.CanSelectTargetItem(_pendingTargetSource, item))
        {
            var source = _pendingTargetSource;
            _pendingTargetSource = null;
            if (TryHandleChoiceModalForUseItemOn(source, item))
                return;
            if (_session.Execute(new UseItemOnCommand(source.Id, item.Id)))
            {
                ActionExecuted?.Invoke();
                Close();
                return;
            }
            Refresh();
            return;
        }

        // 2. 点击底部空快捷栏触发的快速绑定模式
        if (_quickSlotSelectIndex is int qs)
        {
            if (!_session.Hero.Inventory.Bind(qs, item.Id))
                return;
            _quickSlotSelectIndex = null;
            ActionExecuted?.Invoke();
            Close();
            return;
        }

        // 3. 常规模式：弹出严格复刻原版的 WndUseItem
        OpenUseItemModal(item);
    }

    private void OnSlotRightClicked(ItemInstance item)
    {
        if (_session == null) return;
        if (_pendingTargetSource != null || _quickSlotSelectIndex != null || _customSelectCallback != null)
        {
            OnSlotClicked(item);
            return;
        }
        if (!item.Definition.CanQuickSlot)
            return;

        // 原版便捷右键绑定：寻找第一个空闲快捷栏，若已全部占用则绑定至第 1 格
        var inv = _session.Hero.Inventory;
        int existing = -1;
        int freeSlot = -1;
        for (int i = 0; i < 4; i++)
        {
            if (inv.QuickSlots[i] == item.Id) { existing = i; break; }
            if (freeSlot == -1 && (inv.QuickSlots[i] == null || inv.Find(inv.QuickSlots[i]!) == null))
                freeSlot = i;
        }

        int targetSlot = existing >= 0 ? existing : (freeSlot >= 0 ? freeSlot : 0);
        if (!inv.Bind(targetSlot, item.Id))
            return;
        StatusMessage?.Invoke(_app.Text("ui.bag.bound_quick_msg", new Dictionary<string, object?>
        {
            ["item"] = ItemDisplayHelper.ResolveDisplayName(_app, item, includeCount: false),
            ["slot"] = targetSlot + 1
        }));
        ActionExecuted?.Invoke();
        Close();
    }

    private void OpenUseItemModal(ItemInstance item)
    {
        if (_session == null) return;

        Vector2 viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);

        int scale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        int chromeScale = Math.Clamp(scale, 2, 3);
        float panelW = Mathf.Clamp(160f * scale, 300f, MathF.Min(230f * scale, viewSize.X * 0.88f));

        _usePanel.CustomMinimumSize = new Vector2(panelW, 0f);
        _usePanel.AddThemeStyleboxOverride("panel",
            PixelUiFactory.GetChromeStyle(ChromeType.Window, chromeScale, Colors.White, 12, 10));

        bool isEquipped = _session.Hero.Inventory.EquippedSlotOf(item) != null;

        // 1. IconTitle：物品图标 + 物品标题（含未鉴定外观与祝福颜色）
        var rawTex = ItemDisplayHelper.ResolveItemIcon(_app, item);
        _useIcon.Texture = (Texture2D?)PixelUiFactory.GetTrimmedTexture(rawTex) ?? rawTex;
        _useIcon.CustomMinimumSize = new Vector2(16f * Math.Max(2, scale), 16f * Math.Max(2, scale));
        _useIcon.Visible = _useIcon.Texture != null;

        _useTitle.Text = FormatItemName(item);
        _useTitle.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 5 + 4, 16, 22));
        _useTitle.AddThemeColorOverride("font_color", ItemDisplayHelper.ResolveTitleColor(item, isEquipped));

        // 2. WndInfoItem 描述与结构化数值
        _useDesc.CustomMinimumSize = new Vector2(panelW - 28f, 0f);
        _useDesc.AddThemeFontSizeOverride("normal_font_size", Math.Clamp(scale * 4 + 4, 13, 18));
        _useDesc.Text = BuildItemInfoBbCode(item, isEquipped);

        // 3. 严格复刻原版 WndUseItem.layoutButtons（每行最多 3 个等宽伸展 RedButton，默认动作文字亮黄）
        foreach (Node child in _useActionsContainer.GetChildren()) child.QueueFree();

        var actionButtons = new List<Button>();
        string? defaultAction = item.Definition.DefaultAction?.ToLowerInvariant();
        bool canEquip = !string.IsNullOrWhiteSpace(item.Definition.EquipSlot);
        bool isWand = item.Definition.Category == "wand" || item.Definition.Subcategory == "wand";
        bool isArtifact = item.Definition.Category == "artifact";
        bool canUse = !item.IsGun && !isWand && !isArtifact && item.Definition.Behaviors.Any(b => b.Trigger is null or "use");
        bool canThrow = item.Definition.Category is "missile" or "bomb"
                     || item.Definition.Behaviors.Any(b => b.Trigger is "throw_hit" or "shatter");

        if (item.IsGun)
        {
            if (isEquipped)
            {
                actionButtons.Add(CreateUseActionButton(
                    _app.Text(item.Charges <= 0 ? "ui.reload" : "ui.shoot"),
                    isDefault: defaultAction is "shoot" or null,
                    chromeScale,
                    () =>
                    {
                        if (item.Charges <= 0)
                        {
                            if (_session.Execute(new ReloadGunCommand(item.Id)))
                                ActionExecuted?.Invoke();
                            Close();
                            return;
                        }
                        Close();
                        TargetingRequested?.Invoke(item, TargetingActionKind.ShootGun);
                    }));
            }

            if (item.Charges < item.MaxCharges)
            {
                actionButtons.Add(CreateUseActionButton(
                    _app.Text("ui.reload"),
                    isDefault: false,
                    chromeScale,
                    () =>
                    {
                        if (_session.Execute(new ReloadGunCommand(item.Id)))
                            ActionExecuted?.Invoke();
                        Close();
                    }));
            }

            actionButtons.Add(CreateUseActionButton(
                _app.Text(isEquipped ? "ui.unequip" : "ui.equip"),
                isDefault: !isEquipped || defaultAction == "equip",
                chromeScale,
                () =>
                {
                    if (isEquipped && item.IsCursed)
                    {
                        StatusMessage?.Invoke(_app.Text("ui.bag.cursed_locked"));
                        _useOverlay.Visible = false;
                        return;
                    }
                    if (_session.Execute(isEquipped ? new UnequipItemCommand(item.Id) : new EquipItemCommand(item.Id)))
                    {
                        ActionExecuted?.Invoke();
                        _useOverlay.Visible = false;
                        Refresh();
                    }
                }));
        }
        else if (isWand)
        {
            var zapBtn = CreateUseActionButton(
                _app.Text("ui.zap"),
                isDefault: defaultAction is "zap" or null,
                chromeScale,
                () =>
                {
                    Close();
                    TargetingRequested?.Invoke(item, TargetingActionKind.ZapWand);
                });
            zapBtn.Disabled = item.Charges <= 0;
            actionButtons.Add(zapBtn);
        }
        else if (isArtifact)
        {
            if (isEquipped)
            {
                bool needsTarget = item.Definition.Behaviors.Any(b => b.BehaviorId == "chains_pull");
                var actBtn = CreateUseActionButton(
                    _app.Text("ui.activate"),
                    isDefault: defaultAction is "activate" or null,
                    chromeScale,
                    () =>
                    {
                        if (needsTarget)
                        {
                            Close();
                            TargetingRequested?.Invoke(item, TargetingActionKind.ActivateArtifact);
                            return;
                        }
                        if (_session.Execute(new ActivateArtifactCommand(item.Id)))
                            ActionExecuted?.Invoke();
                        Close();
                    });
                actBtn.Disabled = item.MaxCharges > 0 && item.Charges <= 0;
                actionButtons.Add(actBtn);
            }

            actionButtons.Add(CreateUseActionButton(
                _app.Text(isEquipped ? "ui.unequip" : "ui.equip"),
                isDefault: !isEquipped || defaultAction == "equip",
                chromeScale,
                () =>
                {
                    if (isEquipped && item.IsCursed)
                    {
                        StatusMessage?.Invoke(_app.Text("ui.bag.cursed_locked"));
                        _useOverlay.Visible = false;
                        return;
                    }
                    if (_session.Execute(isEquipped ? new UnequipItemCommand(item.Id) : new EquipItemCommand(item.Id)))
                    {
                        ActionExecuted?.Invoke();
                        _useOverlay.Visible = false;
                        Refresh();
                    }
                }));
        }
        else if (canEquip)
        {
            actionButtons.Add(CreateUseActionButton(
                _app.Text(isEquipped ? "ui.unequip" : "ui.equip"),
                isDefault: defaultAction is "equip" or null,
                chromeScale,
                () =>
                {
                    if (isEquipped && item.IsCursed)
                    {
                        StatusMessage?.Invoke(_app.Text("ui.bag.cursed_locked"));
                        _useOverlay.Visible = false;
                        return;
                    }
                    if (_session.Execute(isEquipped ? new UnequipItemCommand(item.Id) : new EquipItemCommand(item.Id)))
                    {
                        ActionExecuted?.Invoke();
                        _useOverlay.Visible = false;
                        Refresh();
                    }
                }));
        }

        if (canUse)
        {
            string useVerb = ResolveUseVerb(item);
            bool useIsDefault = defaultAction is "use" or "drink" or "read" or "eat" or "plant"
                || (defaultAction == null && !canEquip && !item.IsGun && !isArtifact);
            actionButtons.Add(CreateUseActionButton(
                useVerb,
                isDefault: useIsDefault,
                chromeScale,
                () =>
                {
                    if (item.Definition.TargetFilter != null)
                    {
                        _pendingTargetSource = item;
                        _useOverlay.Visible = false;
                        Refresh();
                        return;
                    }
                    if (_session.Execute(new UseItemCommand(item.Id)))
                    {
                        ActionExecuted?.Invoke();
                        Close();
                    }
                    else
                    {
                        _pendingTargetSource = item;
                        _useOverlay.Visible = false;
                        Refresh();
                    }
                }));
        }

        if (canThrow)
        {
            bool throwIsDefault = defaultAction == "throw"
                || (defaultAction == null && !canEquip && !canUse && !item.IsGun && !isWand && !isArtifact);
            actionButtons.Add(CreateUseActionButton(
                _app.Text("ui.throw"),
                isDefault: throwIsDefault,
                chromeScale,
                () =>
                {
                    Close();
                    TargetingRequested?.Invoke(item, TargetingActionKind.ThrowItem);
                }));
        }

        actionButtons.Add(CreateUseActionButton(
            _app.Text("ui.drop"),
            isDefault: false,
            chromeScale,
            () =>
            {
                if (isEquipped && item.IsCursed)
                {
                    StatusMessage?.Invoke(_app.Text("ui.bag.cursed_locked"));
                    _useOverlay.Visible = false;
                    return;
                }
                if (_session.Execute(new DropItemCommand(item.Id)))
                    ActionExecuted?.Invoke();
                _useOverlay.Visible = false;
                Refresh();
            }));

        const int maxPerRow = 3;
        for (int i = 0; i < actionButtons.Count; i += maxPerRow)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 4);
            _useActionsContainer.AddChild(row);

            int end = Math.Min(actionButtons.Count, i + maxPerRow);
            for (int j = i; j < end; j++)
            {
                var b = actionButtons[j];
                b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                row.AddChild(b);
            }
        }

        _useOverlay.Visible = true;
    }

    private string ResolveUseVerb(ItemInstance item)
    {
        string? act = item.Definition.DefaultAction;
        if (!string.IsNullOrEmpty(act))
        {
            string key = $"ui.{act}";
            string loc = _app.Text(key);
            if (loc != key) return loc;
        }
        return _app.Text("ui.use");
    }

    private bool TryHandleChoiceModalForUseItemOn(ItemInstance source, ItemInstance target)
    {
        if (_session == null) return false;
        string srcId = source.Definition.Id;
        string targetName = ItemDisplayHelper.ResolveDisplayName(_app, target, includeCount: false);

        if (srcId == "base:stone_augmentation")
        {
            if (!Inventory.TrySlot(target, out var slot)
                || slot is not (EquipmentSlot.Weapon or EquipmentSlot.SecondaryWeapon or EquipmentSlot.Armor))
            {
                Refresh();
                return true;
            }

            var options = slot == EquipmentSlot.Armor
                ? new List<(string Label, Action OnSelected)>
                {
                    (_app.Text("ui.augment.defense"), () => ExecuteChoiceUseOn(source, target, "defense")),
                    (_app.Text("ui.augment.evasion"), () => ExecuteChoiceUseOn(source, target, "evasion"))
                }
                : new List<(string Label, Action OnSelected)>
                {
                    (_app.Text("ui.augment.damage"), () => ExecuteChoiceUseOn(source, target, "damage")),
                    (_app.Text("ui.augment.speed"), () => ExecuteChoiceUseOn(source, target, "speed"))
                };

            ShowChoiceModal(
                _app.Text("ui.augment.title"),
                _app.Text("ui.augment.desc", new Dictionary<string, object?> { ["item"] = targetName }),
                options);
            return true;
        }

        if (srcId == "base:scroll_enchantment")
        {
            if (!Inventory.TrySlot(target, out var slot)
                || slot is not (EquipmentSlot.Weapon or EquipmentSlot.SecondaryWeapon or EquipmentSlot.Armor))
            {
                Refresh();
                return true;
            }

            string kind = slot == EquipmentSlot.Armor ? "armor_glyph" : "weapon_enchant";
            var pool = _session.Database.Enchantments
                .Where(e => e.Kind == kind && !e.IsCurse && e.Id != target.EnchantmentId)
                .OrderBy(e => e.Id, StringComparer.Ordinal)
                .ToList();
            if (pool.Count == 0)
            {
                Refresh();
                return true;
            }

            var picks = pool.OrderBy(_ => _session.Random.NextInt(10000)).Take(3).ToList();
            var options = picks.Select(e => (
                Label: _app.Text(e.NameKey),
                OnSelected: (Action)(() => ExecuteChoiceUseOn(source, target, e.Id))
            )).ToList();

            ShowChoiceModal(
                _app.Text("ui.enchant.title"),
                _app.Text("ui.enchant.desc", new Dictionary<string, object?> { ["item"] = targetName }),
                options);
            return true;
        }

        if (srcId == "base:stone_intuition")
        {
            if (target.IsIdentified)
            {
                Refresh();
                return true;
            }

            string cat = target.Definition.Category;
            var candidates = _session.Database.Items
                .Where(d => d.Category == cat && !_session.IdentificationState.IsTypeIdentified(d.Id))
                .OrderBy(d => d.Id, StringComparer.Ordinal)
                .Take(6)
                .ToList();
            if (candidates.Count == 0)
            {
                Refresh();
                return true;
            }

            var options = candidates.Select(d => (
                Label: _app.Text(d.NameKey),
                OnSelected: (Action)(() => ExecuteChoiceUseOn(source, target, d.Id))
            )).ToList();

            ShowChoiceModal(
                _app.Text("ui.intuition.title"),
                _app.Text("ui.intuition.desc", new Dictionary<string, object?> { ["item"] = targetName }),
                options);
            return true;
        }

        return false;
    }

    private void ShowChoiceModal(string title, string message, IReadOnlyList<(string Label, Action OnSelected)> options)
    {
        DismissChoiceModal();
        _choiceModal = PixelUiFactory.CreateOptionsModal(
            this,
            title,
            message,
            options,
            titleIcon: null,
            onCancelled: () =>
            {
                _choiceModal = null;
                Refresh();
            });
    }

    private void ExecuteChoiceUseOn(ItemInstance source, ItemInstance target, string choiceParam)
    {
        _choiceModal = null;
        if (_session != null && _session.Execute(new UseItemOnCommand(source.Id, target.Id, choiceParam)))
        {
            ActionExecuted?.Invoke();
            Close();
            return;
        }
        Refresh();
    }

    private Button CreateUseActionButton(string label, bool isDefault, int scale, Action onPressed)
    {
        var btn = new Button
        {
            Text = label,
            CustomMinimumSize = new Vector2(0f, Math.Max(30f, 12f * scale))
        };
        btn.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 4 + 4, 13, 18));
        PixelUiFactory.ApplyButtonChrome(btn, ChromeType.RedButton, scale, 8, 4);
        btn.AddThemeColorOverride("font_color", isDefault ? new Color(1f, 0.94f, 0.35f) : new Color(0.97f, 0.96f, 0.92f));
        btn.Pressed += onPressed;
        return btn;
    }

    private string BuildItemInfoBbCode(ItemInstance item, bool isEquipped)
    {
        if (!item.IsIdentified && item.Definition.Identifiable == true)
            return _app.BbCode("ui.bag.unidentified_desc");

        var lines = new List<string> { _app.BbCode(item.Definition.DescriptionKey) };

        if (item.Definition.BaseValues.TryGetValue("attack_min", out double amin)
            && item.Definition.BaseValues.TryGetValue("attack_max", out double amax))
        {
            int minDmg = (int)amin + item.UpgradeLevel;
            int maxDmg = (int)amax + item.UpgradeLevel * 2;
            string atkText = _app.BbCode("ui.bag.stat_attack", new Dictionary<string, object?> { ["min"] = Math.Max(0, minDmg), ["max"] = Math.Max(0, maxDmg) });
            lines.Add($"\n[color=#B8D4FF]{atkText}[/color]");
        }

        if (item.Definition.BaseValues.TryGetValue("defense_min", out double dmin)
            && item.Definition.BaseValues.TryGetValue("defense_max", out double dmax))
        {
            int minDef = (int)dmin + item.UpgradeLevel;
            int maxDef = (int)dmax + item.UpgradeLevel * 2;
            string defText = _app.BbCode("ui.bag.stat_defense", new Dictionary<string, object?> { ["min"] = Math.Max(0, minDef), ["max"] = Math.Max(0, maxDef) });
            lines.Add($"[color=#B8D4FF]{defText}[/color]");
        }

        if (item.Definition.StrengthRequirement > 0 && _session != null)
        {
            int heroStr = (int)_session.Hero.Stats.GetFinal("base:strength");
            int req = item.Definition.StrengthRequirement;
            string hex = heroStr >= req ? "#D2F4C8" : "#FF6464";
            string strText = _app.BbCode("ui.bag.need_str", new Dictionary<string, object?> { ["str"] = req });
            lines.Add($"[color={hex}]{strText}[/color]");
        }

        if ((item.BlessedTypeKnown || isEquipped) && item.BlessedType != BlessedType.Normal)
        {
            string blessColor = item.BlessedType switch
            {
                BlessedType.Cursed => "#FF6688",
                BlessedType.Divine => "#FFE666",
                _ => "#78D4FF"
            };
            string blessLine = _app.Text("ui.bag.blessing", new Dictionary<string, object?> { ["blessing"] = ItemDisplayHelper.FormatBlessing(_app, item.BlessedType) });
            lines.Add($"[color={blessColor}]{blessLine}[/color]");
        }

        if (!string.IsNullOrEmpty(item.EnchantmentId) && _app.Data.Database.Enchantments.TryGet(item.EnchantmentId, out var ench))
        {
            string eColor = ench.IsCurse ? "#FF6688" : (string.IsNullOrWhiteSpace(ench.ColorHex) ? "#A6E2FF" : ench.ColorHex);
            string eLine = _app.Text("ui.bag.enchantment", new Dictionary<string, object?>
            {
                ["name"] = _app.Text(ench.NameKey),
                ["desc"] = _app.Text(ench.DescriptionKey)
            });
            lines.Add($"[color={eColor}]{eLine}[/color]");
        }

        if (item.MaxCharges > 0)
            lines.Add($"[color=#8CE4FF]{_app.Text("ui.bag.charges", new Dictionary<string, object?> { ["cur"] = item.Charges, ["max"] = item.MaxCharges })}[/color]");

        if (item.MaxDurability > 0)
            lines.Add($"[color=#D8D8E4]{_app.Text("ui.bag.durability", new Dictionary<string, object?> { ["cur"] = item.Durability, ["max"] = item.MaxDurability })}[/color]");

        string aspects = ItemDisplayHelper.FormatAspects(_app, item.Aspects);
        if (!string.IsNullOrEmpty(aspects))
            lines.Add($"[color=#C0C4D4]{_app.Text("ui.bag.aspects", new Dictionary<string, object?> { ["aspects"] = aspects })}[/color]");

        return string.Join("\n", lines);
    }

    private string FormatItemName(ItemInstance item) =>
        ItemDisplayHelper.ResolveDisplayName(_app, item, includeCount: true);
}
