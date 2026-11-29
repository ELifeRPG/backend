namespace ELifeRPG.Phone.Domain.Devices;

/// <summary>
/// Counted per phone, not per character, so switching characters buys no extra guesses. The store
/// forgets it <see cref="Cooldown"/> after the last write.
/// </summary>
public class PhoneUnlockAttempts
{
    public const int MaxFailures = 5;

    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(30);

    public int Failures { get; set; }

    public DateTimeOffset? LockedUntil { get; set; }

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
