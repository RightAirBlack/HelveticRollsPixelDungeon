using System.Buffers.Binary;
using System.Text.Json;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Mods;

namespace HelveticRolls.Core.Tests;

public class ShippedSpritesIntegrityTests
{
    [Fact]
    public void SewerSheetsMatchCatalogFramesAndPhysicalPngDimensions()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "project.godot"))) root = root.Parent;
        Assert.NotNull(root);
        var pack = Path.Combine(root.FullName, "data", "base");
        var db = new ModLoader(new PhysicalFileProvider()).Load(pack, Path.Combine(pack, "mods")).Database;
        Assert.Empty(db.ValidateReferences());
        using var catalog = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root.FullName, "docs", "asset_catalog.json")));
        var sewers = catalog.RootElement.GetProperty("environment").GetProperty("regions").GetProperty("sewers");
        SpriteSheetDefinition CheckTexture(JsonElement asset)
        {
            string path = asset.GetProperty("path").GetString()!;
            Assert.StartsWith("res://assets/environment/sewers/", path);
            var sheet = Assert.Single(db.Sprites, s => s.TexturePath == path);
            string png = Path.Combine(root.FullName, path["res://".Length..]);
            using var stream = File.OpenRead(png);
            Span<byte> header = stackalloc byte[24];
            stream.ReadExactly(header);
            Assert.True(header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }));
            Assert.Equal(asset.GetProperty("width").GetInt32(), BinaryPrimitives.ReadInt32BigEndian(header[16..]));
            Assert.Equal(asset.GetProperty("height").GetInt32(), BinaryPrimitives.ReadInt32BigEndian(header[20..]));
            return sheet;
        }

        var terrain = CheckTexture(sewers.GetProperty("terrain_tiles"));
        Assert.Equal((16, 16), (terrain.FrameWidth, terrain.FrameHeight));
        var tiles = catalog.RootElement.GetProperty("terrain_tiles_layout").GetProperty("tiles");
        Assert.Equal(138, terrain.Frames.Count);
        foreach (var tile in tiles.EnumerateArray())
            Assert.Equal(tile.GetProperty("index").GetInt32(), terrain.Frames[tile.GetProperty("name").GetString()!]);

        foreach (string id in new[] { "door", "high_grass", "statue", "barricade", "alchemy_pot" })
            Assert.True(db.Facilities.TryGet("base:" + id, out _));
        var boundSheets = db.Facilities.SelectMany(f => f.States.Values.Select(s => s.SpriteId ?? f.SpriteId)
            .Append(f.SpriteId)).ToHashSet();
        var expectedSheets = new HashSet<string>();
        foreach (var asset in sewers.GetProperty("facilities").EnumerateArray())
        {
            var sheet = CheckTexture(asset);
            Assert.Equal((16, 32, 16.0), (sheet.FrameWidth, sheet.FrameHeight, sheet.PixelsPerTile));
            Assert.Equal(new[] { 0.5, 1.0 }, sheet.Pivot);
            Assert.All(sheet.Frames.Values, i => Assert.Equal(0, i));
            expectedSheets.Add(sheet.Id);
        }
        Assert.True(expectedSheets.SetEquals(boundSheets));

        // 反向核对文件内的全部记录，避免新加了错误路径却因目录里没有该条目而漏检。
        using var environment = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(pack, "sprites", "sewers_environment.json")));
        expectedSheets.Add(terrain.Id);
        Assert.True(expectedSheets.SetEquals(environment.RootElement.EnumerateArray()
            .Select(sheet => sheet.GetProperty("id").GetString()!)));
    }

    [Fact]
    public void AllEntitySpritesAndShippedSpriteSheetsHaveValidFilesAndFrameBounds()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "project.godot"))) root = root.Parent;
        Assert.NotNull(root);

        var pack = Path.Combine(root.FullName, "data", "base");
        var db = new ModLoader(new PhysicalFileProvider()).Load(pack, Path.Combine(pack, "mods")).Database;
        Assert.Empty(db.ValidateReferences());

        Span<byte> header = stackalloc byte[24];
        foreach (var sheet in db.Sprites)
        {
            Assert.StartsWith("res://assets/", sheet.TexturePath);
            string png = Path.Combine(root.FullName, sheet.TexturePath["res://".Length..]);
            Assert.True(File.Exists(png), $"贴图不存在：{sheet.TexturePath}");
            using var stream = File.OpenRead(png);
            stream.ReadExactly(header);
            Assert.True(header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }));
            int width = BinaryPrimitives.ReadInt32BigEndian(header[16..]);
            int height = BinaryPrimitives.ReadInt32BigEndian(header[20..]);
            int cols = width / sheet.FrameWidth;
            int rows = height / sheet.FrameHeight;
            int maxFrames = cols * rows;
            Assert.True(cols >= 1 && rows >= 1, $"{sheet.Id}: 帧尺寸大于贴图。");
            foreach (var (frameName, index) in sheet.Frames)
                Assert.True(index >= 0 && index < maxFrames, $"{sheet.Id}.{frameName}={index} 超出 {maxFrames}");
            foreach (var (animName, anim) in sheet.Animations)
                foreach (int index in anim.Frames)
                    Assert.True(index >= 0 && index < maxFrames, $"{sheet.Id}.anim.{animName} 帧 {index} 超出 {maxFrames}");
        }

        foreach (var hero in db.Heroes)
            Assert.False(string.IsNullOrWhiteSpace(hero.SpriteSheetId));
        foreach (var mob in db.Mobs)
            Assert.False(string.IsNullOrWhiteSpace(mob.SpriteSheetId));
        foreach (var item in db.Items)
        {
            Assert.False(string.IsNullOrWhiteSpace(item.SpriteSheetId));
            Assert.False(string.IsNullOrWhiteSpace(item.IconKey));
            var sheet = db.Sprites[item.SpriteSheetId!];
            Assert.True(sheet.Frames.ContainsKey(item.IconKey!), $"{item.Id} 的 icon_key={item.IconKey} 不在 {sheet.Id}");
        }
        var buffSheet = db.Sprites["base:buff_icons"];
        foreach (var buff in db.Buffs)
        {
            Assert.False(string.IsNullOrWhiteSpace(buff.IconKey));
            Assert.True(buffSheet.Frames.ContainsKey(buff.IconKey!), $"{buff.Id} 的 icon_key={buff.IconKey} 不在 base:buff_icons");
        }
        foreach (var region in db.Regions)
        {
            Assert.False(string.IsNullOrWhiteSpace(region.TerrainThemeId));
            Assert.True(db.Sprites.TryGet(region.TerrainThemeId!, out _));
        }
    }
}
