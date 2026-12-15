using Xunit;

namespace AttractorLock.Tests;

/// <summary>The controller's rules for a Windows Hello check: every outcome, the deadline and the focus exception.</summary>
public class HelloControllerTests
{
    private static ControllerHarness Started()
    {
        var h = new ControllerHarness();
        h.SettleActive();
        Assert.True(h.C.HelloStarted(h.Now));
        Assert.True(h.C.HelloPending);
        return h;
    }

    [Fact]
    public void Verified_ExitsCleanlyWithoutLocking()
    {
        var h = Started();
        h.C.HelloFinished(HelloOutcome.Verified, h.Now);
        Assert.Equal(new[] { ExitCodes.Clean }, h.Exits);
        Assert.Empty(h.Lock.Reasons);
        Assert.Contains((AwayKinds.UnlockedWithSecret, (string?)AwayKinds.ByWindowsHello, (string?)null), h.Journal.Events);
    }

    [Fact]
    public void Canceled_StaysUpAndThePasswordStillWorks()
    {
        var h = Started();
        h.C.HelloFinished(HelloOutcome.Canceled, h.Now);
        Assert.False(h.C.HelloPending);
        Assert.Empty(h.Exits);
        Assert.Empty(h.Lock.Reasons);
        Assert.Equal(new[] { AwayKinds.HelloCancelled }, h.Journal.Kinds);

        h.C.PasswordSubmitted(true, h.Now);
        Assert.Equal(new[] { ExitCodes.Clean }, h.Exits);
    }

    [Fact]
    public void Unavailable_StaysUpAndRecordsNothing()
    {
        var h = Started();
        h.C.HelloFinished(HelloOutcome.Unavailable, h.Now);
        Assert.False(h.C.HelloPending);
        Assert.Empty(h.Exits);
        Assert.Empty(h.Lock.Reasons);
        Assert.Empty(h.Journal.Events);
    }

    [Fact]
    public void Failed_LocksLikeAWrongCode()
    {
        var h = Started();
        h.C.HelloFinished(HelloOutcome.Failed, h.Now);
        Assert.Equal(new[] { "windows hello failed" }, h.Lock.Reasons);
        Assert.Equal(CurtainState.LockPending, h.C.State);
        Assert.Empty(h.Exits);
        Assert.Contains((AwayKinds.HelloFailed, (string?)AwayKinds.Locked, (string?)null), h.Journal.Events);
    }

    [Fact]
    public void Failed_IsNeverThrottled_EvenRightAfterAnotherLockAttempt()
    {
        var h = new ControllerHarness();
        h.SettleActive();
        h.Lock.Succeeds = false;                  // locking turned off by policy
        h.C.CloseRequested(h.Now);                // a lock attempt a moment ago
        Assert.True(h.C.HelloStarted(h.Now));
        h.C.HelloFinished(HelloOutcome.Failed, h.Advance(100));
        Assert.Equal(2, h.Lock.Reasons.Count);
        Assert.Contains((AwayKinds.HelloFailed, (string?)AwayKinds.LockRefused, (string?)null), h.Journal.Events);
        Assert.Equal(CurtainState.Active, h.C.State);   // still up; the password still works
    }

    [Fact]
    public void NoAnswerBeforeTheDeadline_Locks()
    {
        var h = Started();
        h.Advance(CurtainController.HelloTimeout - TimeSpan.FromMilliseconds(100));
        h.C.ForegroundSample(false, h.Now, foregroundIsHelloPrompt: true);
        Assert.Empty(h.Lock.Reasons);

        h.Advance(100);
        h.C.ForegroundSample(false, h.Now, foregroundIsHelloPrompt: true);
        Assert.Equal(new[] { "windows hello timed out" }, h.Lock.Reasons);
        Assert.False(h.C.HelloPending);
        Assert.Contains((AwayKinds.HelloTimedOut, (string?)AwayKinds.Locked, (string?)null), h.Journal.Events);
    }

    [Fact]
    public void AShorterDeadline_IsHonoured()
    {
        var h = new ControllerHarness(helloTimeout: TimeSpan.FromSeconds(2));
        h.SettleActive();
        h.C.HelloStarted(h.Now);
        h.Advance(2000);
        h.C.ForegroundSample(true, h.Now);
        Assert.Equal(new[] { "windows hello timed out" }, h.Lock.Reasons);
    }

    [Fact]
    public void AnAnswerAfterTheDeadline_IsIgnored()
    {
        var h = Started();
        h.Advance(CurtainController.HelloTimeout);
        h.C.ForegroundSample(true, h.Now);
        h.C.HelloFinished(HelloOutcome.Verified, h.Now);
        Assert.Empty(h.Exits);   // the late "yes" doesn't open the curtain
    }

