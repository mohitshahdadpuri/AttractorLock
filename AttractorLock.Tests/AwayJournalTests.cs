using System.Globalization;
using Xunit;

namespace AttractorLock.Tests;

public sealed class AwayJournalTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "AttractorLockTests", Guid.NewGuid().ToString("N"));
    private string PathName => Path.Combine(_dir, AwayJournal.FileName);
    private static readonly DateTimeOffset T0 = new(2026, 12, 15, 14, 0, 0, TimeSpan.FromHours(5.5));

    public AwayJournalTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (Exception) { }
    }

    private AwayJournal Journal(Guid session, DateTimeOffset? at = null) => new(PathName, session, () => at ?? T0);

    [Fact]
    public void Write_ThenRead_RoundTrips()
    {
        var id = Guid.NewGuid();
        var j = Journal(id);
        j.Write(AwayKinds.Covered, "idle");
        j.Write(AwayKinds.FocusLost, AwayKinds.Locked, "Teams.exe");

        var events = AwayJournal.ReadAll(PathName);
        Assert.Equal(2, events.Count);
        Assert.Equal(new AwayEvent(T0, id.ToString("N"), AwayKinds.Covered, "idle"), events[0]);
        Assert.Equal("Teams.exe", events[1].App);
        Assert.Equal(AwayKinds.Locked, events[1].Detail);
    }

    [Fact]
    public void Lines_UseShortNames_AndLeaveOutEmptyFields()
    {
        Journal(Guid.Empty).Write(AwayKinds.Slept);
        string line = File.ReadAllLines(PathName).Single();
        Assert.StartsWith("{\"t\":", line);
        Assert.Contains("\"kind\":\"slept\"", line);
        Assert.DoesNotContain("detail", line);
        Assert.DoesNotContain("app", line);
    }

    [Fact]
    public void Write_NeverThrows_WhenTheFolderCantBeCreated()
    {
        string blocker = Path.Combine(_dir, "a-file");
        File.WriteAllText(blocker, "x");
        var j = new AwayJournal(Path.Combine(blocker, "away.jsonl"), Guid.NewGuid());
        j.Write(AwayKinds.Covered);   // the "folder" is a file: dropped quietly
    }

    [Fact]
    public void Write_NeverThrows_WhileAnotherProcessHoldsTheFileExclusively()
    {
        File.WriteAllText(PathName, "");
        using (new FileStream(PathName, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Journal(Guid.NewGuid()).Write(AwayKinds.Covered);
        Assert.Empty(AwayJournal.ReadAll(PathName));
    }

    [Fact]
    public void ReadAll_SkipsDamagedLines_AndAMissingFileIsEmpty()
    {
        Assert.Empty(AwayJournal.ReadAll(PathName));
        File.WriteAllText(PathName, "not json\n{\"t\":\"2026-12-15T14:00:00+05:30\",\"session\":\"a\",\"kind\":\"woke\"}\n{\"kind\":\"x\"}\n\0\0\0\n");
        var e = Assert.Single(AwayJournal.ReadAll(PathName));
        Assert.Equal(AwayKinds.Woke, e.Kind);
    }

    [Fact]
    public void ReadAll_ToleratesFieldsFromNewerVersions()
    {
        File.WriteAllText(PathName, "{\"t\":\"2026-12-15T14:00:00+05:30\",\"session\":\"a\",\"kind\":\"hello-failed\",\"extra\":42}\n");
        Assert.Equal("hello-failed", Assert.Single(AwayJournal.ReadAll(PathName)).Kind);
    }

    [Fact]
    public void Trim_DropsOldEvents_AndKeepsLinesItCantRead()
    {
        var id = Guid.NewGuid();
        Journal(id, T0 - TimeSpan.FromDays(40)).Write(AwayKinds.Covered);
        File.AppendAllText(PathName, "{\"future\":true}\n");
        Journal(id, T0 - TimeSpan.FromDays(2)).Write(AwayKinds.Woke);

        AwayJournal.Trim(PathName, 30, T0);

        var lines = File.ReadAllLines(PathName);
        Assert.Equal(2, lines.Length);
        Assert.Equal("{\"future\":true}", lines[0]);
        Assert.Equal(AwayKinds.Woke, Assert.Single(AwayJournal.ReadAll(PathName)).Kind);
    }

    [Fact]
    public void Trim_KeepsTheFileUnderTheSizeCap_DroppingTheOldest()
    {
        var id = Guid.NewGuid();
        var lines = Enumerable.Range(0, 5000).Select(i => System.Text.Json.JsonSerializer.Serialize(
            new AwayEvent(T0.AddSeconds(i), id.ToString("N"), AwayKinds.FocusLost, AwayKinds.Locked, $"App{i}.exe"), AwayJournal.Json));
        File.WriteAllText(PathName, string.Join("\n", lines) + "\n");
        Assert.True(new FileInfo(PathName).Length > AwayJournal.MaxBytes);

        AwayJournal.Trim(PathName, 30, T0.AddSeconds(5000));

        Assert.True(new FileInfo(PathName).Length <= AwayJournal.MaxBytes);
        var kept = AwayJournal.ReadAll(PathName);
        Assert.Equal("App4999.exe", kept[^1].App);
        Assert.NotEqual("App0.exe", kept[0].App);
    }

    [Fact]
    public void Write_TrimsAFileThatGrewPastTheCap()
    {
        File.WriteAllText(PathName, string.Concat(Enumerable.Repeat(new string('x', 1000) + "\n", 300)));
        Journal(Guid.NewGuid()).Write(AwayKinds.Covered);
        Assert.True(new FileInfo(PathName).Length <= AwayJournal.MaxBytes);
        Assert.Equal(AwayKinds.Covered, AwayJournal.ReadAll(PathName)[^1].Kind);
    }

    [Fact]
    public void Clear_RemovesTheHistory()
    {
        Journal(Guid.NewGuid()).Write(AwayKinds.Covered);
        Assert.True(AwayJournal.Clear(PathName));
        Assert.Empty(AwayJournal.ReadAll(PathName));
        Assert.True(AwayJournal.Clear(PathName));   // nothing to clear is fine
    }

    [Fact]
    public void PathFor_KeepsTestEventsApartFromRealOnes()
    {
        string lockLog = Path.Combine(_dir, "lock.log");
        Assert.Equal(Path.Combine(_dir, "away.jsonl"), AwayJournal.PathFor(true, lockLog));
        Assert.EndsWith(Path.Combine("AttractorLock", "test-away.jsonl"), AwayJournal.PathFor(true, null));
        Assert.EndsWith(Path.Combine("AttractorLock", "away.jsonl"), AwayJournal.PathFor(false, null));
        Assert.EndsWith(Path.Combine("AttractorLock", "away.jsonl"), AwayJournal.PathFor(false, lockLog));   // a real tray ignores it
    }

    [Fact]
    public void Sessions_AreGroupedNewestFirst_AndFoundById()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        Journal(a, T0).Write(AwayKinds.Covered);
        Journal(b, T0.AddHours(1)).Write(AwayKinds.Covered);
        Journal(a, T0.AddMinutes(5)).Write(AwayKinds.UnlockedWithSecret);
        new AwayJournal(PathName, null, () => T0).Write(AwayKinds.Covered);   // no session: left out

        var sessions = AwaySession.Group(AwayJournal.ReadAll(PathName));
        Assert.Equal(new[] { b.ToString("N"), a.ToString("N") }, sessions.Select(s => s.Id));
        var found = AwaySession.Find(AwayJournal.ReadAll(PathName), a)!;
        Assert.Equal(new[] { AwayKinds.Covered, AwayKinds.UnlockedWithSecret }, found.Events.Select(e => e.Kind));
        Assert.Null(AwaySession.Find(AwayJournal.ReadAll(PathName), Guid.NewGuid()));
    }
}

