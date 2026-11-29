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
/// The owner is never rate-limited, so a thief's wrong guesses can't lock them out. A suspended phone
/// can still be unlocked; a deactivated one can't.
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

        // Only an actual PIN check is rate-limited.
        if (phone.RegisteredTo == request.Actor.CharacterId || !phone.HasPin)
        {
            return new UnlockPhoneResult.Unlocked();
        }

        var now = timeProvider.GetUtcNow();
        var attempts = await attemptsRepository.FindAsync(request.PhoneId, cancellationToken) ?? new PhoneUnlockAttempts();

        // Before the PIN check, so a correct guess during a lockout is refused too.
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
