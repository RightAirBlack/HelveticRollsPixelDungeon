using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 严格复刻原版 WndJournal.AlchemyTab + QuickRecipe：
/// - 9 大固定分类（width>=180*scale 单行 9 列；否则两行 5+4），缺料/未开放分类灰显 SOMETHING
/// - 每条 QuickRecipe 固定高度：原料槽×N → 带亮蓝能量角标的箭头 → 产出槽（全部带药水/卷轴角标）
/// - 同行多配方间插 1px 竖线，行间插 1px 横线；炼金台中点击亮黄箭头可自动填料
/// </summary>
public partial class AlchemyTabControl : VBoxContainer
{
    private readonly GameApp _app = GameApp.Instance;

    private static readonly (string CategoryKey, string HolderFrame)[] Pages =
    [
        (AlchemyCategories.PotionsSeed, SpriteKeys.HolderSeed),   // 0: SEED_HOLDER（种子炼药，暂未开放植物系统）
        (AlchemyCategories.Stone, SpriteKeys.HolderStone),          // 1: STONE_HOLDER
        (AlchemyCategories.Food, SpriteKeys.HolderFood),            // 2: FOOD_HOLDER
        (AlchemyCategories.ExoticPotion, SpriteKeys.HolderPotion),  // 3: POTION_HOLDER
        (AlchemyCategories.ExoticScroll, SpriteKeys.HolderScroll),  // 4: SCROLL_HOLDER
        (AlchemyCategories.Bomb, SpriteKeys.HolderBomb),            // 5: BOMB_HOLDER
        (AlchemyCategories.Weapons, SpriteKeys.HolderMissile),         // 6: MISSILE_HOLDER
        (AlchemyCategories.BrewElixir, SpriteKeys.HolderElixir),    // 7: ELIXIR_HOLDER
        (AlchemyCategories.Spell, SpriteKeys.HolderSpell)           // 8: SPELL_HOLDER
    ];

    private int _currentPage = 1;
    private GameSession? _session;
    private bool _inAlchemyScene;
    private float _availableWidth;
    private int _uiScale = 2;

    private VBoxContainer _headerContainer = null!;
    private ScrollContainer _scroll = null!;
    private VBoxContainer _contentBox = null!;

    public event Action<string, Texture2D?, Texture2D?, string, string?>? ItemInfoRequested;
    public event Action<List<ItemInstance>>? PopulateRequested;