public sealed class AwaySummaryTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 15, 14, 2, 0, TimeSpan.Zero);

    private static string Hm(DateTimeOffset t) => t.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Builds a session from (minutes after T0, kind, detail, app).</summary>
    private static AwaySummary Summary(params (int Min, string Kind, string? Detail, string? App)[] events) =>
        new(new AwaySession("s", events.Select(e => new AwayEvent(T0.AddMinutes(e.Min), "s", e.Kind, e.Detail, e.App)).ToList()), Hm);

    private static (int, string, string?, string?) E(int min, string kind, string? detail = null, string? app = null) => (min, kind, detail, app);

    [Fact]
    public void CoveredThenUnlocked_IsNothingToReport()
    {
        var s = Summary(E(0, AwayKinds.Covered, "hotkey"), E(10, AwayKinds.AccessOpened), E(10, AwayKinds.UnlockedWithSecret));
        Assert.False(s.SomethingHappened);
        Assert.Equal("Nothing happened while you were away (14:02 to 14:12).", s.Headline);
    }

    [Fact]
    public void WrongCode_IsTheHeadline_WithTheTime()
    {
        var s = Summary(E(0, AwayKinds.Covered), E(1, AwayKinds.AccessOpened), E(12, AwayKinds.WrongCode, AwayKinds.Locked), E(12, AwayKinds.WindowsLocked));
        Assert.True(s.SomethingHappened);
        Assert.Equal("While you were away (14:02 to 14:14): someone entered a wrong code at 14:14, so Windows locked.", s.Headline);
    }

    [Fact]
    public void RepeatedWrongCodes_AreCounted()
    {
        var s = Summary(E(0, AwayKinds.Covered), E(3, AwayKinds.WrongCode, AwayKinds.LockRefused), E(5, AwayKinds.WrongCode, AwayKinds.LockRefused));
        Assert.Contains("someone entered a wrong code (2 times, first at 14:05), but Windows didn't lock", s.Headline);
    }

    [Fact]
    public void FocusLost_NamesTheApp()
    {
        var s = Summary(E(0, AwayKinds.Covered), E(7, AwayKinds.FocusLost, AwayKinds.Locked, "Teams.exe"), E(7, AwayKinds.WindowsLocked));
        Assert.EndsWith("Teams.exe took over the screen at 14:09, so Windows locked.", s.Headline);
    }

    [Fact]
    public void FocusLost_WithoutAnAppName_SaysAnotherWindow()
    {
        var s = Summary(E(0, AwayKinds.Covered), E(7, AwayKinds.FocusLost, AwayKinds.Locked));
        Assert.Contains("another window took over the screen", s.Headline);
    }

    [Fact]
    public void CancelledAccess_CountsAsSomethingHappened()   // decision 4
    {
        var s = Summary(E(0, AwayKinds.Covered), E(4, AwayKinds.AccessOpened), E(4, AwayKinds.AccessCancelled), E(9, AwayKinds.AccessOpened), E(9, AwayKinds.UnlockedWithSecret));
        Assert.True(s.SomethingHappened);
        Assert.Contains("someone clicked Access and cancelled at 14:06.", s.Headline);
    }

    [Fact]
    public void LockOnSleep_IsNotAlarming()
    {
        var s = Summary(E(0, AwayKinds.Covered), E(30, AwayKinds.Slept), E(30, AwayKinds.WindowsLocked));
        Assert.False(s.SomethingHappened);
    }

    [Fact]
    public void LockAfterWaking_StillCounts()
    {
        var s = Summary(E(0, AwayKinds.Covered), E(30, AwayKinds.Slept), E(40, AwayKinds.Woke), E(41, AwayKinds.WindowsLocked));
        Assert.True(s.SomethingHappened);
        Assert.Contains("Windows locked at 14:43.", s.Headline);
    }

    [Fact]
    public void WindowsLockedOnItsOwn_IsReported()   // Win+L or Ctrl+Alt+Del at the desk
    {
        var s = Summary(E(0, AwayKinds.Covered), E(20, AwayKinds.WindowsLocked));
        Assert.True(s.SomethingHappened);
        Assert.Equal("While you were away (14:02 to 14:22): Windows locked at 14:22.", s.Headline);
    }

    [Fact]
    public void TheLockAWrongCodeCaused_IsNotAnExtraThing()
    {
        var s = Summary(E(0, AwayKinds.Covered), E(2, AwayKinds.WrongCode, AwayKinds.Locked), E(2, AwayKinds.WindowsLocked));
        Assert.DoesNotContain("other", s.Headline);
    }

    [Fact]
    public void SeveralKinds_HeadlineIsTheMostAlarming_PlusACount()
    {
        var s = Summary(E(0, AwayKinds.Covered), E(1, AwayKinds.AccessCancelled), E(2, AwayKinds.CloseAttempt, AwayKinds.LockRefused),
            E(3, AwayKinds.WrongCode, AwayKinds.Locked), E(3, AwayKinds.WindowsLocked));
        Assert.Contains("someone entered a wrong code at 14:05, so Windows locked. 2 other things happened too.", s.Headline);

        var one = Summary(E(0, AwayKinds.Covered), E(1, AwayKinds.AccessCancelled), E(2, AwayKinds.Killed));
        Assert.Contains("closed from outside at 14:04 (for example from Task Manager), so Windows locked. One other thing happened too.", one.Headline);
    }

    [Theory]
    [InlineData(AwayKinds.Crashed, "stopped with an error")]
    [InlineData(AwayKinds.Hung, "stopped responding")]
    [InlineData(AwayKinds.Killed, "closed from outside")]
    public void AbnormalEnds_AreReported(string kind, string words)
    {
        var s = Summary(E(0, AwayKinds.Covered), E(5, kind));
        Assert.True(s.SomethingHappened);
        Assert.Contains(words, s.Headline);
    }

    [Fact]
    public void Timeline_HasALineForEveryEvent_InPlainWords()
    {
        var s = Summary(E(0, AwayKinds.Covered, CommandLineOptions.ReasonIdle), E(1, AwayKinds.AccessOpened), E(1, AwayKinds.AccessCancelled),
            E(2, AwayKinds.FocusLost, AwayKinds.Locked, "notepad.exe"), E(2, AwayKinds.WindowsLocked));
        Assert.Equal(new[]
        {
            "14:02  Screen covered after inactivity",
            "14:03  Someone clicked Access",
            "14:03  Access was cancelled",
            "14:04  notepad.exe took over the screen, Windows locked",
            "14:04  Windows locked, and the curtain closed",
        }, s.Timeline);
    }

    [Fact]
    public void Timeline_ShowsUnknownKindsAsThemselves()
    {
        var s = Summary(E(0, AwayKinds.Covered), E(1, "hello-failed"));
        Assert.Equal("14:03  hello-failed", s.Timeline[1]);
        Assert.True(s.SomethingHappened);
        Assert.EndsWith("hello-failed at 14:03.", s.Headline);
    }
}

