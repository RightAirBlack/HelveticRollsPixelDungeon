using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Items;
using HelveticRollsPixelDungeon.Bootstrap;
using HelveticRollsPixelDungeon.Rendering;

namespace HelveticRollsPixelDungeon.UI;

public enum TargetingActionKind
{
    ShootGun,
    ZapWand,
    ThrowItem,
    ActivateArtifact,
    DeveloperCell,
    DeveloperPlacement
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
    internal int QuickSlotPageStart { get; set; }
    private string? _customSelectTitle;
    private Func<ItemInstance, bool>? _customSelectFilter;
    private Action<ItemInstance>? _customSelectCallback;

    private PanelContainer _panel = null!;
    private Label _titleLabel = null!;
    private Label _goldLabel = null!;
    private TextureRect _goldIcon = null!;
    private HBoxContainer _headerRow = null!;
    private Bag? _activeBag;
    private VBoxContainer _shell = null!;
    private MarginContainer _tabInset = null!;
    private ScrollContainer _tabScroll = null!;
    private HBoxContainer _tabs = null!;
    private ScrollContainer _gridScroll = null!;
    private GridContainer _grid = null!;

    // 原版 WndUseItem 叠层子窗
    private Control _useOverlay = null!;
    private PanelContainer _usePanel = null!;
    private ItemSpriteControl _useIcon = null!;
    private Label _useTitle = null!;
    private PixelRichText _useDesc = null!;
    private VBoxContainer _useActionsContainer = null!;
    private Control? _choiceModal;

    public event Action? Closed;
    public event Action<ItemInstance>? DeveloperToolRequested;
    public event Action<ItemInstance>? DeveloperSelectionRequested;
    public event Action? ActionExecuted;
    public event Action<string, object?>? StatusMessage;
    public event Action<ItemInstance, TargetingActionKind>? TargetingRequested;

