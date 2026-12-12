using Godot;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.World;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>地图检视和选择网格共用精灵解析，保持预览与确认窗口的图标一致。</summary>
internal static class InfoSprites
{
    private static Texture2D? Trim(Texture2D? texture) =>
        PixelUiFactory.GetTrimmedTexture(texture) ?? texture ?? PixelUiFactory.GetIcon(UiIcon.Info, 2);

    public static Texture2D? Item(GameApp app, ItemDef def) => Trim(ItemDisplayHelper.ResolveDefIcon(app, def));

    public static Texture2D? Mob(GameApp app, MobDef def)
    {
        if (def.SpriteSheetId is not { } id || !app.Data.Database.Sprites.TryGet(id, out var sheet)) return Trim(null);
        if (sheet.Animations.TryGetValue(SpriteKeys.Idle, out var idle) && idle.Frames.Count > 0)
            return Trim(app.Textures.GetFrame(sheet, idle.Frames[0]));
        return Trim(app.Textures.GetNamedFrame(sheet, SpriteKeys.Idle));
    }

    public static Texture2D? Facility(GameApp app, FacilityInstance facility) =>
        Trim(app.Data.Database.Sprites.TryGet(facility.ActiveSpriteId, out var sheet)
            ? app.Textures.GetNamedFrame(sheet, facility.ActiveFrame) : null);

    /// <summary>立体设施取完整状态帧，水面与陷阱截取单格，其余按本层主题解析。</summary>
    /// <param name="app">当前数据包和纹理缓存。</param>
    /// <param name="tile">目标地形。</param>
    /// <param name="locked">本层出口锁定状态。</param>
    /// <returns>保留透明边缘的地形预览。</returns>
    public static Texture2D? Terrain(GameApp app, TerrainType tile, bool locked)
    {
        var (id, state) = LevelMap.TerrainFacility(tile);
        if (id != null && app.Data.Database.Facilities.TryGet(id, out var def))
            return Facility(app, new FacilityInstance(id, def, default, state));

        var region = app.CurrentSession?.Region;
        string? path = null;
        if (tile.IsTrap()) path = "res://assets/environment/common/terrain_features.png";
        if (tile == TerrainType.Water && region != null && region.Extra.TryGetValue(RegionKeys.WaterTexture, out var water))
            path = water.GetString();
        if (path != null && app.Textures.LoadTexture(path) is { } atlas)
            return new AtlasTexture { Atlas = atlas, Region = new Rect2(0, 0, 16, 16) };

        var frame = tile switch
        {
            TerrainType.Wall or TerrainType.SecretDoor => SpriteKeys.RaisedWall0,
            TerrainType.Chasm => SpriteKeys.Chasm,
            TerrainType.Grass => SpriteKeys.Grass,
            TerrainType.Entrance => SpriteKeys.Entrance,
            TerrainType.Exit => locked ? SpriteKeys.LockedExit : SpriteKeys.Exit,
            TerrainType.Pedestal => SpriteKeys.Pedestal,
            _ => SpriteKeys.Floor
        };
        return app.Data.Database.Sprites.TryGet(region?.TerrainThemeId ?? BaseVisualIds.SewersTerrain, out var sheet)
            ? app.Textures.GetNamedFrame(sheet, frame) : Trim(null);
    }
}
