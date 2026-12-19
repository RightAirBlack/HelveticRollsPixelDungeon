using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 原版 WndHero 风格人物属性与状态弹窗：
/// 顶部展示英雄头像、名字、等级与力量；中间双标签页切换「属性」与「状态 Buff」。
/// </summary>
public partial class HeroInfoDialog : Control
{
    private const int UiScale = 3;
    private readonly GameApp _app = GameApp.Instance;

    private GameSession? _session;
    private int _activeTab;

    private PanelContainer _panel = null!;
    private TextureRect _avatarRect = null!;
    private Label _heroTitle = null!;
    private Button _statsTabBtn = null!;
    private Button _buffsTabBtn = null!;
    private PixelRichText _statsView = null!;
    private ScrollContainer _buffsScroll = null!;
    private VBoxContainer _buffsList = null!;

    public event Action? Closed;
    public event Action<Buff>? BuffSelected;

    public override void _Ready()
    {
        Theme = ThemeFactory.GetDefaultTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;

        var backdrop = new ColorRect { Color = new Color(0f, 0f, 0f, 0.62f) };
        AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PixelUiFactory.BindBackdropDismiss(backdrop, Close);

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _panel = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        center.AddChild(_panel);
        PixelUiFactory.ConfigureFullscreenModal(this);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 10);
        _panel.AddChild(root);

