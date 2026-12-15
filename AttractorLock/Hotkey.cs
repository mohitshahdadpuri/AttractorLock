using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AttractorLock;

/// <summary>The modifier bits RegisterHotKey takes (MOD_ALT, MOD_CONTROL, MOD_SHIFT, MOD_WIN).</summary>
[Flags]
internal enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x1,
    Ctrl = 0x2,
    Shift = 0x4,
    Win = 0x8,
}

/// <summary>
/// The shortcut that covers the screen: modifiers plus a virtual-key code. Pure logic, no Win32,
/// so every rule is unit-tested. Stored in settings.json as text like "Ctrl+Alt+End". The
/// virtual-key code is what's kept, not the character, so non-US keyboard layouts work; keys
/// without a fixed name here (punctuation keys) are written as hex, for example "Ctrl+Alt+0xBA".
/// </summary>
internal readonly record struct Hotkey(HotkeyModifiers Modifiers, uint Key)
{
    /// <summary>What the Pause/Break key reports while Ctrl is held (VK_CANCEL).</summary>
    public const uint VkBreak = 0x03;
    /// <summary>What the Pause/Break key reports on some keyboards, or without Ctrl (VK_PAUSE).</summary>
    public const uint VkPause = 0x13;

    public static Hotkey Default { get; } = new(HotkeyModifiers.Ctrl, VkBreak);

    /// <summary>Registered alongside the default only, because some keyboards send Pause instead of Break.</summary>
    public static Hotkey DefaultFallback { get; } = new(HotkeyModifiers.Ctrl, VkPause);

    public bool IsDefault => this == Default;

    private static readonly (HotkeyModifiers Flag, string Name)[] ModifierOrder =
    {
        (HotkeyModifiers.Ctrl, "Ctrl"),
        (HotkeyModifiers.Alt, "Alt"),
        (HotkeyModifiers.Shift, "Shift"),
        (HotkeyModifiers.Win, "Win"),
    };

    private static readonly Dictionary<uint, string> Names = BuildNames();
    private static readonly Dictionary<string, uint> KeysByName =
        Names.ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.OrdinalIgnoreCase);

    private static Dictionary<uint, string> BuildNames()
    {
        var n = new Dictionary<uint, string>
        {
            [VkBreak] = "Break",
            [0x08] = "Backspace",
            [0x09] = "Tab",
            [0x0D] = "Enter",
            [VkPause] = "Pause",
            [0x14] = "CapsLock",
            [0x1B] = "Esc",
            [0x20] = "Space",
            [0x21] = "PageUp",
            [0x22] = "PageDown",
            [0x23] = "End",
            [0x24] = "Home",
            [0x25] = "Left",
            [0x26] = "Up",
            [0x27] = "Right",
            [0x28] = "Down",
            [0x2C] = "PrintScreen",
            [0x2D] = "Insert",
            [0x2E] = "Delete",
            [0x6A] = "NumMultiply",
            [0x6B] = "NumAdd",
            [0x6D] = "NumSubtract",
            [0x6E] = "NumDecimal",
            [0x6F] = "NumDivide",
            [0x90] = "NumLock",
            [0x91] = "ScrollLock",
        };
        for (uint vk = 0x30; vk <= 0x39; vk++) n[vk] = ((char)vk).ToString();               // 0-9
        for (uint vk = 0x41; vk <= 0x5A; vk++) n[vk] = ((char)vk).ToString();               // A-Z
        for (uint vk = 0x60; vk <= 0x69; vk++) n[vk] = "Num" + (vk - 0x60);                  // NumPad 0-9
        for (uint vk = 0x70; vk <= 0x87; vk++) n[vk] = "F" + (vk - 0x6F);                    // F1-F24
        return n;
    }

    /// <summary>Our fixed name for a key, or null for keys that are only known by code (punctuation).</summary>
    public static string? KnownKeyName(uint vk) => Names.TryGetValue(vk, out var name) ? name : null;

    public override string ToString() => Format(KnownKeyName(Key) ?? Hex(Key));

    /// <summary>
    /// Text for people to read. <paramref name="windowsKeyName"/> names keys we have no fixed name
    /// for (Windows' own name for the key on the current layout, for example ";" or "Ö").
    /// </summary>
    public string ToDisplayString(Func<uint, string?>? windowsKeyName) =>
        Format(KnownKeyName(Key) ?? windowsKeyName?.Invoke(Key) ?? Hex(Key));

    private string Format(string keyName)
    {
        var mods = Modifiers;
        return string.Join("+", ModifierOrder.Where(m => mods.HasFlag(m.Flag)).Select(m => m.Name).Append(keyName));
    }

    private static string Hex(uint vk) => "0x" + vk.ToString("X2", CultureInfo.InvariantCulture);

    /// <summary>Reads "Ctrl+Alt+End" and similar. Case and spaces don't matter. Never throws.</summary>
    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string[] parts = text.Split('+').Select(p => p.Trim()).ToArray();
        if (parts.Any(p => p.Length == 0)) return false;

        var mods = HotkeyModifiers.None;
        foreach (string part in parts[..^1])
        {
            HotkeyModifiers? m = part.ToLowerInvariant() switch
            {
                "ctrl" or "control" => HotkeyModifiers.Ctrl,
                "alt" => HotkeyModifiers.Alt,
                "shift" => HotkeyModifiers.Shift,
                "win" or "windows" => HotkeyModifiers.Win,
                _ => null,
            };
            if (m is null) return false;
            mods |= m.Value;
        }

        string key = parts[^1];
        uint vk;
        if (KeysByName.TryGetValue(key, out uint named)) vk = named;
        else if (key.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                 && uint.TryParse(key.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hex)
                 && hex is > 0 and <= 0xFE)
            vk = hex;
        else return false;

        hotkey = new Hotkey(mods, vk);
        return true;
    }

    // ---------- Validation ----------

    /// <summary>Keys that never type text, so they may be used without Ctrl, Alt or Win.</summary>
    public static bool NeverTypesText(uint vk) =>
        vk is >= 0x7C and <= 0x87     // F13-F24
        || vk == VkPause
        || vk == 0x91;                // Scroll Lock

    /// <summary>Keys that type a character on some layout: letters, digits, punctuation, the number pad's digits and signs, and Space.</summary>
    public static bool TypesCharacter(uint vk) =>
        vk is >= 0x30 and <= 0x39     // 0-9
        or >= 0x41 and <= 0x5A        // A-Z
        or >= 0x60 and <= 0x6F        // number pad
        or >= 0xBA and <= 0xC0        // ; = , - . / `
        or >= 0xDB and <= 0xDF        // [ \ ] ' and OEM_8
        or 0xE2                       // the extra key on ISO keyboards (< > |)
        or 0x20;                      // Space

    private static bool IsModifierOrNotAKey(uint vk) =>
        vk is 0
        or 0x01 or 0x02 or 0x04 or 0x05 or 0x06   // mouse buttons
        or 0x10 or 0x11 or 0x12                   // Shift, Ctrl, Alt
        or 0x5B or 0x5C                           // Windows keys
        or >= 0xA0 and <= 0xA5                    // left/right Shift, Ctrl, Alt
        or 0xE7                                   // VK_PACKET (injected Unicode)
        or > 0xFE;

    private static readonly (HotkeyModifiers Required, uint Key, string Name)[] Reserved =
    {
        (HotkeyModifiers.Win, 0x4C, "Win+L"),
        (HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 0x2E, "Ctrl+Alt+Del"),
        (HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, 0x1B, "Ctrl+Shift+Esc"),
        (HotkeyModifiers.Alt, 0x09, "Alt+Tab"),
        (HotkeyModifiers.Win, 0x09, "Win+Tab"),
    };

    /// <summary>Returns null when the hotkey can be used, otherwise a message saying why not.</summary>
    public static string? Validate(Hotkey h)
    {
        if (IsModifierOrNotAKey(h.Key))
            return "Press a key together with the modifiers, for example Ctrl+Alt+End.";
        if (h.Key is 0x14 or 0x90)
            return "Caps Lock and Num Lock can't be used, because pressing them changes how the keyboard types.";

        foreach (var r in Reserved)
            if (h.Key == r.Key && (h.Modifiers & r.Required) == r.Required)
                return $"Windows keeps {r.Name} for itself, so it can't be used.";

        bool strongModifier = (h.Modifiers & (HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Win)) != 0;
        if (!strongModifier && !NeverTypesText(h.Key))
        {
            return h.Modifiers == HotkeyModifiers.Shift
                ? "Shift with a key would catch capital letters and symbols as you type. Add Ctrl, Alt or Win."
                : "Add Ctrl, Alt or Win, so the hotkey doesn't catch normal typing.";
        }

        // AltGr is Ctrl+Alt to Windows. On many layouts AltGr with a letter, digit or symbol types a
        // character (AltGr+E is € on a German keyboard). A hotkey there would swallow that character
        // everywhere, including in the curtain's password box, so a password using it couldn't be typed.
        bool ctrlAlt = (h.Modifiers & (HotkeyModifiers.Ctrl | HotkeyModifiers.Alt)) == (HotkeyModifiers.Ctrl | HotkeyModifiers.Alt);
        if (ctrlAlt && !h.Modifiers.HasFlag(HotkeyModifiers.Win) && TypesCharacter(h.Key))
            return "Ctrl+Alt with a letter, digit or symbol is what AltGr types on many keyboards, so it could stop " +
                   "a password from being typed. Add Win, or pick a key that doesn't type, like End or F8.";

        return null;
    }
}