    public override void _Ready()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 4);

        _headerContainer = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _headerContainer.AddThemeConstantOverride("separation", 2);
        AddChild(_headerContainer);

        _scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        AddChild(_scroll);

        _contentBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _contentBox.AddThemeConstantOverride("separation", 4);
        _scroll.AddChild(_contentBox);
    }

    public void Bind(GameSession? session, bool inAlchemyScene, float availableWidth, int uiScale)
    {
        _session = session;
        _inAlchemyScene = inAlchemyScene;
        _availableWidth = MathF.Max(180f, availableWidth);
        _uiScale = Math.Max(2, uiScale);

        if (!IsPageUnlocked(_currentPage))
        {
            for (int i = 0; i < Pages.Length; i++)
            {
                if (IsPageUnlocked(i))
                {
                    _currentPage = i;
                    break;
                }
            }
        }
        Rebuild();
    }

    private bool IsPageUnlocked(int pageIdx)
    {
        if (pageIdx < 0 || pageIdx >= Pages.Length) return false;
        string cat = Pages[pageIdx].CategoryKey;
        return _app.Data.Database.AlchemyRecipes.Any(r =>
            string.Equals(r.Category, cat, StringComparison.OrdinalIgnoreCase)
            && AlchemyRecipeMatcher.IsRegularRecipe(_app.Data.Database, r));
    }

    private void Rebuild()
    {
        if (!IsInsideTree()) return;
        foreach (Node c in _headerContainer.GetChildren()) c.QueueFree();
        foreach (Node c in _contentBox.GetChildren()) c.QueueFree();

        int chromeScale = Math.Clamp(_uiScale, 2, 3);
        float logicalW = _availableWidth / _uiScale;
        float btnH = MathF.Max(30f, 18f * _uiScale);

        // 对照 WndJournal.AlchemyTab: width >= 180 单行 9 列；否则两行 5+4
        if (logicalW >= 180f)
        {
            var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            row.AddThemeConstantOverride("separation", 2);
            _headerContainer.AddChild(row);
            for (int i = 0; i < Pages.Length; i++)
                row.AddChild(CreatePageButton(i, btnH, chromeScale));
        }
        else
        {
            var row1 = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            row1.AddThemeConstantOverride("separation", 2);
            _headerContainer.AddChild(row1);
            for (int i = 0; i < 5; i++)
                row1.AddChild(CreatePageButton(i, btnH, chromeScale));

            var row2 = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            row2.AddThemeConstantOverride("separation", 2);
            _headerContainer.AddChild(row2);
            for (int i = 5; i < Pages.Length; i++)
                row2.AddChild(CreatePageButton(i, btnH, chromeScale));
        }

        // 页面标题与说明
        var titleRow = new HBoxContainer();
        titleRow.AddThemeConstantOverride("separation", Math.Max(4, _uiScale * 2));
        _contentBox.AddChild(titleRow);
        titleRow.AddChild(new TextureRect
        {
            Texture = PixelUiFactory.GetIcon(UiIcon.Alchemy, Math.Clamp(_uiScale, 2, 2)),
            StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        });

        var pageTitle = new Label
        {
            Text = _app.Text($"ui.alchemy.page.{_currentPage}.title"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center
        };
        pageTitle.AddThemeFontSizeOverride("font_size", Math.Clamp(_uiScale * 5 + 3, 15, 22));
        pageTitle.AddThemeColorOverride("font_color", new Color(1f, 1f, 0x44 / 255f));
        titleRow.AddChild(pageTitle);

        var bodyLbl = new Label
        {
            Text = _app.Text($"ui.alchemy.page.{_currentPage}.body"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        bodyLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(_uiScale * 3 + 4, 12, 16));
        bodyLbl.AddThemeColorOverride("font_color", new Color(0.86f, 0.88f, 0.90f));
        _contentBox.AddChild(bodyLbl);

        // 获取当前分类配方并按原版流式行打包
        string catKey = Pages[_currentPage].CategoryKey;
        var recipes = _app.Data.Database.AlchemyRecipes
            .Where(r => string.Equals(r.Category, catKey, StringComparison.OrdinalIgnoreCase))
            .Where(r => AlchemyRecipeMatcher.IsRegularRecipe(_app.Data.Database, r))
            .OrderBy(r => r.EnergyCost)
            .ThenBy(r => r.Id, StringComparer.Ordinal)
            .ToList();

        float slotSide = MathF.Max(36f, 18f * _uiScale + 4f);
        float arrowW = MathF.Max(28f, 16f * _uiScale);
        float rowAvailW = MathF.Max(160f, _availableWidth - 16f);

        var rowWidgets = new List<(Control Widget, float Width)>();
        float usedW = 0f;

        void FlushRow(bool addBottomDivider)
        {
            if (rowWidgets.Count == 0) return;
            var rowBox = new HBoxContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = BoxContainer.AlignmentMode.Center
            };
            rowBox.AddThemeConstantOverride("separation", Math.Max(4, _uiScale * 2));
            _contentBox.AddChild(rowBox);

            for (int i = 0; i < rowWidgets.Count; i++)
            {
                if (i > 0)
                {
                    rowBox.AddChild(new ColorRect
                    {
                        CustomMinimumSize = new Vector2(Math.Max(1f, _uiScale * 0.5f), slotSide),
                        Color = new Color(0x22 / 255f, 0x22 / 255f, 0x22 / 255f, 1f),
                        MouseFilter = MouseFilterEnum.Ignore
                    });
                }
                rowBox.AddChild(rowWidgets[i].Widget);
            }

            if (addBottomDivider)
            {
                _contentBox.AddChild(new ColorRect
                {
                    CustomMinimumSize = new Vector2(0f, Math.Max(1f, _uiScale * 0.5f)),
                    Color = new Color(0x22 / 255f, 0x22 / 255f, 0x22 / 255f, 1f),
                    MouseFilter = MouseFilterEnum.Ignore
                });
            }

            rowWidgets.Clear();
            usedW = 0f;
        }

        for (int idx = 0; idx < recipes.Count; idx++)
        {
            var recipe = recipes[idx];
            var (widget, widgetW) = BuildQuickRecipeWidget(recipe, slotSide, arrowW);
            float sep = rowWidgets.Count > 0 ? Math.Max(6f, _uiScale * 3f) : 0f;
            if (rowWidgets.Count > 0 && usedW + sep + widgetW > rowAvailW)
                FlushRow(addBottomDivider: true);

            rowWidgets.Add((widget, widgetW));
            usedW += (rowWidgets.Count > 1 ? sep : 0f) + widgetW;
        }
        FlushRow(addBottomDivider: false);
    }

    private Button CreatePageButton(int pageIdx, float btnH, int chromeScale)
    {
        bool unlocked = IsPageUnlocked(pageIdx);
        bool selected = pageIdx == _currentPage;
        string frame = unlocked ? Pages[pageIdx].HolderFrame : SpriteKeys.Default;
        int iconScale = Math.Clamp(_uiScale, 2, 3);
        var tex = PixelUiFactory.GetTrimmedItemSheetFrame(frame, iconScale);

        var btn = new Button
        {
            Text = "",
            TooltipText = _app.Text($"ui.alchemy.page.{pageIdx}.title"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0f, btnH),
            Disabled = !unlocked,
            FocusMode = FocusModeEnum.None
        };
        PixelUiFactory.ApplyButtonChrome(btn, ChromeType.RedButton, chromeScale, 2, 2);

        var iconRect = new TextureRect
        {
            Texture = tex,
            StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore,
            Modulate = !unlocked
                ? new Color(0.6f, 0.6f, 0.6f, 0.55f)
                : selected
                    ? new Color(1f, 1f, 0x44 / 255f)
                    : Colors.White
        };
        iconRect.SetAnchorsPreset(LayoutPreset.FullRect);
        btn.AddChild(iconRect);

        btn.Pressed += () =>
        {
            _currentPage = pageIdx;
            Rebuild();
        };
        return btn;
    }

    private (Control Widget, float Width) BuildQuickRecipeWidget(
        AlchemyRecipeDef recipe,
        float slotSide,
        float arrowW)
    {
        var matchedPool = TryMatchHeroIngredients(recipe, out var resolvedItems);
        bool hasAllInputs = matchedPool;
        float pad = recipe.Ingredients.Count == 1 ? MathF.Round(slotSide * 0.25f) : 0f;

        var hbox = new HBoxContainer();
        hbox.AddThemeConstantOverride("separation", Math.Max(1, _uiScale / 2));

        if (pad > 0f)
            hbox.AddChild(new Control { CustomMinimumSize = new Vector2(pad, slotSide), MouseFilter = MouseFilterEnum.Ignore });

        for (int i = 0; i < recipe.Ingredients.Count; i++)
        {
            string ingKey = recipe.Ingredients[i];
            bool slotAvailable = resolvedItems[i] != null || _session == null;
            var (tex, corner, title, desc) = ResolveIngredientVisual(ingKey);
            Color tint = _session != null && !slotAvailable ? new Color(1f, 1f, 1f, 0.30f) : Colors.White;

            var slot = new ItemSlotControl(slotSide, _uiScale);
            slot.BindCustomVisual(
                tex,
                corner,
                new Color(0f, 0f, 0f, 0f), // QuickRecipe 槽位透明底，保持整洁紧凑
                tint,
                new Color(1f, 1f, 1f, tint.A),
                clickable: true,
                tooltip: title);
            slot.SlotPressed += () => ItemInfoRequested?.Invoke(title, tex, corner, desc, ingKey);
            hbox.AddChild(slot);
        }

        // 中央箭头 + 左上角亮蓝能量数字（cost > 0）
        var arrowWrap = new Control
        {
            CustomMinimumSize = new Vector2(arrowW, slotSide),
            MouseFilter = MouseFilterEnum.Stop
        };
        bool arrowClickable = _inAlchemyScene && hasAllInputs && PopulateRequested != null;
        Color arrowTint = hasAllInputs
            ? new Color(1f, 1f, 0.2f, 1f)
            : new Color(0.10f, 0.10f, 0.10f, 0.75f);

        var arrowBtn = new TextureButton
        {
            TextureNormal = PixelUiFactory.GetIcon(UiIcon.Arrow, Math.Clamp(_uiScale, 2, 3)),
            StretchMode = TextureButton.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            Disabled = !arrowClickable,
            Modulate = arrowTint,
            MouseDefaultCursorShape = arrowClickable ? CursorShape.PointingHand : CursorShape.Arrow
        };
        arrowBtn.SetAnchorsPreset(LayoutPreset.FullRect);
        if (arrowClickable)
        {
            var captured = resolvedItems.Where(x => x != null).Select(x => x!).ToList();
            arrowBtn.Pressed += () => PopulateRequested?.Invoke(captured);
        }
        arrowWrap.AddChild(arrowBtn);

        if (recipe.EnergyCost > 0)
        {
            var costLbl = new Label
            {
                Text = recipe.EnergyCost.ToString(),
                Position = Vector2.Zero,
                MouseFilter = MouseFilterEnum.Ignore
            };
            costLbl.AddThemeFontOverride("font", ThemeFactory.GetPixelBadgeFont());
            costLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(_uiScale * 5, 10, 18));
            costLbl.AddThemeColorOverride("font_color", new Color(0x44 / 255f, 0xCC / 255f, 1f));
            costLbl.AddThemeColorOverride("font_outline_color", Colors.Black);
            costLbl.AddThemeConstantOverride("outline_size", Math.Max(1, _uiScale / 2));
            arrowWrap.AddChild(costLbl);
        }
        hbox.AddChild(arrowWrap);

        // 产出物槽位
        _app.Data.Database.Items.TryGet(recipe.OutputItemId, out var outDef);
        Texture2D? outTex = outDef != null ? ItemDisplayHelper.ResolveDefIcon(_app, outDef) : null;
        Texture2D? outCorner = outDef != null ? ItemDisplayHelper.ResolveCornerIconTexture(outDef.Id) : null;
        string outTitle = outDef != null ? _app.Text(outDef.NameKey) : recipe.OutputItemId;
        string outDesc = outDef != null ? $"${outDef.DescriptionKey}" : "";
        Color outTint = _session != null && !hasAllInputs ? new Color(1f, 1f, 1f, 0.30f) : Colors.White;

        var outSlot = new ItemSlotControl(slotSide, _uiScale);
        outSlot.BindCustomVisual(
            outTex,
            outCorner,
            new Color(0f, 0f, 0f, 0f),
            outTint,
            new Color(1f, 1f, 1f, outTint.A),
            clickable: true,
            qtyBadge: recipe.OutputCount > 1 ? recipe.OutputCount.ToString() : null,
            tooltip: outTitle);
        outSlot.SlotPressed += () => ItemInfoRequested?.Invoke(outTitle, outTex, outCorner, outDesc, outDef?.Id);
        hbox.AddChild(outSlot);

        if (pad > 0f)
            hbox.AddChild(new Control { CustomMinimumSize = new Vector2(pad, slotSide), MouseFilter = MouseFilterEnum.Ignore });

        float totalW = pad * 2f + recipe.Ingredients.Count * slotSide + arrowW + slotSide + (recipe.Ingredients.Count + 2) * Math.Max(1, _uiScale / 2);
        return (hbox, totalW);
    }

    private (Texture2D? Tex, Texture2D? Corner, string Title, string Desc) ResolveIngredientVisual(string key)
    {
        if (key == AlchemyIngredients.CategoryPrefix + ItemCategories.Missile)
        {
            return (PixelUiFactory.GetTrimmedItemSheetFrame(SpriteKeys.HolderMissile, 1), null,
                _app.Text("ui.alchemy.cat.missile"), "$ui.alchemy.page.6.body");
        }
        if (key == AlchemyIngredients.CategoryPrefix + ItemCategories.Wand)
        {
            return (PixelUiFactory.GetTrimmedItemSheetFrame(SpriteKeys.HolderWand, 1), null,
                _app.Text("ui.alchemy.cat.wand"), "$ui.alchemy.page.6.body");
        }
        if (key == AlchemyIngredients.CategoryPrefix + ItemCategories.Potion)
        {
            return (PixelUiFactory.GetTrimmedItemSheetFrame(SpriteKeys.HolderPotion, 1), null,
                _app.Text("ui.alchemy.cat.potion"), "");
        }
        if (key == AlchemyIngredients.CategoryPrefix + ItemCategories.Scroll)
        {
            return (PixelUiFactory.GetTrimmedItemSheetFrame(SpriteKeys.HolderScroll, 1), null,
                _app.Text("ui.alchemy.cat.scroll"), "");
        }
        if (key == AlchemyIngredients.TagPrefix + DefTags.Meat)
        {
            _app.Data.Database.Items.TryGet(BaseItemIds.MysteryMeat, out var meatDef);
            return (meatDef != null ? ItemDisplayHelper.ResolveDefIcon(_app, meatDef) : PixelUiFactory.GetTrimmedItemSheetFrame(SpriteKeys.HolderFood, 1),
                null, _app.Text("ui.alchemy.tag.meat"), meatDef != null ? $"${meatDef.DescriptionKey}" : "");
        }
        if (_app.Data.Database.Items.TryGet(key, out var def))
        {
            return (ItemDisplayHelper.ResolveDefIcon(_app, def),
                ItemDisplayHelper.ResolveCornerIconTexture(def.Id),
                _app.Text(def.NameKey),
                $"${def.DescriptionKey}");
        }
        return (PixelUiFactory.GetTrimmedItemSheetFrame(SpriteKeys.Default, 1), null, key, "");
    }

    /// <summary>按配方顺序预选可用材料，同一堆物品按剩余数量分配。</summary>
    /// <param name="recipe">当前预览的配方。</param>
    /// <param name="matched">各材料位置对应的背包物品，缺少的材料留空。</param>
    /// <returns>是否为每个位置都找到了材料。</returns>
    private bool TryMatchHeroIngredients(AlchemyRecipeDef recipe, out ItemInstance?[] matched)
    {
        matched = new ItemInstance?[recipe.Ingredients.Count];
        if (_session == null) return false;

        var inv = _session.Hero.Inventory;
        var usedCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        bool allFound = true;

        for (int r = 0; r < recipe.Ingredients.Count; r++)
        {
            string req = recipe.Ingredients[r];
            var candidate = inv.Items.FirstOrDefault(item =>
            {
                if (inv.EquippedSlotOf(item) != null || item.IsCursed) return false;
                if (ItemDisplayHelper.IsHidden(item.Def, item.IsIdentified) && req == item.Def.Id) return false;
                if (usedCounts.GetValueOrDefault(item.Id) >= item.Quantity) return false;
                return AlchemyRecipeMatcher.MatchesIngredient(req, item.Def);
            });

            if (candidate != null)
            {
                matched[r] = candidate;
                usedCounts[candidate.Id] = usedCounts.GetValueOrDefault(candidate.Id) + 1;
            }
            else
            {
                allFound = false;
            }
        }
        return allFound;
    }
}
