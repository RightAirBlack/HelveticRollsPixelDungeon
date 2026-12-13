using System.Text.Json;
using Godot;
using HelveticRolls.Core.Data;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>按 icons.png 的行和用途分组。成员名转为小写蛇形命名后作为内置 ID 的本地名。</summary>
public enum UiIcon
{
    // 标题菜单（横向步长 17 像素）
    Enter,
    Gold,
    Rankings,
    Badges,
    News,
    Changes,
    Prefs,
    Shpx,
    Journal,

    // 灰色按钮、显示与设置
    Exit,
    Display, // 按当前窗口方向选择横屏或竖屏图标
    DisplayPort,
    DisplayLand,
    Data,
    Audio,
    Langs,
    Controller,
    Keyboard,
    Stats,
    ChallengeGrey,
    ScrollGrey,
    Seed,
    LeftArrow,
    RightArrow,
    Calendar,
    Chevron,

    // 操作按钮、勾选框与提示
    Target,
    Info,
    Warning,
    Unchecked,
    Checked,
    Close,
    Plus,
    Repeat,
    Arrow,
    ChallengeColor,
    ScrollColor,
    Copy,
    Paste,

    // 背包、天赋与图鉴页签
    BackpackLrg,
    Talent,
    Magnify,
    Snake,
    Buffs,
    Catalog,
    Alchemy,
    Grass,

    // 楼梯、楼层特征与特殊设施
    Stairs,
    StairsChasm,
    StairsWater,
    StairsGrass,
    StairsDark,
    StairsLarge,
    StairsTraps,
    StairsSecrets,
    WellHealth,
    WellAwareness,
    SacrificeAltar,
    DistantWell,

    // 状态栏与角色头顶标记
    Skull,
    Busy,
    Compass,
    Sleep,
    Alert,
    Lost,

    // 楼层小图标（普通局）
    Depth,
    DepthChasm,
    DepthWater,
    DepthGrass,
    DepthDark,
    DepthLarge,
    DepthTraps,
    DepthSecrets,

    // 挑战计数、货币与容器
    ChalCount,
    CoinSml,
    EnergySml,
    Backpack,
    ScrollHolder,
    SeedPouch,
    WandHolster,
    PotionBandolier,

    // 关于页面的标志与头像
    Libgdx,
    Aleks,
    Wata,
    Celesti,
    Kristjan,
    Arcnor,
    Purigro,
    CubeCode,
}

public static partial class PixelUiFactory
{
    public const string IconsPath = "res://assets/interfaces/icons.png";

    private static readonly Dictionary<string, UiIcon> BuiltInIcons = Enum.GetValues<UiIcon>()
        .ToDictionary(GetIconId, StringComparer.Ordinal);

    public static string GetIconId(UiIcon icon) =>
        DataCategories.BasePrefix + JsonNamingPolicy.SnakeCaseLower.ConvertName(icon.ToString());

    internal static bool LandscapeDisplay =>
        Engine.GetMainLoop() is SceneTree tree && IsLandscape(tree.Root.GetVisibleRect().Size);

