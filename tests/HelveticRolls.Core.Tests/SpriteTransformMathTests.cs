using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.Tests;

public class SpriteTransformMathTests
{
    [Theory]
    [InlineData(16, 16, 16, 1, 1)]
    [InlineData(64, 64, 64, 0.25, 1)]
    [InlineData(16, 32, 16, 1, 2)]
    [InlineData(64, 128, 64, 0.25, 2)]
    public void DensityPreservesLogicalSizeAndBottomCenter(int w, int h, double density, double scale, int height)
    {
        var sheet = new SpriteSheetDefinition { Id = "test:sheet", PixelsPerTile = density };
        Assert.Equal(new ResolvedSpriteTransform(scale, scale, 1, height, -8, -height * 16),
            SpriteTransformMath.Compute(sheet, w, h));
    }

    [Fact]
    public void ScalePivotAndOffsetsUseTheTargetPixelGrid()
    {
        var sheet = new SpriteSheetDefinition { Id = "test:sheet", Scale = [1.5, 0.75], Pivot = [0.25, 1],
            OffsetTiles = [0.125, -0.5] };
        Assert.Equal(new ResolvedSpriteTransform(3, 1.5, 1.5, 1.5, -8, -64),
            SpriteTransformMath.Compute(sheet, 16, 32, 32));
    }

    [Fact]
    public void ExplicitSizeOverridesBothDensityAndScaleForANonProportionalFrame()
    {
        var sheet = TestPacks.Load(("base/sprites/test.json", """
            {"id":"base:boss","pixels_per_tile":64,"scale":[5,6],"pivot":[1,0.25],
             "offset_tiles":[0.5,-1],"target_size_tiles":[3.5,0.75]}
            """)).Database.Sprites["base:boss"];
        var actual = SpriteTransformMath.Compute(sheet, 64, 128, 24);
        Assert.Equal(new ResolvedSpriteTransform(84.0 / 64, 18.0 / 128, 3.5, 0.75, -72, -28.5), actual);
    }

    [Theory]
    [InlineData("\"scale\":[1]")]
    [InlineData("\"pivot\":[]")]
    [InlineData("\"offset_tiles\":[0,0,0]")]
    [InlineData("\"target_size_tiles\":[0,2]")]
    [InlineData("\"pixels_per_tile\":0")]
    public void InvalidModTransformsIdentifyTheSourceFile(string field)
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            TestPacks.Load(("base/sprites/broken.json", "{\"id\":\"base:sheet\"," + field + "}")));
        Assert.Contains("broken.json", error.Message);
    }
}
