using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.World;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 严格复刻原版 WndInfoMob / WndInfoItem / WndInfoCell 的格子检视弹窗：
/// 点击放大镜进入检视模式并选择地图格子后弹出，展示目标像素图标、名称、怪物血条（如适用）与详细描述。
/// </summary>
public partial class CellInfoDialog : Control
{
    private readonly GameApp _app = GameApp.Instance;

    private PanelContainer _panel = null!;
    private TextureRect _iconRect = null!;
    private Label _titleLabel = null!;
    private Control _hpBarWrap = null!;
    private ColorRect _hpFill = null!;
    private Label _hpLabel = null!;
    private RichTextLabel _descLabel = null!;

    public event Action? Closed;

    public override void _Ready()
    {
        Theme = ThemeFactory.GetDefaultTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;

        var backdrop = new ColorRect { Color = new Color(0f, 0f, 0f, 0.55f) };
        AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        backdrop.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                Close();
        };
        PixelUiFactory.ConfigureFullscreenModal(this);

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _panel = new PanelContainer { CustomMinimumSize = new Vector2(360f, 0f) };
        center.AddChild(_panel);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        _panel.AddChild(box);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 8);
        box.AddChild(header);

        _iconRect = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.Nearest
        };
        header.AddChild(_iconRect);

        _titleLabel = new Label
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        _titleLabel.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.35f));
        header.AddChild(_titleLabel);

        _hpBarWrap = new Control
        {
            CustomMinimumSize = new Vector2(0f, 16f),
            Visible = false
        };
        box.AddChild(_hpBarWrap);

        var hpBg = new ColorRect { Color = new Color(0.18f, 0.05f, 0.05f, 1f) };
        hpBg.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _hpBarWrap.AddChild(hpBg);

        _hpFill = new ColorRect { Color = new Color(0.78f, 0.14f, 0.14f, 1f) };
        _hpBarWrap.AddChild(_hpFill);

        _hpLabel = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        _hpLabel.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _hpLabel.AddThemeFontSizeOverride("font_size", 12);
        _hpLabel.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.9f));
        _hpLabel.AddThemeConstantOverride("outline_size", 2);
        _hpBarWrap.AddChild(_hpLabel);

        _descLabel = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false
        };
        box.AddChild(_descLabel);
    }

    public void OpenUnexplored()
    {
        PrepareWindowLayout();
        SetIcon(PixelUiFactory.GetIcon(UiIcon.Magnify, 2));
        _titleLabel.Text = _app.Text("ui.examine.unknown_title");
        _hpBarWrap.Visible = false;
        _descLabel.Text = _app.BbCode("ui.examine.unknown_desc");
        Visible = true;
    }

    public void OpenMob(Mob mob)
    {
        var (scale, _) = PrepareWindowLayout();

        Texture2D? iconTex = null;
        if (mob.Definition.SpriteSheetId is { } sid && _app.Data.Database.Sprites.TryGet(sid, out var sheet))
            iconTex = _app.Textures.GetNamedFrame(sheet, "idle");
        SetIcon(PixelUiFactory.GetTrimmedTexture(iconTex) ?? iconTex);

        _titleLabel.Text = _app.Text(mob.Definition.NameKey);

        _hpBarWrap.Visible = true;
        float ratio = Math.Clamp(mob.Hp / MathF.Max(1f, mob.MaxHp), 0f, 1f);
        float barW = _panel.CustomMinimumSize.X - 28f;
        _hpFill.Position = Vector2.Zero;
        _hpFill.Size = new Vector2(MathF.Round(barW * ratio), 16f);
        _hpLabel.Text = _app.Text("ui.examine.mob_hp", new Dictionary<string, object?>
        {
            ["hp"] = mob.Hp,
            ["max"] = mob.MaxHp
        });

        string stateKey = "ui.examine.mob_state_" + mob.State.ToString().ToLowerInvariant();
        string desc = _app.BbCode(mob.Definition.DescriptionKey);
        string stateLine = _app.BbCode(stateKey);
        _descLabel.Text = $"{desc}\n\n[color=#E6DCAA]{stateLine}[/color]";
        Visible = true;
    }

    public void OpenItem(ItemInstance item, GameSession session)
    {
        PrepareWindowLayout();
        Texture2D? iconTex = null;
        if (item.Definition.SpriteSheetId is { } sid && _app.Data.Database.Sprites.TryGet(sid, out var sheet))
            iconTex = _app.Textures.GetNamedFrame(sheet, item.Definition.IconKey ?? "default");
        SetIcon(PixelUiFactory.GetTrimmedTexture(iconTex) ?? iconTex);

        string title = _app.Text(item.Definition.NameKey);
        if (item.UpgradeLevel > 0) title += $" +{item.UpgradeLevel}";
        else if (item.UpgradeLevel < 0) title += $" {item.UpgradeLevel}";
        if (item.Quantity > 1) title += $" ({item.Quantity})";
        _titleLabel.Text = title;

        _hpBarWrap.Visible = false;
        _descLabel.Text = _app.BbCode(item.Definition.DescriptionKey);
        Visible = true;
    }

    public void OpenFacility(FacilityInstance facility)
    {
        PrepareWindowLayout();
        Texture2D? iconTex = null;
        if (_app.Data.Database.Sprites.TryGet(facility.ActiveSpriteId, out var sheet))
            iconTex = _app.Textures.GetNamedFrame(sheet, facility.ActiveFrame);
        SetIcon(PixelUiFactory.GetTrimmedTexture(iconTex) ?? iconTex ?? PixelUiFactory.GetIcon(UiIcon.Info, 2));

        _titleLabel.Text = _app.Text(facility.Definition.NameKey);
        _hpBarWrap.Visible = false;
        _descLabel.Text = _app.BbCode(facility.Definition.DescriptionKey);
        Visible = true;
    }

    public void OpenTerrain(TerrainType terrain, LevelMap map, GridPoint cell)
    {
        PrepareWindowLayout();

        // 从当前区域地形图集里拿对应代表帧
        string regionTerrainId = GameApp.Instance.CurrentSession?.Region.TerrainThemeId ?? "base:sewers_terrain";
        Texture2D? tileTex = null;
        if (_app.Data.Database.Sprites.TryGet(regionTerrainId, out var terrainSheet))
        {
            string? frameName = terrain switch
            {
                TerrainType.Wall => "raised_wall_0",
                TerrainType.Floor => "floor",
                TerrainType.Chasm => "chasm_0",
                TerrainType.Grass => "grass",
                TerrainType.HighGrass => "high_grass",
                TerrainType.Entrance => "entrance",
                TerrainType.Exit => map.IsExitLocked ? "exit_locked" : "exit",
                TerrainType.Pedestal => "pedestal",
                _ => "floor"
            };
            if (frameName != null)
                tileTex = _app.Textures.GetNamedFrame(terrainSheet, frameName);
        }
        SetIcon(tileTex ?? PixelUiFactory.GetIcon(UiIcon.Info, 2));

        string keyPrefix = terrain switch
        {
            TerrainType.Wall => "wall",
            TerrainType.Chasm => "chasm",
            TerrainType.Water => "water",
            TerrainType.Grass => "grass",
            TerrainType.HighGrass => "high_grass",
            TerrainType.ClosedDoor => "closed_door",
            TerrainType.OpenDoor => "open_door",
            TerrainType.Entrance => "entrance",
            TerrainType.Exit => "exit",
            TerrainType.TrapVisible => "trap_visible",
            TerrainType.Pedestal => "pedestal",
            _ => "floor"
        };

        _titleLabel.Text = _app.Text($"ui.examine.terrain.{keyPrefix}.name");
        _hpBarWrap.Visible = false;
        string body = _app.BbCode($"ui.examine.terrain.{keyPrefix}.desc");
        if (terrain == TerrainType.Exit && map.IsExitLocked)
            body += _app.Text("ui.examine.terrain.exit_locked");
        _descLabel.Text = body;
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

    private (int Scale, float PanelW) PrepareWindowLayout()
    {
        Vector2 viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);

        int scale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        int chromeScale = Math.Clamp(scale, 2, 3);
        float panelW = PixelUiFactory.ComputeAdaptiveWindowWidth(viewSize, scale, ChromeType.Window, chromeScale, 145f, 0f, 0.88f);

        _panel.CustomMinimumSize = new Vector2(panelW, 0f);
        _panel.AddThemeStyleboxOverride("panel",
            PixelUiFactory.GetChromeStyle(ChromeType.Window, chromeScale));

        var (ml, _, mr, _) = PixelUiFactory.GetChromeMargins(ChromeType.Window, chromeScale);
        float iconPx = 16f * Math.Max(2, scale);
        _iconRect.CustomMinimumSize = new Vector2(iconPx, iconPx);
        _titleLabel.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 5 + 4, 16, 22));
        _descLabel.CustomMinimumSize = new Vector2(MathF.Max(120f, panelW - ml - mr), 0f);
        _descLabel.AddThemeFontSizeOverride("normal_font_size", Math.Clamp(scale * 4 + 4, 13, 18));
        return (scale, panelW);
    }

    private void SetIcon(Texture2D? tex)
    {
        _iconRect.Texture = tex;
        _iconRect.Visible = tex != null;
    }
}