/// <summary>Registers and unregisters a global hotkey. Win32 in the app; a fake in tests.</summary>
internal interface IHotkeyRegistrar
{
    bool Register(int id, Hotkey hotkey);
    void Unregister(int id);
}

/// <summary>
/// Keeps the chosen hotkey registered. The Ctrl+Pause fallback is registered only while the
/// default Ctrl+Break is chosen. A change that can't be registered (another app owns the
/// combination) leaves the previous hotkey working.
/// </summary>
internal sealed class HotkeyBinding
{
    public const int MainId = 0xA17;
    public const int FallbackId = 0xA18;

    private readonly IHotkeyRegistrar _registrar;
    private bool _main;
    private bool _fallback;

    public Hotkey Current { get; private set; }
    public bool Suspended { get; private set; }

    /// <summary>True while pressing <see cref="Current"/> covers the screen.</summary>
    public bool Registered => _main || _fallback;

    public HotkeyBinding(IHotkeyRegistrar registrar, Hotkey initial)
    {
        _registrar = registrar;
        Current = initial;
        RegisterCurrent();
    }

    public static bool IsOurs(int id) => id is MainId or FallbackId;

    /// <summary>
    /// Switches to <paramref name="next"/>. Returns false, with the previous hotkey registered again,
    /// when Windows refuses the new one. Validate the hotkey before calling this.
    /// </summary>
    public bool TryChange(Hotkey next)
    {
        Suspended = false;
        if (next == Current && Registered) return true;

        Hotkey previous = Current;
        UnregisterAll();
        Current = next;
        if (RegisterCurrent()) return true;

        Current = previous;
        RegisterCurrent();
        return false;
    }

    /// <summary>Lets the Settings window capture the current combination without triggering it.</summary>
    public void Suspend()
    {
        if (Suspended) return;
        UnregisterAll();
        Suspended = true;
    }

    public void Resume()
    {
        if (!Suspended) return;
        Suspended = false;
        RegisterCurrent();
    }

    public void UnregisterAll()
    {
        if (_main) _registrar.Unregister(MainId);
        if (_fallback) _registrar.Unregister(FallbackId);
        _main = _fallback = false;
    }

    private bool RegisterCurrent()
    {
        _main = _registrar.Register(MainId, Current);
        _fallback = Current.IsDefault && _registrar.Register(FallbackId, Hotkey.DefaultFallback);
        return Registered;
    }
}
