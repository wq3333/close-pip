using System.Text;
using ClosePip.Interop;

namespace ClosePip.Core;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Control = 1,
    Alt = 2,
    Shift = 4,
    Windows = 8,
}

/// <summary>Result of one "record shortcut" attempt.</summary>
public sealed record CaptureAttempt(Hotkey? Hotkey, string? Error);

/// <summary>A global keyboard shortcut: optional modifiers plus one non-modifier key.</summary>
public readonly record struct Hotkey(int VirtualKey, HotkeyModifiers Modifiers)
{
    private const int VkEscape = 0x1B;

    private sealed record KeyDefinition(string Name, string DisplayName, int VirtualKey);

    private static readonly KeyDefinition[] KeyDefinitions = BuildKeyDefinitions();
    private static readonly Dictionary<string, KeyDefinition> KeysByName =
        KeyDefinitions.ToDictionary(key => key.Name, StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<int, KeyDefinition> KeysByVirtualKey =
        KeyDefinitions.ToDictionary(key => key.VirtualKey);
    private static readonly HashSet<int> ModifierVirtualKeys =
    [
        0x10, // VK_SHIFT
        0x11, // VK_CONTROL
        0x12, // VK_MENU
        0x5B, // VK_LWIN
        0x5C, // VK_RWIN
        0xA0, // VK_LSHIFT
        0xA1, // VK_RSHIFT
        0xA2, // VK_LCONTROL
        0xA3, // VK_RCONTROL
        0xA4, // VK_LMENU
        0xA5, // VK_RMENU
    ];

    public static Hotkey Default { get; } = new(VkEscape, HotkeyModifiers.None);

    public string DisplayText
    {
        get
        {
            var parts = new List<string>(5);
            if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
            if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
            if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
            if (Modifiers.HasFlag(HotkeyModifiers.Windows)) parts.Add("Win");
            parts.Add(KeysByVirtualKey.TryGetValue(VirtualKey, out var key)
                ? key.DisplayName
                : $"VK {VirtualKey:X2}");
            return string.Join("+", parts);
        }
    }

    public string KeyName => KeysByVirtualKey.TryGetValue(VirtualKey, out var key) ? key.Name : string.Empty;

    public IReadOnlyList<string> ModifierNames
    {
        get
        {
            var names = new List<string>(4);
            if (Modifiers.HasFlag(HotkeyModifiers.Control)) names.Add("ctrl");
            if (Modifiers.HasFlag(HotkeyModifiers.Alt)) names.Add("alt");
            if (Modifiers.HasFlag(HotkeyModifiers.Shift)) names.Add("shift");
            if (Modifiers.HasFlag(HotkeyModifiers.Windows)) names.Add("win");
            return names;
        }
    }

    public bool Matches(int virtualKey, HotkeyModifiers currentModifiers) =>
        VirtualKey == virtualKey && Modifiers == currentModifiers;

    public static bool IsModifierKey(int virtualKey) => ModifierVirtualKeys.Contains(virtualKey);

    public static bool TryCreate(
        int virtualKey,
        HotkeyModifiers modifiers,
        out Hotkey hotkey,
        out string? error)
    {
        modifiers &= HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift | HotkeyModifiers.Windows;
        if (IsModifierKey(virtualKey))
        {
            hotkey = default;
            error = "快捷键需要一个非修饰键，请同时按下一个字母、数字或功能键。";
            return false;
        }

        if (!KeysByVirtualKey.ContainsKey(virtualKey))
        {
            hotkey = default;
            error = "这个按键暂不支持，请换一个（支持字母、数字、F1–F24、Esc、方向键等）。";
            return false;
        }

        hotkey = new Hotkey(virtualKey, modifiers);
        error = null;
        return true;
    }

    public static bool TryParse(
        string? keyName,
        IEnumerable<string>? modifierNames,
        out Hotkey hotkey,
        out string? error)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(keyName) || !KeysByName.TryGetValue(keyName.Trim(), out var key))
        {
            error = "快捷键的主键无效。";
            return false;
        }

        var modifiers = HotkeyModifiers.None;
        if (modifierNames is not null)
        {
            foreach (var raw in modifierNames)
            {
                switch (raw?.Trim().ToLowerInvariant())
                {
                    case "ctrl":
                    case "control":
                        modifiers |= HotkeyModifiers.Control;
                        break;
                    case "alt":
                        modifiers |= HotkeyModifiers.Alt;
                        break;
                    case "shift":
                        modifiers |= HotkeyModifiers.Shift;
                        break;
                    case "win":
                    case "windows":
                        modifiers |= HotkeyModifiers.Windows;
                        break;
                    default:
                        error = "快捷键包含不认识的修饰键。";
                        return false;
                }
            }
        }

        hotkey = new Hotkey(key.VirtualKey, modifiers);
        error = null;
        return true;
    }

    public static HotkeyModifiers GetCurrentModifiers()
    {
        var modifiers = HotkeyModifiers.None;
        if (IsDown(NativeMethods.VK_CONTROL)) modifiers |= HotkeyModifiers.Control;
        if (IsDown(NativeMethods.VK_MENU)) modifiers |= HotkeyModifiers.Alt;
        if (IsDown(NativeMethods.VK_SHIFT)) modifiers |= HotkeyModifiers.Shift;
        if (IsDown(NativeMethods.VK_LWIN) || IsDown(NativeMethods.VK_RWIN)) modifiers |= HotkeyModifiers.Windows;
        return modifiers;
    }

    public override string ToString() => DisplayText;

    private static bool IsDown(int virtualKey) => (NativeMethods.GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    private static KeyDefinition[] BuildKeyDefinitions()
    {
        var keys = new List<KeyDefinition>
        {
            new("Escape", "Esc", 0x1B),
            new("Tab", "Tab", 0x09),
            new("Enter", "Enter", 0x0D),
            new("Space", "Space", 0x20),
            new("Backspace", "Backspace", 0x08),
            new("Insert", "Insert", 0x2D),
            new("Delete", "Delete", 0x2E),
            new("Home", "Home", 0x24),
            new("End", "End", 0x23),
            new("PageUp", "PageUp", 0x21),
            new("PageDown", "PageDown", 0x22),
            new("Up", "↑", 0x26),
            new("Down", "↓", 0x28),
            new("Left", "←", 0x25),
            new("Right", "→", 0x27),
            new("PrintScreen", "PrintScreen", 0x2C),
            new("Pause", "Pause", 0x13),
            new("ScrollLock", "ScrollLock", 0x91),
        };

        for (var i = 1; i <= 24; i++)
        {
            keys.Add(new KeyDefinition($"F{i}", $"F{i}", 0x6F + i));
        }

        for (var c = 'A'; c <= 'Z'; c++)
        {
            keys.Add(new KeyDefinition(c.ToString(), c.ToString(), c));
        }

        for (var digit = 0; digit <= 9; digit++)
        {
            keys.Add(new KeyDefinition(digit.ToString(), digit.ToString(), 0x30 + digit));
            keys.Add(new KeyDefinition($"Num{digit}", $"Num {digit}", 0x60 + digit));
        }

        keys.AddRange(
        [
            new("NumMultiply", "Num *", 0x6A),
            new("NumAdd", "Num +", 0x6B),
            new("NumSubtract", "Num -", 0x6D),
            new("NumDecimal", "Num .", 0x6E),
            new("NumDivide", "Num /", 0x6F),
            new("Semicolon", ";", 0xBA),
            new("Equals", "=", 0xBB),
            new("Comma", ",", 0xBC),
            new("Minus", "-", 0xBD),
            new("Period", ".", 0xBE),
            new("Slash", "/", 0xBF),
            new("Backtick", "`", 0xC0),
            new("LeftBracket", "[", 0xDB),
            new("Backslash", "\\", 0xDC),
            new("RightBracket", "]", 0xDD),
            new("Quote", "'", 0xDE),
        ]);
        return keys.ToArray();
    }
}