/// <summary>Each decision point in the controller writes the right event, and nothing typed.</summary>
public sealed class ControllerJournalTests
{
    [Fact]
    public void CorrectPassword_WritesUnlocked()
    {
        var h = new ControllerHarness();
        h.SettleActive();
        h.C.AccessOpened();
        h.C.PasswordSubmitted(true, h.Now);
        Assert.Equal(new[] { AwayKinds.AccessOpened, AwayKinds.UnlockedWithSecret }, h.Journal.Kinds);
    }

    [Fact]
    public void WrongPassword_WritesWhetherWindowsLocked()
    {
        var h = new ControllerHarness();
        h.SettleActive();
        h.C.PasswordSubmitted(false, h.Now);
        Assert.Equal((AwayKinds.WrongCode, AwayKinds.Locked, (string?)null), h.Journal.Events.Single());

        var refused = new ControllerHarness();
        refused.Lock.Succeeds = false;
        refused.SettleActive();
        refused.C.PasswordSubmitted(false, refused.Now);
        Assert.Equal(AwayKinds.LockRefused, refused.Journal.Events.Single().Detail);
    }

    [Fact]
    public void Cancel_WritesCancelled()
    {
        var h = new ControllerHarness();
        h.SettleActive();
        h.C.Cancelled();
        Assert.Equal(new[] { AwayKinds.AccessCancelled }, h.Journal.Kinds);
    }

