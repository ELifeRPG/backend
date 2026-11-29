using ELifeRPG.Phone.Domain.Devices;
using Xunit;

namespace ELifeRPG.Phone.Domain.UnitTests;

public class PhoneUnlockAttemptsTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Fresh_IsNotLockedOut()
    {
        Assert.Null(new PhoneUnlockAttempts().RemainingLockout(Now));
    }

    [Fact]
    public void FailuresBelowTheLimit_DoNotLockOut()
    {
        var attempts = new PhoneUnlockAttempts();

        for (var i = 0; i < PhoneUnlockAttempts.MaxFailures - 1; i++)
        {
            attempts.RecordFailure(Now);
        }

        Assert.Null(attempts.RemainingLockout(Now));
    }

    [Fact]
    public void TheLastAllowedFailure_LocksOutForTheCooldown()
    {
        var attempts = new PhoneUnlockAttempts();

        for (var i = 0; i < PhoneUnlockAttempts.MaxFailures; i++)
        {
            attempts.RecordFailure(Now);
        }

        Assert.Equal(PhoneUnlockAttempts.Cooldown, attempts.RemainingLockout(Now));
        Assert.Equal(TimeSpan.FromSeconds(10), attempts.RemainingLockout(Now + PhoneUnlockAttempts.Cooldown - TimeSpan.FromSeconds(10)));
        Assert.Null(attempts.RemainingLockout(Now + PhoneUnlockAttempts.Cooldown));
    }

    [Fact]
    public void AfterALockout_TheCountStartsAgain()
    {
        // A lockout spends the failures that caused it, so the first wrong guess after it ends does
        // not lock the phone straight back up.
        var attempts = new PhoneUnlockAttempts();
        for (var i = 0; i < PhoneUnlockAttempts.MaxFailures; i++)
        {
            attempts.RecordFailure(Now);
        }

        var later = Now + PhoneUnlockAttempts.Cooldown;
        attempts.RecordFailure(later);

        Assert.Null(attempts.RemainingLockout(later));
        Assert.Equal(1, attempts.Failures);
    }
}
