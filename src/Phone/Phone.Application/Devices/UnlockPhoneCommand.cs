using ELifeRPG.Phone.Application.Common;

namespace ELifeRPG.Phone.Application.Devices;

public union UnlockPhoneResult(
    UnlockPhoneResult.Unlocked,
    UnlockPhoneResult.WrongPin,
    UnlockPhoneResult.TooManyAttempts,
    UnlockPhoneResult.PhoneNotFound,
    UnlockPhoneResult.PhoneDeactivated)
{
    public record Unlocked;

    public record WrongPin;

    public record TooManyAttempts(TimeSpan RetryAfter);

    public record PhoneNotFound;

    public record PhoneDeactivated;
}

/// <summary>
/// The lock screen's check, so a phone restored after a gameserver restart can be unlocked without
/// the gameserver holding a copy of its PIN. The same rule as every other action on the phone —
/// <see cref="PhoneDevice.Unlock"/> — plus a bound on wrong guesses that lives here, on the backend,
/// so it survives the gameserver restarting too.
///
/// The owner always passes and is never counted: they can reset the PIN anyway, so a lockout could
/// not protect anything from them, and counting them would let a thief lock the owner out of their
/// own phone. A phone with no PIN always opens, lockout or not. A suspended phone can still be unlocked — suspension stops what the phone does, not
/// whether its screen opens — but a deactivated one is gone.
/// </summary>
public sealed record UnlockPhoneCommand(PhoneDeviceId PhoneId, PhoneActor Actor) : IRequest<UnlockPhoneResult>;

public sealed class UnlockPhoneHandler(
    IPhoneDeviceRepository phoneRepository,
    IPhoneUnlockAttemptsRepository attemptsRepository,
    TimeProvider timeProvider)
    : IRequestHandler<UnlockPhoneCommand, UnlockPhoneResult>
{
    public async ValueTask<UnlockPhoneResult> Handle(UnlockPhoneCommand request, CancellationToken cancellationToken)
    {
        var phone = await phoneRepository.FindByIdAsync(request.PhoneId, cancellationToken);
        if (phone is null)
        {
            return new UnlockPhoneResult.PhoneNotFound();
        }

        if (phone.Status == PhoneStatus.Deactivated)
        {
            return new UnlockPhoneResult.PhoneDeactivated();
        }

        // The limiter bounds guessing a PIN, so it only applies when a PIN is actually being checked:
        // the owner needs none, and a phone without one has nothing to guess — even if a lockout from
        // guessing the old PIN is still running.
        if (phone.RegisteredTo == request.Actor.CharacterId || !phone.HasPin)
        {
            return new UnlockPhoneResult.Unlocked();
        }

        var now = timeProvider.GetUtcNow();
        var attempts = await attemptsRepository.FindAsync(request.PhoneId, cancellationToken) ?? new PhoneUnlockAttempts();

        // Checked before the PIN, so a correct guess during the lockout is refused like any other.
        if (attempts.RemainingLockout(now) is { } retryAfter)
        {
            return new UnlockPhoneResult.TooManyAttempts(retryAfter);
        }

        if (phone.Unlock(request.Actor))
        {
            if (attempts.Failures > 0)
            {
                await attemptsRepository.ClearAsync(request.PhoneId, cancellationToken);
            }

            return new UnlockPhoneResult.Unlocked();
        }

        attempts.RecordFailure(now);
        await attemptsRepository.StoreAsync(request.PhoneId, attempts, cancellationToken);

        return new UnlockPhoneResult.WrongPin();
    }
}