    [Fact]
    public void CloseAttempts_AreWrittenOncePerLock_NotForThrottledRepeats()
    {
        var h = new ControllerHarness();
        h.Lock.Succeeds = false;   // stays up, so repeats are possible
        h.SettleActive();
        h.C.CloseRequested(h.Now);
        h.Advance(500);
        h.C.CloseRequested(h.Now);   // throttled: no lock tried
        Assert.Equal(new[] { AwayKinds.CloseAttempt }, h.Journal.Kinds);
        h.Advance(CurtainController.LockRetryInterval);
        h.C.CloseRequested(h.Now);
        Assert.Equal(2, h.Journal.Kinds.Length);
    }

    [Fact]
    public void FocusLost_WritesTheForegroundApp_AskedOnlyWhenItLocks()
    {
        var h = new ControllerHarness();
        h.SettleActive();
        int asked = 0;
        Func<string?> app = () => { asked++; return "Teams.exe"; };
        h.C.ForegroundSample(false, h.Now, app);
        h.Advance(100);
        h.C.ForegroundSample(false, h.Now, app);
        Assert.Equal(0, asked);   // still debouncing
        h.Advance(CurtainController.FocusLossConfirm);
        h.C.ForegroundSample(false, h.Now, app);

        Assert.Equal(1, asked);
        Assert.Equal((AwayKinds.FocusLost, AwayKinds.Locked, "Teams.exe"), h.Journal.Events.Single());
    }

