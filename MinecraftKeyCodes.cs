using System.Windows.Input;
using System.Text.RegularExpressions;

namespace McProfileStudio;

public static class MinecraftKeyCodes
{
    private static readonly Dictionary<string, string> OldNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["multiply"] = "keypad.multiply", ["divide"] = "keypad.divide", ["add"] = "keypad.add",
        ["subtract"] = "keypad.subtract", ["decimal"] = "keypad.decimal",
        ["pageup"] = "page.up", ["pagedown"] = "page.down", ["capital"] = "caps.lock", ["capslock"] = "caps.lock",
        ["numlock"] = "num.lock", ["scroll"] = "scroll.lock", ["scrolllock"] = "scroll.lock", ["snapshot"] = "print.screen", ["printscreen"] = "print.screen",
        ["lwin"] = "left.win", ["rwin"] = "right.win", ["left.super"] = "left.win", ["right.super"] = "right.win",
        ["apps"] = "menu", ["return"] = "enter", ["back"] = "backspace"
    };
    private static readonly HashSet<string> NamedKeys = new(StringComparer.Ordinal)
    {
        "unknown", "escape", "enter", "tab", "backspace", "insert", "delete", "right", "left", "down", "up",
        "page.up", "page.down", "home", "end", "caps.lock", "scroll.lock", "num.lock", "print.screen", "pause",
        "space", "apostrophe", "comma", "minus", "period", "slash", "semicolon", "equal", "left.bracket", "backslash", "right.bracket", "grave.accent",
        "world.1", "world.2", "left.shift", "left.control", "left.alt", "left.win", "right.shift", "right.control", "right.alt", "right.win", "menu",
        "keypad.decimal", "keypad.divide", "keypad.multiply", "keypad.subtract", "keypad.add", "keypad.enter", "keypad.equal"
    };
    private static readonly Dictionary<Key, string> WpfKeys = new()
    {
        [Key.Oem1] = "semicolon", [Key.Oem2] = "slash", [Key.Oem3] = "grave.accent", [Key.Oem4] = "left.bracket", [Key.Oem5] = "backslash", [Key.Oem6] = "right.bracket", [Key.Oem7] = "apostrophe",
        [Key.OemComma] = "comma", [Key.OemPeriod] = "period", [Key.OemMinus] = "minus", [Key.OemPlus] = "equal", [Key.Oem102] = "world.2",
        [Key.Return] = "enter", [Key.Back] = "backspace", [Key.Space] = "space", [Key.Escape] = "escape", [Key.Tab] = "tab",
        [Key.LeftShift] = "left.shift", [Key.RightShift] = "right.shift", [Key.LeftCtrl] = "left.control", [Key.RightCtrl] = "right.control", [Key.LeftAlt] = "left.alt", [Key.RightAlt] = "right.alt", [Key.LWin] = "left.win", [Key.RWin] = "right.win", [Key.Apps] = "menu",
        [Key.Add] = "keypad.add", [Key.Subtract] = "keypad.subtract", [Key.Multiply] = "keypad.multiply", [Key.Divide] = "keypad.divide", [Key.Decimal] = "keypad.decimal",
        [Key.PageUp] = "page.up", [Key.PageDown] = "page.down", [Key.CapsLock] = "caps.lock", [Key.NumLock] = "num.lock", [Key.Scroll] = "scroll.lock", [Key.PrintScreen] = "print.screen",
        [Key.Home] = "home", [Key.End] = "end", [Key.Insert] = "insert", [Key.Delete] = "delete", [Key.Left] = "left", [Key.Right] = "right", [Key.Up] = "up", [Key.Down] = "down", [Key.Pause] = "pause"
    };

    public static string Normalize(string value)
    {
        var parts = value.Split(':', 2);
        if (!parts[0].StartsWith("key.keyboard.", StringComparison.OrdinalIgnoreCase)) return value;
        var name = parts[0][13..].ToLowerInvariant();
        if (OldNames.TryGetValue(name, out var corrected)) name = corrected;
        return "key.keyboard." + name + (parts.Length == 2 ? ":" + parts[1].ToUpperInvariant() : "");
    }

    public static bool IsValid(string value)
    {
        var parts = value.Split(':');
        if (parts.Length > 2 || (parts.Length == 2 && parts[1] is not ("CONTROL" or "SHIFT" or "ALT"))) return false;
        var main = parts[0];
        if (Regex.IsMatch(main, @"^scancode\.[0-9]+$")) return true;
        if (main.StartsWith("key.mouse.", StringComparison.Ordinal))
        {
            var mouse = main[10..];
            return mouse is "left" or "right" or "middle" || (int.TryParse(mouse, out var button) && button >= 4);
        }
        if (!main.StartsWith("key.keyboard.", StringComparison.Ordinal)) return false;
        var name = main[13..];
        return NamedKeys.Contains(name) || Regex.IsMatch(name, @"^(?:[a-z0-9]|f(?:[1-9]|1[0-9]|2[0-5])|keypad\.[0-9])$");
    }

    public static bool IsModifier(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt;

    internal static string? FromMouseButton(MouseButton button) => button switch
    {
        MouseButton.Left => "key.mouse.left",
        MouseButton.Right => "key.mouse.right",
        MouseButton.Middle => "key.mouse.middle",
        MouseButton.XButton1 => "key.mouse.4",
        MouseButton.XButton2 => "key.mouse.5",
        _ => null
    };

    internal static string? FromWindowsSideButton(nint mouseMessageParameter) =>
        (mouseMessageParameter.ToInt64() >> 16) switch
        {
            1 => FromMouseButton(MouseButton.XButton1),
            2 => FromMouseButton(MouseButton.XButton2),
            _ => null
        };

    // GLFW's Windows backend binds physical scan codes, independent of the OS keyboard layout.
    // Reference: https://github.com/glfw/glfw/blob/3.4/src/win32_init.c (createKeyTables).
    public static string? FromWindowsScanCode(int scan)
    {
        if (scan is >= 0x02 and <= 0x0B) return "key.keyboard." + "1234567890"[scan - 0x02];
        if (scan is >= 0x10 and <= 0x19) return "key.keyboard." + "qwertyuiop"[scan - 0x10];
        if (scan is >= 0x1E and <= 0x26) return "key.keyboard." + "asdfghjkl"[scan - 0x1E];
        if (scan is >= 0x2C and <= 0x32) return "key.keyboard." + "zxcvbnm"[scan - 0x2C];
        if (scan is >= 0x3B and <= 0x44) return "key.keyboard.f" + (scan - 0x3B + 1);
        if (scan is >= 0x64 and <= 0x6E) return "key.keyboard.f" + (scan - 0x64 + 13);
        var name = scan switch
        {
            0x01 => "escape", 0x0C => "minus", 0x0D => "equal", 0x0E => "backspace", 0x0F => "tab",
            0x1A => "left.bracket", 0x1B => "right.bracket", 0x1C => "enter", 0x1D => "left.control",
            0x27 => "semicolon", 0x28 => "apostrophe", 0x29 => "grave.accent", 0x2A => "left.shift", 0x2B => "backslash",
            0x33 => "comma", 0x34 => "period", 0x35 => "slash", 0x36 => "right.shift", 0x37 => "keypad.multiply", 0x38 => "left.alt", 0x39 => "space", 0x3A => "caps.lock",
            0x45 => "pause", 0x46 => "scroll.lock", 0x47 => "keypad.7", 0x48 => "keypad.8", 0x49 => "keypad.9", 0x4A => "keypad.subtract",
            0x4B => "keypad.4", 0x4C => "keypad.5", 0x4D => "keypad.6", 0x4E => "keypad.add", 0x4F => "keypad.1", 0x50 => "keypad.2", 0x51 => "keypad.3", 0x52 => "keypad.0", 0x53 => "keypad.decimal",
            0x56 => "world.2", 0x57 => "f11", 0x58 => "f12", 0x59 => "keypad.equal", 0x76 => "f24",
            0x11C => "keypad.enter", 0x11D => "right.control", 0x135 => "keypad.divide", 0x137 => "print.screen", 0x138 => "right.alt", 0x145 => "num.lock",
            0x147 => "home", 0x148 => "up", 0x149 => "page.up", 0x14B => "left", 0x14D => "right", 0x14F => "end", 0x150 => "down", 0x151 => "page.down", 0x152 => "insert", 0x153 => "delete",
            0x15B => "left.win", 0x15C => "right.win", 0x15D => "menu", _ => null
        };
        return name == null ? null : "key.keyboard." + name;
    }

    public static string? FromWpf(Key key, bool extended = false)
    {
        if (key == Key.Return && extended) return "key.keyboard.keypad.enter";
        // Windows reports keypad navigation as non-extended keys when NumLock is off.
        if (!extended && key is Key.Insert or Key.End or Key.Down or Key.PageDown or Key.Left or Key.Clear or Key.Right or Key.Home or Key.Up or Key.PageUp or Key.Delete)
        {
            var num = key switch { Key.Insert => "0", Key.End => "1", Key.Down => "2", Key.PageDown => "3", Key.Left => "4", Key.Clear => "5", Key.Right => "6", Key.Home => "7", Key.Up => "8", Key.PageUp => "9", _ => "decimal" };
            return "key.keyboard.keypad." + num;
        }
        if (key >= Key.A && key <= Key.Z) return "key.keyboard." + key.ToString().ToLowerInvariant();
        if (key >= Key.D0 && key <= Key.D9) return "key.keyboard." + ((int)key - (int)Key.D0);
        if (key >= Key.NumPad0 && key <= Key.NumPad9) return "key.keyboard.keypad." + ((int)key - (int)Key.NumPad0);
        if (key >= Key.F1 && key <= Key.F24) return "key.keyboard.f" + ((int)key - (int)Key.F1 + 1);
        return WpfKeys.TryGetValue(key, out var name) ? "key.keyboard." + name : null;
    }

    public static string? ToMali(Key key, bool extended = false)
    {
        return ToMaliBinding(FromWpf(key, extended));
    }
    public static string? ToMaliBinding(string? value)
    {
        if (value is "key.mouse.left") return "BUTTON_1";
        if (value is "key.mouse.right") return "BUTTON_2";
        if (value is "key.mouse.middle") return "BUTTON_3";
        if (value is "key.mouse.4") return "BUTTON_4";
        if (value is "key.mouse.5") return "BUTTON_5";
        if (value == null || !value.StartsWith("key.keyboard.", StringComparison.Ordinal)) return null;
        var name = value[13..];
        if (name.StartsWith("keypad.")) return "KP_" + name[7..].ToUpperInvariant();
        return name.Replace('.', '_').ToUpperInvariant().Replace("_WIN", "_SUPER");
    }

    public static string PhysicalKey(string value)
    {
        var main = ForDisplay(value).Split(':', 2)[0];
        if (main.StartsWith("key.mouse.")) return "鼠标 " + main[10..].ToUpperInvariant();
        var key = main.StartsWith("key.keyboard.") ? main[13..] : main;
        if (key.StartsWith("keypad.")) return "NUM" + (key[7..] switch
        { "decimal" => ".", "add" => "+", "subtract" => "-", "multiply" => "*", "divide" => "/", "enter" => "ENTER", "equal" => "=", var name => name.ToUpperInvariant() });
        return key switch
        {
            "grave.accent" => "`", "apostrophe" => "'", "semicolon" => ";", "left.bracket" => "[", "right.bracket" => "]", "backslash" => "\\",
            "comma" => ",", "period" => ".", "slash" => "/", "minus" => "-", "equal" => "=", "left.shift" => "LSHIFT", "right.shift" => "RSHIFT",
            "left.control" => "LCTRL", "right.control" => "RCTRL", "left.alt" => "LALT", "right.alt" => "RALT", "left.win" => "LWIN", "right.win" => "RWIN",
            "escape" => "ESC", "delete" => "DEL", "insert" => "INS", "caps.lock" => "CAPS", "num.lock" => "NUMLOCK",
            "page.up" => "PGUP", "page.down" => "PGDN", "print.screen" => "PRTSC", "scroll.lock" => "SCRLK", var name => name.ToUpperInvariant()
        };
    }

    internal static string ForDisplay(string value) =>
        int.TryParse(value, out var legacy) && MinecraftConfig.TryLegacyToModernKey(legacy, out var modern)
            ? modern : Normalize(value);

    public static bool MigrateSettings(AppSettings settings)
    {
        var changed = false;
        void Migrate(Dictionary<string, Dictionary<string, string>> groups)
        {
            foreach (var group in groups.Values)
                foreach (var key in group.Keys.ToList())
                { var value = Normalize(group[key]); if (value != group[key]) { group[key] = value; changed = true; } }
        }
        Migrate(settings.ModKeyProfiles);
        foreach (var profile in settings.KeyProfiles.Values)
        {
            Migrate(profile.ModBindings);
            foreach (var binding in profile.SemanticBindings ?? [])
            { var value = Normalize(binding.Value); if (value != binding.Value) { binding.Value = value; changed = true; } }
        }
        return changed;
    }
}
