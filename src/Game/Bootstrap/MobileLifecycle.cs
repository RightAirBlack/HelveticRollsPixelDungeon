using Godot;

namespace HelveticRollsPixelDungeon.Bootstrap;

/// <summary>跨场景转发 Android 返回键，并在后台冻结游戏和音频，保留原有暂停状态。</summary>
public partial class MobileLifecycle : Node
{
    private bool _suspended;
    private bool _wasPaused;
    private bool _wasMuted;

    private ulong _lastBack;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        SetProcessInput(GamePlatform.IsAndroid);
        // 固定逻辑短边，横竖屏共用一套触控尺寸，并给四倍工具栏保留边距。
        if (GamePlatform.IsAndroid) GetTree().Root.ContentScaleSize = new Vector2I(760, 760);
    }

    /// <summary>部分设备同时上报 Escape 和系统返回通知，同一次操作只交给界面一次。</summary>
    /// <param name="ev">视口分发的输入事件。</param>
    public override void _Input(InputEvent ev)
    {
        if (ev is not InputEventKey { Keycode: Key.Escape, Pressed: true }) return;
        ulong now = Time.GetTicksMsec();
        if (_lastBack != 0 && now - _lastBack < 120) GetViewport().SetInputAsHandled();
        else _lastBack = now;
    }

    public override void _Notification(int what)
    {
        if ((long)what is not (NotificationApplicationPaused or NotificationApplicationResumed or NotificationWMGoBackRequest)
            || !IsInsideTree() || !GamePlatform.IsAndroid) return;
        if (what == NotificationWMGoBackRequest)
        {
            if (_lastBack != 0 && Time.GetTicksMsec() - _lastBack < 120) return;
            foreach (bool down in new[] { true, false })
                GetViewport().PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = down });
        }
        else if (what == NotificationApplicationPaused && !_suspended)
        {
            _suspended = true;
            _wasPaused = GetTree().Paused;
            _wasMuted = AudioServer.IsBusMute(0);
            AudioServer.SetBusMute(0, true);
            GetTree().Paused = true;
        }
        else if (what == NotificationApplicationResumed && _suspended)
        {
            _suspended = false;
            GetTree().Paused = _wasPaused;
            AudioServer.SetBusMute(0, _wasMuted);
        }
    }
}
