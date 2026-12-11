using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 严格复刻原版 AlchemyScene.java 的全屏炼金场景：
/// - 暗化水纹全屏背景 + 顶部 20px 居中 IconTitle + 右上角无底框 Icons.EXIT
/// - 左侧 TOAST_TR 框内竖排 3 个 28×28 输入槽 + 下方清空(Close)与重复上次(Repeat)按钮
/// - 中间 CombineButton(RedButton + Arrow + 亮蓝/红能量消耗) + 右侧输出槽预览
/// - 底部居中指南按钮 + 能量值显示 + 加号分解充能按钮
/// - 桌面宽屏(逻辑分辨率 >= 300×200)支持右侧分屏展开 AlchemyTabControl；窄屏弹窗展示，点击可用配方箭头自动填料
/// </summary>
public partial class AlchemyPotDialog : Control
{
    private readonly GameApp _app = GameApp.Instance;

    private GameSession? _session;
    private readonly ItemInstance?[] _inputs = new ItemInstance?[3];
    private readonly string?[] _lastInputIds = new string?[3];
    private bool _splitGuideOpen;

    private Control _headerBar = null!;
    private Control _stageRoot = null!;
    private Control? _guideModalOverlay;
    private Control? _itemInfoOverlay;

    public event Action? Closed;
    public event Action? ActionExecuted;
    public event Action<string, Func<ItemInstance, bool>, Action<ItemInstance>>? ItemPickRequested;

    public override void _Ready()
    {
        Theme = ThemeFactory.GetDefaultTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;

        // 对照 AlchemyScene：深蓝水纹暗化全屏背景
        AddChild(new PixelArchsBackground
        {
            Modulate = new Color(0.55f, 0.78f, 0.96f),
            DarknessAlpha = 0.56f
        });

        _stageRoot = new Control { MouseFilter = MouseFilterEnum.Ignore };
        _stageRoot.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_stageRoot);