    /// <summary>内置图标直接按枚举裁剪，不经过数据包注册表。</summary>
    /// <param name="icon">内置图标。</param>
    /// <param name="scale">整数像素倍率。</param>
    /// <returns>缓存的图标纹理，找不到时返回空值。</returns>
    public static ImageTexture? GetIcon(UiIcon icon, int scale = 2)
    {
        if (icon == UiIcon.Display)
            icon = LandscapeDisplay ? UiIcon.DisplayLand : UiIcon.DisplayPort;

        var rect = icon switch
        {
            UiIcon.Enter => new Rect2I(0, 0, 16, 16),
            UiIcon.Gold => new Rect2I(17, 0, 17, 16),
            UiIcon.Rankings => new Rect2I(34, 0, 17, 16),
            UiIcon.Badges => new Rect2I(51, 0, 16, 16),
            UiIcon.News => new Rect2I(68, 0, 16, 15),
            UiIcon.Changes => new Rect2I(85, 0, 15, 15),
            UiIcon.Prefs => new Rect2I(102, 0, 14, 14),
            UiIcon.Shpx => new Rect2I(119, 0, 16, 16),
            UiIcon.Journal => new Rect2I(136, 0, 17, 15),

            UiIcon.Exit => new Rect2I(0, 16, 15, 11),
            UiIcon.DisplayPort => new Rect2I(16, 16, 12, 16),
            UiIcon.DisplayLand => new Rect2I(32, 16, 16, 12),
            UiIcon.Data => new Rect2I(48, 16, 14, 15),
            UiIcon.Audio => new Rect2I(64, 16, 14, 14),
            UiIcon.Langs => new Rect2I(80, 16, 14, 11),
            UiIcon.Controller => new Rect2I(96, 16, 16, 12),
            UiIcon.Keyboard => new Rect2I(112, 16, 15, 12),
            UiIcon.Stats => new Rect2I(128, 16, 16, 13),
            UiIcon.ChallengeGrey => new Rect2I(144, 16, 15, 12),
            UiIcon.ScrollGrey => new Rect2I(160, 16, 15, 14),
            UiIcon.Seed => new Rect2I(176, 16, 15, 10),
            UiIcon.LeftArrow => new Rect2I(192, 16, 14, 9),
            UiIcon.RightArrow => new Rect2I(208, 16, 14, 9),
            UiIcon.Calendar => new Rect2I(224, 16, 15, 12),
            UiIcon.Chevron => new Rect2I(240, 16, 13, 10),

            UiIcon.Target => new Rect2I(0, 32, 16, 16),
            UiIcon.Info => new Rect2I(16, 32, 14, 14),
            UiIcon.Warning => new Rect2I(32, 32, 14, 14),
            UiIcon.Unchecked => new Rect2I(48, 32, 12, 12),
            UiIcon.Checked => new Rect2I(64, 32, 12, 12),
            UiIcon.Close => new Rect2I(80, 32, 11, 11),
            UiIcon.Plus => new Rect2I(96, 32, 11, 11),
            UiIcon.Repeat => new Rect2I(112, 32, 11, 11),
            UiIcon.Arrow => new Rect2I(128, 32, 11, 11),
            UiIcon.ChallengeColor => new Rect2I(144, 32, 15, 12),
            UiIcon.ScrollColor => new Rect2I(160, 32, 15, 14),
            UiIcon.Copy => new Rect2I(176, 32, 13, 13),
            UiIcon.Paste => new Rect2I(192, 32, 13, 13),

            UiIcon.BackpackLrg => new Rect2I(0, 48, 16, 16),
            UiIcon.Talent => new Rect2I(16, 48, 13, 13),
            UiIcon.Magnify => new Rect2I(32, 48, 14, 14),
            UiIcon.Snake => new Rect2I(48, 48, 9, 13),
            UiIcon.Buffs => new Rect2I(64, 48, 16, 15),
            UiIcon.Catalog => new Rect2I(80, 48, 13, 16),
            UiIcon.Alchemy => new Rect2I(96, 48, 16, 16),
            UiIcon.Grass => new Rect2I(112, 48, 16, 16),

            UiIcon.Stairs => new Rect2I(0, 64, 15, 16),
            UiIcon.StairsChasm => new Rect2I(16, 64, 15, 16),
            UiIcon.StairsWater => new Rect2I(32, 64, 15, 16),
            UiIcon.StairsGrass => new Rect2I(48, 64, 15, 16),
            UiIcon.StairsDark => new Rect2I(64, 64, 15, 16),
            UiIcon.StairsLarge => new Rect2I(80, 64, 15, 16),
            UiIcon.StairsTraps => new Rect2I(96, 64, 15, 16),
            UiIcon.StairsSecrets => new Rect2I(112, 64, 15, 16),
            UiIcon.WellHealth => new Rect2I(128, 64, 16, 16),
            UiIcon.WellAwareness => new Rect2I(144, 64, 16, 16),
            UiIcon.SacrificeAltar => new Rect2I(160, 64, 16, 16),
            UiIcon.DistantWell => new Rect2I(176, 64, 16, 16),

            UiIcon.Skull => new Rect2I(0, 80, 8, 8),
            UiIcon.Busy => new Rect2I(8, 80, 8, 8),
            UiIcon.Compass => new Rect2I(0, 88, 7, 5),
            UiIcon.Sleep => new Rect2I(16, 80, 9, 8),
            UiIcon.Alert => new Rect2I(16, 88, 8, 8),
            UiIcon.Lost => new Rect2I(24, 88, 8, 8),

            UiIcon.Depth => new Rect2I(32, 80, 6, 7),
            UiIcon.DepthChasm => new Rect2I(40, 80, 7, 7),
            UiIcon.DepthWater => new Rect2I(48, 80, 7, 7),
            UiIcon.DepthGrass => new Rect2I(56, 80, 7, 7),
            UiIcon.DepthDark => new Rect2I(64, 80, 7, 7),
            UiIcon.DepthLarge => new Rect2I(72, 80, 7, 7),
            UiIcon.DepthTraps => new Rect2I(80, 80, 7, 7),
            UiIcon.DepthSecrets => new Rect2I(88, 80, 7, 7),

            UiIcon.ChalCount => new Rect2I(160, 80, 7, 7),
            UiIcon.CoinSml => new Rect2I(168, 80, 7, 7),
            UiIcon.EnergySml => new Rect2I(168, 88, 8, 7),
            UiIcon.Backpack => new Rect2I(176, 80, 10, 10),
            UiIcon.ScrollHolder => new Rect2I(186, 80, 10, 10),
            UiIcon.SeedPouch => new Rect2I(196, 80, 10, 10),
            UiIcon.WandHolster => new Rect2I(206, 80, 10, 10),
            UiIcon.PotionBandolier => new Rect2I(216, 80, 10, 10),

            UiIcon.Libgdx => new Rect2I(0, 96, 16, 13),
            UiIcon.Aleks => new Rect2I(16, 96, 16, 13),
            UiIcon.Wata => new Rect2I(0, 112, 17, 12),
            UiIcon.Celesti => new Rect2I(32, 96, 32, 32),
            UiIcon.Kristjan => new Rect2I(64, 96, 32, 32),
            UiIcon.Arcnor => new Rect2I(96, 96, 32, 32),
            UiIcon.Purigro => new Rect2I(128, 96, 32, 32),
            UiIcon.CubeCode => new Rect2I(160, 96, 27, 30),
            _ => default
        };
        return rect.HasArea() ? GetScaledTexture(IconsPath, rect, scale) : null;
    }

    /// <summary>完整 ID 按序数匹配。内置图标走枚举入口，外部图标从当前数据包快照读取。</summary>
    /// <param name="id">图标 ID，不含富文本的 ui: 前缀。</param>
    /// <param name="scale">整数像素倍率。</param>
    /// <returns>与枚举入口共享缓存的纹理，缺失或裁剪越界时返回空值。</returns>
    public static ImageTexture? GetIcon(string? id, int scale = 2)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        if (BuiltInIcons.TryGetValue(id, out var icon)) return GetIcon(icon, scale);

        if (!GameApp.Instance.Data.Database.UiIcons.TryGet(id, out var def)
            || GetSourceImage(def.TexturePath) is not { } image) return null;

        var size = image.GetSize();
        var rect = def.Region is [var x, var y, var w, var h]
            ? new Rect2I(x, y, w, h)
            : new Rect2I(Vector2I.Zero, size);
        if (rect.Position.X > size.X - rect.Size.X || rect.Position.Y > size.Y - rect.Size.Y)
            return null;

        return GetScaledTexture(def.TexturePath, rect, scale);
    }
}
