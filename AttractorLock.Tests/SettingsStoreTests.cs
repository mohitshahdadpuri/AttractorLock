using System.Text;
using Xunit;

namespace AttractorLock.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "AttractorLockTests", Guid.NewGuid().ToString("N"));
    private SettingsStore Store => new(_dir);
    private string FilePath => Path.Combine(_dir, "settings.json");

    public SettingsStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // Encoding.UTF8 writes a byte order mark, as Notepad does: hand-edited files must still load.
    private void WriteRaw(string json) => File.WriteAllText(FilePath, json, Encoding.UTF8);

    [Fact]
    public void AFileWithoutAByteOrderMark_LoadsToo()
    {
        File.WriteAllText(FilePath, """{ "Hotkey": "Ctrl+Alt+End" }""", new UTF8Encoding(false));
        Assert.Equal(SettingsStatus.Loaded, Store.TryLoad(out var s));
        Assert.Equal("Ctrl+Alt+End", s.Hotkey.ToString());
    }

    [Fact]
    public void Missing_GivesDefaults()
    {
        Assert.Equal(SettingsStatus.Missing, Store.TryLoad(out var s));
        Assert.Equal(Hotkey.Default, s.Hotkey);
        Assert.False(s.AutoCover!.Enabled);   // decision 1: off by default
        Assert.Equal(5, s.AutoCover.Minutes);
        Assert.True(s.AutoCover.Warn);
        Assert.True(s.AutoCover.SkipWhenBusy);
        Assert.False(s.Notices!.AutoCoverIntroShown);
        Assert.Equal(AppSettings.CurrentVersion, s.Version);
    }

    [Fact]
    public void SaveAndLoad_RoundTrips()
    {
        var s = new AppSettings { HotkeyText = "Ctrl+Alt+End" };
        s.AutoCover!.Enabled = true;
        s.AutoCover.Minutes = 12;
        s.AutoCover.Warn = false;
        s.AutoCover.SkipWhenBusy = false;
        s.Notices!.AutoCoverIntroShown = true;
        Store.Save(s);

        Assert.Equal(SettingsStatus.Loaded, Store.TryLoad(out var back));
        Assert.Equal(new Hotkey(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 0x23), back.Hotkey);
        Assert.True(back.AutoCover!.Enabled);
        Assert.Equal(12, back.AutoCover.Minutes);
        Assert.False(back.AutoCover.Warn);
        Assert.False(back.AutoCover.SkipWhenBusy);
        Assert.True(back.Notices!.AutoCoverIntroShown);
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void Save_WritesReadableJsonWithAVersion()
    {
        Store.Save(new AppSettings());
        string json = File.ReadAllText(FilePath);
        Assert.Contains("\"Version\": 1", json);
        Assert.Contains("\"Hotkey\": \"Ctrl+Break\"", json);
        Assert.Contains("\"AutoCover\"", json);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[1,2,3]")]
    [InlineData("\"text\"")]
    [InlineData("{\"AutoCover\": {\"Minutes\": \"lots\"}}")]
    [InlineData("{\"Version\": true}")]
    public void Damaged_GivesDefaultsAndSaysSo(string json)
    {
        WriteRaw(json);
        Assert.Equal(SettingsStatus.Damaged, Store.TryLoad(out var s));
        Assert.Equal(Hotkey.Default, s.Hotkey);
        Assert.False(s.AutoCover!.Enabled);
    }

    [Fact]
    public void ZeroFilledFile_IsDamaged()
    {
        File.WriteAllBytes(FilePath, new byte[64]);
        Assert.Equal(SettingsStatus.Damaged, Store.TryLoad(out _));
    }

    [Fact]
    public void Damaged_IsReplacedByTheNextSave()
    {
        WriteRaw("{ not json");
        Store.Save(new AppSettings { HotkeyText = "Ctrl+Alt+End" });
        Assert.Equal(SettingsStatus.Loaded, Store.TryLoad(out var s));
        Assert.Equal("Ctrl+Alt+End", s.Hotkey.ToString());
    }

    [Fact]
    public void LockedFile_IsUnreadable_NotDamaged()
    {
        Store.Save(new AppSettings());
        using var hold = new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(SettingsStatus.Unreadable, Store.TryLoad(out var s));
        Assert.Equal(Hotkey.Default, s.Hotkey);
    }

    [Fact]
    public void UnknownFields_AreKeptOnSave()
    {
        // A newer build's settings must survive an older build saving.
        WriteRaw("""
            {
              "Version": 3,
              "Hotkey": "Ctrl+Alt+End",
              "Bluetooth": { "DeviceId": "abc", "Seconds": 30 },
              "AutoCover": { "Enabled": true, "Minutes": 7, "FutureOption": [1, 2] },
              "Notices": { "SomethingElse": true }
            }
            """);
        Assert.Equal(SettingsStatus.Loaded, Store.TryLoad(out var s));
        s.AutoCover!.Minutes = 9;
        Store.Save(s);

        string json = File.ReadAllText(FilePath);
        Assert.Contains("\"Bluetooth\"", json);
        Assert.Contains("\"DeviceId\": \"abc\"", json);
        Assert.Contains("\"FutureOption\"", json);
        Assert.Contains("\"SomethingElse\": true", json);
        Assert.Contains("\"Version\": 3", json);   // never downgraded
        Assert.Equal(SettingsStatus.Loaded, Store.TryLoad(out var back));
        Assert.Equal(9, back.AutoCover!.Minutes);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(1, 1)]
    [InlineData(60, 60)]
    [InlineData(61, 60)]
    [InlineData(100000, 60)]
    public void Minutes_AreClamped(int stored, int expected)
    {
        WriteRaw($$"""{ "AutoCover": { "Enabled": true, "Minutes": {{stored}} } }""");
        Assert.Equal(SettingsStatus.Loaded, Store.TryLoad(out var s));
        Assert.Equal(expected, s.AutoCover!.Minutes);
    }

    [Theory]
    [InlineData("Win+L")]          // reserved
    [InlineData("K")]              // would catch typing
    [InlineData("Ctrl+Alt+E")]     // AltGr character
    [InlineData("nonsense")]
    [InlineData("")]
    public void InvalidHotkey_FallsBackToCtrlBreak(string hotkey)
    {
        WriteRaw($$"""{ "Hotkey": "{{hotkey}}" }""");
        Assert.Equal(SettingsStatus.Loaded, Store.TryLoad(out var s));
        Assert.Equal(Hotkey.Default, s.Hotkey);
    }

    [Fact]
    public void MissingAndNullSections_GetDefaults()
    {
        WriteRaw("""{ "AutoCover": null, "Hotkey": null }""");
        Assert.Equal(SettingsStatus.Loaded, Store.TryLoad(out var s));
        Assert.NotNull(s.AutoCover);
        Assert.NotNull(s.Notices);
        Assert.Equal(Hotkey.Default, s.Hotkey);
    }

    [Fact]
    public void PropertyNames_AreCaseInsensitive_AndCommentsAllowed()
    {
        WriteRaw("""
            // hand-edited
            { "hotkey": "Ctrl+Alt+End", "autocover": { "enabled": true, }, }
            """);
        Assert.Equal(SettingsStatus.Loaded, Store.TryLoad(out var s));
        Assert.Equal("Ctrl+Alt+End", s.Hotkey.ToString());
        Assert.True(s.AutoCover!.Enabled);
    }

    [Fact]
    public void Clone_IsIndependent()
    {
        var a = new AppSettings();
        var b = a.Clone();
        b.AutoCover!.Enabled = true;
        Assert.False(a.AutoCover!.Enabled);
    }

    [Fact]
    public void Save_CreatesTheFolder()
    {
        var store = new SettingsStore(Path.Combine(_dir, "nested", "deeper"));
        store.Save(new AppSettings());
        Assert.True(File.Exists(store.FilePath));
    }

    [Fact]
    public void DefaultStore_FollowsTheDataDirOverride()
    {
        string? before = Environment.GetEnvironmentVariable(PasswordStore.DataDirEnvVar);
        try
        {
            Environment.SetEnvironmentVariable(PasswordStore.DataDirEnvVar, _dir);
            Assert.Equal(FilePath, SettingsStore.CreateDefault().FilePath);
            Assert.Equal(_dir, PasswordStore.CreateDefault().DirectoryPath);
        }
        finally
        {
            Environment.SetEnvironmentVariable(PasswordStore.DataDirEnvVar, before);
        }
    }

    [Fact]
    public void Settings_NeverHoldTheSecret()
    {
        // Saving settings next to a password must not touch cfg.dat, and settings.json has no secret fields.
        var pw = new PasswordStore(_dir, 1_000);
        pw.Set("correct horse 42");
        byte[] before = File.ReadAllBytes(pw.FilePath);
        Store.Save(new AppSettings());
        Assert.Equal(before, File.ReadAllBytes(pw.FilePath));
        string json = File.ReadAllText(FilePath);
        Assert.DoesNotContain("correct horse", json);
        Assert.DoesNotContain("assword", json);
    }
}
