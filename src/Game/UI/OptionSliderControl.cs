using Godot;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 严格复刻原版 OptionSlider.java 的像素滑块控件：
/// - 半透明 RedButton 底框、顶部居中标题（超宽自动降字号）、轨道左右两端 min/max 文案
/// - 深灰水平滑轨与竖向整数刻度线，以及 RedButton 像素滑块把手
/// - 按下/拖动平滑跟随且跨刻度实时触发变更，松手自动吸附最近整数刻度
/// </summary>
public partial class OptionSliderControl : Control
{
    private static readonly Color TrackColor = new(0x22 / 255f, 0x22 / 255f, 0x22 / 255f, 1f);

    private readonly int _min;
    private readonly int _max;
    private readonly int _scale;
    private readonly Action<int> _onChanged;

    private readonly NinePatchRect _bg;
    private readonly Label _titleLbl;
    private readonly Label _minLbl;
    private readonly Label _maxLbl;
    private readonly ColorRect _trackLine;
    private readonly ColorRect[] _ticks;
    private readonly NinePatchRect _knob;

    private int _value;
    private bool _pressed;
    private float _trackLeft;
    private float _trackWidth;
    private float _tickDist;
    private float _knobW;
    private float _knobH;

    public int Value => _value;

    public OptionSliderControl(
        string title,
        string minLabel,
        string maxLabel,
        int min,
        int max,
        int initial,
        int scale,
        Action<int> onChanged)
    {
        _min = min;
        _max = Math.Max(min, max);
        _value = Math.Clamp(initial, _min, _max);
        _scale = Math.Clamp(scale, 2, 4);
        _onChanged = onChanged;

        MouseFilter = MouseFilterEnum.Stop;
        FocusMode = FocusModeEnum.None;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        CustomMinimumSize = new Vector2(0f, MathF.Max(GamePlatform.IsAndroid ? 66f : 54f, 22f * _scale));

        var redStyle = PixelUiFactory.GetChromeStyle(ChromeType.RedButton, _scale, Colors.White, 0, 0);

        // 原版 BG = Chrome.get(RED_BUTTON), alpha = 0.5f
        _bg = CreateNinePatch(redStyle, 2 * _scale);
        _bg.Modulate = new Color(1f, 1f, 1f, 0.5f);
        AddChild(_bg);

        _titleLbl = new Label
        {
            Text = title,
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _titleLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(_scale * 4 + 4, 13, 19));
        _titleLbl.AddThemeColorOverride("font_color", new Color(0.96f, 0.94f, 0.88f));
        _titleLbl.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.9f));
        _titleLbl.AddThemeConstantOverride("outline_size", 2);
        AddChild(_titleLbl);

        int subFontSize = Math.Clamp(_scale * 3 + 3, 10, 14);
        _minLbl = new Label
        {
            Text = minLabel,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _minLbl.AddThemeFontSizeOverride("font_size", subFontSize);
        _minLbl.AddThemeColorOverride("font_color", new Color(0.9f, 0.9f, 0.92f));
        _minLbl.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.9f));
        _minLbl.AddThemeConstantOverride("outline_size", 2);
        AddChild(_minLbl);

        _maxLbl = new Label
        {
            Text = maxLabel,
            HorizontalAlignment = HorizontalAlignment.Right,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _maxLbl.AddThemeFontSizeOverride("font_size", subFontSize);
        _maxLbl.AddThemeColorOverride("font_color", new Color(0.9f, 0.9f, 0.92f));
        _maxLbl.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.9f));
        _maxLbl.AddThemeConstantOverride("outline_size", 2);
        AddChild(_maxLbl);

        _trackLine = new ColorRect
        {
            Color = TrackColor,
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_trackLine);

        int tickCount = (_max - _min) + 1;
        _ticks = new ColorRect[tickCount];
        for (int i = 0; i < tickCount; i++)
        {
            var tick = new ColorRect
            {
                Color = TrackColor,
                MouseFilter = MouseFilterEnum.Ignore
            };
            _ticks[i] = tick;
            AddChild(tick);
        }

        // 原版 sliderNode = Chrome.get(RED_BUTTON), 4x7 逻辑像素按 UI 倍率放大并保障可拖拽最小尺寸
        _knobW = MathF.Max(10f, 4f * _scale);
        _knobH = MathF.Max(18f, 7f * _scale);
        _knob = CreateNinePatch(redStyle, 2 * _scale);
        _knob.Size = new Vector2(_knobW, _knobH);
        AddChild(_knob);
    }

    public override void _Ready()
    {
        LayoutElements();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized)
            LayoutElements();
        else if (what == NotificationMouseExit && !_pressed)
            _knob.Modulate = Colors.White;
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (_max <= _min) return;

        if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
        {
            if (mb.Pressed)
            {
                _pressed = true;
                _knob.Modulate = new Color(1.5f, 1.5f, 1.5f, 1f);
                UpdateKnobAndValue(mb.Position.X, snapToTick: false);
            }
            else if (_pressed)
            {
                _pressed = false;
                _knob.Modulate = Colors.White;
                UpdateKnobAndValue(mb.Position.X, snapToTick: true);
            }
            AcceptEvent();
        }
        else if (@event is InputEventMouseMotion mm && _pressed)
        {
            UpdateKnobAndValue(mm.Position.X, snapToTick: false);
            AcceptEvent();
        }
    }

    private void UpdateKnobAndValue(float pointerX, bool snapToTick)
    {
        if (_trackWidth <= 0f || _tickDist <= 0f) return;

        float knobLeft = Mathf.Clamp(
            pointerX - _knobW * 0.5f,
            _trackLeft - _knobW * 0.5f,
            _trackLeft + _trackWidth - _knobW * 0.5f);

        float normalized = ((knobLeft + _knobW * 0.5f) - _trackLeft) / _tickDist;
        int nextVal = Math.Clamp(_min + (int)MathF.Round(normalized), _min, _max);

        if (snapToTick)
        {
            _knob.Position = new Vector2(SnapKnobX(nextVal), _knob.Position.Y);
        }
        else
        {
            _knob.Position = new Vector2(MathF.Round(knobLeft), _knob.Position.Y);
        }

        if (nextVal != _value)
        {
            _value = nextVal;
            _onChanged(_value);
        }
    }

    private void LayoutElements()
    {
        float w = Size.X > 1f ? Size.X : 200f;
        float h = Size.Y > 1f ? Size.Y : CustomMinimumSize.Y;

        _bg.Position = Vector2.Zero;
        _bg.Size = new Vector2(w, h);

        // 对照 OptionSlider.java：标题宽度若超过 70% 控件宽则自动缩小字号
        int baseTitleSize = Math.Clamp(_scale * 4 + 4, 13, 19);
        _titleLbl.AddThemeFontSizeOverride("font_size", baseTitleSize);
        Vector2 titleSize = _titleLbl.GetMinimumSize();
        if (titleSize.X > w * 0.72f)
        {
            _titleLbl.AddThemeFontSizeOverride("font_size", Math.Max(10, baseTitleSize - 3));
            titleSize = _titleLbl.GetMinimumSize();
        }

        _titleLbl.Position = new Vector2(MathF.Floor((w - titleSize.X) * 0.5f), 2f * _scale);
        _titleLbl.Size = new Vector2(titleSize.X, titleSize.Y);

        float marginX = MathF.Max(8f, 3f * _scale + _knobW * 0.5f);
        float trackY = h - MathF.Max(14f, 6.5f * _scale);
        float lineThickness = MathF.Max(2f, _scale);
        _trackLeft = marginX;
        _trackWidth = MathF.Max(20f, w - marginX * 2f);

        _trackLine.Position = new Vector2(_trackLeft, trackY);
        _trackLine.Size = new Vector2(_trackWidth, lineThickness);

        int span = Math.Max(1, _max - _min);
        _tickDist = _trackWidth / span;
        float tickW = MathF.Max(2f, _scale);
        float tickH = MathF.Max(12f, 6f * _scale);

        for (int i = 0; i < _ticks.Length; i++)
        {
            float tx = MathF.Round(_trackLeft + _tickDist * i - tickW * 0.5f);
            _ticks[i].Position = new Vector2(tx, MathF.Round(trackY - (tickH - lineThickness) * 0.5f));
            _ticks[i].Size = new Vector2(tickW, tickH);
        }

        Vector2 minSize = _minLbl.GetMinimumSize();
        Vector2 maxSize = _maxLbl.GetMinimumSize();
        float labelY = MathF.Max(_titleLbl.Position.Y + titleSize.Y + 1f,
            trackY - MathF.Max(minSize.Y, maxSize.Y) - _knobH * 0.5f - 2f);
        _minLbl.Position = new Vector2(MathF.Max(5f, 2f * _scale), labelY);
        _minLbl.Size = minSize;

        _maxLbl.Position = new Vector2(w - maxSize.X - MathF.Max(5f, 2f * _scale), labelY);
        _maxLbl.Size = maxSize;

        if (!_pressed)
        {
            _knob.Position = new Vector2(SnapKnobX(_value), MathF.Round(trackY - (_knobH - lineThickness) * 0.5f));
        }
    }

    private float SnapKnobX(int val) =>
        MathF.Round(_trackLeft + _tickDist * (val - _min) - _knobW * 0.5f);

    private static NinePatchRect CreateNinePatch(StyleBoxTexture style, int patchMargin) =>
        new()
        {
            Texture = style.Texture,
            PatchMarginLeft = patchMargin,
            PatchMarginTop = patchMargin,
            PatchMarginRight = patchMargin,
            PatchMarginBottom = patchMargin,
            AxisStretchHorizontal = NinePatchRect.AxisStretchMode.Stretch,
            AxisStretchVertical = NinePatchRect.AxisStretchMode.Stretch,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
}
