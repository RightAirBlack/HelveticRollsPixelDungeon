using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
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

    private AdaptiveWindowHandle _adaptiveHandle = null!;
    private float _hpRatio;
    private TextureRect _iconRect = null!;
    private Label _titleLabel = null!;
    private Control _hpBarWrap = null!;
    private ColorRect _hpFill = null!;
    private Label _hpLabel = null!;
    private PixelRichText _descLabel = null!;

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

        var panel = new PanelContainer();
        center.AddChild(panel);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        panel.AddChild(box);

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

        _descLabel = new PixelRichText();
        box.AddChild(_descLabel);
        _adaptiveHandle = AdaptiveWindowHelper.Bind(this, panel, _descLabel, new()
        {
            BaseLogicalWidth = 145f,
            CompactMinLogicalWidth = 105f,
            MinContentWidthProvider = scale => (_iconRect.Visible ? 16f * Math.Max(2, scale) + 8f : 0f)
                + _titleLabel.GetThemeFont("font").GetStringSize(_titleLabel.Text,
                    fontSize: Math.Clamp(scale * 5 + 4, 16, 22)).X,
            OnApplyLayout = ApplyLayout
        });
    }

    public void OpenUnexplored()
    {
        SetIcon(PixelUiFactory.GetIcon(UiIcon.Magnify, 2));
        _titleLabel.Text = _app.Text("ui.examine.unknown_title");
        _hpBarWrap.Visible = false;
        ShowDescription("$ui.examine.unknown_desc");
    }

    public void OpenMob(Mob mob)
    {
        Texture2D? iconTex = null;
        if (mob.Def.SpriteSheetId is { } sid && _app.Data.Database.Sprites.TryGet(sid, out var sheet))
            iconTex = _app.Textures.GetNamedFrame(sheet, SpriteKeys.Idle);
        SetIcon(PixelUiFactory.GetTrimmedTexture(iconTex) ?? iconTex);

        _titleLabel.Text = _app.Text(mob.Def.NameKey);

        _hpBarWrap.Visible = true;
        _hpRatio = Math.Clamp(mob.Hp / MathF.Max(1f, mob.MaxHp), 0f, 1f);
        _hpLabel.Text = _app.Text("ui.examine.mob_hp", new Dictionary<string, object?>
        {
            ["hp"] = mob.Hp,
            ["max"] = mob.MaxHp
        });

        string stateKey = "ui.examine.mob_state_" + mob.State.ToString().ToLowerInvariant();
        ShowDescription($"${mob.Def.DescriptionKey}\n\n[color #E6DCAA]${stateKey}[/color]");
    }

    public void OpenItem(ItemInstance item, GameSession session)
    {
        Texture2D? iconTex = null;
        if (item.Def.SpriteSheetId is { } sid && _app.Data.Database.Sprites.TryGet(sid, out var sheet))
            iconTex = _app.Textures.GetNamedFrame(sheet, item.Def.IconKey ?? SpriteKeys.Default);
        SetIcon(PixelUiFactory.GetTrimmedTexture(iconTex) ?? iconTex);

        string title = _app.Text(item.Def.NameKey);
        if (item.UpgradeLevel > 0) title += $" +{item.UpgradeLevel}";
        else if (item.UpgradeLevel < 0) title += $" {item.UpgradeLevel}";
        if (item.Quantity > 1) title += $" ({item.Quantity})";
        _titleLabel.Text = title;

        _hpBarWrap.Visible = false;
        ShowDescription($"${item.Def.DescriptionKey}");
    }

    public void OpenFacility(FacilityInstance facility)
    {
        Texture2D? iconTex = null;
        if (_app.Data.Database.Sprites.TryGet(facility.ActiveSpriteId, out var sheet))
            iconTex = _app.Textures.GetNamedFrame(sheet, facility.ActiveFrame);
        SetIcon(PixelUiFactory.GetTrimmedTexture(iconTex) ?? iconTex ?? PixelUiFactory.GetIcon(UiIcon.Info, 2));

        _titleLabel.Text = _app.Text(facility.Def.NameKey);
        _hpBarWrap.Visible = false;
        ShowDescription($"${facility.Def.DescriptionKey}");
    }

    public void OpenTerrain(TerrainType terrain, LevelMap map, GridPoint cell)
    {
        // 从当前区域地形图集里拿对应代表帧
        string regionTerrainId = GameApp.Instance.CurrentSession?.Region.TerrainThemeId ?? BaseVisualIds.SewersTerrain;
        Texture2D? tileTex = null;
        if (_app.Data.Database.Sprites.TryGet(regionTerrainId, out var terrainSheet))
        {
            string? frameName = terrain switch
            {
                TerrainType.Wall => SpriteKeys.RaisedWall0,
                TerrainType.Floor => SpriteKeys.Floor,
                TerrainType.Chasm => SpriteKeys.Chasm0,
                TerrainType.Grass => SpriteKeys.Grass,
                TerrainType.HighGrass => SpriteKeys.HighGrass,
                TerrainType.Entrance => SpriteKeys.Entrance,
                TerrainType.Exit => map.IsExitLocked ? SpriteKeys.ExitLocked : SpriteKeys.Exit,
                TerrainType.Pedestal => SpriteKeys.Pedestal,
                _ => SpriteKeys.Floor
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
        string body = $"$ui.examine.terrain.{keyPrefix}.desc";
        if (terrain == TerrainType.Exit && map.IsExitLocked)
            body += "$ui.examine.terrain.exit_locked";
        ShowDescription(body);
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

    private void ShowDescription(string source)
    {
        _descLabel.SetRichText(source);
        Visible = true;
        _adaptiveHandle.RequestRelayout();
    }

    /// <summary>用当前正文宽度重算血条，避免缩放后仍沿用打开时的像素宽度。</summary>
    private void ApplyLayout(AdaptiveWindowLayout layout)
    {
        _iconRect.CustomMinimumSize = Vector2.One * (16f * Math.Max(2, layout.Scale));
        _titleLabel.AddThemeFontSizeOverride("font_size", Math.Clamp(layout.Scale * 5 + 4, 16, 22));
        if (_hpBarWrap.Visible)
            _hpFill.Size = new Vector2(MathF.Round(layout.ContentWidth * _hpRatio), 16f);
    }

    private void SetIcon(Texture2D? tex)
    {
        _iconRect.Texture = tex;
        _iconRect.Visible = tex != null;
    }
}
