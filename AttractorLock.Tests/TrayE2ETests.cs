using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Xunit;

namespace AttractorLock.Tests;

/// <summary>
/// End-to-end tests of the tray: the real exe started with --test (see <see cref="TrayProcess"/>),
/// so every curtain it launches is a test curtain and nothing ever locks Windows. They put a tray
/// icon up, and some put a test curtain on screen for a moment. Skipped unless ATTRACTORLOCK_E2E=1.
///
/// They never press Ctrl+Break: on a PC where the real AttractorLock is running, that would start
/// a real curtain. The default hotkey's registration is covered by the HotkeyBinding unit tests.
/// </summary>
[Trait("Category", "E2E")]
public sealed class TrayE2ETests
{
    private const string Password = "correct horse 42";
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(15);

    private static Dictionary<string, string> Hooks(string idle, bool busy = false) => new()
    {
        [TestHooks.IdleVar] = idle,
        [TestHooks.BusyVar] = busy ? "1" : "0",
        [TestHooks.MinuteVar] = "2000",   // an auto-cover "minute" lasts 2 seconds
    };

    private static void SaveSettings(TestDataDir data, Action<AppSettings> change)
    {
        var s = new AppSettings();
        change(s);
        new SettingsStore(data.Dir).Save(s);
    }

    private static void EnableAutoCover(AppSettings s)
    {
        s.AutoCover!.Enabled = true;
        s.AutoCover.Minutes = 1;
    }

    [E2EFact]
    public void IdleCover_LaunchesATestCurtain_WithReasonIdle()
    {
        using var data = new TestDataDir(Password);
        SaveSettings(data, EnableAutoCover);
        using var tray = TrayProcess.Start(data, Hooks("idle"));

        Assert.True(tray.WaitForLog("curtain starting (TEST mode, reason idle", Short), tray.Log);
        Assert.Contains("[tray] curtain launched (reason idle", tray.Log);
        Assert.Empty(new CurtainLogReader(data).LockReasons());
    }

    [E2EFact]
    public void IdleCover_IsHeldBack_WhileTheScreenIsBusy()
    {
        using var data = new TestDataDir(Password);
        SaveSettings(data, EnableAutoCover);
        using var tray = TrayProcess.Start(data, Hooks("idle", busy: true));

        Assert.True(tray.WaitForLog("auto-cover held back", Short), tray.Log);
        Thread.Sleep(TimeSpan.FromSeconds(6));   // three idle "minutes"
        Assert.DoesNotContain("curtain launched", tray.Log);
        Assert.False(tray.Process.HasExited);
    }

    [E2EFact]
    public void IdleCover_IsOffByDefault()
    {
        using var data = new TestDataDir(Password);   // no settings file
        using var tray = TrayProcess.Start(data, Hooks("idle"));

        Assert.True(tray.WaitForLog("settings Missing", Short), tray.Log);
        Thread.Sleep(TimeSpan.FromSeconds(6));
        Assert.DoesNotContain("curtain launched", tray.Log);
    }

    [E2EFact]
    public void IdleCover_DoesNothingWhileTheUserIsActive()
    {
        using var data = new TestDataDir(Password);
        SaveSettings(data, EnableAutoCover);
        using var tray = TrayProcess.Start(data, Hooks("active"));

        Assert.True(tray.WaitForLog("tray starting", Short), tray.Log);
        Thread.Sleep(TimeSpan.FromSeconds(6));
        Assert.DoesNotContain("curtain launched", tray.Log);
    }

    [E2EFact]
    public void ChosenHotkey_LaunchesATestCurtain_WithReasonHotkey()
    {
        using var data = new TestDataDir(Password);
        SaveSettings(data, s => s.HotkeyText = "Ctrl+Alt+Shift+F11");
        using var tray = TrayProcess.Start(data, Hooks("active"));

        Assert.True(tray.WaitForLog("hotkey Ctrl+Alt+Shift+F11 registered", Short), tray.Log);
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.SHIFT, VirtualKeyShort.F11);