        // 顶部头像与标题
        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 10);
        root.AddChild(header);

        _avatarRect = new TextureRect
        {
            StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest
        };
        header.AddChild(_avatarRect);

        _heroTitle = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _heroTitle.AddThemeFontSizeOverride("font_size", 22);
        _heroTitle.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.45f));
        header.AddChild(_heroTitle);

        // 标签页按钮
        var tabRow = new HBoxContainer();
        tabRow.AddThemeConstantOverride("separation", 8);
        root.AddChild(tabRow);

        _statsTabBtn = new Button { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        PixelUiFactory.ApplyButtonChrome(_statsTabBtn, ChromeType.GreyButton, UiScale);
        _statsTabBtn.Pressed += () => SwitchTab(0);
        tabRow.AddChild(_statsTabBtn);

        _buffsTabBtn = new Button { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        PixelUiFactory.ApplyButtonChrome(_buffsTabBtn, ChromeType.GreyButton, UiScale);
        _buffsTabBtn.Pressed += () => SwitchTab(1);
        tabRow.AddChild(_buffsTabBtn);

        // 属性页
        _statsView = new PixelRichText
        {
            BaseFontSize = 17,
            FitContent = false,
            ScrollActive = true,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        root.AddChild(_statsView);

        // Buff 状态页
        _buffsScroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_buffsScroll);

        _buffsList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _buffsList.AddThemeConstantOverride("separation", 6);
        _buffsScroll.AddChild(_buffsList);

        AdaptiveWindowHelper.Bind(this, _panel, _statsView, new()
        {
            BaseLogicalWidth = 130f,
            MaxViewportWidthRatio = 0.90f,
            MaxViewportHeightRatio = 0.84f,
            ManageFontSize = false,
            LimitRichTextHeight = false,
            MinContentWidthProvider = scale =>
            {
                if (!PixelUiFactory.IsLandscape(GetViewportRect().Size)) return 0f;
                var margins = PixelUiFactory.GetChromeMargins(ChromeType.Window, Math.Clamp(scale, 2, 3));
                return 175f * scale - margins.Left - margins.Right;
            },
            OnApplyLayout = ApplyLayout
        });
    }

    /// <summary>两个标签页共用面板高度，属性和状态列表各自在剩余区域内滚动。</summary>
    private void ApplyLayout(AdaptiveWindowLayout layout)
    {
        var margins = PixelUiFactory.GetChromeMargins(ChromeType.Window, layout.ChromeScale);
        float height = MathF.Min(145f * layout.Scale, layout.MaxContentHeight + margins.Top + margins.Bottom);
        _panel.CustomMinimumSize = new Vector2(layout.PanelWidth, height);
    }

    public void Open(GameSession session, int tab = 0)
    {
        _session = session;
        _activeTab = tab;
        Refresh();
        Visible = true;
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        Closed?.Invoke();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || !PixelUiFactory.IsEscapePressed(@event)) return;
        Close();
        GetViewport().SetInputAsHandled();
    }

    private void SwitchTab(int tab)
    {
        _activeTab = tab;
        Refresh();
    }

    public void Refresh()
    {
        if (_session == null) return;
        var hero = _session.Hero;
        _avatarRect.Texture = PixelUiFactory.GetHeroAvatar(PixelUiFactory.ResolveHeroSheet(hero.Def.Id), hero.ArmorTier, UiScale);

        _heroTitle.Text = _app.Text("ui.hero_info.level_title", new Dictionary<string, object?>
        {
            ["level"] = hero.Level,
            ["hero"] = _app.Text(hero.Def.NameKey)
        });
        _statsTabBtn.Text = _app.Text("ui.hero_info.tab_stats");
        _buffsTabBtn.Text = _app.Text("ui.hero_info.tab_buffs", new Dictionary<string, object?>
        {
            ["count"] = hero.Buffs.Count
        });

        _statsTabBtn.Modulate = _activeTab == 0 ? new Color(1f, 0.94f, 0.65f) : Colors.White;
        _buffsTabBtn.Modulate = _activeTab == 1 ? new Color(1f, 0.94f, 0.65f) : Colors.White;
        _statsView.Visible = _activeTab == 0;
        _buffsScroll.Visible = _activeTab == 1;

        if (_activeTab == 0)
        {
            int str = (int)hero.Stats.GetFinal(BaseStatIds.Strength);
            int atkMin = (int)hero.Stats.GetFinal(BaseStatIds.AttackMin);
            int atkMax = (int)hero.Stats.GetFinal(BaseStatIds.AttackMax);
            int defMin = (int)hero.Stats.GetFinal(BaseStatIds.DefenseMin);
            int defMax = (int)hero.Stats.GetFinal(BaseStatIds.DefenseMax);
            int hungerVal = (int)hero.Stats.GetFinal(BaseStatIds.Hunger);
            int hungerMax = (int)hero.Stats.GetFinal(BaseStatIds.MaxHunger);
            string stage = $"$ui.hero_info.hunger_{hero.HungerStage.ToString().ToLowerInvariant()}";

            string intrinsicsSummary = CharacterIntrinsicFormatter.FormatSummary(_app, hero);
            var lines = new List<(string, object?)>
            {
                ($"$stat.hp: [b]{hero.Hp} / {hero.MaxHp}[/b]", null),
                ("$ui.hero_info.exp", new { exp = hero.Experience, next = hero.ExperienceToNextLevel }),
                ($"$stat.strength: [b]{str}[/b]", null),
                ("$ui.hero_info.attack", new { min = atkMin, max = atkMax }),
                ("$ui.hero_info.defense", new { min = defMin, max = defMax }),
                ($"$stat.accuracy: {(int)hero.Stats.GetFinal(BaseStatIds.Accuracy)}   |   $stat.evasion: {(int)hero.Stats.GetFinal(BaseStatIds.Evasion)}", null),
                ($"$stat.view_distance: {hero.HeroVisionRadius()}", null),
                ("$ui.hero_info.hunger", new { stage, val = hungerVal, max = hungerMax }),
                ("$ui.hud.energy", new { energy = hero.AlchemyEnergy }),
                ("$ui.hud.floor", new { region = $"${_session.Region.NameKey}", depth = _session.Map.Depth }),
                ($"$ui.rankings.seed: [b]{DungeonSeed.FormatAnySeed(_session.Seed)}[/b]", null)
            };
            if (!string.IsNullOrEmpty(intrinsicsSummary))
                lines.Add(("$ui.hero_info.intrinsics", new { list = intrinsicsSummary }));
            _statsView.SetRichTextLines(lines);
        }
        else
        {
            foreach (Node child in _buffsList.GetChildren()) child.QueueFree();
            if (hero.Buffs.Count == 0)
            {
                var empty = new Label { Text = _app.Text("ui.hero_info.no_buffs") };
                empty.Modulate = new Color(0.75f, 0.75f, 0.75f);
                _buffsList.AddChild(empty);
                return;
            }

            // 严格仿照原版 WndHero.BuffsTab：每一行不加 GreyButton 框，仅显示大号 Buff 贴图 + 名字，点击弹详情。
            var emptyStyle = new StyleBoxEmpty { ContentMarginLeft = 4, ContentMarginRight = 4, ContentMarginTop = 2, ContentMarginBottom = 2 };
            var hoverStyle = new StyleBoxFlat
            {
                BgColor = new Color(1f, 1f, 1f, 0.08f),
                ContentMarginLeft = 4,
                ContentMarginRight = 4,
                ContentMarginTop = 2,
                ContentMarginBottom = 2
            };

            foreach (var buff in hero.Buffs)
            {
                var captured = buff;
                var rowBtn = new Button
                {
                    Alignment = HorizontalAlignment.Left,
                    CustomMinimumSize = new Vector2(0f, 44f),
                    Text = buff.Remaining > 0
                        ? $"{_app.Text(buff.Def.NameKey)} ({buff.Remaining})"
                        : _app.Text(buff.Def.NameKey),
                    Icon = PixelUiFactory.GetBuffIcon(buff, large: true, scale: 3),
                    ExpandIcon = false
                };
                rowBtn.AddThemeConstantOverride("h_separation", 10);
                rowBtn.AddThemeFontSizeOverride("font_size", 17);
                rowBtn.AddThemeColorOverride("font_color", new Color(0.95f, 0.94f, 0.9f));
                rowBtn.AddThemeColorOverride("font_hover_color", new Color(1f, 0.92f, 0.6f));
                rowBtn.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.9f));
                rowBtn.AddThemeConstantOverride("outline_size", 2);
                rowBtn.AddThemeStyleboxOverride("normal", emptyStyle);
                rowBtn.AddThemeStyleboxOverride("focus", emptyStyle);
                rowBtn.AddThemeStyleboxOverride("hover", hoverStyle);
                rowBtn.AddThemeStyleboxOverride("pressed", hoverStyle);
                rowBtn.Pressed += () => BuffSelected?.Invoke(captured);
                _buffsList.AddChild(rowBtn);
            }
        }
    }
}