    public override void _Ready()
    {
        Theme = ThemeFactory.GetDefaultTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;

        var backdrop = new ColorRect { Color = new Color(0f, 0f, 0f, 0.65f) };
        AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PixelUiFactory.BindBackdropDismiss(backdrop, Close);

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _panel = new PanelContainer();
        _shell = new VBoxContainer();
        center.AddChild(_shell);
        _shell.AddChild(_panel);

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

        _tabScroll = new ScrollContainer
        {
            FollowFocus = true,
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        _tabInset = new MarginContainer();
        _shell.AddChild(_tabInset);
        _tabInset.AddChild(_tabScroll);
        _tabs = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
        _tabScroll.AddChild(_tabs);

        _gridScroll = new ScrollContainer
        {
            FollowFocus = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        root.AddChild(_gridScroll);
        _grid = new GridContainer { Columns = 7, SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        _gridScroll.AddChild(_grid);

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

        _useIcon = new ItemSpriteControl
        {
            ScaleMode = ItemSpriteScaleMode.FitContainer
        };
        header.AddChild(_useIcon);

        _useTitle = new Label
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        header.AddChild(_useTitle);

        _useDesc = new PixelRichText();
        box.AddChild(_useDesc);

        _useActionsContainer = new VBoxContainer();
        _useActionsContainer.AddThemeConstantOverride("separation", 4);
        box.AddChild(_useActionsContainer);
        AdaptiveWindowHelper.Bind(_useOverlay, _usePanel, _useDesc, new()
        {
            BaseLogicalWidth = 160f,
            ManageFontSize = !GamePlatform.IsAndroid,
            MinContentWidthProvider = _ => _useActionsContainer.GetCombinedMinimumSize().X,
            OnApplyLayout = ApplyUseLayout
        });
    }

    /// <summary>标题和操作行随窗口缩放，助手按剩余空间限制正文高度。</summary>
    private void ApplyUseLayout(AdaptiveWindowLayout layout)
    {
        bool mobile = GamePlatform.IsAndroid;
        int iconScale = Math.Max(mobile ? 4 : 2, layout.Scale);
        _useIcon.CustomMinimumSize = Vector2.One * (16f * iconScale);
        _useTitle.AddThemeFontSizeOverride("font_size", mobile ? Math.Clamp(layout.Scale * 6, 24, 30)
            : Math.Clamp(layout.Scale * 5 + 4, 16, 22));

        // 手机按可用高度分配按钮行，横屏时至少给说明留出四行可滚动空间。
        float buttonHeight = Math.Max(30f, 12f * layout.ChromeScale);
        int fontSize = layout.FontSize;
        if (mobile)
        {
            fontSize = Math.Clamp(layout.Scale * 5, 22, 26);
            _useDesc.BaseFontSize = fontSize;
            int rows = Math.Max(1, _useActionsContainer.GetChildCount());
            float available = layout.MaxContentHeight - _useIcon.CustomMinimumSize.Y - 6 * fontSize - 12;
            buttonHeight = Math.Clamp(MathF.Floor(available / rows) - 8, 60f, 96f);
            _useActionsContainer.AddThemeConstantOverride("separation", 8);
        }
        foreach (HBoxContainer row in _useActionsContainer.GetChildren())
        {
            foreach (Button button in row.GetChildren())
            {
                button.CustomMinimumSize = new Vector2(0f, buttonHeight);
                button.AddThemeFontSizeOverride("font_size", fontSize);
                Color textColor = button.GetThemeColor("font_color");
                PixelUiFactory.ApplyButtonChrome(button, ChromeType.RedButton, layout.ChromeScale, 8, 4);
                button.AddThemeColorOverride("font_color", textColor);
            }
        }
    }

    public void Open(GameSession session)
    {
        if (session != _session) _activeBag = null;
        _session = session;
        _pendingTargetSource = null;
        _quickSlotSelectIndex = null;
        _customSelectTitle = null;
        _customSelectFilter = null;
        _customSelectCallback = null;
        _useOverlay.Visible = false;
        Visible = true;
        Refresh();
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
        Visible = true;
        Refresh();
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
        Visible = true;
        Refresh();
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
        Visible = true;
        Refresh();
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
        Refresh();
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

    private string BagTitle(Bag bag) =>
        _app.Text(bag.Owner == null ? "ui.bag.title" : "ui.bag.container", new Dictionary<string, object?>
        {
            ["name"] = bag.Owner == null ? "" : FormatItemName(bag.Owner),
            ["used"] = bag.Items.Count,
            ["cap"] = bag.Capacity
        });

    /// <summary>按容器实例切页，保留选材、使用目标或快捷栏绑定模式。</summary>
    /// <param name="bag">要显示的主包或子袋。</param>
    private void SelectBag(Bag bag)
    {
        _useOverlay.Visible = false;
        _activeBag = bag;
        _gridScroll.ScrollVertical = 0;
        Refresh();
    }

    /// <summary>标准袋使用界面图集的独立小图标，自定义袋沿用自己的物品图标。</summary>
    /// <param name="bag">页签对应的袋子。</param>
    /// <param name="scale">整倍像素缩放。</param>
    /// <returns>页签图标。</returns>
    private Texture2D? TabIcon(Bag bag, int scale) => bag.Owner?.Def.Id switch
    {
        null => PixelUiFactory.GetIcon(UiIcon.Backpack, scale),
        BaseItemIds.VelvetPouch => PixelUiFactory.GetIcon(UiIcon.SeedPouch, scale),
        BaseItemIds.ScrollHolder => PixelUiFactory.GetIcon(UiIcon.ScrollHolder, scale),
        BaseItemIds.PotionBandolier => PixelUiFactory.GetIcon(UiIcon.PotionBandolier, scale),
        BaseItemIds.MagicalHolster => PixelUiFactory.GetIcon(UiIcon.WandHolster, scale),
        _ => ItemDisplayHelper.ResolveItemIcon(_app, bag.Owner)
    };

    /// <summary>页签压住窗口下边框，左右各留一像素。未选中的图标上移两像素并裁去伸入窗口的部分。</summary>
    /// <param name="bags">主包在首位的容器列表。</param>
    /// <param name="chromeScale">窗口边框的缩放倍数。</param>
    /// <param name="tabScale">页签本身的整倍缩放。</param>
    private void BuildTabs(Bag[] bags, int chromeScale, int tabScale)
    {
        foreach (Node child in _tabs.GetChildren())
        {
            _tabs.RemoveChild(child);
            child.QueueFree();
        }
        _tabInset.Visible = bags.Length > 1;
        if (!_tabInset.Visible) return;
        PixelUiFactory.LayoutBottomTabs(_shell, _tabInset, _tabs, chromeScale, tabScale);
        _tabScroll.CustomMinimumSize = new Vector2(0, 20 * tabScale);
        foreach (var bag in bags)
        {
            bool active = bag == _activeBag;
            var tab = PixelUiFactory.CreateBottomTab(TabIcon(bag, tabScale), BagTitle(bag), active, tabScale, 20, new(10, 10));
            _tabs.AddChild(tab);
            tab.Pressed += () =>
            {
                if (bag != _activeBag) SelectBag(bag);
            };
        }
    }

    public void Refresh()
    {
        if (_session == null) return;
        var inv = _session.Hero.Inventory;
        int heroStr = (int)_session.Hero.Stats.GetFinal(BaseStatIds.Strength);

        Vector2 viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);

        int scale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        bool landscape = PixelUiFactory.IsLandscape(viewSize);

        // 按原版 WndBag：横屏 9 列（SLOT 25），竖屏/移动紧凑模式 6 列（SLOT 20），且保持首行 6 装备槽后换行。
        int nCols = landscape ? 9 : 6;
        int slotMargin = Math.Max(1, scale);
        var bags = inv.Bags.ToArray();
        if (_activeBag == null || !bags.Contains(_activeBag)) _activeBag = inv.Backpack;
        // 各页共用同一窗口尺寸，切换时页签保持在原鼠标位置。
        int bagCapacity = bags.Max(b => b.Capacity + (b.Owner == null ? 0 : 1));
        int equipCellCount = landscape ? 9 : 6; // 横屏第一行末尾 3 格透明占位，让背包物品从第 2 行第 0 列齐整开始
        int totalCells = equipCellCount + bagCapacity;
        int nRows = (int)MathF.Ceiling(totalCells / (float)nCols);

        // 动态计算绝对不越界的 slotSize（对照 WndBag.java 自适应循环收缩）
        int chromeScale = Math.Clamp(scale, 2, 3);
        int tabScale = PixelUiFactory.GetTabScale(scale, chromeScale);
        int padX = 6 * chromeScale;
        int padY = 6 * chromeScale;
        BuildTabs(bags, chromeScale, tabScale);
        int headerH = 14 * scale;
        int tabExtension = bags.Length > 1 ? 14 * tabScale : 0;

        float slotSize = (landscape ? 25f : 20f) * scale;
        float maxW = viewSize.X * 0.92f;
        float maxH = viewSize.Y * 0.92f - tabExtension;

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
        float visibleGridH = Math.Min(finalGridH, Math.Max(slotSize, maxH - headerH - padY * 2 - 28f));
        float scrollbarW = visibleGridH < finalGridH ? 20f : 0f;
        _gridScroll.CustomMinimumSize = new Vector2(finalGridW + scrollbarW, visibleGridH);
        _panel.CustomMinimumSize = new Vector2(finalGridW + scrollbarW + padX * 2, headerH + visibleGridH + padY * 2 + 6f);
        _panel.AddThemeStyleboxOverride("panel",
            PixelUiFactory.GetChromeStyle(bags.Length > 1 ? ChromeType.TabSet : ChromeType.Window, chromeScale, Colors.White, padX, padY));

        // 顶部标题与金币图标
        if (_customSelectTitle != null)
            _titleLabel.Text = _customSelectTitle;
        else if (_pendingTargetSource != null)
            _titleLabel.Text = _app.Text("ui.target_item");
        else if (_quickSlotSelectIndex is int qs)
            _titleLabel.Text = _app.Text("ui.bag.select_quickslot", new Dictionary<string, object?> { ["slot"] = qs + 1 });
        else
            _titleLabel.Text = BagTitle(_activeBag);
        if (_customSelectTitle != null || _pendingTargetSource != null || _quickSlotSelectIndex != null)
            _titleLabel.Text += " · " + BagTitle(_activeBag);
        _titleLabel.TooltipText = _titleLabel.Text;

        int titleFontSize = Math.Clamp(scale * 5 + 4, 15, 22);
        _titleLabel.AddThemeFontSizeOverride("font_size", titleFontSize);
        int goldAmount = inv.Items
            .Where(i => string.Equals(i.Def.Category, ItemCategories.Gold, StringComparison.OrdinalIgnoreCase)
                     || i.Def.Id.EndsWith(DefIdPatterns.GoldSuffix, StringComparison.OrdinalIgnoreCase))
            .Sum(i => i.Quantity);
        _goldLabel.Text = goldAmount.ToString();
        _goldLabel.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 4 + 4, 13, 20));
        _goldIcon.Texture = PixelUiFactory.GetItemSprite(BaseItemIds.Gold, Math.Max(1, scale - 1));

        // 重建统一像素格阵
        foreach (Node child in _grid.GetChildren())
        {
            _grid.RemoveChild(child);
            child.QueueFree();
        }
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
        AddEquipOrPlaceholderSlot(weapon, SpriteKeys.HolderWeapon, _app.Text("ui.bag.equip_weapon"), slotSize, scale, heroStr);
        AddEquipOrPlaceholderSlot(secWeapon, SpriteKeys.HolderGun, _app.Text("ui.bag.equip_sec_weapon"), slotSize, scale, heroStr);
        AddEquipOrPlaceholderSlot(armor, SpriteKeys.HolderArmor, _app.Text("ui.bag.equip_armor"), slotSize, scale, heroStr);
        AddEquipOrPlaceholderSlot(artifact, SpriteKeys.HolderArtifact, _app.Text("ui.bag.equip_artifact"), slotSize, scale, heroStr);
        AddEquipOrPlaceholderSlot(misc, SpriteKeys.Default, _app.Text("ui.bag.equip_misc"), slotSize, scale, heroStr);
        AddEquipOrPlaceholderSlot(ring, SpriteKeys.HolderRing, _app.Text("ui.bag.equip_ring"), slotSize, scale, heroStr);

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
        var unequipped = _activeBag.Items.Where(i => i.Bag == null && inv.EquippedSlotOf(i) == null).ToList();
        // 首格复用主包中的袋子实例，仅加入显示列表，不占子袋容量或改变物品归属。
        if (_activeBag.Owner is { } owner) unequipped.Insert(0, owner);
        for (int i = 0; i < unequipped.Count + _activeBag.FreeSlots; i++)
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
            return item.Def.CanQuickSlot;
        return true;
    }

    private void AddEquipOrPlaceholderSlot(ItemInstance? equipped, string placeholderFrame, string hint, float slotSize, int uiScale, int heroStr)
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
            if (_session.BeginHeroAction(new UseItemOnCommand(source.Id, item.Id)))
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
        if (!item.Def.CanQuickSlot)
            return;

        // 优先填充当前页，再查另一页；已有绑定保持原位。
        var inv = _session.Hero.Inventory;
        int existing = -1;
        int freeSlot = -1;
        for (int offset = 0; offset < Inventory.QuickSlotCount; offset++)
        {
            int i = (QuickSlotPageStart + offset) % Inventory.QuickSlotCount;
            if (inv.QuickSlots[i] == item.Id) { existing = i; break; }
            if (freeSlot == -1 && (inv.QuickSlots[i] == null || inv.Find(inv.QuickSlots[i]!) == null))
                freeSlot = i;
        }

        int targetSlot = existing >= 0 ? existing : (freeSlot >= 0 ? freeSlot : QuickSlotPageStart);
        if (!inv.Bind(targetSlot, item.Id))
            return;
        StatusMessage?.Invoke("$ui.bag.bound_quick_msg", new
        {
            item = QuickSlotNameSource(item),
            slot = targetSlot + 1
        });
        ActionExecuted?.Invoke();
        Close();
    }

