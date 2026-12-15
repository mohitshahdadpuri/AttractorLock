using Xunit;

namespace AttractorLock.Tests;

public class HotkeyTests
{
    private static Hotkey P(string text)
    {
        Assert.True(Hotkey.TryParse(text, out var h), $"should parse: {text}");
        return h;
    }

    [Fact]
    public void Default_IsCtrlBreak()
    {
        Assert.Equal("Ctrl+Break", Hotkey.Default.ToString());
        Assert.Equal(new Hotkey(HotkeyModifiers.Ctrl, 0x03), Hotkey.Default);
        Assert.True(Hotkey.Default.IsDefault);
        Assert.Null(Hotkey.Validate(Hotkey.Default));
        Assert.Null(Hotkey.Validate(Hotkey.DefaultFallback));
    }

    [Theory]
    [InlineData("Ctrl+Alt+End")]
    [InlineData("Ctrl+Break")]
    [InlineData("Shift+Win+K")]
    [InlineData("Alt+F8")]
    [InlineData("F13")]
    [InlineData("Ctrl+Alt+Shift+F11")]
    [InlineData("Ctrl+Win+0xBA")]
    [InlineData("Ctrl+Num5")]
    [InlineData("Ctrl+Alt+Win+7")]
    [InlineData("Pause")]
    public void Format_RoundTrips(string text) => Assert.Equal(text, P(text).ToString());

