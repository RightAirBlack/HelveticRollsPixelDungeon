using Godot;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>对照原版 FloatingText.java 的 7×7 飘字图标索引（res://assets/effects/text_icons.png）。</summary>
public enum FloatingTextIcon
{
    None = -1,
    PhysDmg = 0,
    PhysDmgNoBlock = 1,
    MagicDmg = 2,
    PickDmg = 3,

    Explosion = 4,
    Hunger = 5,
    Burning = 6,
    Shocking = 7,
    Frost = 8,
    Water = 9,
    Bleeding = 10,
    Toxic = 11,
    Corrosion = 12,
    Poison = 13,
    Ooze = 14,
    Deferred = 15,
    Corruption = 16,
    Amulet = 17,

    Healing = 18,
    Shielding = 19,
    Experience = 20,
    Strength = 21,

    Gold = 23,
    Energy = 24,
    Bullet = 25,
    Tuft = 26,
    Exclamation = 27,
    Question = 28,
    HammerDmg = 29,
    HammerDmgNoBlock = 30
}

public readonly record struct FloatingTextRequest(
    string StackKey,
    Vector2 WorldPos,
    string Text,
    Color Color,
    FloatingTextIcon Icon = FloatingTextIcon.None,
    bool IconLeft = true,
    bool ShouldScale = false);

/// <summary>
/// HUD 层 1:1 飘字容器：支持 text_icons.png 7×7 图标与同目标栈式上顶防重叠。
/// </summary>
public partial class FloatingTextLayer : Control
{
    private const int IconSize = 7;
    private const float Lifespan = 1.0f;
    private const float StackGapPx = 3f;
    private const string IconsPath = "res://assets/effects/text_icons.png";

    private sealed class ActiveEntry
    {
        public required Control Container { get; init; }
        public required string StackKey { get; init; }
        public required float RiseSpeed { get; init; }
        public required bool ShouldScale { get; init; }
        public float TimeLeft { get; set; }
    }

    private readonly List<ActiveEntry> _active = [];
    private readonly Dictionary<string, List<ActiveEntry>> _stacks = new(StringComparer.Ordinal);

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    public override void _ExitTree() => Clear();

    public void Clear()
    {
        foreach (var entry in _active)
        {
            if (IsInstanceValid(entry.Container))
                entry.Container.QueueFree();
        }
        _active.Clear();
        _stacks.Clear();
    }