        PixelUiFactory.ConfigureFullscreenModal(this);
        var vp = GetViewport();
        if (vp != null) vp.SizeChanged += () => { if (Visible) Refresh(); };
    }

    public void Open(GameSession session)
    {
        _session = session;
        Array.Clear(_inputs);
        CloseSubModals();
        Refresh();
        Visible = true;
    }

    public void Close()
    {
        if (!Visible) return;
        Array.Clear(_inputs);
        CloseSubModals();
        Visible = false;
        Closed?.Invoke();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || !PixelUiFactory.IsEscapePressed(@event)) return;
        if (IsInstanceValid(_itemInfoOverlay))
        {
            CloseOverlay(ref _itemInfoOverlay);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (IsInstanceValid(_guideModalOverlay))
        {
            CloseOverlay(ref _guideModalOverlay);
            GetViewport().SetInputAsHandled();
            return;
        }
        Close();
        GetViewport().SetInputAsHandled();
    }

    public void Refresh()
    {
        if (_session == null || !IsInsideTree()) return;

        Vector2 viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);

        int scale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        int chromeScale = Math.Clamp(scale, 2, 3);
        float logicalW = viewSize.X / scale;
        float logicalH = viewSize.Y / scale;
        bool canSplit = logicalW >= 300f && logicalH >= 200f;
        if (!canSplit && _splitGuideOpen)
            _splitGuideOpen = false;

        if (IsInstanceValid(_headerBar)) _headerBar.QueueFree();
        (_headerBar, _, _, _) = PixelUiFactory.CreateFullscreenHeader(
            this, UiIcon.Alchemy, _app.Text("ui.alchemy.title"), scale, Close);

        foreach (Node c in _stageRoot.GetChildren()) c.QueueFree();

        // 清理失效引用
        var inv = _session.Hero.Inventory;
        for (int i = 0; i < 3; i++)
        {
            if (_inputs[i] != null && inv.Find(_inputs[i]!.Id) == null)
                _inputs[i] = null;
        }

        int headerH = Math.Max(36, 20 * scale);
        float availH = MathF.Max(220f, viewSize.Y - headerH - 12f * scale);

        float workAreaW = _splitGuideOpen
            ? MathF.Min(150f * scale, viewSize.X * 0.48f)
            : MathF.Min(MathF.Max(260f, viewSize.X * 0.72f), 160f * scale);
        float rightPanelW = _splitGuideOpen
            ? MathF.Min(MathF.Max(260f, 134f * scale), viewSize.X * 0.48f)
            : 0f;

        float totalW = _splitGuideOpen ? workAreaW + rightPanelW + 8f * scale : workAreaW;
        float startX = (viewSize.X - totalW) * 0.5f;

        BuildWorkstation(startX, headerH + 6f * scale, workAreaW, availH, scale, chromeScale, canSplit);

        if (_splitGuideOpen)
            BuildSplitGuidePanel(startX + workAreaW + 8f * scale, headerH + 6f * scale, rightPanelW, availH, scale, chromeScale);
    }

    private void BuildWorkstation(
        float x,
        float y,
        float w,
        float h,
        int scale,
        int chromeScale,
        bool canSplit)
    {
        var centerWrap = new CenterContainer
        {
            Position = new Vector2(x, y),
            Size = new Vector2(w, h),
            MouseFilter = MouseFilterEnum.Ignore
        };
        _stageRoot.AddChild(centerWrap);

        var rootCol = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        rootCol.AddThemeConstantOverride("separation", Math.Max(8, 5 * scale));
        centerWrap.AddChild(rootCol);

        // 主台面：左 3 竖排输入槽 | 中 1~3 个合成按钮 | 右 1~3 个输出预览槽
        var benchRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        benchRow.AddThemeConstantOverride("separation", Math.Max(6, 4 * scale));
        rootCol.AddChild(benchRow);

        float slotSide = Math.Clamp(28f * scale, 52f, 84f);
        int heroStr = (int)_session!.Hero.Stats.GetFinal("base:strength");

        // 左侧输入槽区 + 清空/重复小按钮
        var leftCol = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        leftCol.AddThemeConstantOverride("separation", Math.Max(4, 2 * scale));
        benchRow.AddChild(leftCol);

        var inputFrame = new PanelContainer();
        inputFrame.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.ToastTrHeavy, chromeScale, Colors.White, 6, 6));
        leftCol.AddChild(inputFrame);

        var inputStack = new VBoxContainer();
        inputStack.AddThemeConstantOverride("separation", Math.Max(4, 2 * scale));
        inputFrame.AddChild(inputStack);

        for (int i = 0; i < 3; i++)
        {
            int idx = i;
            var slot = new ItemSlotControl(slotSide, Math.Max(2, scale - 1));
            var item = _inputs[i];
            if (item != null)
            {
                slot.BindItem(item, isEquipped: false, heroStrength: heroStr, selectable: true,
                    tooltip: ItemDisplayHelper.ResolveDisplayName(_app, item, includeCount: false));
                slot.Clicked += _ =>
                {
                    _inputs[idx] = null;
                    Refresh();
                };
            }
            else
            {
                slot.BindPlaceholder(ItemSlotControl.FrameSomething, _app.Text("ui.alchemy.title"));
                slot.SlotPressed += () => PickIngredientForSlot(idx);
            }
            inputStack.AddChild(slot);
        }

        // 清空 (Icons.CLOSE) + 重复上次 (Icons.REPEAT)
        var toolsRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        toolsRow.AddThemeConstantOverride("separation", Math.Max(4, 2 * scale));
        leftCol.AddChild(toolsRow);

        float smallSide = MathF.Max(28f, 16f * scale);
        var clearBtn = CreateSmallIconBtn(UiIcon.Close, smallSide, scale, _app.Text("ui.alchemy.clear"), ClearInputs);
        clearBtn.Disabled = _inputs.All(x => x == null);
        toolsRow.AddChild(clearBtn);

        var repeatBtn = CreateSmallIconBtn(UiIcon.Repeat, smallSide, scale, _app.Text("ui.alchemy.repeat"), RepeatLastInputs);
        repeatBtn.Disabled = _lastInputIds.All(string.IsNullOrEmpty);
        toolsRow.AddChild(repeatBtn);

        // 匹配全部配方（最多展示 3 条匹配结果）
        var placed = _inputs.Where(x => x != null).Select(x => x!.Definition).ToArray();
        var matches = AlchemyRecipeMatcher.FindMatches(_app.Data.Database, placed).Take(3).ToList();

        var midCol = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        midCol.AddThemeConstantOverride("separation", Math.Max(6, 4 * scale));
        benchRow.AddChild(midCol);

        var outCol = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        outCol.AddThemeConstantOverride("separation", Math.Max(6, 4 * scale));
        benchRow.AddChild(outCol);

        if (matches.Count == 0)
        {
            var disabledCombine = CreateCombineWidget(null, scale, chromeScale);
            midCol.AddChild(disabledCombine);

            var outFrame = new PanelContainer();
            outFrame.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.ToastTrHeavy, chromeScale, Colors.White, 6, 6));
            outCol.AddChild(outFrame);
            var outSlot = new ItemSlotControl(slotSide, Math.Max(2, scale - 1));
            outSlot.BindPlaceholder(ItemSlotControl.FrameSomething, _app.Text("ui.alchemy.no_match"));
            outFrame.AddChild(outSlot);
        }
        else
        {
            foreach (var recipe in matches)
            {
                midCol.AddChild(CreateCombineWidget(recipe, scale, chromeScale));

                var outFrame = new PanelContainer();
                outFrame.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.ToastTrHeavy, chromeScale, Colors.White, 6, 6));
                outCol.AddChild(outFrame);
                var outSlot = new ItemSlotControl(slotSide, Math.Max(2, scale - 1));
                if (_app.Data.Database.Items.TryGet(recipe.OutputItemId, out var outDef))
                {
                    var tex = ItemDisplayHelper.ResolveDefinitionIcon(_app, outDef);
                    var corner = ItemDisplayHelper.ResolveCornerIconTexture(outDef.Id);
                    string title = _app.Text(outDef.NameKey);
                    int previewCount = EstimatePreviewCount(recipe, outDef);
                    outSlot.BindCustomVisual(
                        tex,
                        corner,
                        new Color(0x47 / 255f, 0x47 / 255f, 0x47 / 255f, 0x99 / 255f),
                        Colors.White,
                        Colors.White,
                        clickable: true,
                        qtyBadge: previewCount > 1 ? previewCount.ToString() : null,
                        tooltip: title);
                    outSlot.SlotPressed += () => OpenItemInfoModal(title, tex, corner, _app.BbCode(outDef.DescriptionKey));
                }
                else
                {
                    outSlot.BindPlaceholder(ItemSlotControl.FrameSomething);
                }
                outFrame.AddChild(outSlot);
            }
        }

        // 底部：炼金指南按钮 + 炼金能量栏 + 加号转化能量按钮
        var bottomBox = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        bottomBox.AddThemeConstantOverride("separation", Math.Max(5, 3 * scale));
        rootCol.AddChild(bottomBox);

        var (guideBtn, _) = PixelUiFactory.CreateStyledButton(
            _app.Text("ui.alchemy.guide"),
            PixelUiFactory.GetIcon(UiIcon.Alchemy, Math.Max(1, scale - 1)),
            _splitGuideOpen ? ChromeType.RedButton : ChromeType.GreyButtonTr,
            scale,
            () =>
            {
                if (canSplit)
                {
                    _splitGuideOpen = !_splitGuideOpen;
                    Refresh();
                }
                else
                {
                    OpenMobileGuideModal(scale, chromeScale);
                }
            },
            minHeight: (int)MathF.Max(34f, 18f * scale));
        guideBtn.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        bottomBox.AddChild(guideBtn);

        var energyRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        energyRow.AddThemeConstantOverride("separation", Math.Max(4, 2 * scale));
        bottomBox.AddChild(energyRow);

        energyRow.AddChild(new TextureRect
        {
            Texture = PixelUiFactory.GetIcon(UiIcon.EnergySml, Math.Clamp(scale, 2, 3)),
            StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        });

        var energyLbl = new Label
        {
            Text = _app.Text("ui.alchemy.energy", new Dictionary<string, object?> { ["energy"] = _session.Hero.AlchemyEnergy }),
            VerticalAlignment = VerticalAlignment.Center
        };
        energyLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 5 + 2, 14, 22));
        energyLbl.AddThemeColorOverride("font_color", new Color(0x44 / 255f, 0xCC / 255f, 1f));
        energyRow.AddChild(energyLbl);

        var plusBtn = CreateSmallIconBtn(UiIcon.Plus, smallSide, scale, _app.Text("ui.alchemy.energize"), RequestEnergizePick);
        energyRow.AddChild(plusBtn);
    }

    private Control CreateCombineWidget(AlchemyRecipeDefinition? recipe, int scale, int chromeScale)
    {
        var box = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        box.AddThemeConstantOverride("separation", 2);

        if (recipe != null && recipe.EnergyCost > 0)
        {
            bool enough = _session!.Hero.AlchemyEnergy >= recipe.EnergyCost;
            var costLbl = new Label
            {
                Text = recipe.EnergyCost.ToString(),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            costLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 4 + 2, 12, 18));
            costLbl.AddThemeColorOverride("font_color",
                enough ? new Color(0x44 / 255f, 0xCC / 255f, 1f) : new Color(1f, 0.25f, 0.25f));
            box.AddChild(costLbl);
        }

        bool enabled = recipe != null && _session!.Hero.AlchemyEnergy >= recipe.EnergyCost;
        var btn = new Button
        {
            Text = "",
            CustomMinimumSize = new Vector2(MathF.Max(44f, 30f * scale), MathF.Max(30f, 20f * scale)),
            Disabled = !enabled,
            FocusMode = FocusModeEnum.None
        };
        PixelUiFactory.ApplyButtonChrome(btn, ChromeType.RedButton, chromeScale, 4, 2);
        var arrow = new TextureRect
        {
            Texture = PixelUiFactory.GetIcon(UiIcon.Arrow, Math.Clamp(scale, 2, 2)),
            StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore,
            Modulate = enabled ? Colors.White : new Color(1f, 1f, 1f, 0.35f)
        };
        arrow.SetAnchorsPreset(LayoutPreset.FullRect);
        btn.AddChild(arrow);

        if (enabled && recipe != null)
        {
            var captured = recipe;
            btn.Pressed += () => CraftRecipe(captured);
        }
        box.AddChild(btn);
        return box;
    }

    private void BuildSplitGuidePanel(float x, float y, float w, float h, int scale, int chromeScale)
    {
        var panel = new PanelContainer
        {
            Position = new Vector2(x, y),
            Size = new Vector2(w, h),
            CustomMinimumSize = new Vector2(w, h),
            MouseFilter = MouseFilterEnum.Stop
        };
        panel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Toast, chromeScale));
        _stageRoot.AddChild(panel);

        var tab = new AlchemyTabControl();
        panel.AddChild(tab);
        var (ml, _, mr, _) = PixelUiFactory.GetChromeMargins(ChromeType.Toast, chromeScale);
        tab.ItemInfoRequested += OpenItemInfoModal;
        tab.PopulateRequested += items => PopulateFromRecipe(items, closeGuideModal: false);
        tab.Bind(_session, inAlchemyScene: true, w - ml - mr, scale);
    }

    private void OpenMobileGuideModal(int scale, int chromeScale)
    {
        CloseOverlay(ref _guideModalOverlay);
        Vector2 viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);

        var overlay = new ColorRect { Color = new Color(0f, 0f, 0f, 0.65f) };
        _guideModalOverlay = overlay;
        AddChild(overlay);
        overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        overlay.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                CloseOverlay(ref _guideModalOverlay);
        };

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        overlay.AddChild(center);

        bool landscape = PixelUiFactory.IsLandscape(viewSize);
        float panelW = PixelUiFactory.ComputeAdaptiveWindowWidth(viewSize, scale, ChromeType.Window, chromeScale, landscape ? 216f : 126f, 0f, 0.92f);
        float panelH = MathF.Min(MathF.Max(280f, (landscape ? 140f : 190f) * scale), viewSize.Y * 0.84f);

        var panel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(panelW, panelH),
            MouseFilter = MouseFilterEnum.Stop
        };
        panel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Window, chromeScale));
        center.AddChild(panel);

        var tab = new AlchemyTabControl();
        panel.AddChild(tab);
        var (ml, _, mr, _) = PixelUiFactory.GetChromeMargins(ChromeType.Window, chromeScale);
        tab.ItemInfoRequested += OpenItemInfoModal;
        tab.PopulateRequested += items => PopulateFromRecipe(items, closeGuideModal: true);
        tab.Bind(_session, inAlchemyScene: true, panelW - ml - mr, scale);

        PixelUiFactory.ConfigureFullscreenModal(overlay);
    }

    private void OpenItemInfoModal(string title, Texture2D? tex, Texture2D? corner, string bbcodeDesc)
    {
        CloseOverlay(ref _itemInfoOverlay);
        Vector2 viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);
        int scale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        int chromeScale = Math.Clamp(scale, 2, 3);

        var overlay = new ColorRect { Color = new Color(0f, 0f, 0f, 0.58f) };
        _itemInfoOverlay = overlay;
        AddChild(overlay);
        overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        overlay.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                CloseOverlay(ref _itemInfoOverlay);
        };

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        overlay.AddChild(center);

        float panelW = PixelUiFactory.ComputeAdaptiveWindowWidth(viewSize, scale, ChromeType.Window, chromeScale, 130f, 0f, 0.86f);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(panelW, 0f), MouseFilter = MouseFilterEnum.Stop };
        panel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Window, chromeScale));
        center.AddChild(panel);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 6);
        panel.AddChild(box);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 8);
        box.AddChild(header);

        var slot = new ItemSlotControl(MathF.Max(32f, 18f * scale), Math.Max(1, scale - 1));
        slot.BindCustomVisual(tex, corner, new Color(0x47 / 255f, 0x47 / 255f, 0x47 / 255f, 0x99 / 255f), Colors.White, Colors.White, clickable: false);
        header.AddChild(slot);

        var titleLbl = new Label
        {
            Text = title,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        titleLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 5 + 3, 15, 22));
        titleLbl.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.35f));
        header.AddChild(titleLbl);

        var descLbl = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false,
            Text = bbcodeDesc
        };
        descLbl.AddThemeFontSizeOverride("normal_font_size", Math.Clamp(scale * 4 + 3, 13, 18));
        box.AddChild(descLbl);

        PixelUiFactory.ConfigureFullscreenModal(overlay);
    }

    private void PopulateFromRecipe(List<ItemInstance> items, bool closeGuideModal)
    {
        Array.Clear(_inputs);
        for (int i = 0; i < Math.Min(3, items.Count); i++)
            _inputs[i] = items[i];
        if (closeGuideModal)
            CloseOverlay(ref _guideModalOverlay);
        Refresh();
    }

    private int EstimatePreviewCount(AlchemyRecipeDefinition recipe, ItemDefinition outDef)
    {
        if (outDef.Id == "base:arcane_resin" && _inputs[0] is { } wand)
            return Math.Max(2, 2 * (1 + Math.Max(0, wand.UpgradeLevel)));
        if (outDef.Id == "base:liquid_metal" && _inputs[0] is { } missile)
            return Math.Max(2, 5 * Math.Max(1, missile.Definition.Tier + 1) * (1 << Math.Min(3, Math.Max(0, missile.UpgradeLevel))) / 4);
        return recipe.OutputCount;
    }

    private static TextureButton CreateSmallIconBtn(UiIcon icon, float side, int scale, string tooltip, Action onPressed)
    {
        var btn = new TextureButton
        {
            TextureNormal = PixelUiFactory.GetIcon(icon, Math.Max(1, scale - 1)),
            CustomMinimumSize = new Vector2(side, side),
            StretchMode = TextureButton.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            TooltipText = tooltip,
            FocusMode = FocusModeEnum.None
        };
        btn.Pressed += onPressed;
        return btn;
    }

    private void PickIngredientForSlot(int slotIdx)
    {
        if (_session == null) return;
        var inv = _session.Hero.Inventory;
        var usedCounts = _inputs.Where(x => x != null)
            .GroupBy(x => x!.Id)
            .ToDictionary(g => g.Key, g => g.Count());

        ItemPickRequested?.Invoke(
            _app.Text("ui.alchemy.title"),
            item => inv.EquippedSlotOf(item) == null
                    && !item.IsCursed
                    && usedCounts.GetValueOrDefault(item.Id) < item.Quantity,
            picked =>
            {
                _inputs[slotIdx] = picked;
                Refresh();
            });
    }

    private void RequestEnergizePick()
    {
        if (_session == null) return;
        var inv = _session.Hero.Inventory;
        ItemPickRequested?.Invoke(
            _app.Text("ui.alchemy.energize_pick"),
            item => inv.EquippedSlotOf(item) == null
                    && !item.IsCursed
                    && AlchemyRecipeMatcher.GetEnergyValue(item.Definition) > 0,
            picked =>
            {
                if (_session.Execute(new EnergizeItemCommand(picked.Id)))
                {
                    ActionExecuted?.Invoke();
                    Refresh();
                }
            });
    }

    private void ClearInputs()
    {
        Array.Clear(_inputs);
        Refresh();
    }

    private void RepeatLastInputs()
    {
        if (_session == null) return;
        var inv = _session.Hero.Inventory;
        var usedCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        Array.Clear(_inputs);
        for (int i = 0; i < 3; i++)
        {
            if (_lastInputIds[i] is not { } defId) continue;
            var item = inv.Items.FirstOrDefault(x =>
                x.Definition.Id == defId
                && inv.EquippedSlotOf(x) == null
                && !x.IsCursed
                && usedCounts.GetValueOrDefault(x.Id) < x.Quantity);
            if (item != null)
            {
                _inputs[i] = item;
                usedCounts[item.Id] = usedCounts.GetValueOrDefault(item.Id) + 1;
            }
        }
        Refresh();
    }

    private void CraftRecipe(AlchemyRecipeDefinition recipe)
    {
        if (_session == null) return;
        for (int i = 0; i < 3; i++)
            _lastInputIds[i] = _inputs[i]?.Definition.Id;

        var ids = _inputs.Where(x => x != null).Select(x => x!.Id).ToArray();
        if (_session.Execute(new CraftAlchemyCommand(recipe.Id, ids)))
        {
            Array.Clear(_inputs);
            ActionExecuted?.Invoke();
            Refresh();
        }
    }

    private void CloseSubModals()
    {
        CloseOverlay(ref _itemInfoOverlay);
        CloseOverlay(ref _guideModalOverlay);
    }

    private static void CloseOverlay(ref Control? overlay)
    {
        if (IsInstanceValid(overlay))
        {
            overlay.Visible = false;
            overlay.QueueFree();
        }
        overlay = null;
    }
}
