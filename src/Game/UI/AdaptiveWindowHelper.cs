using Godot;
using HelveticRollsPixelDungeon.Bootstrap;
using static Godot.GodotObject;

namespace HelveticRollsPixelDungeon.UI;

public sealed class AdaptiveWindowOptions
{
    public ChromeType Chrome { get; init; } = ChromeType.Window;
    public float BaseLogicalWidth { get; init; } = 136f;
    public float? CompactMinLogicalWidth { get; init; }
    public float MaxViewportWidthRatio { get; init; } = 0.88f;
    public float MaxViewportHeightRatio { get; init; } = 0.80f;
    public bool ManageFontSize { get; init; } = true;

    /// <summary>默认由外层滚动容器托管时跳过正文限高，设为真可强制正文独立滚动。</summary>
    public bool? LimitRichTextHeight { get; init; }

    /// <summary>按当前缩放返回标题、按钮等所需的最小内容宽度，不含边框。</summary>
    public Func<int, float>? MinContentWidthProvider { get; init; }

    /// <summary>返回正文之外的内容高度，包含控件间距，不含边框；省略时由容器的最小高度推算。</summary>
    public Func<float>? ExtraVerticalHeightProvider { get; init; }
    public Action<AdaptiveWindowLayout>? OnApplyLayout { get; init; }
}

/// <summary>本轮窗口布局，尺寸均为像素，最大内容高度已扣除上下边框。</summary>
public readonly record struct AdaptiveWindowLayout(int Scale, int ChromeScale, float PanelWidth,
    float ContentWidth, int FontSize, float MaxContentHeight);

public static class AdaptiveWindowHelper
{
    /// <summary>将布局订阅绑定至遮罩本次在树中的生命周期，也可在入树前绑定。</summary>
    /// <param name="overlay">控制弹窗显隐的遮罩。</param>
    /// <param name="panel">由父容器居中或定位的窗口面板。</param>
    /// <param name="primaryRichText">可选的正文控件。</param>
    /// <param name="options">窗口尺寸约束和宿主回调。</param>
    /// <returns>可主动请求重排或提前解除订阅的句柄。</returns>
    public static AdaptiveWindowHandle Bind(Control overlay, PanelContainer panel,
        PixelRichText? primaryRichText = null, AdaptiveWindowOptions? options = null) =>
        new(overlay, panel, primaryRichText, options ?? new());
}

public sealed class AdaptiveWindowHandle : IDisposable
{
    private const float MinContentWidth = 120f;
    private readonly Control _overlay;
    private readonly PanelContainer _panel;
    private readonly PixelRichText? _rich;
    private readonly AdaptiveWindowOptions _options;
    private readonly GameSettings _settings;
    private Viewport? _viewport;
    private bool _disposed;
    private bool _queued;
    private bool _applying;
    private bool _verifyQueued;
    private float _maxContentHeight;
    private float _chromeHeight;

    internal AdaptiveWindowHandle(Control overlay, PanelContainer panel, PixelRichText? rich, AdaptiveWindowOptions options)
    {
        _overlay = overlay;
        _panel = panel;
        _rich = rich;
        _options = options;
        _settings = GameApp.Instance.Settings;
        _overlay.TreeExiting += Dispose;
        _overlay.TreeEntered += AttachViewport;
        _overlay.VisibilityChanged += RequestRelayout;
        _settings.Changed += RequestRelayout;
        if (_rich != null) _rich.ContentSizeChanged += RequestRelayout;
        if (_overlay.IsInsideTree()) AttachViewport();
    }

    private void AttachViewport()
    {
        _viewport = _overlay.GetViewport();
        _viewport.SizeChanged += RequestRelayout;
        RequestRelayout();
    }