    [Fact]
    public void FocusLost_AnAppLookupThatThrows_StillLocksAndWrites()
    {
        var h = new ControllerHarness();
        h.SettleActive();
        h.C.ForegroundSample(false, h.Now, () => throw new InvalidOperationException());
        h.Advance(CurtainController.FocusLossConfirm + TimeSpan.FromMilliseconds(50));
        h.C.ForegroundSample(false, h.Now, () => throw new InvalidOperationException());
        Assert.Equal(new[] { "focus lost" }, h.Lock.Reasons);
        Assert.Null(h.Journal.Events.Single().App);
    }

    [Fact]
    public void SessionLock_WritesWindowsLocked_OnceOnly()
    {
        var h = new ControllerHarness();
        h.SettleActive();
        h.C.SessionLocked();
        h.C.SessionLocked();
        Assert.Equal(new[] { AwayKinds.WindowsLocked }, h.Journal.Kinds);
    }

    [Fact]
    public void Crash_And_Hang_AreWrittenByTheCurtain()
    {
        var crash = new ControllerHarness();
        crash.C.FatalError("boom");
        Assert.Equal(new[] { AwayKinds.Crashed }, crash.Journal.Kinds);

        var hang = new ControllerHarness();
        hang.C.Hung();
        Assert.Equal(new[] { AwayKinds.Hung }, hang.Journal.Kinds);
    }

    [Fact]
    public void NothingIsWrittenAfterExit()
    {
        var h = new ControllerHarness();
        h.SettleActive();
        h.C.PasswordSubmitted(true, h.Now);
        h.C.Cancelled();
        h.C.AccessOpened();
        h.C.PasswordSubmitted(false, h.Now);
        h.C.SessionLocked();
        Assert.Equal(new[] { AwayKinds.UnlockedWithSecret }, h.Journal.Kinds);
    }

    [Fact]
    public void NoJournal_IsFine()
    {
        var c = new CurtainController(new FakeLock(), _ => { }, DateTime.UtcNow);
        c.Cancelled();
        c.PasswordSubmitted(false, DateTime.UtcNow);
    }
}
