using Godot;

namespace HelveticRollsPixelDungeon.Input;

/// <summary>
/// 桌面按键配置，支持 WASD/HJKL 预设切换、自定义绑定与冲突检测。
/// </summary>
public sealed class KeyBindingsConfig
{
    public const string SchemeWasdNumpad = "wasd_numpad";
    public const string SchemeViNumpad = "vi_numpad";
    public const string SchemeCustom = "custom";

    public static readonly string[] ActionOrder =
    [
        "move_north",
        "move_south",
        "move_west",
        "move_east",
        "move_northwest",
        "move_northeast",
        "move_southwest",
        "move_southeast",
        "wait",
        "search",
        "auto_explore",
        "pickup",
        "open_inventory",
        "hero_info",
        "journal",
        "focus_hero",
        "quickslot_1",
        "quickslot_2",
        "quickslot_3",
        "quickslot_4",
        "open_menu"
    ];

    public string ActiveScheme { get; set; } = SchemeWasdNumpad;
    public Dictionary<string, List<long>> Bindings { get; set; } = new(StringComparer.Ordinal);

    public KeyBindingsConfig Clone()
    {
        EnsureComplete();
        var copy = new KeyBindingsConfig { ActiveScheme = ActiveScheme };
        foreach (var kv in Bindings)
            copy.Bindings[kv.Key] = [.. kv.Value];
        return copy;
    }

    public static KeyBindingsConfig CreateDefault()
    {
        var cfg = new KeyBindingsConfig();
        cfg.ApplyPreset(SchemeWasdNumpad);
        return cfg;
    }

    public void EnsureComplete()
    {
        var fallback = CreatePresetMap(ActiveScheme == SchemeViNumpad ? SchemeViNumpad : SchemeWasdNumpad);
        Bindings ??= new Dictionary<string, List<long>>(StringComparer.Ordinal);

        // 归一化比较器与键位槽上限，避免反序列化丢失大小写敏感规则。
        var normalized = new Dictionary<string, List<long>>(StringComparer.Ordinal);
        foreach (string action in ActionOrder)
        {
            if (Bindings.TryGetValue(action, out var list) && list != null)
            {
                normalized[action] = list
                    .Where(k => k != 0)
                    .Distinct()
                    .Take(3)
                    .ToList();
            }
            else if (fallback.TryGetValue(action, out var defList))
            {
                normalized[action] = new List<long>(defList);
            }
            else
            {
                normalized[action] = [];
            }
        }

        // open_menu 始终保留兜底键，防止清空 Escape 后无法退出界面。
        if (normalized["open_menu"].Count == 0)
            normalized["open_menu"].Add((long)Key.Escape);

        Bindings = normalized;
        if (ActiveScheme is not (SchemeWasdNumpad or SchemeViNumpad or SchemeCustom))
            ActiveScheme = SchemeWasdNumpad;
    }

    public void ApplyPreset(string schemeId)
    {
        ActiveScheme = schemeId == SchemeViNumpad ? SchemeViNumpad : SchemeWasdNumpad;
        Bindings = CreatePresetMap(ActiveScheme);
    }

    public static Dictionary<string, List<long>> CreatePresetMap(string schemeId) =>
        schemeId == SchemeViNumpad ? CreateViNumpadPreset() : CreateWasdNumpadPreset();

    public static Dictionary<string, List<long>> CreateWasdNumpadPreset() => new(StringComparer.Ordinal)
    {
        ["move_north"] = [(long)Key.W, (long)Key.Up, (long)Key.Kp8],
        ["move_south"] = [(long)Key.S, (long)Key.Down, (long)Key.Kp2],
        ["move_west"] = [(long)Key.A, (long)Key.Left, (long)Key.Kp4],
        ["move_east"] = [(long)Key.D, (long)Key.Right, (long)Key.Kp6],
        ["move_northwest"] = [(long)Key.Kp7],
        ["move_northeast"] = [(long)Key.Kp9],
        ["move_southwest"] = [(long)Key.Kp1],
        ["move_southeast"] = [(long)Key.Kp3],
        ["wait"] = [(long)Key.Space, (long)Key.Period, (long)Key.Kp5],
        ["search"] = [(long)Key.F, (long)Key.V],
        ["auto_explore"] = [(long)Key.O, (long)Key.X],
        ["pickup"] = [(long)Key.E, (long)Key.G, (long)Key.Enter],
        ["open_inventory"] = [(long)Key.I, (long)Key.Tab],
        ["hero_info"] = [(long)Key.C],
        ["journal"] = [(long)Key.J],
        ["focus_hero"] = [(long)Key.Home],
        ["quickslot_1"] = [(long)Key.Key1],
        ["quickslot_2"] = [(long)Key.Key2],
        ["quickslot_3"] = [(long)Key.Key3],
        ["quickslot_4"] = [(long)Key.Key4],
        ["open_menu"] = [(long)Key.Escape]
    };