    [Fact]
    public void Parse_IgnoresCaseSpacesAndModifierOrder()
    {
        Assert.Equal(P("Ctrl+Alt+End"), P(" alt + CONTROL+end "));
        Assert.Equal("Ctrl+Alt+Shift+Win+Home", P("win+shift+alt+ctrl+home").ToString());
        Assert.Equal(P("Ctrl+Win+0xBA"), P("ctrl+windows+0xba"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Ctrl+")]
    [InlineData("+End")]
    [InlineData("Ctrl++End")]
    [InlineData("Hyper+End")]
    [InlineData("Ctrl+NoSuchKey")]
    [InlineData("Ctrl+0x")]
    [InlineData("Ctrl+0xZZ")]
    [InlineData("Ctrl+0x100")]
    [InlineData("Ctrl+0x00")]
    public void Parse_RejectsGarbage(string? text) => Assert.False(Hotkey.TryParse(text, out _));

    [Theory]
    [InlineData("Ctrl+Alt+End")]
    [InlineData("Ctrl+Shift+F5")]
    [InlineData("Alt+Home")]
    [InlineData("Win+Shift+K")]
    [InlineData("Ctrl+K")]
    [InlineData("Ctrl+Alt+Win+K")]   // Win frees Ctrl+Alt from the AltGr rule
    [InlineData("F13")]
    [InlineData("F24")]
    [InlineData("Pause")]
    [InlineData("ScrollLock")]
    [InlineData("Shift+F13")]
    [InlineData("Ctrl+Alt+F11")]
    [InlineData("Ctrl+Alt+Insert")]
    public void Validate_Accepts(string text) => Assert.Null(Hotkey.Validate(P(text)));

    [Theory]
    [InlineData("K", "Add Ctrl, Alt or Win")]
    [InlineData("End", "Add Ctrl, Alt or Win")]
    [InlineData("F5", "Add Ctrl, Alt or Win")]     // F1-F12 do things in apps
    [InlineData("Shift+K", "capital letters")]
    [InlineData("Shift+End", "capital letters")]
    [InlineData("Win+L", "Win+L")]
    [InlineData("Win+Shift+L", "Win+L")]
    [InlineData("Ctrl+Alt+Delete", "Ctrl+Alt+Del")]
    [InlineData("Ctrl+Shift+Esc", "Ctrl+Shift+Esc")]
    [InlineData("Alt+Tab", "Alt+Tab")]
    [InlineData("Alt+Shift+Tab", "Alt+Tab")]
    [InlineData("Win+Tab", "Win+Tab")]
    [InlineData("Ctrl+CapsLock", "Caps Lock")]
    [InlineData("Ctrl+NumLock", "Caps Lock and Num Lock")]
    [InlineData("Ctrl+Alt+E", "AltGr")]             // € on German keyboards
    [InlineData("Ctrl+Alt+7", "AltGr")]             // { on German keyboards
    [InlineData("Ctrl+Alt+0xDB", "AltGr")]          // [ \ ] keys
    [InlineData("Ctrl+Alt+Shift+Q", "AltGr")]
    [InlineData("Ctrl+Alt+Space", "AltGr")]
    public void Validate_Refuses(string text, string reasonFragment)
    {
        string? error = Hotkey.Validate(P(text));
        Assert.NotNull(error);
        Assert.Contains(reasonFragment, error);
    }

    [Theory]
    [InlineData(0x11u)]   // Ctrl
    [InlineData(0x10u)]   // Shift
    [InlineData(0x12u)]   // Alt
    [InlineData(0x5Bu)]   // Win
    [InlineData(0xA2u)]   // left Ctrl
    [InlineData(0x01u)]   // mouse button
    [InlineData(0xE7u)]   // injected Unicode
    [InlineData(0u)]
    public void Validate_RefusesModifierOnlyAndNonKeys(uint vk) =>
        Assert.Contains("Press a key", Hotkey.Validate(new Hotkey(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, vk)));

    [Fact]
    public void Display_UsesWindowsNamesOnlyForKeysWithoutAFixedName()
    {
        Assert.Equal("Ctrl+Win+Ö", P("Ctrl+Win+0xC0").ToDisplayString(vk => vk == 0xC0 ? "Ö" : null));
        Assert.Equal("Ctrl+Alt+End", P("Ctrl+Alt+End").ToDisplayString(_ => "should not be asked"));
        Assert.Equal("Ctrl+Win+0xC0", P("Ctrl+Win+0xC0").ToDisplayString(_ => null));
    }
}

/// <summary>Records RegisterHotKey calls; combinations in <see cref="Taken"/> belong to "another app".</summary>
internal sealed class FakeRegistrar : IHotkeyRegistrar
{
    public HashSet<Hotkey> Taken { get; } = new();
    public Dictionary<int, Hotkey> Live { get; } = new();

    public bool Register(int id, Hotkey hotkey)
    {
        if (Taken.Contains(hotkey) || Live.ContainsValue(hotkey) || Live.ContainsKey(id)) return false;
        Live[id] = hotkey;
        return true;
    }

    public void Unregister(int id) => Live.Remove(id);
}

public class HotkeyBindingTests
{
    private static readonly Hotkey Custom = new(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 0x23);   // Ctrl+Alt+End
    private static readonly Hotkey Other = new(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 0x24);    // Ctrl+Alt+Home

    [Fact]
    public void Default_RegistersCtrlBreakAndThePauseFallback()
    {
        var reg = new FakeRegistrar();
        var b = new HotkeyBinding(reg, Hotkey.Default);
        Assert.True(b.Registered);
        Assert.Equal(Hotkey.Default, reg.Live[HotkeyBinding.MainId]);
        Assert.Equal(Hotkey.DefaultFallback, reg.Live[HotkeyBinding.FallbackId]);
    }

    [Fact]
    public void Custom_RegistersOnlyItself()
    {
        var reg = new FakeRegistrar();
        var b = new HotkeyBinding(reg, Custom);
        Assert.Equal(new[] { Custom }, reg.Live.Values);
        Assert.Equal(Custom, b.Current);
    }

    [Fact]
    public void Default_CountsAsRegisteredWhenOnlyTheFallbackWorks()
    {
        var reg = new FakeRegistrar();
        reg.Taken.Add(Hotkey.Default);
        var b = new HotkeyBinding(reg, Hotkey.Default);
        Assert.True(b.Registered);
        Assert.Equal(new[] { Hotkey.DefaultFallback }, reg.Live.Values);
    }

    [Fact]
    public void TakenAtStart_IsReportedNotRegistered()
    {
        var reg = new FakeRegistrar();
        reg.Taken.Add(Custom);
        var b = new HotkeyBinding(reg, Custom);
        Assert.False(b.Registered);
        Assert.Empty(reg.Live);
    }

    [Fact]
    public void Change_SwapsImmediately_AndDropsTheFallback()
    {
        var reg = new FakeRegistrar();
        var b = new HotkeyBinding(reg, Hotkey.Default);
        Assert.True(b.TryChange(Custom));
        Assert.Equal(Custom, b.Current);
        Assert.Equal(new[] { Custom }, reg.Live.Values);
    }

    [Fact]
    public void Change_ToATakenCombination_KeepsTheOldOne()
    {
        var reg = new FakeRegistrar();
        reg.Taken.Add(Other);
        var b = new HotkeyBinding(reg, Custom);
        Assert.False(b.TryChange(Other));
        Assert.Equal(Custom, b.Current);
        Assert.True(b.Registered);
        Assert.Equal(new[] { Custom }, reg.Live.Values);
    }

    [Fact]
    public void Change_BackToDefault_RegistersTheFallbackAgain()
    {
        var reg = new FakeRegistrar();
        var b = new HotkeyBinding(reg, Custom);
        Assert.True(b.TryChange(Hotkey.Default));
        Assert.Equal(2, reg.Live.Count);
    }

    [Fact]
    public void Change_ToCtrlPauseFromDefault_Works()
    {
        // Ctrl+Pause is the default's own fallback; switching to it must not collide with ourselves.
        var reg = new FakeRegistrar();
        var b = new HotkeyBinding(reg, Hotkey.Default);
        Assert.True(b.TryChange(Hotkey.DefaultFallback));
        Assert.Equal(new[] { Hotkey.DefaultFallback }, reg.Live.Values);
    }

    [Fact]
    public void Change_ToTheSameHotkey_IsANoOp()
    {
        var reg = new FakeRegistrar();
        var b = new HotkeyBinding(reg, Custom);
        Assert.True(b.TryChange(Custom));
        Assert.Equal(new[] { Custom }, reg.Live.Values);
    }

    [Fact]
    public void SuspendAndResume_UnregisterThenRestore()
    {
        var reg = new FakeRegistrar();
        var b = new HotkeyBinding(reg, Hotkey.Default);
        b.Suspend();
        Assert.Empty(reg.Live);
        Assert.False(b.Registered);
        b.Resume();
        Assert.Equal(2, reg.Live.Count);
        b.Resume();   // twice is harmless
        Assert.Equal(2, reg.Live.Count);
    }

    [Fact]
    public void ChangeWhileSuspended_EndsTheSuspension()
    {
        var reg = new FakeRegistrar();
        var b = new HotkeyBinding(reg, Hotkey.Default);
        b.Suspend();
        Assert.True(b.TryChange(Custom));
        Assert.False(b.Suspended);
        Assert.Equal(new[] { Custom }, reg.Live.Values);
        b.Resume();
        Assert.Equal(new[] { Custom }, reg.Live.Values);
    }

    [Fact]
    public void OnlyOurIdsCount()
    {
        Assert.True(HotkeyBinding.IsOurs(HotkeyBinding.MainId));
        Assert.True(HotkeyBinding.IsOurs(HotkeyBinding.FallbackId));
        Assert.False(HotkeyBinding.IsOurs(1));
    }
}
