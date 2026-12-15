using System;

namespace AttractorLock;

internal enum IdleDecision
{
    None,
    /// <summary>Show the "covering in 15 seconds" balloon.</summary>
    Warn,
    /// <summary>Launch the curtain.</summary>
    Cover,
}

/// <summary>How auto-cover is set up for this evaluation.</summary>
internal readonly record struct IdleConfig(bool Enabled, TimeSpan Threshold, bool Warn, TimeSpan WarningLead);

/// <summary>
/// Things that hold auto-cover back. Any of them pauses the countdown, and when they clear the
/// countdown starts again from zero, so a cover always needs a full idle period (and the warning)
/// after, for example, a video ends or the curtain closes.
/// </summary>
internal readonly record struct IdleConditions(
    bool CurtainUp = false,
    bool SessionLocked = false,
    bool RemoteSession = false,
    bool DialogOpen = false,
    bool UserPaused = false,
    bool ScreenBusy = false)
{
    public bool AnyPause => CurtainUp || SessionLocked || RemoteSession || DialogOpen || UserPaused || ScreenBusy;
}

/// <summary>
/// Decides when auto-cover warns and covers. Pure logic with no Win32 or timers, the same split as
/// <see cref="CurtainController"/>, so every rule is unit-tested with a fake clock. Times are
/// monotonic (time since an arbitrary start), never wall-clock, so clock changes can't trigger it.
/// Auto-cover only ever covers; nothing here can remove a curtain.
/// </summary>
internal sealed class IdlePolicy
{
    public static readonly TimeSpan DefaultWarningLead = TimeSpan.FromSeconds(15);

    private TimeSpan _floor;          // idle time counts from here at the earliest
    private TimeSpan? _warnedAt;

    public IdlePolicy(TimeSpan now) => _floor = now;

    /// <summary>
    /// Starts the countdown again from now: at start, after a curtain closes, after resume from sleep,
    /// after a Windows unlock and after a settings change. The input clock can lag behind those events.
    /// </summary>
    public void Restart(TimeSpan now)
    {
        _floor = now;
        _warnedAt = null;
    }

    public bool Warned => _warnedAt is not null;

    /// <param name="now">Monotonic time now.</param>
    /// <param name="idleFor">Time since the last keyboard or mouse input, as Windows reports it.</param>
    public IdleDecision Evaluate(TimeSpan now, TimeSpan idleFor, IdleConfig config, IdleConditions conditions)
    {
        if (!config.Enabled || conditions.AnyPause)
        {
            Restart(now);
            return IdleDecision.None;
        }

        // Never count further back than the last restart.
        TimeSpan sinceFloor = now - _floor;
        TimeSpan idle = idleFor < sinceFloor ? idleFor : sinceFloor;
        if (idle < TimeSpan.Zero) idle = TimeSpan.Zero;

        TimeSpan lead = config.Warn ? config.WarningLead : TimeSpan.Zero;
        if (lead > config.Threshold) lead = config.Threshold;
        TimeSpan warnAt = config.Threshold - lead;

        if (idle < warnAt)
        {
            _warnedAt = null;   // there was input since the warning: it's cancelled
            return IdleDecision.None;
        }

        if (config.Warn && _warnedAt is null)
        {
            _warnedAt = now;
            return IdleDecision.Warn;
        }

        // With the warning on, cover only once the whole warning period has passed since it was
        // shown, even if a tick was late, so nobody gets less notice than promised.
        bool warnedLongEnough = !config.Warn || now - _warnedAt!.Value >= lead;
        if (idle >= config.Threshold && warnedLongEnough)
        {
            Restart(now);
            return IdleDecision.Cover;
        }
        return IdleDecision.None;
    }

    /// <summary>
    /// Time since the last input from GetLastInputInfo's tick count and GetTickCount, both 32-bit
    /// milliseconds that wrap every 49.7 days. Unsigned subtraction keeps the answer right across the wrap.
    /// </summary>
    public static TimeSpan IdleSince(uint lastInputTick, uint nowTick) =>
        TimeSpan.FromMilliseconds(unchecked(nowTick - lastInputTick));
}

/// <summary>
/// The advice Settings shows when Windows would lock the PC before auto-cover gets a chance.
/// </summary>
internal static class IdleAdvice
{
    /// <param name="windowsLockSeconds">When Windows locks after inactivity (secure screen saver or
    /// the machine inactivity limit), or null when it doesn't.</param>
    public static string? WindowsLocksFirst(int? windowsLockSeconds, int minutes)
    {
        if (windowsLockSeconds is not > 0) return null;
        int seconds = windowsLockSeconds.Value;
        if (minutes * 60 < seconds) return null;
        string when = seconds % 60 == 0
            ? $"{seconds / 60} minute{(seconds / 60 == 1 ? "" : "s")}"
            : $"{seconds} seconds";
        return $"Windows locks this PC after {when} of inactivity, so set this shorter to get the curtain instead.";
    }
}