    /// <summary>
    /// 默认方案 B：传统 Vi (HJKL + YUBN) 八向 + 小键盘 8 向 + 方向键。
    /// 注意：状态与日志改至 C / O，防止与 H / J 移动键冲突！
    /// </summary>
    public static Dictionary<string, List<long>> CreateViNumpadPreset() => new(StringComparer.Ordinal)
    {
        ["move_north"] = [(long)Key.K, (long)Key.Up, (long)Key.Kp8],
        ["move_south"] = [(long)Key.J, (long)Key.Down, (long)Key.Kp2],
        ["move_west"] = [(long)Key.H, (long)Key.Left, (long)Key.Kp4],
        ["move_east"] = [(long)Key.L, (long)Key.Right, (long)Key.Kp6],
        ["move_northwest"] = [(long)Key.Y, (long)Key.Kp7],
        ["move_northeast"] = [(long)Key.U, (long)Key.Kp9],
        ["move_southwest"] = [(long)Key.B, (long)Key.Kp1],
        ["move_southeast"] = [(long)Key.N, (long)Key.Kp3],
        ["wait"] = [(long)Key.Space, (long)Key.Period, (long)Key.Kp5],
        ["search"] = [(long)Key.S, (long)Key.F],
        ["auto_explore"] = [(long)Key.X],
        ["pickup"] = [(long)Key.G, (long)Key.Comma, (long)Key.Enter],
        ["open_inventory"] = [(long)Key.I, (long)Key.Tab],
        ["hero_info"] = [(long)Key.C],
        ["journal"] = [(long)Key.O],
        ["focus_hero"] = [(long)Key.Home],
        ["quickslot_1"] = [(long)Key.Key1],
        ["quickslot_2"] = [(long)Key.Key2],
        ["quickslot_3"] = [(long)Key.Key3],
        ["quickslot_4"] = [(long)Key.Key4],
        ["open_menu"] = [(long)Key.Escape]
    };

    public List<long> GetKeys(string actionId)
    {
        EnsureComplete();
        return Bindings.TryGetValue(actionId, out var list) ? list : [];
    }

    public void SetKeySlot(string actionId, int slotIndex, Key newKey)
    {
        EnsureComplete();
        if (!Bindings.TryGetValue(actionId, out var list))
        {
            list = [];
            Bindings[actionId] = list;
        }

        long raw = (long)newKey;
        if (slotIndex < list.Count)
        {
            if (raw == 0)
                list.RemoveAt(slotIndex);
            else
                list[slotIndex] = raw;
        }
        else if (raw != 0 && list.Count < 3)
        {
            list.Add(raw);
        }

        Bindings[actionId] = list.Where(k => k != 0).Distinct().Take(3).ToList();
        if (actionId == "open_menu" && Bindings[actionId].Count == 0)
            Bindings[actionId].Add((long)Key.Escape);

        ActiveScheme = SchemeCustom;
    }

    /// <summary>检测所有被超过 1 个动作同时占用的按键冲突。</summary>
    public Dictionary<Key, List<string>> DetectConflicts()
    {
        EnsureComplete();
        var byKey = new Dictionary<Key, List<string>>();
        foreach (string action in ActionOrder)
        {
            if (!Bindings.TryGetValue(action, out var list)) continue;
            foreach (long raw in list)
            {
                if (raw == 0) continue;
                var key = (Key)raw;
                if (!byKey.TryGetValue(key, out var actions))
                {
                    actions = [];
                    byKey[key] = actions;
                }
                if (!actions.Contains(action))
                    actions.Add(action);
            }
        }

        return byKey
            .Where(kv => kv.Value.Count > 1)
            .ToDictionary(kv => kv.Key, kv => kv.Value);
    }

    public bool HasActionConflict(string actionId, out List<Key> conflictingKeys)
    {
        conflictingKeys = [];
        var conflicts = DetectConflicts();
        foreach (long raw in GetKeys(actionId))
        {
            var key = (Key)raw;
            if (conflicts.ContainsKey(key))
                conflictingKeys.Add(key);
        }
        return conflictingKeys.Count > 0;
    }

    public bool IsActionPressed(InputEvent @event, string actionId, bool allowEcho = false)
    {
        if (@event is not InputEventKey keyEvent || !keyEvent.Pressed) return false;
        if (!allowEcho && keyEvent.Echo) return false;

        Key evKey = NormalizeEventKey(keyEvent);
        if (evKey == Key.None) return false;

        foreach (long raw in GetKeys(actionId))
        {
            if ((Key)raw == evKey)
                return true;
        }
        return false;
    }

    public bool IsActionHeld(string actionId)
    {
        foreach (long raw in GetKeys(actionId))
        {
            var key = (Key)raw;
            if (key != Key.None && (Godot.Input.IsKeyPressed(key) || Godot.Input.IsPhysicalKeyPressed(key)))
                return true;
        }
        return false;
    }

    public static Key NormalizeEventKey(InputEventKey keyEvent)
    {
        if (keyEvent.Keycode != Key.None) return keyEvent.Keycode;
        return keyEvent.PhysicalKeycode;
    }

    public static string FormatKeyName(Key key) => key switch
    {
        Key.None => "---",
        Key.Kp0 => "Num0",
        Key.Kp1 => "Num1",
        Key.Kp2 => "Num2",
        Key.Kp3 => "Num3",
        Key.Kp4 => "Num4",
        Key.Kp5 => "Num5",
        Key.Kp6 => "Num6",
        Key.Kp7 => "Num7",
        Key.Kp8 => "Num8",
        Key.Kp9 => "Num9",
        Key.Period => ".",
        Key.Comma => ",",
        Key.Space => "Space",
        Key.Enter or Key.KpEnter => "Enter",
        Key.Escape => "Esc",
        Key.Up => "↑",
        Key.Down => "↓",
        Key.Left => "←",
        Key.Right => "→",
        Key.Key0 => "0",
        Key.Key1 => "1",
        Key.Key2 => "2",
        Key.Key3 => "3",
        Key.Key4 => "4",
        Key.Key5 => "5",
        Key.Key6 => "6",
        Key.Key7 => "7",
        Key.Key8 => "8",
        Key.Key9 => "9",
        _ => OS.GetKeycodeString(key) is { Length: > 0 } s ? s : key.ToString()
    };
}
