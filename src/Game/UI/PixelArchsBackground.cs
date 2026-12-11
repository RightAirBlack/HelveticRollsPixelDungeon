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

    private static float _offsBg;
    private static float _offsFg;

    public bool Reversed { get; set; }
    public float DarknessAlpha { get; set; } = 0f;

    private Texture2D? _bgTex;
    private Texture2D? _fgTex;
    private int _texScale = -1;

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Ignore;
        TextureFilter = TextureFilterEnum.Nearest;
        TextureRepeat = TextureRepeatEnum.Enabled;
        EnsureTextures();
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        float dir = Reversed ? -1f : 1f;
        float shift = (float)delta * ScrollSpeed * Math.Max(1, _texScale) * dir;
        _offsBg += shift;
        _offsFg += shift * 2f;
        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), Colors.Black);
        EnsureTextures();

        DrawTiledLayer(_bgTex, _offsBg);
        DrawTiledLayer(_fgTex, _offsFg);

        // 纵向暗化渐变（对应原版 0x00000000 -> 0xEE000000）
        const int bands = 12;
        float h = Size.Y;
        float w = Size.X;
        for (int i = 0; i < bands; i++)
        {
            float t0 = i / (float)bands;
            float t1 = (i + 1) / (float)bands;
            float y0 = t0 * h;
            float bh = (t1 - t0) * h + 1f;
            float a = MathF.Pow((t0 + t1) * 0.5f, 1.35f) * (0xEE / 255f);
            DrawRect(new Rect2(0f, y0, w, bh), new Color(0f, 0f, 0f, a));
        }

        if (DarknessAlpha > 0f)
            DrawRect(new Rect2(Vector2.Zero, Size), new Color(0f, 0f, 0f, DarknessAlpha));
    }

    private void DrawTiledLayer(Texture2D? tex, float offset)
    {
        if (tex == null) return;
        float tw = tex.GetWidth();
        float th = tex.GetHeight();
        if (tw <= 0f || th <= 0f) return;

        float ox = ((tw * 0.25f - (Size.X % tw) * 0.5f) % tw + tw) % tw;
        float oy = (offset % th + th) % th;
        float startX = ox - tw;
        float startY = oy - th;

        for (float y = startY; y < Size.Y; y += th)
        {
            for (float x = startX; x < Size.X; x += tw)
            {
                DrawTexture(tex, new Vector2(x, y));
            }
        }
    }

    private void EnsureTextures()
    {
        Vector2 viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);
        int scale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        if (scale == _texScale && _bgTex != null && _fgTex != null) return;

        _texScale = scale;
        _bgTex = LoadFullScaled(ArcsBgPath, scale);
        _fgTex = LoadFullScaled(ArcsFgPath, scale);
    }

    private static Texture2D? LoadFullScaled(string path, int scale)
    {
        var img = PixelUiFactory.GetSourceImage(path);
        if (img == null || img.IsEmpty()) return null;
        return PixelUiFactory.GetScaledTexture(path, new Rect2I(0, 0, img.GetWidth(), img.GetHeight()), scale);
    }
}
