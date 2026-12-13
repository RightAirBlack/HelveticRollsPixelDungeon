using System.Collections.Immutable;

namespace HelveticRolls.Core.Data;

/// <summary>固定 UI 图集工厂。帧名在这里统一加基础包命名空间，坐标从左上角 (0, 0) 开始。</summary>
internal static class BuiltInSprites
{
    internal static readonly IReadOnlyDictionary<string, SpriteSheetDef> Sheets =
        Create().ToDictionary(sheet => sheet.Id, StringComparer.Ordinal);

    private static ImmutableDictionary<string, int> Grid(int columns, params (string Name, int X, int Y)[] cells) =>
        cells.ToImmutableDictionary(c => DataCategories.BasePrefix + c.Name, c => c.Y * columns + c.X);

    private static IEnumerable<SpriteSheetDef> Create()
    {
        yield return new()
        {
            Id = BaseVisualIds.UiChrome, TexturePath = "res://assets/interfaces/chrome.png",
            FrameWidth = 128, FrameHeight = 64, FrameColumns = 1,
            Pivot = [0, 0],
            Frames = Grid(1,
                ("full", 0, 0))
        };
        yield return new()
        {
            Id = BaseVisualIds.UiStatusPane, TexturePath = "res://assets/interfaces/status_pane.png",
            FrameWidth = 128, FrameHeight = 128, FrameColumns = 1,
            Pivot = [0, 0],
            Frames = Grid(1,
                ("full", 0, 0))
        };
        yield return new()
        {
            Id = BaseVisualIds.UiToolbar, TexturePath = "res://assets/interfaces/toolbar.png",
            FrameWidth = 256, FrameHeight = 32, FrameColumns = 1,
            Pivot = [0, 0],
            Frames = Grid(1,
                ("full", 0, 0))
        };
        yield return new()
        {
            Id = BaseVisualIds.UiBossHp, TexturePath = "res://assets/interfaces/boss_hp.png",
            FrameWidth = 64, FrameHeight = 32, FrameColumns = 1,
            Pivot = [0, 0],
            Frames = Grid(1,
                ("full", 0, 0))
        };
    }
}