    /// <summary>退出场景时解绑外部事件。已排队的延迟调用通过释放标记失效。</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _settings.Changed -= RequestRelayout;
        if (_viewport != null && IsInstanceValid(_viewport)) _viewport.SizeChanged -= RequestRelayout;
        if (_rich != null) _rich.ContentSizeChanged -= RequestRelayout;
        if (IsInstanceValid(_overlay))
        {
            _overlay.TreeExiting -= Dispose;
            _overlay.TreeEntered -= AttachViewport;
            _overlay.VisibilityChanged -= RequestRelayout;
        }
    }

    private bool CanLayout => !_disposed && IsInstanceValid(_overlay) && _overlay.IsInsideTree()
        && _overlay.Visible && IsInstanceValid(_panel) && (_rich == null || IsInstanceValid(_rich));

    /// <summary>合并同一轮的显隐、视口、设置及内容通知，忽略布局自身修改字号引发的同步通知。</summary>
    public void RequestRelayout()
    {
        if (_queued || _applying || !CanLayout) return;
        _queued = true;
        Callable.From(ApplyQueuedLayout).CallDeferred();
    }

    private void ApplyQueuedLayout()
    {
        if (_queued) RelayoutNow();
    }

    /// <summary>同步确定宽度并初测高度；主动重排会接管尚未执行的排队请求。</summary>
    public void RelayoutNow()
    {
        _queued = false;
        if (_applying || !CanLayout) return;
        _applying = true;
        try
        {
            var layout = ComputeLayout();
            _panel.CustomMinimumSize = new Vector2(layout.PanelWidth, 0);
            _options.OnApplyLayout?.Invoke(layout);
            if (!CanLayout || _rich == null || !ShouldLimitHeight(_rich)) return;

            _maxContentHeight = layout.MaxContentHeight;
            _rich.CustomMinimumSize = new Vector2(layout.ContentWidth, 0);
            _rich.FitContent = true;
            _rich.ScrollActive = false;
            _rich.Size = new Vector2(layout.ContentWidth, _rich.Size.Y);
            ApplyHeight(_rich);
            if (!_verifyQueued)
            {
                _verifyQueued = true;
                Callable.From(DeferredVerifyHeight).CallDeferred();
            }
        }
        finally
        {
            _applying = false;
        }
    }

    /// <summary>先应用边框与字号，再测量未折行的正文。仅有正文且启用紧凑下限时允许低于基准宽度。</summary>
    /// <returns>已按视口安全范围限制的布局。</returns>
    private AdaptiveWindowLayout ComputeLayout()
    {
        var view = _overlay.GetViewportRect().Size;
        if (view.X <= 0 || view.Y <= 0) view = new Vector2(1152, 648);
        int scale = PixelUiFactory.GetEffectiveUiScale(view);
        int chromeScale = Math.Clamp(scale, 2, 3);
        var chrome = _options.Chrome;
        var (left, top, right, bottom) = PixelUiFactory.GetChromeMargins(chrome, chromeScale);
        float chromeWidth = left + right;
        _chromeHeight = top + bottom;
        _panel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(chrome, chromeScale));

        int fontSize = Math.Clamp(scale * 4 + 4, 13, 18);
        if (_rich != null)
        {
            if (_options.ManageFontSize) _rich.BaseFontSize = fontSize;
            else fontSize = _rich.BaseFontSize;
        }

        float measured = MathF.Max(_rich?.MeasureNaturalSingleLineWidth() ?? 0f,
            _options.MinContentWidthProvider?.Invoke(scale) ?? 0f);
        float panelWidth;
        if (_rich != null && _options.CompactMinLogicalWidth is { } compact)
        {
            float safeMax = MathF.Max(220f, view.X * _options.MaxViewportWidthRatio);
            float desired = MathF.Max(MathF.Max(MinContentWidth, compact * scale), measured + 8f) + chromeWidth;
            panelWidth = MathF.Min(desired, safeMax);
        }
        else
        {
            panelWidth = PixelUiFactory.ComputeAdaptiveWindowWidth(view, scale, chrome, chromeScale,
                _options.BaseLogicalWidth, measured, _options.MaxViewportWidthRatio);
        }

        float contentWidth = MathF.Max(MinContentWidth, panelWidth - chromeWidth);
        float maxHeight = MathF.Max(0f, view.Y * _options.MaxViewportHeightRatio - _chromeHeight);
        return new(scale, chromeScale, panelWidth, contentWidth, fontSize, maxHeight);
    }

    /// <summary>优先尊重宿主的滚动设置，默认避免在同一窗口中嵌套两层滚动区域。</summary>
    /// <param name="rich">正文控件。</param>
    /// <returns>是否由本句柄管理正文限高。</returns>
    private bool ShouldLimitHeight(PixelRichText rich)
    {
        if (!rich.SyncScrollState) return false;
        if (_options.LimitRichTextHeight is { } limit) return limit;
        for (Node? parent = rich.GetParent(); parent != null && parent != _overlay; parent = parent.GetParent())
            if (parent is ScrollContainer) return false;
        return true;
    }

    /// <summary>容器完成折行后仅复核一次高度。若已有新请求，则由下一轮处理，避免旧宽度反复触发校正。</summary>
    private void DeferredVerifyHeight()
    {
        _verifyQueued = false;
        if (_queued || !CanLayout || _rich == null || !ShouldLimitHeight(_rich)) return;
        ApplyHeight(_rich);
    }

    /// <summary>面板的组合最小高度已包含边框，自动估算时先剔除边框，避免从可用高度重复扣减。</summary>
    /// <param name="rich">已确定宽度的正文控件，校验时只改变其纵向约束和滚动状态。</param>
    private void ApplyHeight(PixelRichText rich)
    {
        float natural = rich.GetContentHeight();
        float extra = _options.ExtraVerticalHeightProvider?.Invoke()
            ?? (_panel.GetCombinedMinimumSize().Y - rich.GetCombinedMinimumSize().Y - _chromeHeight);
        float limit = MathF.Max(72f, _maxContentHeight - MathF.Max(0f, extra));
        bool scroll = natural > limit;
        float height = scroll ? limit : 0f;
        if (rich.FitContent == scroll) rich.FitContent = !scroll;
        if (rich.ScrollActive != scroll) rich.ScrollActive = scroll;
        if (!Mathf.IsEqualApprox(rich.CustomMinimumSize.Y, height))
            rich.CustomMinimumSize = new Vector2(rich.CustomMinimumSize.X, height);
    }
}
