using Godot;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 严格复刻原版 SPD StatusPane.java 中的 CircleArc(18, 4.25f) 与 BusyIndicator：
/// - 扇形盘按 (1 - Time % 1) % 1 显示当前回合的小数 tick 进度，整回合时隐藏；
/// - 忙碌时（睡眠 / 自动寻路 / 自动探索）叠加 icons.png 的 8x8 BUSY 图标并以 720°/s 旋转。
/// </summary>
public partial class TurnClockIndicator : Control
{
    private const int ArcSegments = 18;
    private const float ArcRadiusPx = 4.25f;
    private const float BusySpinDegreesPerSec = 720f;
    private static readonly Color ArcColor = new(0.5f, 0.5f, 0.5f, 1f);

    private readonly ArcCanvas _arc;
    private readonly TextureRect _busyIcon;
    private float _sweep;

    public TurnClockIndicator(int uiScale)
    {
        uiScale = Math.Max(1, uiScale);
        MouseFilter = MouseFilterEnum.Ignore;
        Size = new Vector2(8f * uiScale, 8f * uiScale);

        _arc = new ArcCanvas(uiScale)
        {
            Size = Size,
            MouseFilter = MouseFilterEnum.Ignore,
            Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add }
        };
        AddChild(_arc);

        _busyIcon = new TextureRect
        {
            Texture = PixelUiFactory.GetIcon(UiIcon.Busy, uiScale),
            Size = Size,
            PivotOffset = new Vector2(4f * uiScale, 4f * uiScale),
            StretchMode = TextureRect.StretchModeEnum.Keep,
            TextureFilter = TextureFilterEnum.Nearest,
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_busyIcon);
    }

    public void UpdateState(double worldTime, bool isBusy, float delta)
    {
        double frac = worldTime - Math.Floor(worldTime);
        float nextSweep = frac is < 0.001 or > 0.999 ? 0f : (float)(1.0 - frac);
        if (MathF.Abs(nextSweep - _sweep) > 0.0005f)
        {
            _sweep = nextSweep;
            _arc.Sweep = _sweep;
            _arc.QueueRedraw();
        }

        _busyIcon.Visible = isBusy;
        if (isBusy)
            _busyIcon.Rotation = (_busyIcon.Rotation + Mathf.DegToRad(BusySpinDegreesPerSec) * delta) % Mathf.Tau;
        else if (_busyIcon.Rotation != 0f)
            _busyIcon.Rotation = 0f;
    }

    private partial class ArcCanvas(int uiScale) : Control
    {
        private readonly float _radius = ArcRadiusPx * uiScale;
        private readonly Vector2 _center = new(4f * uiScale, 4f * uiScale);
        private readonly Color[] _triColors = [ArcColor, ArcColor, ArcColor];
        public float Sweep { get; set; }

        public override void _Draw()
        {
            if (Sweep <= 0.001f) return;

            double start = 2.0 * (Math.PI - Math.PI * Sweep) - Math.PI / 2.0;
            double step = Math.PI * 2.0 / ArcSegments * Sweep;
            for (int i = 0; i < ArcSegments; i++)
            {
                double a1 = start + i * step;
                double a2 = a1 + step;
                Vector2 p1 = _center + new Vector2((float)Math.Cos(a1) * _radius, (float)Math.Sin(a1) * _radius);
                Vector2 p2 = _center + new Vector2((float)Math.Cos(a2) * _radius, (float)Math.Sin(a2) * _radius);
                DrawPolygon([_center, p1, p2], _triColors);
            }
        }
    }
}
