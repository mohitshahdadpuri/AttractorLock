using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace AttractorLock;

/// <summary>
/// The choices kept in settings.json. Nothing secret ever goes here: no passwords, keys or codes
/// (those stay in cfg.dat). Fields this build doesn't know are kept in <c>Extra</c> and written
/// back on save, so an older build doesn't wipe a newer build's settings.
/// </summary>
internal sealed class AppSettings
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>The cover hotkey as text, for example "Ctrl+Break". See <see cref="Hotkey"/>.</summary>
    [JsonPropertyName("Hotkey")]
    public string? HotkeyText { get; set; } = AttractorLock.Hotkey.Default.ToString();

    public AutoCoverSettings? AutoCover { get; set; } = new();

    public AwayReportSettings? AwayReport { get; set; } = new();

    public WindowsHelloSettings? WindowsHello { get; set; } = new();

    public BluetoothCoverSettings? Bluetooth { get; set; } = new();

    public NoticeSettings? Notices { get; set; } = new();

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>The hotkey to use: the saved one if it is valid, otherwise Ctrl+Break.</summary>
    [JsonIgnore]
    public Hotkey Hotkey =>
        AttractorLock.Hotkey.TryParse(HotkeyText, out var h) && AttractorLock.Hotkey.Validate(h) is null
            ? h
            : AttractorLock.Hotkey.Default;

    /// <summary>Fills in missing sections and pulls numbers back into range. Returns this.</summary>
    public AppSettings Normalize()
    {
        Version = Math.Max(Version, CurrentVersion);
        HotkeyText = Hotkey.ToString();
        AutoCover ??= new AutoCoverSettings();
        AutoCover.Minutes = Math.Clamp(AutoCover.Minutes, AutoCoverSettings.MinMinutes, AutoCoverSettings.MaxMinutes);
        AwayReport ??= new AwayReportSettings();
        AwayReport.KeepDays = Math.Clamp(AwayReport.KeepDays, AwayReportSettings.MinKeepDays, AwayReportSettings.MaxKeepDays);
        Notices ??= new NoticeSettings();
        WindowsHello ??= new WindowsHelloSettings();
        Bluetooth ??= new BluetoothCoverSettings();
        Bluetooth.Normalize();
        return this;
    }

    public AppSettings Clone() => SettingsStore.Parse(SettingsStore.Serialize(this)) ?? new AppSettings();
}

internal sealed class AutoCoverSettings
{
    public const int MinMinutes = 1;
    public const int MaxMinutes = 60;

    /// <summary>Off by default for everyone (decision 1 in docs/FEATURE_PLAN.md).</summary>
    public bool Enabled { get; set; }
    public int Minutes { get; set; } = 5;
    /// <summary>A tray balloon 15 seconds before covering. Any input in that time cancels it.</summary>
    public bool Warn { get; set; } = true;
    /// <summary>Don't cover while a full-screen app, presentation, video or call is on screen.</summary>
    public bool SkipWhenBusy { get; set; } = true;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

internal sealed class AwayReportSettings
{
    public const int MinKeepDays = 1;
    public const int MaxKeepDays = 365;

    /// <summary>False: a report only when something happened. True: one every time you come back.</summary>
    public bool ShowAlways { get; set; }
    /// <summary>Events older than this are dropped from away.jsonl (it is also capped at 256 KB).</summary>
    public int KeepDays { get; set; } = AwayJournal.DefaultKeepDays;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

internal sealed class WindowsHelloSettings
{
    /// <summary>
    /// Off by default, and never turned on automatically (decision 7 in docs/FEATURE_PLAN.md): it's a
    /// check on this PC only, which isn't acceptable on desks with endpoint MFA.
    /// </summary>
    public bool Enabled { get; set; }
    /// <summary>When on: clicking Access goes straight to the Hello prompt, and Cancel shows the password box (decision 6).</summary>
    public bool TryFirst { get; set; } = true;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

internal sealed class BluetoothCoverSettings
{
    public const int MinSeconds = 10;
    public const int MaxSeconds = 300;
    public const int MinWeakSignalDbm = -100;
    public const int MaxWeakSignalDbm = -30;

