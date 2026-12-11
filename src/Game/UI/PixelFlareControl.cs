using Godot;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 复刻原版 SPD Flare.java：带加法混合（Additive）的旋转多道渐变光芒射线，用于关于界面人物头像与排行榜最新记录高亮。
/// </summary>
public partial class PixelFlareControl : Control
{
    private float _angleDeg = 45f;

    public int Rays { get; set; } = 7;
    public float Radius { get; set; } = 48f;
    public float AngularSpeedDeg { get; set; } = 20f;
    public Color FlareColor { get; set; } = Colors.White;
    public bool LightMode { get; set; } = true;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = false;
        if (LightMode)
            Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree() || Rays <= 0 || Radius <= 0f) return;
        _angleDeg = (_angleDeg + AngularSpeedDeg * (float)delta) % 360f;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (Rays <= 0 || Radius <= 0f) return;

        Vector2 center = Size * 0.5f;
        float baseRad = Mathf.DegToRad(_angleDeg);
        float step = Mathf.Tau / Rays;
        float halfRay = step * 0.5f;
        float midR = Radius * 0.45f;

        Color c0 = new(FlareColor.R, FlareColor.G, FlareColor.B, FlareColor.A * 0.85f);
        Color c1 = new(FlareColor.R, FlareColor.G, FlareColor.B, FlareColor.A * 0.42f);
        Color c2 = new(FlareColor.R, FlareColor.G, FlareColor.B, 0f);

        for (int i = 0; i < Rays; i++)
        {
            float a0 = baseRad + i * step;
            float a1 = a0 + halfRay;

            Vector2 dir0 = new(Mathf.Cos(a0), Mathf.Sin(a0));
            Vector2 dir1 = new(Mathf.Cos(a1), Mathf.Sin(a1));

            Vector2 m0 = center + dir0 * midR;
            Vector2 m1 = center + dir1 * midR;
            Vector2 o0 = center + dir0 * Radius;
            Vector2 o1 = center + dir1 * Radius;

            // 分两段径向衰减绘制，对齐原版 {0xFFFFFFFF, 0xBBFFFFFF, 0x88FFFFFF, 0x00FFFFFF} 渐变。
            DrawPolygon([center, m0, m1], [c0, c1, c1]);
            DrawPolygon([m0, o0, o1, m1], [c1, c2, c2, c1]);
        }
    }
}
