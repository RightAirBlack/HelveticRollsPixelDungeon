using Godot;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 严格复刻原版 Archs.java 的双层垂直滚动石拱背景 + 顶部到底部渐暗遮罩。
/// </summary>
public partial class PixelArchsBackground : Control
{
    private const string ArcsBgPath = "res://assets/interfaces/arcs1.png";
    private const string ArcsFgPath = "res://assets/interfaces/arcs2.png";
    private const float ScrollSpeed = 20f;

    // 以原图像素保存相位，切换菜单或改变界面倍率时保持两层连续。
    private static float _scroll;

    public bool Reversed { get; set; }
    public float DarknessAlpha { get; set; }

    private Texture2D? _bgTex;
    private Texture2D? _fgTex;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Ignore;
        TextureFilter = TextureFilterEnum.Nearest;
        TextureRepeat = TextureRepeatEnum.Enabled;
        _bgTex = PixelUiFactory.LoadRawTexture(ArcsBgPath);
        _fgTex = PixelUiFactory.LoadRawTexture(ArcsFgPath);
        if (_bgTex == null || _fgTex == null)
            GD.PushError($"Missing arch background texture: {(_bgTex == null ? ArcsBgPath : ArcsFgPath)}");
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        // 后景高 32，前景高 64 且速度加倍，两层同时回到起点。
        _scroll = Mathf.PosMod(_scroll + (float)delta * ScrollSpeed * (Reversed ? -1f : 1f), 32f);
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (Size.X <= 0 || Size.Y <= 0) return;
        int scale = Math.Max(1, PixelUiFactory.LocalLayout(this).Scale);
        DrawRect(new Rect2(Vector2.Zero, Size), Colors.Black);
        DrawTiledLayer(_bgTex, _scroll, scale);
        DrawTiledLayer(_fgTex, _scroll * 2f, scale);
        DrawSetTransform(Vector2.Zero);

        ReadOnlySpan<byte> stops = [0, 0x22, 0x55, 0x99, 0xEE];
        for (int i = 1; i < stops.Length; i++)
        {
            float top = Size.Y * (i - 1) / (stops.Length - 1);
            float bottom = Size.Y * i / (stops.Length - 1);
            var a = new Color(0, 0, 0, stops[i - 1] / 255f);
            var b = new Color(0, 0, 0, stops[i] / 255f);
            DrawPolygon([new(0, top), new(Size.X, top), new(Size.X, bottom), new(0, bottom)], [a, a, b, b]);
        }
        if (DarknessAlpha > 0f)
            DrawRect(new Rect2(Vector2.Zero, Size), new Color(0f, 0f, 0f, DarknessAlpha));
    }

    /// <summary>直接平铺原图，绘制范围在左侧和上方各多留一格，避免滚动露缝。</summary>
    /// <param name="texture">当前层的原始纹理。</param>
    /// <param name="offset">以原图像素计的纵向偏移。</param>
    /// <param name="scale">当前界面的整数倍率。</param>
    private void DrawTiledLayer(Texture2D? texture, float offset, int scale)
    {
        if (texture == null) return;
        Vector2 tile = texture.GetSize();
        Vector2 view = Size / scale;
        float x = Mathf.PosMod(tile.X * 0.25f - (view.X % tile.X) * 0.5f, tile.X);
        Vector2 origin = (new Vector2(x, offset) - tile) * scale;
        DrawSetTransform(origin.Round(), 0f, Vector2.One * scale);
        DrawTextureRect(texture, new Rect2(Vector2.Zero, view.Ceil() + tile), true);
    }
}
