using Godot;

namespace HelveticRollsPixelDungeon.Bootstrap;

/// <summary>启动界面不依赖 GameApp，数据装载失败时仍能显示异常并重试。</summary>
public partial class Startup : CenterContainer
{
    private readonly Label _status = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Button _retry = new() { Text = "↻", Visible = false };

    public override void _Ready()
    {
        var box = new VBoxContainer();
        AddChild(box);
        box.AddChild(_status);
        box.AddChild(_retry);
        _status.AddThemeFontSizeOverride("font_size", 24);
        _retry.AddThemeFontSizeOverride("font_size", 44);
        _retry.CustomMinimumSize = new Vector2(160, 80);
        _retry.Pressed += Begin;
        Begin();
    }

    /// <summary>首帧绘制完成后再在主线程访问 Godot 资源。</summary>
    private async void Begin()
    {
        _retry.Hide();
        _status.Text = "◆  ·  ·  ·";
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (!IsInsideTree()) return;
        try
        {
            _ = GameApp.Instance;
            var result = GetTree().ChangeSceneToFile("res://scenes/MainMenu.tscn");
            if (result != Error.Ok) throw new InvalidOperationException($"Cannot open main menu: {result}");
        }
        catch (Exception ex)
        {
            GD.PushError($"[Startup] Initialization failed: {ex}");
            _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _status.CustomMinimumSize = new Vector2(GetViewportRect().Size.X * 0.8f, 0);
            _status.Text = ex.Message;
            _retry.Show();
        }
    }
}
