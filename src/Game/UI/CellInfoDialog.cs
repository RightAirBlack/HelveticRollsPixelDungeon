using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.World;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>地图检视窗，在统一标题与正文之间展示存活怪物的实时生命值。</summary>
public partial class CellInfoDialog : WndInfo
{
    private float _hpRatio;
    private Control _hpBarWrap = null!;
    private ColorRect _hpFill = null!;
    private Label _hpLabel = null!;

    protected override void BuildHeader(VBoxContainer titles, VBoxContainer box)
    {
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
        SetIcon(InfoSprites.Mob(_app, mob.Def));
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
        ItemDisplayHelper.BindInfoIcon(_iconRect, _app, item);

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
        SetIcon(InfoSprites.Facility(_app, facility));
        _titleLabel.Text = _app.Text(facility.Def.NameKey);
        _hpBarWrap.Visible = false;
        ShowDescription($"${facility.Def.DescriptionKey}");
    }

    public void OpenTerrain(TerrainType terrain, LevelMap map, GridPoint cell)
    {
        SetIcon(InfoSprites.Terrain(_app, terrain, map.IsExitLocked));
        _titleLabel.Text = _app.Text(DeveloperUi.TerrainName(terrain));
        _hpBarWrap.Visible = false;
        string body = "$" + DeveloperUi.TerrainDescription(terrain);
        if (terrain == TerrainType.Exit && map.IsExitLocked)
            body += "$ui.examine.terrain.exit_locked";
        ShowDescription(body);
    }

    protected override void ApplyLayout(AdaptiveWindowLayout layout)
    {
        base.ApplyLayout(layout);
        if (_hpBarWrap.Visible)
            _hpFill.Size = new Vector2(MathF.Round(layout.ContentWidth * _hpRatio), 16f);
    }
}