        Assert.True(tray.WaitForLog("curtain starting (TEST mode, reason hotkey", Short), tray.Log);
        Assert.Empty(new CurtainLogReader(data).LockReasons());
    }

    [E2EFact]
    public void DamagedSettings_TrayStillStarts_WithTheDefaults()
    {
        using var data = new TestDataDir(Password);
        File.WriteAllText(Path.Combine(data.Dir, "settings.json"), "{ this is not json");
        using var tray = TrayProcess.Start(data, Hooks("active"));

        Assert.True(tray.WaitForLog("settings Damaged", Short), tray.Log);
        Thread.Sleep(1000);
        Assert.False(tray.Process.HasExited, "tray should keep running with default settings");
        Assert.Contains("Ctrl+Break", tray.Log);   // registered or reported in use, but the default
    }

    [E2EFact]
    public void KilledCurtain_TestTrayLogsInsteadOfLocking()
    {
        using var data = new TestDataDir(Password);
        SaveSettings(data, EnableAutoCover);
        using var tray = TrayProcess.Start(data, Hooks("idle"));
        Assert.True(tray.WaitForLog("curtain starting (TEST mode, reason idle", Short), tray.Log);
        // Wait until the curtain is really up (it has written its "covered" event) before killing
        // it: killed any earlier, the journal only has the tray's "killed" line.
        Assert.True(SpinWait.SpinUntil(() => data.JournalKinds().Contains(AwayKinds.Covered), Short), tray.Log + "\n" + data.CurtainLogText);

        // Kill the curtain the way Task Manager would. A real tray would lock Windows here.
        int pid = new CurtainLogReader(data).CurtainPid();
        using (var curtain = System.Diagnostics.Process.GetProcessById(pid))
        {
            curtain.Kill(entireProcessTree: true);
            curtain.WaitForExit(5000);
        }

        var reader = new CurtainLogReader(data);
        Assert.True(SpinWait.SpinUntil(() => reader.LockReasons().Any(r => r.StartsWith("tray: curtain exited abnormally")), Short),
            "the test tray should write the lock it would have made");
        Assert.False(tray.Process.HasExited);

        // The away report: the tray records the kill (the curtain can't), and a test tray shows the
        // report straight away because Windows never really locked.
        Assert.True(tray.WaitForLog("away report: While you were away", Short), tray.Log);
        Assert.Contains("the curtain was closed from outside", tray.Log);
        // (Still "idle", so the tray may already have started the next curtain: look at the first one only.)
        var first = data.JournalEvents();
        var firstCurtain = first.Where(e => e.Session == first[0].Session).ToList();
        Assert.Equal(new[] { AwayKinds.Covered, AwayKinds.Killed }, firstCurtain.Select(e => e.Kind));
        Assert.Equal(CommandLineOptions.ReasonIdle, firstCurtain[0].Detail);
    }

    [E2EFact]
    public void AwayReport_CurtainEventsCarryTheSessionTheTrayGaveIt()
    {
        using var data = new TestDataDir(Password);
        SaveSettings(data, EnableAutoCover);
        using var tray = TrayProcess.Start(data, Hooks("idle"));
        Assert.True(tray.WaitForLog("curtain starting (TEST mode, reason idle", Short), tray.Log);

        string launched = tray.Log.Split('\n').Last(l => l.Contains("[tray] curtain launched"));
        string session = launched[(launched.IndexOf("session ") + 8)..].Split(',', ')')[0];
        Assert.True(SpinWait.SpinUntil(() => data.JournalKinds().Contains(AwayKinds.Covered), Short), tray.Log + "\n" + data.CurtainLogText);
        Assert.Equal(session, data.JournalEvents()[0].Session);
    }
}

/// <summary>Reads the lock log and finds the curtain's process id in curtain.log.</summary>
internal sealed class CurtainLogReader
{
    private readonly TestDataDir _data;
    public CurtainLogReader(TestDataDir data) => _data = data;

    public string[] LockReasons()
    {
        if (!File.Exists(_data.LockLog)) return Array.Empty<string>();
        try
        {
            return File.ReadAllLines(_data.LockLog).Where(l => l.Length > 0).Select(l => l.Split('\t', 2)[1]).ToArray();
        }
        catch (IOException) { return Array.Empty<string>(); }
    }

    /// <summary>Lines look like "2026-12-15 16:00:00.000 [1234] curtain starting (...)".</summary>
    public int CurtainPid()
    {
        string line = File.ReadAllLines(_data.CurtainLog).Last(l => l.Contains("curtain starting"));
        int open = line.IndexOf('['), close = line.IndexOf(']');
        return int.Parse(line[(open + 1)..close]);
    }
}
