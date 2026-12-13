using Godot;

namespace HelveticRollsPixelDungeon;

/// <summary>统一读取 Godot 运行平台，避免视图和输入模块各自维护平台名称。</summary>
internal static class GamePlatform
{
    public static bool IsAndroid { get; } = OS.HasFeature("android");
    public static bool IsDesktop { get; } = OS.GetName() is "Windows" or "macOS" or "Linux";
    public static bool IsHeadless => DisplayServer.GetName().Equals("headless", StringComparison.OrdinalIgnoreCase);
}