    /// <summary>只保存绑定时可见的名称键和等级，之后鉴定物品或切换语言都不会改写历史状态。</summary>
    private string QuickSlotNameSource(ItemInstance item)
    {
        if (!item.IsIdentified && item.Def.Identifiable == true && !string.IsNullOrEmpty(item.AppearanceKey))
        {
            string key = $"appearance.{item.AppearanceKey}";
            return _app.Text(key) == key ? $"${item.Def.NameKey}" : $"${key}";
        }
        string suffix = item.UpgradeLevel == 0 ? "" : $" {item.UpgradeLevel:+0;-0}";
        return $"${item.Def.NameKey}{suffix}";
    }

    private void OpenUseItemModal(ItemInstance item)
    {
        if (_session == null) return;

        bool isEquipped = _session.Hero.Inventory.EquippedSlotOf(item) != null;

        // 1. IconTitle：物品图标 + 物品标题（含未鉴定外观与祝福颜色）
        _useIcon.BindItem(item);
        _useIcon.Visible = _useIcon.HasTexture;

        _useTitle.Text = FormatItemName(item);
        _useTitle.AddThemeColorOverride("font_color", ItemDisplayHelper.ResolveTitleColor(item, isEquipped));

        // 2. WndInfoItem 描述与结构化数值
        _useDesc.SetRichTextLines(BuildItemInfoRichText(item, isEquipped));

        // 3. 严格复刻原版 WndUseItem.layoutButtons（每行最多 3 个等宽伸展 RedButton，默认动作文字亮黄）
        foreach (Node child in _useActionsContainer.GetChildren()) child.QueueFree();

        var actionButtons = new List<Button>();
        string? defaultAction = item.Def.DefaultAction?.ToLowerInvariant();
        bool canEquip = !string.IsNullOrWhiteSpace(item.Def.EquipSlot);
        bool isWand = item.Def.Category == ItemCategories.Wand || item.Def.Subcategory == ItemCategories.Wand;
        bool isArtifact = item.Def.Category == ItemCategories.Artifact;
        bool canUse = item.Bag == null && !item.IsGun && !isWand && !isArtifact && item.Def.Behaviors.Any(b => b.Trigger is null or BehaviorTriggers.Use);

        // 对齐原版 Item.actions，先放通用动作，再追加各类物品的专属动作。
        if (item.Def.CanDrop)
        {
            var dropButton = CreateUseActionButton(_app.Text("ui.drop"), isDefault: false, () =>
            {
                if (_session.BeginHeroAction(new DropItemCommand(item.Id)))
                    ActionExecuted?.Invoke();
                Close();
            });
            dropButton.Disabled = !_session.Hero.Inventory.CanDrop(item);
            actionButtons.Add(dropButton);

            if (item.Def.CanThrow)
            {
                var throwButton = CreateUseActionButton(_app.Text("ui.throw"), defaultAction == ItemActions.Throw, () =>
                {
                    Close();
                    TargetingRequested?.Invoke(item, TargetingActionKind.ThrowItem);
                });
                throwButton.Disabled = !_session.Hero.Inventory.CanThrow(item);
                actionButtons.Add(throwButton);
            }
        }

        if (item.IsGun)
        {
            if (isEquipped)
            {
                actionButtons.Add(CreateUseActionButton(
                    _app.Text(item.Charges <= 0 ? "ui.reload" : "ui.shoot"),
                    isDefault: defaultAction is ItemActions.Shoot or null,
                    () =>
                    {
                        if (item.Charges <= 0)
                        {
                            if (_session.BeginHeroAction(new ReloadGunCommand(item.Id)))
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
                    () =>
                    {
                        if (_session.BeginHeroAction(new ReloadGunCommand(item.Id)))
                            ActionExecuted?.Invoke();
                        Close();
                    }));
            }

            actionButtons.Add(CreateUseActionButton(
                _app.Text(isEquipped ? "ui.unequip" : "ui.equip"),
                isDefault: !isEquipped || defaultAction == ItemActions.Equip,
                () =>
                {
                    if (isEquipped && item.IsCursed)
                    {
                        StatusMessage?.Invoke("$ui.bag.cursed_locked", null);
                        _useOverlay.Visible = false;
                        return;
                    }
                    if (_session.BeginHeroAction(isEquipped ? new UnequipItemCommand(item.Id) : new EquipItemCommand(item.Id)))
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
                isDefault: defaultAction is ItemActions.Zap or null,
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
                bool needsTarget = item.Def.Behaviors.Any(b => b.BehaviorId == BehaviorIds.ChainsPull);
                var actBtn = CreateUseActionButton(
                    _app.Text("ui.activate"),
                    isDefault: defaultAction is ItemActions.Activate or null,
                    () =>
                    {
                        if (needsTarget)
                        {
                            Close();
                            TargetingRequested?.Invoke(item, TargetingActionKind.ActivateArtifact);
                            return;
                        }
                        if (_session.BeginHeroAction(new ActivateArtifactCommand(item.Id)))
                            ActionExecuted?.Invoke();
                        Close();
                    });
                actBtn.Disabled = item.MaxCharges > 0 && item.Charges <= 0;
                actionButtons.Add(actBtn);
            }

            actionButtons.Add(CreateUseActionButton(
                _app.Text(isEquipped ? "ui.unequip" : "ui.equip"),
                isDefault: !isEquipped || defaultAction == ItemActions.Equip,
                () =>
                {
                    if (isEquipped && item.IsCursed)
                    {
                        StatusMessage?.Invoke("$ui.bag.cursed_locked", null);
                        _useOverlay.Visible = false;
                        return;
                    }
                    if (_session.BeginHeroAction(isEquipped ? new UnequipItemCommand(item.Id) : new EquipItemCommand(item.Id)))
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
                isDefault: defaultAction is ItemActions.Equip or null,
                () =>
                {
                    if (isEquipped && item.IsCursed)
                    {
                        StatusMessage?.Invoke("$ui.bag.cursed_locked", null);
                        _useOverlay.Visible = false;
                        return;
                    }
                    if (_session.BeginHeroAction(isEquipped ? new UnequipItemCommand(item.Id) : new EquipItemCommand(item.Id)))
                    {
                        ActionExecuted?.Invoke();
                        _useOverlay.Visible = false;
                        Refresh();
                    }
                }));
        }

        if (_session.ResolveDeveloperTool(item.Id) is { } tool)
        {
            if (tool is DeveloperTool.MobSpawner or DeveloperTool.TerrainEditor)
            {
                var choose = tool == DeveloperTool.MobSpawner ? DeveloperUi.ChooseMob : DeveloperUi.ChooseTerrain;
                actionButtons.Add(CreateUseActionButton(_app.Text(choose), false, () =>
                {
                    Close();
                    DeveloperSelectionRequested?.Invoke(item);
                }));
            }
            string verb = defaultAction switch
            {
                ItemActions.Spawn => DeveloperUi.Spawn,
                ItemActions.Paint => DeveloperUi.Paint,
                _ => "ui.use"
            };
            actionButtons.Add(CreateUseActionButton(_app.Text(verb), true, () =>
            {
                Close();
                DeveloperToolRequested?.Invoke(item);
            }));
        }
        else if (canUse)
        {
            string useVerb = ResolveUseVerb(item);
            bool useIsDefault = defaultAction is ItemActions.Use or ItemActions.Drink or ItemActions.Read or ItemActions.Eat or ItemActions.Plant
                || (defaultAction == null && !canEquip && !item.IsGun && !isArtifact);
            actionButtons.Add(CreateUseActionButton(
                useVerb,
                isDefault: useIsDefault,
                () =>
                {
                    if (item.Def.TargetFilter != null)
                    {
                        _pendingTargetSource = item;
                        _useOverlay.Visible = false;
                        Refresh();
                        return;
                    }
                    if (_session.BeginHeroAction(new UseItemCommand(item.Id)))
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

        const int maxPerRow = 3;
        for (int i = 0; i < actionButtons.Count; i += maxPerRow)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", GamePlatform.IsAndroid ? 8 : 4);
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
        string? act = item.Def.DefaultAction;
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
        string srcId = source.Def.Id;
        string targetName = ItemDisplayHelper.ResolveDisplayName(_app, target, includeCount: false);

        if (srcId == BaseItemIds.StoneAugmentation)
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

        if (srcId == BaseItemIds.ScrollEnchantment)
        {
            if (!Inventory.TrySlot(target, out var slot)
                || slot is not (EquipmentSlot.Weapon or EquipmentSlot.SecondaryWeapon or EquipmentSlot.Armor))
            {
                Refresh();
                return true;
            }

            string kind = slot == EquipmentSlot.Armor ? EnchantmentKinds.ArmorGlyph : EnchantmentKinds.WeaponEnchant;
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

        if (srcId == BaseItemIds.StoneIntuition)
        {
            if (target.IsIdentified)
            {
                Refresh();
                return true;
            }

            string cat = target.Def.Category;
            var candidates = _session.Database.Items
                .Where(d => !d.IsDeveloper && d.Category == cat && !_session.IdentificationState.IsTypeIdentified(d.Id))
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
        if (_session != null && _session.BeginHeroAction(new UseItemOnCommand(source.Id, target.Id, choiceParam)))
        {
            ActionExecuted?.Invoke();
            Close();
            return;
        }
        Refresh();
    }

    private Button CreateUseActionButton(string label, bool isDefault, Action onPressed)
    {
        var btn = new Button { Text = label };
        btn.AddThemeColorOverride("font_color", isDefault ? new Color(1f, 0.94f, 0.35f) : new Color(0.97f, 0.96f, 0.92f));
        btn.Pressed += onPressed;
        return btn;
    }

    /// <summary>保留每行的翻译键和独立参数，避免数值占位符相互覆盖。</summary>
    private IEnumerable<(string Source, object? Args)> BuildItemInfoRichText(ItemInstance item, bool isEquipped)
    {
        if (!item.IsIdentified && item.Def.Identifiable == true)
        {
            yield return ("$ui.bag.unidentified_desc", null);
            yield break;
        }

        yield return ($"${item.Def.DescriptionKey}", null);
        if (_session?.ResolveDeveloperTool(item.Id) is { } tool && _session.DeveloperSelectionKey(tool) is { } key)
            yield return ($"\n${DeveloperUi.Current}", new { name = $"${key}" });

        if (item.Def.BaseValues.TryGetValue(ItemValueKeys.AttackMin, out double amin)
            && item.Def.BaseValues.TryGetValue(ItemValueKeys.AttackMax, out double amax))
        {
            int minDmg = (int)amin + item.UpgradeLevel;
            int maxDmg = (int)amax + item.UpgradeLevel * 2;
            yield return ("\n[color #B8D4FF]$ui.bag.stat_attack[/color]", new { min = Math.Max(0, minDmg), max = Math.Max(0, maxDmg) });
        }

        if (item.Def.BaseValues.TryGetValue(ItemValueKeys.DefenseMin, out double dmin)
            && item.Def.BaseValues.TryGetValue(ItemValueKeys.DefenseMax, out double dmax))
        {
            int minDef = (int)dmin + item.UpgradeLevel;
            int maxDef = (int)dmax + item.UpgradeLevel * 2;
            yield return ("[color #B8D4FF]$ui.bag.stat_defense[/color]", new { min = Math.Max(0, minDef), max = Math.Max(0, maxDef) });
        }

        if (item.Def.StrengthRequirement > 0 && _session != null)
        {
            int heroStr = (int)_session.Hero.Stats.GetFinal(BaseStatIds.Strength);
            int req = item.Def.StrengthRequirement;
            string hex = heroStr >= req ? "#D2F4C8" : "#FF6464";
            yield return ($"[color {hex}]$ui.bag.need_str[/color]", new { str = req });
        }

        if ((item.BlessedTypeKnown || isEquipped) && item.BlessedType != BlessedType.Normal)
        {
            string blessColor = item.BlessedType switch
            {
                BlessedType.Cursed => "#FF6688",
                BlessedType.Divine => "#FFE666",
                _ => "#78D4FF"
            };
            yield return ($"[color {blessColor}]$ui.bag.blessing[/color]",
                new { blessing = $"$blessing.{item.BlessedType.ToString().ToLowerInvariant()}" });
        }

        if (!string.IsNullOrEmpty(item.EnchantmentId) && _app.Data.Database.Enchantments.TryGet(item.EnchantmentId, out var ench))
        {
            string eColor = ench.IsCurse ? "#FF6688"
                : ench.ColorHex is { Length: 7 } color && color[0] == '#' && Color.HtmlIsValid(color) ? color : "#A6E2FF";
            yield return ($"[color {eColor}]$ui.bag.enchantment[/color]",
                new { name = $"${ench.NameKey}", desc = $"${ench.DescriptionKey}" });
        }

        if (item.MaxCharges > 0)
            yield return ("[color #8CE4FF]$ui.bag.charges[/color]", new { cur = item.Charges, max = item.MaxCharges });

        if (item.MaxDurability > 0)
            yield return ("[color #D8D8E4]$ui.bag.durability[/color]", new { cur = item.Durability, max = item.MaxDurability });

        if (item.Aspects.Count > 0)
            yield return ("[color #C0C4D4]$ui.bag.aspects[/color]", new { aspects = new AspectList(item.Aspects) });
    }

    private string FormatItemName(ItemInstance item) =>
        ItemDisplayHelper.ResolveDisplayName(_app, item, includeCount: true);
}

/// <summary>图鉴和背包在每次重绘时按当前语言格式化属性列表。</summary>
internal sealed record AspectList(IReadOnlyDictionary<Aspect, int> Values)
{
    public override string ToString() => ItemDisplayHelper.FormatAspects(GameApp.Instance, Values);
}
