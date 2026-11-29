namespace ELifeRPG.Phone.Domain.Devices;

/// <summary>
/// Failed unlock attempts on one phone, bounding how fast someone else's PIN can be guessed from the
/// lock screen: <see cref="MaxFailures"/> wrong PINs lock the phone for <see cref="Cooldown"/>.
///
/// Throwaway throttling state, like <see cref="PhoneSendWindow"/>, but kept in the distributed cache
/// rather than Postgres: it is written on every wrong guess and expires on its own. The store forgets
/// it <see cref="Cooldown"/> after the last write, so failures that far apart never add up, and a
/// lockout ends when the entry does.
///
/// Counted per phone rather than per character, so switching characters does not buy more guesses.
/// The owner is never counted — see <c>UnlockPhoneHandler</c>.
/// </summary>
public class PhoneUnlockAttempts
{
    public const int MaxFailures = 5;

    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(30);

    public int Failures { get; set; }

    public DateTimeOffset? LockedUntil { get; set; }

    /// <summary>How long the phone stays locked out, or null when it is not.</summary>
    public TimeSpan? RemainingLockout(DateTimeOffset now) =>
        LockedUntil is { } until && until > now ? until - now : null;

    public void RecordFailure(DateTimeOffset now)
    {
        Failures++;

        if (Failures >= MaxFailures)
        {
            Failures = 0;
            LockedUntil = now + Cooldown;
        }
    }
}