    [Fact]
    public void ThePrompt_CountsAsOurs_OnlyDuringTheCheck()
    {
        var h = Started();
        for (int i = 0; i < 20; i++) h.C.ForegroundSample(false, h.Advance(100), foregroundIsHelloPrompt: true);
        Assert.Empty(h.Lock.Reasons);

        h.C.HelloFinished(HelloOutcome.Canceled, h.Now);
        h.C.ForegroundSample(false, h.Advance(100), foregroundIsHelloPrompt: true);
        h.C.ForegroundSample(false, h.Advance(300), foregroundIsHelloPrompt: true);
        Assert.Equal(new[] { "focus lost" }, h.Lock.Reasons);
    }

    [Fact]
    public void AnotherAppTakingFocusDuringTheCheck_StillLocks()
    {
        var h = Started();
        h.C.ForegroundSample(false, h.Advance(100), () => "notepad.exe");
        h.C.ForegroundSample(false, h.Advance(300), () => "notepad.exe");
        Assert.Equal(new[] { "focus lost" }, h.Lock.Reasons);
        Assert.Contains((AwayKinds.FocusLost, (string?)AwayKinds.Locked, (string?)"notepad.exe"), h.Journal.Events);
    }

    [Fact]
    public void ThePromptOutsideACheck_IsJustAnotherWindow()
    {
        var h = new ControllerHarness();
        h.SettleActive();
        h.C.ForegroundSample(false, h.Advance(100), foregroundIsHelloPrompt: true);
        h.C.ForegroundSample(false, h.Advance(300), foregroundIsHelloPrompt: true);
        Assert.Equal(new[] { "focus lost" }, h.Lock.Reasons);
    }

    [Fact]
    public void Abandoned_EndsTheCheckWithoutLocking()
    {
        var h = Started();
        h.C.HelloAbandoned();
        Assert.False(h.C.HelloPending);
        h.Advance(CurtainController.HelloTimeout + TimeSpan.FromSeconds(1));
        h.C.ForegroundSample(true, h.Now);
        h.C.HelloFinished(HelloOutcome.Verified, h.Now);
        Assert.Empty(h.Lock.Reasons);
        Assert.Empty(h.Exits);
        Assert.Empty(h.Journal.Events);
    }

    [Fact]
    public void NoCheckStarts_WhileALockIsUnderWayOrAfterExit()
    {
        var h = new ControllerHarness();
        h.SettleActive();
        h.C.PasswordSubmitted(false, h.Now);             // lock pending
        Assert.False(h.C.HelloStarted(h.Now));
        Assert.False(h.C.HelloPending);

        var e = new ControllerHarness();
        e.SettleActive();
        e.C.SessionLocked();
        Assert.False(e.C.HelloStarted(e.Now));
    }

    [Fact]
    public void WindowsLockingDuringTheCheck_ExitsAndALateAnswerChangesNothing()
    {
        var h = Started();
        h.C.SessionLocked();
        Assert.False(h.C.HelloPending);
        h.C.HelloFinished(HelloOutcome.Failed, h.Now);
        Assert.Empty(h.Lock.Reasons);
        Assert.Equal(new[] { ExitCodes.Clean }, h.Exits);
    }

    [Fact]
    public void Unavailable_IsRecordedWithTheReason()
    {
        var h = new ControllerHarness();
        h.C.HelloUnavailable(HelloAvailability.DeviceNotPresent);
        Assert.Contains((AwayKinds.HelloUnavailable, (string?)"DeviceNotPresent", (string?)null), h.Journal.Events);
    }
}

/// <summary>The keyboard hook and the focus guard share one rule for what counts as ours.</summary>
public class HelloForegroundRuleTests
{
    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, false, true)]
    [InlineData(false, false, false, false)]
    [InlineData(false, false, true, false)]   // the prompt outside a check: not ours
    [InlineData(false, true, false, false)]   // another app during a check: not ours
    [InlineData(false, true, true, true)]     // the prompt during a check: ours
    public void ForegroundAllowed(bool ours, bool pending, bool prompt, bool expected) =>
        Assert.Equal(expected, KeyFilter.ForegroundAllowed(ours, pending, prompt));

    [Fact]
    public void DuringACheck_ThePromptGetsTypedKeys_ButBlockedShortcutsStayBlocked()
    {
        var f = new KeyFilter();
        bool allowed = KeyFilter.ForegroundAllowed(false, helloPending: true, foregroundIsHelloPrompt: true);
        Assert.False(f.ShouldSwallow(0x31 /* '1' */, 0, true, allowed, false));
        Assert.True(f.ShouldSwallow(Native.VK_LWIN, 0, true, allowed, false));
        Assert.True(f.ShouldSwallow(Native.VK_TAB, Native.LLKHF_ALTDOWN, true, allowed, false));
        Assert.True(f.ShouldSwallow(Native.VK_ESCAPE, 0, true, allowed, false));
    }

    [Fact]
    public void AfterTheCheck_KeysToThePromptAreSwallowedAgain()
    {
        var f = new KeyFilter();
        bool allowed = KeyFilter.ForegroundAllowed(false, helloPending: false, foregroundIsHelloPrompt: true);
        Assert.True(f.ShouldSwallow(0x31, 0, true, allowed, false));
    }
}

