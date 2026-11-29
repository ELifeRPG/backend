using ELifeRPG.Phone.Application.Common;
using ELifeRPG.Phone.Domain.Devices.Events;
using ELifeRPG.Phone.Domain.Exceptions;

namespace ELifeRPG.Phone.Application.Devices;

public union RemovePinResult(
    RemovePinResult.Removed,
    RemovePinResult.PhoneNotFound,
    RemovePinResult.NotAuthorized,
    RemovePinResult.PhoneDeactivated)
{
    public record Removed;

    public record PhoneNotFound;

    public record NotAuthorized;

    public record PhoneDeactivated;
}

/// <summary>
/// Takes the PIN off, leaving the phone open to whoever holds it, and marks it as set up — this is
/// also how an owner chooses "no PIN" on first launch. The same gate as <see cref="ChangePinCommand"/>.
/// Removing a PIN that is already gone is not an error, so a retried request still gets a success.
/// </summary>
public sealed record RemovePinCommand(PhoneDeviceId PhoneId, PhoneActor Actor) : IRequest<RemovePinResult>;

public sealed class RemovePinHandler(IPhoneDeviceRepository phoneRepository)
    : IRequestHandler<RemovePinCommand, RemovePinResult>
{
    public async ValueTask<RemovePinResult> Handle(RemovePinCommand request, CancellationToken cancellationToken)
    {
        var phone = await phoneRepository.FindByIdAsync(request.PhoneId, cancellationToken);
        if (phone is null)
        {
            return new RemovePinResult.PhoneNotFound();
        }

        PhonePinRemoved? removed;
        try
        {
            removed = phone.RemovePin(request.Actor);
        }
        catch (PhoneNotAuthorizedException)
        {
            return new RemovePinResult.NotAuthorized();
        }
        catch (PhoneDeactivatedException)
        {
            return new RemovePinResult.PhoneDeactivated();
        }

        if (removed is not null)
        {
            phoneRepository.Append(request.PhoneId, removed);
            await phoneRepository.SaveChangesAsync(cancellationToken);
        }

        return new RemovePinResult.Removed();
    }
}