    /// <summary>
    /// Off by default. When on, the screen is covered once your phone has been away for
    /// <see cref="Seconds"/>, or Bluetooth is turned off while armed (decision 8). It only ever
    /// covers: having your phone near never removes the curtain (decision 9).
    /// </summary>
    public bool Enabled { get; set; }
    /// <summary>The paired device's Windows id. Not a secret: it names the device, nothing more.</summary>
    public string? DeviceId { get; set; }
    /// <summary>The name shown in Settings and the log.</summary>
    public string? DeviceName { get; set; }
    public int Seconds { get; set; } = 30;
    /// <summary>Optional: a signal weaker than this counts as away. Unset by default, because idle phones report it rarely.</summary>
    public int? WeakSignalDbm { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    public void Normalize()
    {
        Seconds = Math.Clamp(Seconds, MinSeconds, MaxSeconds);
        if (WeakSignalDbm is { } w) WeakSignalDbm = Math.Clamp(w, MinWeakSignalDbm, MaxWeakSignalDbm);
        if (string.IsNullOrWhiteSpace(DeviceId)) { DeviceId = null; DeviceName = null; }
    }
}

internal sealed class NoticeSettings
{
    /// <summary>The one-time balloon saying auto-cover exists and is off has been shown.</summary>
    public bool AutoCoverIntroShown { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

internal enum SettingsStatus
{
    /// <summary>No settings file yet: defaults.</summary>
    Missing,
    /// <summary>Read fine.</summary>
    Loaded,
    /// <summary>The file is damaged: defaults are used, and the next save replaces it.</summary>
    Damaged,
    /// <summary>The file couldn't be read right now (locked, access denied): defaults are used.</summary>
    Unreadable,
}

/// <summary>
/// Reads and writes %APPDATA%\AttractorLock\settings.json (the folder that holds cfg.dat, and the
/// same ATTRACTORLOCK_DATA_DIR override for tests). Loading never throws: a missing or damaged
/// file means defaults. Saving is atomic, like <see cref="PasswordStore"/>: write a temp file,
/// flush it, check it reads back the same, then rename it over the real file.
/// </summary>
internal sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // Keep "Ctrl+Break" readable in the file instead of "Ctrl\u002BBreak".
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string DirectoryPath { get; }
    public string FilePath => Path.Combine(DirectoryPath, "settings.json");
    private string TempPath => FilePath + ".tmp";

    public SettingsStore(string directory) => DirectoryPath = directory;

    public static SettingsStore CreateDefault() => new(PasswordStore.DefaultDirectory());

    /// <summary>Never throws. Retries briefly so a transient AV or sync lock doesn't count as damage.</summary>
    public SettingsStatus TryLoad(out AppSettings settings)
    {
        settings = new AppSettings().Normalize();
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                if (!File.Exists(FilePath)) return SettingsStatus.Missing;
                var parsed = Parse(File.ReadAllBytes(FilePath));
                if (parsed is null) return SettingsStatus.Damaged;
                settings = parsed;
                return SettingsStatus.Loaded;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 2) return SettingsStatus.Unreadable;
                Thread.Sleep(100);
            }
        }
    }

    /// <summary>Saves atomically. Throws if it can't; the previous file is then left as it was.</summary>
    public void Save(AppSettings settings)
    {
        byte[] blob = Serialize(settings.Clone().Normalize());
        Directory.CreateDirectory(DirectoryPath);
        try
        {
            using (var fs = new FileStream(TempPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                fs.Write(blob);
                fs.Flush(flushToDisk: true);
            }

            var check = Parse(File.ReadAllBytes(TempPath));
            if (check is null || !Serialize(check).AsSpan().SequenceEqual(blob))
                throw new IOException("Settings file failed verification after writing.");

            File.Move(TempPath, FilePath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(TempPath)) File.Delete(TempPath); } catch (Exception) { /* best effort */ }
        }
    }

    private static ReadOnlySpan<byte> Utf8Bom => new byte[] { 0xEF, 0xBB, 0xBF };

    internal static byte[] Serialize(AppSettings settings) =>
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(settings, Options));

    /// <summary>Returns null for anything that isn't a readable settings object. Never throws.</summary>
    internal static AppSettings? Parse(byte[] blob)
    {
        try
        {
            // A file saved by Notepad and many other editors starts with a UTF-8 byte order mark.
            ReadOnlySpan<byte> json = blob;
            if (json.StartsWith(Utf8Bom)) json = json[Utf8Bom.Length..];
            var s = JsonSerializer.Deserialize<AppSettings>(json, Options);
            return s?.Normalize();
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }
}