public class HelloPromptTests
{
    private static readonly string Sys = Path.Combine(Path.GetTempPath(), "fake-windows", "System32");

    [Fact]
    public void TheBrokerInTheSystemFolder_IsThePrompt()
    {
        Assert.True(HelloPrompt.IsPromptImage(Path.Combine(Sys, "CredentialUIBroker.exe"), Sys));
        Assert.True(HelloPrompt.IsPromptImage(Path.Combine(Sys, "credentialuibroker.EXE"), Sys + Path.DirectorySeparatorChar));
    }

    [Theory]
    [InlineData("CredentialUIBroker.exe.exe")]
    [InlineData("notepad.exe")]
    [InlineData("CredentialUIBroker")]
    public void OtherProgramsInTheSystemFolder_AreNot(string name) =>
        Assert.False(HelloPrompt.IsPromptImage(Path.Combine(Sys, name), Sys));

    [Fact]
    public void TheSameNameElsewhere_IsNot()
    {
        string elsewhere = Path.Combine(Path.GetTempPath(), "Downloads");
        Assert.False(HelloPrompt.IsPromptImage(Path.Combine(elsewhere, "CredentialUIBroker.exe"), Sys));
        Assert.False(HelloPrompt.IsPromptImage(Path.Combine(Sys, "sub", "CredentialUIBroker.exe"), Sys));
        Assert.False(HelloPrompt.IsPromptImage(Path.Combine(Sys, "..", "CredentialUIBroker.exe"), Sys));
    }

    [Fact]
    public void UnknownPaths_AreNot()
    {
        Assert.False(HelloPrompt.IsPromptImage(null, Sys));
        Assert.False(HelloPrompt.IsPromptImage("", Sys));
        Assert.False(HelloPrompt.IsPromptImage(Path.Combine(Sys, "CredentialUIBroker.exe"), null));
    }
}

public class HelloVerifierChoiceTests
{
    private sealed class RealStandIn : IHelloVerifier
    {
        public Task<HelloAvailability> CheckAvailabilityAsync() => Task.FromResult(HelloAvailability.Available);
        public Task<HelloOutcome> VerifyAsync(IntPtr owner, string message, CancellationToken cancel) =>
            Task.FromResult(HelloOutcome.Canceled);
    }

    private static Func<string, string?> Env(string? fake, string? timeout = null) => name =>
        name == HelloVerifiers.FakeVar ? fake : name == HelloVerifiers.TimeoutVar ? timeout : null;

    [Theory]
    [InlineData("verified")]
    [InlineData("failed")]
    [InlineData("hang")]
    public void TheFake_CanNeverBeChosenInRealMode(string mode)
    {
        var real = new RealStandIn();
        Assert.Same(real, HelloVerifiers.Create(test: false, Env(mode), () => real));
    }

    [Fact]
    public void InTestMode_TheFakeIsChosenOnlyForAKnownMode()
    {
        var real = new RealStandIn();
        Assert.IsType<FakeHelloVerifier>(HelloVerifiers.Create(test: true, Env("Verified"), () => real));
        Assert.Same(real, HelloVerifiers.Create(test: true, Env("yes please"), () => real));
        Assert.Same(real, HelloVerifiers.Create(test: true, Env(null), () => real));
    }

    [Fact]
    public void TheShorterDeadline_IsForTestModeOnly_AndKeptInRange()
    {
        Assert.Equal(TimeSpan.FromSeconds(3), HelloVerifiers.Timeout(true, Env(null, "3000")));
        Assert.Equal(CurtainController.HelloTimeout, HelloVerifiers.Timeout(false, Env(null, "3000")));
        Assert.Equal(CurtainController.HelloTimeout, HelloVerifiers.Timeout(true, Env(null, "10")));
        Assert.Equal(CurtainController.HelloTimeout, HelloVerifiers.Timeout(true, Env(null, "999999")));
    }

    [Theory]
    [InlineData("verified", "Verified")]
    [InlineData("canceled", "Canceled")]
    [InlineData("failed", "Failed")]
    [InlineData("unavailable", "Unavailable")]
    public async Task TheFake_AnswersAsAsked(string mode, string expected)
    {
        Assert.True(FakeHelloVerifier.TryCreate(mode, out var fake));
        Assert.Equal(Enum.Parse<HelloOutcome>(expected), await fake.VerifyAsync(IntPtr.Zero, "x", CancellationToken.None));
    }

