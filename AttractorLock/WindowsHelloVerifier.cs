using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.Security.Credentials.UI;

namespace AttractorLock;

/// <summary>
/// The real Windows Hello check, through Windows' UserConsentVerifier. The prompt is parented to
/// the curtain window whose Access button was clicked, so it opens in front of the topmost curtain
/// on the right monitor. This only asks Windows "is this the signed-in user?": it doesn't sign in
/// to Windows and doesn't touch any company sign-in (MFA) check.
/// </summary>
internal sealed class WindowsHelloVerifier : IHelloVerifier
{
    public async Task<HelloAvailability> CheckAvailabilityAsync()
    {
        try
        {
            var a = await UserConsentVerifier.CheckAvailabilityAsync();
            return a switch
            {
                UserConsentVerifierAvailability.Available => HelloAvailability.Available,
                UserConsentVerifierAvailability.DeviceNotPresent => HelloAvailability.DeviceNotPresent,
                UserConsentVerifierAvailability.NotConfiguredForUser => HelloAvailability.NotConfiguredForUser,
                UserConsentVerifierAvailability.DisabledByPolicy => HelloAvailability.DisabledByPolicy,
                UserConsentVerifierAvailability.DeviceBusy => HelloAvailability.DeviceBusy,
                _ => HelloAvailability.Unknown,
            };
        }
        catch (Exception ex)
        {
            CurtainLog.Write($"windows hello: availability check failed: {ex.GetType().Name}: {ex.Message}");
            return HelloAvailability.Unknown;
        }
    }

    public async Task<HelloOutcome> VerifyAsync(IntPtr owner, string message, CancellationToken cancel)
    {
        UserConsentVerificationResult result;
        try
        {
            var operation = UserConsentVerifierInterop.RequestVerificationForWindowAsync(owner, message);
            result = await operation.AsTask(cancel);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            CurtainLog.Write($"windows hello: prompt failed: {ex.GetType().Name}: {ex.Message}");
            return HelloOutcome.Unavailable;
        }
        return result switch
        {
            UserConsentVerificationResult.Verified => HelloOutcome.Verified,
            UserConsentVerificationResult.Canceled => HelloOutcome.Canceled,
            UserConsentVerificationResult.RetriesExhausted => HelloOutcome.Failed,
            _ => HelloOutcome.Unavailable,   // DeviceNotPresent, NotConfiguredForUser, DisabledByPolicy, DeviceBusy
        };
    }
}
