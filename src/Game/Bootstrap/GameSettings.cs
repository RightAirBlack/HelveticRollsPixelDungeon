using System.Text.Json;
using Godot;
using HelveticRollsPixelDungeon.Input;

namespace HelveticRollsPixelDungeon.Bootstrap;

/// <summary>
/// 全局设置持久化与运行时应用模型（对齐原版 SPDSettings）：
/// 涵盖显示（全屏/亮度/视野网格/镜头跟随/震动）、界面尺寸与缩放（移动/平板/完整 + 自动/2X..4X）、
/// 音频音量与静音、以及当前语言，序列化至 user://settings.json。
/// </summary>
public sealed class GameSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public bool Fullscreen { get; set; }
    public int Brightness { get; set; } // -1..1
    public int VisualGrid { get; set; } // -1..2
    public int CameraFollow { get; set; } = 3; // 1..4
    public int ScreenShake { get; set; } = 2; // 0..4

    /// <summary>0=移动(Compact), 1=平板(Tablet), 2=完整(Full)</summary>
    public int InterfaceSize { get; set; } = 2;

    /// <summary>0 表示自动；手动从 2 倍起，安卓最高 6 倍，桌面最高 4 倍。</summary>
    public int UiScale { get; set; } = 0;
    public static int MaximumUiScale => GamePlatform.IsAndroid ? 6 : 4;

    public bool FlipTags { get; set; }
    public int MusicVolume { get; set; } = 8; // 0..10
    public int SfxVolume { get; set; } = 8;   // 0..10
    public bool MusicMute { get; set; }
    public bool SfxMute { get; set; }
    public bool UnlockAllJournal { get; set; }
    public string Locale { get; set; } = "zh_CN";
    public KeyBindingsConfig KeyBindings { get; set; } = KeyBindingsConfig.CreateDefault();

    public event Action? Changed;

    private static string SettingsFilePath => ProjectSettings.GlobalizePath("user://settings.json");

    public static GameSettings Load()
    {
        try
        {
            string path = SettingsFilePath;
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path);
                if (JsonSerializer.Deserialize<GameSettings>(json, JsonOptions) is { } loaded)
                {
                    loaded.ClampAll();
                    return loaded;
                }
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[Settings] Failed to load settings, using defaults: {ex.Message}");
        }

        var defaults = new GameSettings();
        if (GamePlatform.IsAndroid) defaults.InterfaceSize = 0;
        defaults.ClampAll();
        return defaults;
    }

    public void ClampAll()
    {
        Brightness = Math.Clamp(Brightness, -1, 1);
        VisualGrid = Math.Clamp(VisualGrid, -1, 2);
        CameraFollow = Math.Clamp(CameraFollow, 1, 4);
        ScreenShake = Math.Clamp(ScreenShake, 0, 4);
        InterfaceSize = Math.Clamp(InterfaceSize, 0, 2);
        UiScale = UiScale <= 0 ? 0 : Math.Clamp(UiScale, 2, MaximumUiScale);
        MusicVolume = Math.Clamp(MusicVolume, 0, 10);
        SfxVolume = Math.Clamp(SfxVolume, 0, 10);
        if (string.IsNullOrWhiteSpace(Locale))
            Locale = "zh_CN";
        KeyBindings ??= KeyBindingsConfig.CreateDefault();
        KeyBindings.EnsureComplete();
    }

    public void Save()
    {
        ClampAll();
        try
        {
            string path = SettingsFilePath;
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[Settings] Failed to save settings: {ex.Message}");
        }
    }

    public void ApplyAndNotify()
    {
        ClampAll();
        ApplyDisplaySettings();
        Save();
        Changed?.Invoke();
    }

    public void ApplyDisplaySettings()
    {
        if (GamePlatform.IsAndroid || GamePlatform.IsHeadless)
            return;

        try
        {
            var current = DisplayServer.WindowGetMode();
            var target = Fullscreen ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed;
            if (current != target)
                DisplayServer.WindowSetMode(target);
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[Settings] Failed to switch window mode: {ex.Message}");
        }
    }
}
