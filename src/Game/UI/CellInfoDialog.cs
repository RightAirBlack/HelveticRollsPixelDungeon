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

    private Button _closeBlock = null!;
    private Label _closeBlockLabel = null!;
    private Action? _onCloseBlock;

    protected override void BuildFooter(VBoxContainer box)
    {
        (_closeBlock, _closeBlockLabel) = PixelUiFactory.CreateStyledButton(_app.Text("prison.close"), null, ChromeType.GreyButton,
            PixelUiFactory.LocalLayout(this).Scale, () =>
            {
                var action = _onCloseBlock;
                Close();
                action?.Invoke();
            });
        box.AddChild(_closeBlock);
        _closeBlock.Hide();
    }

    public override void Close()
    {
        _closeBlock.Hide();
        _onCloseBlock = null;
        base.Close();
    }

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

    public void OpenFeeling(LevelFeeling feeling)
    {
        string key = $"feeling.{feeling.ToString().ToLowerInvariant()}";
        SetIcon(PixelUiFactory.GetIcon(UiIcon.Stairs + (int)feeling, PixelUiFactory.LocalLayout(this).Scale));
        _titleLabel.Text = _app.Text($"{key}.title");
        _hpBarWrap.Hide();
        ShowDescription($"${key}.desc");
    }

    public void OpenUnexplored()
    {
        SetIcon(PixelUiFactory.GetIcon(UiIcon.Magnify, PixelUiFactory.LocalLayout(this).Scale));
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
        string body = $"${mob.Def.DescriptionKey}\n\n[color=#E6DCAA]${stateKey}[/color]";
        string intrinsicsSummary = CharacterIntrinsicFormatter.FormatSummary(_app, mob);
        if (!string.IsNullOrEmpty(intrinsicsSummary))
        {
            string line = _app.Text("ui.examine.intrinsics", new Dictionary<string, object?> { ["list"] = intrinsicsSummary });
            body += $"\n[color=#C8DCF0]{line}[/color]";
        }
        ShowDescription(body);
    }

    public void OpenItem(ItemInstance item, GameSession session)
    {
        SetItemIcon(item);

        _titleLabel.Text = ItemDisplayHelper.ResolveDisplayName(_app, item);
        _hpBarWrap.Visible = false;
        ShowDescription(ItemDisplayHelper.IsHidden(item.Def, item.IsIdentified)
            ? "$ui.bag.unidentified_desc" : $"${item.Def.DescriptionKey}");
    }

    public void OpenFacility(FacilityInstance facility, LevelMap map, Action? closeBlock = null)
    {
        SetIcon(InfoSprites.Facility(_app, facility));
        _titleLabel.Text = _app.Text(facility.Def.NameKey);
        _hpBarWrap.Visible = false;
        if (map.BlockAt(facility.Position) != null)
        {
            _titleLabel.Text = _app.Text("prison.gate");
            _onCloseBlock = closeBlock;
            _closeBlock.Visible = closeBlock != null;
            ShowDescription(map[facility.Position] == TerrainType.OpenDoor ? "$prison.gate_open" : "$prison.gate_closed");
            return;
        }
        if (facility.IsChest)
        {
            string type = facility.State switch
            {
                FacilityStates.Remains => "facilities.remains",
                FacilityStates.Locked => "facilities.locked_chest",
                FacilityStates.Crystal => "facilities.crystal_chest",
                _ => "facilities.chest"
            };
            _titleLabel.Text = _app.Text(type + ".name");
            string text = "$" + type + ".description";
            if (facility.MimicId != null) text += "\n\n$ui.room.mimic_motion";
            text += facility.CrystalCategory switch
            {
                ItemCategories.Wand => "\n\n$ui.room.see_wand",
                ItemCategories.Artifact => "\n\n$ui.room.see_artifact",
                ItemCategories.Ring => "\n\n$ui.room.see_ring",
                _ => ""
            };
            ShowDescription(text);
            return;
        }
        string description = map.LockAt(facility.Position)?.Kind switch
        {
            RoomLockKind.Iron => map.IronKeys > 0 ? "ui.room.has_iron" : "ui.room.need_iron",
            RoomLockKind.Crystal => map.CrystalKeys > 0 ? "ui.room.has_crystal" : "ui.room.need_crystal",
            RoomLockKind.Inside => "ui.room.pit_door",
            _ => facility.Def.DescriptionKey
        };
        ShowDescription($"${description}");
    }

    public void OpenTerrain(TerrainType terrain, LevelMap map, GridPoint cell)
    {
        if (map.TrapAt(cell) is { IsVisible: true } trap && _app.Data.Database.Traps.TryGet(trap.TrapId, out var def))
        {
            SetIcon(InfoSprites.Trap(_app, def, !trap.IsActive));
            _titleLabel.Text = _app.Text(def.NameKey);
            _hpBarWrap.Visible = false;
            ShowDescription(!trap.IsActive && def.IsHazard ? "$traps.spent" : "$" + def.DescriptionKey);
            return;
        }
        SetIcon(InfoSprites.Terrain(_app, terrain, map.IsExitLocked));
        _titleLabel.Text = _app.Text(DeveloperUi.TerrainName(terrain));
        _hpBarWrap.Visible = false;
        string body = terrain == TerrainType.Chasm && map.Well?.Contains(cell) == true
            ? "$ui.room.shaft" : "$" + DeveloperUi.TerrainDescription(terrain);
        if (terrain == TerrainType.Exit && map.IsExitLocked)
            body += "$ui.examine.terrain.exit_locked";
        ShowDescription(body);
    }

    protected override void ApplyLayout(AdaptiveWindowLayout layout)
    {
        base.ApplyLayout(layout);
        int chromeScale = Math.Clamp(layout.Scale, 2, 3);
        PixelUiFactory.ApplyButtonChrome(_closeBlock, ChromeType.GreyButton, chromeScale, padX: 8, padY: 4);
        _closeBlock.CustomMinimumSize = new Vector2(0f, MathF.Max(36f, 20f * layout.Scale));
        _closeBlockLabel.AddThemeFontSizeOverride("font_size", Math.Clamp(layout.Scale * 4 + 5, 14, 20));

        float barHeight = MathF.Max(16f, 8f * layout.Scale);
        _hpBarWrap.CustomMinimumSize = new Vector2(0f, barHeight);
        _hpLabel.AddThemeFontSizeOverride("font_size", Math.Clamp(layout.Scale * 4 + 4, 12, 18));
        if (_hpBarWrap.Visible)
            _hpFill.Size = new Vector2(MathF.Round(layout.ContentWidth * _hpRatio), barHeight);
    }
}
