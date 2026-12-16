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
        return app.MobSprites.Preview(sheet) ?? Trim(null);
    }

    public static Texture2D? Facility(GameApp app, FacilityInstance facility)
    {
        var db = app.Data.Database;
        var (id, frame) = facility.ResolveVisual(db.TerrainSheet(app.CurrentSession?.Region));
        return Trim(db.Sprites.TryGet(id, out var sheet) ? app.Textures.GetNamedFrame(sheet, frame) : null);
    }

    public static string TrapFrame(RoomTrap? trap, bool spent) => (trap, spent) switch
    {
        (RoomTrap.Flock or RoomTrap.Summoning, true) => SpriteKeys.SpentFlock,
        (RoomTrap.Toxic or RoomTrap.Confusion or RoomTrap.Vent, true) => SpriteKeys.SpentGrillTrap,
        (RoomTrap.PoisonDart or RoomTrap.WornDart or RoomTrap.Gateway, true) => SpriteKeys.SpentCrossTrap,
        (RoomTrap.Geyser or RoomTrap.Explosive, true) => SpriteKeys.SpentDiamondTrap,
        (_, true) => SpriteKeys.SpentTrap,
        (RoomTrap.Gripping, _) => SpriteKeys.GrippingTrap,
        (RoomTrap.Teleport, _) => SpriteKeys.TeleportTrap,
        (RoomTrap.Flock, _) => SpriteKeys.FlockTrap,
        (RoomTrap.Chilling, _) => SpriteKeys.ChillingTrap,
        (RoomTrap.Shocking, _) => SpriteKeys.ShockingTrap,
        (RoomTrap.Toxic, _) => SpriteKeys.ToxicTrap,
        (RoomTrap.Burning, _) => SpriteKeys.BurningTrap,
        (RoomTrap.PoisonDart, _) => SpriteKeys.PoisonDartTrap,
        (RoomTrap.Alarm, _) => SpriteKeys.AlarmTrap,
        (RoomTrap.Ooze, _) => SpriteKeys.OozeTrap,
        (RoomTrap.Confusion, _) => SpriteKeys.ConfusionTrap,
        (RoomTrap.Summoning, _) => SpriteKeys.SummoningTrap,
        (RoomTrap.Gateway, _) => SpriteKeys.GatewayTrap,
        (RoomTrap.Geyser, _) => SpriteKeys.GeyserTrap,
        (RoomTrap.Explosive, _) => SpriteKeys.ExplosiveTrap,
        (RoomTrap.Vent, _) => SpriteKeys.VentTrap,
        _ => SpriteKeys.Trap
    };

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

        if (tile == TerrainType.Cage)
            return app.Textures.GetNamedFrame(app.Data.Database.Sprites[BaseVisualIds.PrisonCage], SpriteKeys.Intact);
        var sheet = app.Data.Database.TerrainSheet(app.CurrentSession?.Region);
        if (tile.IsTrap())
            return app.Textures.GetNamedFrame(app.Data.Database.Sprites[BaseVisualIds.TerrainFeatures], SpriteKeys.Trap);
        if (tile.IsWater() && sheet.WaterTexture is { } path && app.Textures.LoadTexture(path) is { } atlas)
            return new AtlasTexture { Atlas = atlas, Region = new Rect2(0, 0, 16, 16) };

        var frame = tile switch
        {
            TerrainType.Wall or TerrainType.SecretDoor => SpriteKeys.RaisedWall0,
            TerrainType.Chasm => SpriteKeys.Chasm,
            TerrainType.Grass => SpriteKeys.Grass,
            TerrainType.Entrance => SpriteKeys.Entrance,
            TerrainType.Exit => locked ? SpriteKeys.LockedExit
                : app.CurrentSession?.IsSpecialExit == true ? SpriteKeys.UnlockedExit : SpriteKeys.Exit,
            TerrainType.Pedestal => SpriteKeys.Pedestal,
            TerrainType.WoodenBridge or TerrainType.CellFloor => SpriteKeys.FloorSp,
            _ => SpriteKeys.Floor
        };
        return app.Textures.GetNamedFrame(sheet, frame) ?? Trim(null);
    }
}