    /// <summary>
    /// 在指定屏幕坐标生成一条 HUD 飘字，结合相机缩放与 UI 缩放预放大 7×7 像素图标以贴合字号。
    /// </summary>
    /// <param name="screenPos">目标锚定的屏幕坐标。</param>
    /// <param name="req">飘字文本、颜色、图标与叠放键。</param>
    /// <param name="uiScale">当前 HUD 整数倍缩放。</param>
    /// <param name="cameraZoom">当前地牢相机缩放倍率（<= 0 时回退至 uiScale）。</param>
    public void Show(Vector2 screenPos, FloatingTextRequest req, int uiScale, float cameraZoom = 0f)
    {
        float worldScale = cameraZoom > 0.1f ? cameraZoom : Math.Clamp(uiScale, 2, 4);
        float effectiveScale = Math.Clamp(MathF.Max(worldScale, uiScale), 2f, 6f);
        bool hasText = !string.IsNullOrEmpty(req.Text);
        bool isAscii = hasText && IsAscii(req.Text);
        int fontSize = isAscii
            ? Math.Clamp((int)MathF.Round(effectiveScale * 5f + 3f), 16, 30)
            : Math.Clamp((int)MathF.Round(effectiveScale * 5f + 4f), 17, 30);
        int iconScale = hasText
            ? Math.Clamp((int)MathF.Ceiling(MathF.Max(effectiveScale, (fontSize + 4f) / IconSize)), 3, 6)
            : Math.Clamp((int)MathF.Round(effectiveScale) + 1, 4, 6);

        var container = new HBoxContainer
        {
            MouseFilter = MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.Center
        };
        container.AddThemeConstantOverride("separation", Math.Max(3, iconScale));

        TextureRect? iconRect = null;
        if (GetScaledIconTexture(req.Icon, iconScale) is { } iconTex)
        {
            float iconPx = IconSize * iconScale;
            iconRect = new TextureRect
            {
                Texture = iconTex,
                ExpandMode = TextureRect.ExpandModeEnum.KeepSize,
                StretchMode = TextureRect.StretchModeEnum.KeepCentered,
                TextureFilter = TextureFilterEnum.Nearest,
                CustomMinimumSize = new Vector2(iconPx, iconPx),
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                MouseFilter = MouseFilterEnum.Ignore,
                // text_icons.png 本身自带像素着色（血红/毒绿/金星等），不再二次染色以免失真。
                Modulate = Colors.White
            };
        }

        Label? label = null;
        if (hasText)
        {
            label = new Label
            {
                Text = req.Text,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                MouseFilter = MouseFilterEnum.Ignore
            };
            if (isAscii)
                label.AddThemeFontOverride("font", ThemeFactory.GetPixelBadgeFont());
            label.AddThemeFontSizeOverride("font_size", fontSize);
            label.AddThemeColorOverride("font_color", req.Color);
            label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.95f));
            label.AddThemeConstantOverride("outline_size", 3);
        }

        if (req.IconLeft)
        {
            if (iconRect != null) container.AddChild(iconRect);
            if (label != null) container.AddChild(label);
        }
        else
        {
            if (label != null) container.AddChild(label);
            if (iconRect != null) container.AddChild(iconRect);
        }

        if (container.GetChildCount() == 0)
        {
            container.QueueFree();
            return;
        }

        AddChild(container);
        Vector2 size = container.GetCombinedMinimumSize();
        container.Size = size;
        container.PivotOffset = size * 0.5f;
        container.Position = new Vector2(
            MathF.Round(screenPos.X - size.X * 0.5f),
            MathF.Round(screenPos.Y - size.Y));
        if (req.ShouldScale)
            container.Scale = new Vector2(1.45f, 1.45f);

        var entry = new ActiveEntry
        {
            Container = container,
            StackKey = req.StackKey,
            RiseSpeed = 16f * effectiveScale,
            ShouldScale = req.ShouldScale,
            TimeLeft = Lifespan
        };
        _active.Add(entry);

        if (!string.IsNullOrEmpty(req.StackKey))
            PushStack(entry);
    }

    public override void _Process(double delta)
    {
        if (_active.Count == 0) return;
        float dt = (float)delta;

        for (int i = _active.Count - 1; i >= 0; i--)
        {
            var entry = _active[i];
            if (!IsInstanceValid(entry.Container))
            {
                RemoveEntryAt(i, entry);
                continue;
            }

            entry.TimeLeft -= dt;
            if (entry.TimeLeft <= 0f)
            {
                entry.Container.QueueFree();
                RemoveEntryAt(i, entry);
                continue;
            }

            float p = entry.TimeLeft / Lifespan;
            var pos = entry.Container.Position;
            pos.Y -= entry.RiseSpeed * dt;
            entry.Container.Position = pos;

            var mod = entry.Container.Modulate;
            mod.A = p > 0.5f ? 1f : p * 2f;
            entry.Container.Modulate = mod;

            if (entry.ShouldScale)
            {
                float elapsed = Lifespan - entry.TimeLeft;
                float t = Math.Clamp(elapsed / 0.16f, 0f, 1f);
                float s = Mathf.Lerp(1.45f, 1.0f, t);
                entry.Container.Scale = new Vector2(s, s);
            }
        }
    }

    private void PushStack(ActiveEntry entry)
    {
        if (!_stacks.TryGetValue(entry.StackKey, out var stack))
        {
            stack = [];
            _stacks[entry.StackKey] = stack;
        }

        // 同目标连续飘字时沿垂直方向推开旧文本并缩短被挤开条目的剩余时间，复刻原版防堆叠遮挡。
        if (stack.Count > 0)
        {
            var below = entry.Container;
            int aboveIndex = stack.Count - 1;
            int numBelow = 0;
            while (aboveIndex >= 0)
            {
                numBelow++;
                var aboveEntry = stack[aboveIndex];
                var above = aboveEntry.Container;
                if (!IsInstanceValid(above))
                {
                    stack.RemoveAt(aboveIndex);
                    aboveIndex--;
                    continue;
                }

                float aboveHeight = MathF.Max(above.Size.Y, above.GetCombinedMinimumSize().Y);
                float aboveBottom = above.Position.Y + aboveHeight;
                if (aboveBottom + StackGapPx > below.Position.Y)
                {
                    above.Position = new Vector2(above.Position.X, below.Position.Y - aboveHeight - StackGapPx);
                    aboveEntry.TimeLeft = MathF.Max(0f, MathF.Min(aboveEntry.TimeLeft, Lifespan - numBelow * 0.2f));
                    below = above;
                    aboveIndex--;
                }
                else
                {
                    break;
                }
            }
        }

        stack.Add(entry);
    }

    private void RemoveEntryAt(int activeIndex, ActiveEntry entry)
    {
        _active.RemoveAt(activeIndex);
        if (!string.IsNullOrEmpty(entry.StackKey) && _stacks.TryGetValue(entry.StackKey, out var stack))
        {
            stack.Remove(entry);
            if (stack.Count == 0)
                _stacks.Remove(entry.StackKey);
        }
    }

    private static Texture2D? GetScaledIconTexture(FloatingTextIcon icon, int scale)
    {
        if (icon == FloatingTextIcon.None) return null;
        var src = PixelUiFactory.GetSourceImage(IconsPath);
        if (src == null) return null;

        int index = (int)icon;
        int cols = Math.Max(1, src.GetWidth() / IconSize);
        int x = (index % cols) * IconSize;
        int y = (index / cols) * IconSize;
        if (x + IconSize > src.GetWidth() || y + IconSize > src.GetHeight())
            return null;

        return PixelUiFactory.GetScaledTexture(IconsPath, new Rect2I(x, y, IconSize, IconSize), scale);
    }

    private static bool IsAscii(string text)
    {
        foreach (char c in text)
        {
            if (c > 0x7F) return false;
        }
        return true;
    }
}
