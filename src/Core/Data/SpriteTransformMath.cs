namespace HelveticRolls.Core.Data;

public readonly record struct ResolvedSpriteTransform(double ScaleX, double ScaleY, double LogicalWidthTiles,
    double LogicalHeightTiles, double OriginOffsetPxX, double OriginOffsetPxY);

public static class SpriteTransformMath
{
    public static ResolvedSpriteTransform Compute(SpriteSheetDefinition def, int frameWidthPx, int frameHeightPx,
        double targetTilePixels = 16.0)
    {
        ArgumentNullException.ThrowIfNull(def);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameWidthPx);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameHeightPx);
        if (!double.IsFinite(targetTilePixels) || targetTilePixels <= 0)
            throw new ArgumentOutOfRangeException(nameof(targetTilePixels));
        Validate(def);

        // 先把源像素换算为格数，再按轴乘视觉倍率；显式目标格数直接给出最终宽高。
        double width = def.TargetSizeTiles?[0] ?? frameWidthPx / def.PixelsPerTile * def.Scale[0];
        double height = def.TargetSizeTiles?[1] ?? frameHeightPx / def.PixelsPerTile * def.Scale[1];
        // 格数 × 目标格像素 = 屏幕尺寸。左上角相对排序锚点的偏移也以屏幕像素计，
        // 因此绘制时只对源图应用 ScaleX/Y，不能再把 OriginOffset 乘一次缩放。
        return new(width * targetTilePixels / frameWidthPx, height * targetTilePixels / frameHeightPx,
            width, height, (def.OffsetTiles[0] - width * def.Pivot[0]) * targetTilePixels,
            (def.OffsetTiles[1] - height * def.Pivot[1]) * targetTilePixels);
    }

    internal static void Validate(SpriteSheetDefinition def)
    {
        if (!double.IsFinite(def.PixelsPerTile) || def.PixelsPerTile <= 0)
            throw new ArgumentException("pixels_per_tile must be finite and positive.");
        CheckPair(def.Scale, "scale", positive: true);
        CheckPair(def.Pivot, "pivot");
        CheckPair(def.OffsetTiles, "offset_tiles");
        if (def.TargetSizeTiles != null) CheckPair(def.TargetSizeTiles, "target_size_tiles", positive: true);
    }

    private static void CheckPair(double[] values, string field, bool positive = false)
    {
        if (values is not { Length: 2 } || values.Any(v => !double.IsFinite(v) || positive && v <= 0))
            throw new ArgumentException($"{field} requires two finite{(positive ? " positive" : "")} numbers.");
    }
}