    [Fact]
    public async Task TheHangingFake_EndsOnlyWhenCancelled()
    {
        Assert.True(FakeHelloVerifier.TryCreate("hang", out var fake));
        using var cts = new CancellationTokenSource(300);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fake.VerifyAsync(IntPtr.Zero, "x", cts.Token));
    }

    [Fact]
    public async Task TheUnavailableFake_SaysSoBeforeAnyPrompt()
    {
        Assert.True(FakeHelloVerifier.TryCreate("unavailable", out var fake));
        Assert.Equal(HelloAvailability.NotConfiguredForUser, await fake.CheckAvailabilityAsync());
    }
}

public class HelloSettingsTests
{
    [Fact]
    public void HelloIsOffByDefault_AndTriedFirstOnceTurnedOn()
    {
        var s = new AppSettings().Normalize();
        Assert.False(s.WindowsHello!.Enabled);
        Assert.True(s.WindowsHello.TryFirst);
    }

    [Fact]
    public void AnOlderFileWithoutTheSection_GetsItOff()
    {
        var s = SettingsStore.Parse(System.Text.Encoding.UTF8.GetBytes("{\"Version\":1,\"Hotkey\":\"Ctrl+Break\"}"));
        Assert.NotNull(s);
        Assert.False(s!.WindowsHello!.Enabled);
    }

    [Fact]
    public void TheSection_RoundTrips()
    {
        var s = new AppSettings().Normalize();
        s.WindowsHello!.Enabled = true;
        s.WindowsHello.TryFirst = false;
        var back = SettingsStore.Parse(SettingsStore.Serialize(s))!;
        Assert.True(back.WindowsHello!.Enabled);
        Assert.False(back.WindowsHello.TryFirst);
    }
}

public class HelloSummaryTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 15, 14, 0, 0, TimeSpan.Zero);

    private static AwaySummary Summary(params (int Minute, string Kind, string? Detail)[] events)
    {
        var list = events.Select(e => new AwayEvent(T0.AddMinutes(e.Minute), "s", e.Kind, e.Detail)).ToList();
        return new AwaySummary(new AwaySession("s", list), t => t.ToString("HH:mm"));
    }

    [Fact]
    public void AFailedHelloCheck_IsTheHeadline_AndItsLockIsNotCountedTwice()
    {
        var s = Summary((0, AwayKinds.Covered, null), (5, AwayKinds.AccessOpened, null),
            (5, AwayKinds.HelloFailed, AwayKinds.Locked), (5, AwayKinds.WindowsLocked, null));
        Assert.Equal("While you were away (14:00 to 14:05): Windows Hello didn't recognise someone at 14:05, so Windows locked.", s.Headline);
    }

    [Fact]
    public void UnlockingWithHello_IsQuiet_AndSaysSoInTheTimeline()
    {
        var s = Summary((0, AwayKinds.Covered, null), (3, AwayKinds.AccessOpened, null),
            (3, AwayKinds.UnlockedWithSecret, AwayKinds.ByWindowsHello));
        Assert.False(s.SomethingHappened);
        Assert.Contains("14:03  Unlocked with Windows Hello", s.Timeline);
    }

    [Fact]
    public void ACancelledHelloCheck_CountsAsSomethingHappening()
    {
        var s = Summary((0, AwayKinds.Covered, null), (2, AwayKinds.AccessOpened, null), (2, AwayKinds.HelloCancelled, null),
            (2, AwayKinds.UnlockedWithSecret, null));
        Assert.True(s.SomethingHappened);
        Assert.Contains("someone cancelled Windows Hello at 14:02.", s.Headline);
    }

    [Fact]
    public void AnUnansweredPrompt_IsReported()
    {
        var s = Summary((0, AwayKinds.Covered, null), (1, AwayKinds.HelloTimedOut, AwayKinds.Locked), (1, AwayKinds.WindowsLocked, null));
        Assert.Contains("the Windows Hello prompt was left unanswered at 14:01, so Windows locked.", s.Headline);
        Assert.DoesNotContain("other thing", s.Headline);
    }

    [Fact]
    public void HelloNotAvailable_IsOnlyInTheTimeline()
    {
        var s = Summary((0, AwayKinds.Covered, null), (1, AwayKinds.HelloUnavailable, nameof(HelloAvailability.DeviceNotPresent)),
            (1, AwayKinds.UnlockedWithSecret, null));
        Assert.False(s.SomethingHappened);
        Assert.Contains("14:01  Windows Hello wasn't available (no face camera or fingerprint reader found)", s.Timeline);
    }
}
