using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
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
    private RichTextLabel _statsView = null!;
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
        backdrop.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                Close();
        };

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _panel = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Window, UiScale, Colors.White, 18, 16));
        center.AddChild(_panel);
        PixelUiFactory.ConfigureFullscreenModal(this);
        var vp = GetViewport();
        if (vp != null) vp.SizeChanged += () => { if (Visible) Refresh(); };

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

        _heroTitle = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill };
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
        _statsView = new RichTextLabel
        {
            BbcodeEnabled = true,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        _statsView.AddThemeFontSizeOverride("normal_font_size", 17);
        root.AddChild(_statsView);

        // Buff 状态页
        _buffsScroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_buffsScroll);

        _buffsList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _buffsList.AddThemeConstantOverride("separation", 6);
        _buffsScroll.AddChild(_buffsList);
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
        var viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);
        int scale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        int chromeScale = Math.Clamp(scale, 2, 3);
        bool landscape = PixelUiFactory.IsLandscape(viewSize);
        float panelW = PixelUiFactory.ComputeAdaptiveWindowWidth(viewSize, scale, ChromeType.Window, chromeScale, landscape ? 175f : 130f, 0f, 0.90f);
        float panelH = MathF.Min(145f * scale, viewSize.Y * 0.84f);
        _panel.CustomMinimumSize = new Vector2(panelW, panelH);
        _panel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Window, chromeScale));

        var hero = _session.Hero;
        _avatarRect.Texture = PixelUiFactory.GetHeroAvatar(PixelUiFactory.ResolveHeroSpritePath(hero.Definition.Id), hero.ArmorTier, UiScale);

        _heroTitle.Text = _app.Text("ui.hero_info.level_title", new Dictionary<string, object?>
        {
            ["level"] = hero.Level,
            ["hero"] = _app.Text(hero.Definition.NameKey)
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
            int str = (int)hero.Stats.GetFinal("base:strength");
            int atkMin = (int)hero.Stats.GetFinal("base:attack_min");
            int atkMax = (int)hero.Stats.GetFinal("base:attack_max");
            int defMin = (int)hero.Stats.GetFinal("base:defense_min");
            int defMax = (int)hero.Stats.GetFinal("base:defense_max");
            int hungerVal = (int)hero.Stats.GetFinal("base:hunger");
            int hungerMax = (int)hero.Stats.GetFinal("base:max_hunger");
            string stageText = _app.Text("ui.hero_info.hunger_" + hero.HungerStage.ToString().ToLowerInvariant());

            _statsView.Text = string.Join("\n", new[]
            {
                $"{_app.Text("stat.hp")}: [b]{hero.Hp} / {hero.MaxHp}[/b]",
                _app.Text("ui.hero_info.exp", new Dictionary<string, object?>
                {
                    ["exp"] = hero.Experience,
                    ["next"] = hero.ExperienceToNextLevel
                }),
                $"{_app.Text("stat.strength")}: [b]{str}[/b]",
                _app.Text("ui.hero_info.attack", new Dictionary<string, object?> { ["min"] = atkMin, ["max"] = atkMax }),
                _app.Text("ui.hero_info.defense", new Dictionary<string, object?> { ["min"] = defMin, ["max"] = defMax }),
                $"{_app.Text("stat.accuracy")}: {(int)hero.Stats.GetFinal("base:accuracy")}   |   {_app.Text("stat.evasion")}: {(int)hero.Stats.GetFinal("base:evasion")}",
                $"{_app.Text("stat.view_distance")}: {(int)hero.Stats.GetFinal("base:view_distance")}",
                _app.Text("ui.hero_info.hunger", new Dictionary<string, object?>
                {
                    ["stage"] = stageText,
                    ["val"] = hungerVal,
                    ["max"] = hungerMax
                }),
                _app.Text("ui.hud.floor", new Dictionary<string, object?>
                {
                    ["region"] = _app.Text(_session.Region.NameKey),
                    ["depth"] = _session.Map.Depth
                }),
                $"{_app.Text("ui.rankings.seed")}: [b]{DungeonSeed.FormatAnySeed(_session.Seed)}[/b]"
            });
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
                        ? $"{_app.Text(buff.Definition.NameKey)} ({buff.Remaining})"
                        : _app.Text(buff.Definition.NameKey),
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
