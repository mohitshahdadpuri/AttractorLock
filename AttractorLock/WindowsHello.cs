using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace AttractorLock;

/// <summary>What a Windows Hello check came to, mapped onto what the curtain does.</summary>
internal enum HelloOutcome
{
    /// <summary>Your face, fingerprint or Windows Hello PIN: the curtain exits, like the right password.</summary>
    Verified,
    /// <summary>The prompt was cancelled: the curtain stays up and the password box opens.</summary>
    Canceled,
    /// <summary>Too many failed tries: Windows locks, like a wrong code.</summary>
    Failed,
    /// <summary>No sensor, busy, not set up or turned off by policy: the password box opens.</summary>
    Unavailable,
}

/// <summary>Whether Windows Hello can be used right now. The names match Windows' own.</summary>
internal enum HelloAvailability
{
    Available,
    DeviceNotPresent,
    NotConfiguredForUser,
    DisabledByPolicy,
    DeviceBusy,
    Unknown,
}

/// <summary>Asks Windows Hello. The real one is <see cref="WindowsHelloVerifier"/>.</summary>
internal interface IHelloVerifier
{
    Task<HelloAvailability> CheckAvailabilityAsync();

    /// <summary>
    /// Shows the prompt over <paramref name="owner"/> (a curtain window) and waits for the answer.
    /// Cancelling the token closes the prompt and ends with <see cref="OperationCanceledException"/>.
    /// Never returns a "yes" for anything but a real verification.
    /// </summary>
    Task<HelloOutcome> VerifyAsync(IntPtr owner, string message, CancellationToken cancel);
}

/// <summary>Plain words for the Settings window, the curtain log and the away report.</summary>
internal static class HelloText
{
    public static string Availability(HelloAvailability a) => a switch
    {
        HelloAvailability.Available => "ready to use",
        HelloAvailability.DeviceNotPresent => "no face camera or fingerprint reader found",
        HelloAvailability.NotConfiguredForUser => "not set up for you yet (Settings > Accounts > Sign-in options)",
        HelloAvailability.DisabledByPolicy => "turned off by your organisation",
        HelloAvailability.DeviceBusy => "the camera or reader is busy",
        _ => "couldn't be checked",
    };

    /// <summary>For journal details, which store the enum name.</summary>
    public static string Availability(string name) =>
        Enum.TryParse<HelloAvailability>(name, ignoreCase: false, out var a) ? Availability(a) : "couldn't be checked";
}

/// <summary>
/// Picks the verifier. A fake can only be chosen in test mode, through
/// ATTRACTORLOCK_TEST_FAKE_HELLO = verified | canceled | failed | unavailable | hang.
/// In real mode the variable is ignored, whatever it says.
/// </summary>
internal static class HelloVerifiers
{
    public const string FakeVar = "ATTRACTORLOCK_TEST_FAKE_HELLO";
    public const string TimeoutVar = "ATTRACTORLOCK_TEST_HELLO_TIMEOUT_MS";

    public static IHelloVerifier Create(bool test, Func<string, string?> getEnv, Func<IHelloVerifier> real)
    {
        if (test && FakeHelloVerifier.TryCreate(getEnv(FakeVar), out var fake)) return fake;
        return real();
    }

    /// <summary>How long the Hello prompt may stay up. Test mode can shorten it (1 to 60 seconds).</summary>
    public static TimeSpan Timeout(bool test, Func<string, string?> getEnv)
    {
        if (test && int.TryParse(getEnv(TimeoutVar), out int ms) && ms >= 1000 && ms <= 60_000)
            return TimeSpan.FromMilliseconds(ms);
        return CurtainController.HelloTimeout;
    }
}

/// <summary>Test mode only: answers like Windows Hello would, without a camera.</summary>
internal sealed class FakeHelloVerifier : IHelloVerifier
{
    private static readonly TimeSpan AnswerDelay = TimeSpan.FromMilliseconds(400);

    public string Mode { get; }

    private FakeHelloVerifier(string mode) => Mode = mode;

    public static bool TryCreate(string? mode, out FakeHelloVerifier fake)
    {
        string m = (mode ?? "").Trim().ToLowerInvariant();
        fake = new FakeHelloVerifier(m);
        return m is "verified" or "canceled" or "failed" or "unavailable" or "hang";
    }

    public Task<HelloAvailability> CheckAvailabilityAsync() =>
        Task.FromResult(Mode == "unavailable" ? HelloAvailability.NotConfiguredForUser : HelloAvailability.Available);

    public async Task<HelloOutcome> VerifyAsync(IntPtr owner, string message, CancellationToken cancel)
    {
        if (Mode == "hang")
        {
            await Task.Delay(Timeout.Infinite, cancel);
            throw new OperationCanceledException(cancel);
        }
        await Task.Delay(AnswerDelay, cancel);
        return Mode switch
        {
            "verified" => HelloOutcome.Verified,
            "failed" => HelloOutcome.Failed,
            "unavailable" => HelloOutcome.Unavailable,
            _ => HelloOutcome.Canceled,
        };
    }
}

/// <summary>
/// Recognises the Windows process that draws the Hello prompt, so the focus guard and the keyboard
/// hook can let it through while (and only while) a Hello check is under way. Checked by the full
/// image path in the Windows system folder, never by window title, which any app can set.
/// </summary>
internal static class HelloPrompt
{
    /// <summary>The prompt's host on Windows 10 2004 and later, including Windows 11.</summary>
    public static readonly IReadOnlyCollection<string> ImageNames = new[] { "CredentialUIBroker.exe" };

    public static bool IsPromptImage(string? fullPath, string? systemDirectory)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || string.IsNullOrWhiteSpace(systemDirectory)) return false;
        try
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(fullPath)) ?? "";
            string sys = Path.GetFullPath(systemDirectory).TrimEnd('\\', '/');
            if (!string.Equals(dir.TrimEnd('\\', '/'), sys, StringComparison.OrdinalIgnoreCase)) return false;
            string name = Path.GetFileName(fullPath);
            foreach (var n in ImageNames)
                if (string.Equals(name, n, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        catch (Exception) { return false; }
    }
}
