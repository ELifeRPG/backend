using System.Globalization;
using ELifeRPG.Phone.Api.Common;
using ELifeRPG.Phone.Api.Devices;
using ELifeRPG.Phone.Application.Devices;
using ELifeRPG.Phone.Domain.Devices;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

// ReSharper disable once CheckNamespace
namespace Microsoft.AspNetCore.Builder;

public static partial class PhoneModule
{
    private static void MapDevices(RouteGroupBuilder group)
    {
        group.MapPost("phones", async (
                [FromBody] ProvisionPhoneRequestDto request,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                var result = await mediator.Send(request.ToCommand(), cancellationToken);

                return result switch
                {
                    ProvisionPhoneResult.Provisioned provisioned => Results.Ok(
                        new ProvisionPhoneResponseDto(provisioned.PhoneId.Value, provisioned.Number.Value)),
                    ProvisionPhoneResult.InvalidPin invalid => Results.Problem(
                        title: invalid.Reason, statusCode: StatusCodes.Status400BadRequest),
                    ProvisionPhoneResult.NumberExhausted => Results.Problem(
                        title: "Could not allocate a free phone number", statusCode: StatusCodes.Status503ServiceUnavailable),
                };
            })
            .RequireAuthorization(ProvisionPolicy)
            .Produces<ProvisionPhoneResponseDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .WithName("ProvisionPhone")
            .WithDescription("Provisions a phone with a fresh number, registered to a character. The PIN is optional: without one the phone starts with no PIN (hasPin false), and every new phone starts with setupCompleted false. Ships powered off, with its system apps installed.");

        group.MapGet("characters/{characterId:guid}/phones", async (
                Guid characterId, IMediator mediator, CancellationToken cancellationToken) =>
            {
                var phones = await mediator.Send(new CharacterPhonesQuery(new CharacterId(characterId)), cancellationToken);
                return Results.Ok(phones.Select(PhoneDto.Create));
            })
            .RequireAuthorization(ReadPolicy)
            .Produces<IEnumerable<PhoneDto>>()
            .WithName("ListCharacterPhones")
            .WithDescription("Lists the phones registered to a character. A character may hold several, each with its own number.");

        group.MapGet("phones/{phoneId:guid}", async (
                Guid phoneId, IMediator mediator, CancellationToken cancellationToken) =>
            {
                var result = await mediator.Send(new PhoneDeviceLookupQuery(new PhoneDeviceId(phoneId)), cancellationToken);

                return result switch
                {
                    PhoneDeviceLookupResult.Found found => Results.Ok(PhoneDto.Create(found.Phone, found.Preferences)),
                    PhoneDeviceLookupResult.NotFound => Results.Problem(
                        title: "Phone not found", statusCode: StatusCodes.Status404NotFound),
                };
            })
            .RequireAuthorization(ReadPolicy)
            .Produces<PhoneDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetPhone")
            .WithDescription("Gets a phone, including its number, status, blocklist and preferences, whether it has a PIN, and whether it has been set up. Never the PIN itself.");

        group.MapGet("phones/{phoneId:guid}/preferences", async (
                Guid phoneId, IMediator mediator, CancellationToken cancellationToken) =>
            {
                var result = await mediator.Send(new PhoneDeviceLookupQuery(new PhoneDeviceId(phoneId)), cancellationToken);

                return result switch
                {
                    PhoneDeviceLookupResult.Found found => Results.Ok(PhonePreferencesDto.Create(found.Preferences)),
                    PhoneDeviceLookupResult.NotFound => Results.Problem(
                        title: "Phone not found", statusCode: StatusCodes.Status404NotFound),
                };
            })
            .RequireAuthorization(ReadPolicy)
            .Produces<PhonePreferencesDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetPhonePreferences")
            .WithDescription("Gets a phone's home screen layout, wallpaper and Do Not Disturb. Empty values mean the mod's defaults.");

        group.MapPatch("phones/{phoneId:guid}/preferences", async (
                Guid phoneId,
                [FromBody] UpdatePhonePreferencesRequestDto request,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                var result = await mediator.Send(request.ToCommand(new PhoneDeviceId(phoneId)), cancellationToken);

                return result switch
                {
                    UpdatePhonePreferencesResult.Updated updated => Results.Ok(PhonePreferencesDto.Create(updated.Preferences)),
                    UpdatePhonePreferencesResult.Invalid invalid => Results.Problem(
                        title: invalid.Reason, statusCode: StatusCodes.Status400BadRequest),
                    UpdatePhonePreferencesResult.PhoneNotFound => Results.Problem(
                        title: "Phone not found", statusCode: StatusCodes.Status404NotFound),
                    UpdatePhonePreferencesResult.NotAuthorized => NotAuthorized(),
                    UpdatePhonePreferencesResult.PhoneDeactivated => Results.Problem(
                        title: "Phone has been deactivated", statusCode: StatusCodes.Status410Gone),
                };
            })
            .RequireAuthorization(WritePolicy)
            .Produces<PhonePreferencesDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status410Gone)
            .WithName("UpdatePhonePreferences")
            .WithDescription("Partially updates a phone's preferences; omitted fields are left unchanged. homeLayout (at most 1024 characters) and layoutVersion must be sent together. Takes the owner, or the PIN from whoever else is holding the phone.");

        group.MapPost("phones/{phoneId:guid}/power", async (
                Guid phoneId,
                [FromBody] SetPhonePowerRequestDto request,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                var result = await mediator.Send(
                    new SetPhonePowerCommand(new PhoneDeviceId(phoneId), request.ToActor(), request.IsPoweredOn),
                    cancellationToken);

                return result switch
                {
                    SetPhonePowerResult.PowerChanged changed => Results.Ok(new SetPhonePowerResponseDto(changed.IsPoweredOn)),
                    // Not an error: a bridge retrying after a dropped response is ordinary.
                    SetPhonePowerResult.AlreadyInState already => Results.Ok(new SetPhonePowerResponseDto(already.IsPoweredOn)),
                    SetPhonePowerResult.PhoneNotFound => Results.Problem(
                        title: "Phone not found", statusCode: StatusCodes.Status404NotFound),
                    SetPhonePowerResult.NotAuthorized => NotAuthorized(),
                };
            })
            .RequireAuthorization(WritePolicy)
            .Produces<SetPhonePowerResponseDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("SetPhonePower")
            .WithDescription("Powers a phone on or off. Powering on delivers anything queued for its number.");

        group.MapPost("phones/{phoneId:guid}/pin", async (
                Guid phoneId,
                [FromBody] ChangePinRequestDto request,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                var result = await mediator.Send(
                    new ChangePinCommand(new PhoneDeviceId(phoneId), request.ToActor(), request.NewPin),
                    cancellationToken);

                return result switch
                {
                    ChangePinResult.Changed => Results.NoContent(),
                    ChangePinResult.InvalidPin invalid => Results.Problem(
                        title: invalid.Reason, statusCode: StatusCodes.Status400BadRequest),
                    ChangePinResult.PhoneNotFound => Results.Problem(
                        title: "Phone not found", statusCode: StatusCodes.Status404NotFound),
                    ChangePinResult.NotAuthorized => NotAuthorized(),
                    ChangePinResult.PhoneDeactivated => Results.Problem(
                        title: "Phone has been deactivated", statusCode: StatusCodes.Status410Gone),
                };
            })
            .RequireAuthorization(WritePolicy)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status410Gone)
            .WithName("ChangePhonePin")
            .WithDescription("Sets a new PIN and marks the phone as set up. Takes the owner (no current PIN needed), or the current PIN from whoever else is holding the phone; anyone may set one on a phone with no PIN.");

        group.MapDelete("phones/{phoneId:guid}/pin", async (
                Guid phoneId,
                [FromQuery] Guid characterId,
                [FromQuery] string? pin,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                var result = await mediator.Send(
                    new RemovePinCommand(new PhoneDeviceId(phoneId), new PhoneActor(new CharacterId(characterId), pin)),
                    cancellationToken);

                return result switch
                {
                    RemovePinResult.Removed => Results.NoContent(),
                    RemovePinResult.PhoneNotFound => Results.Problem(
                        title: "Phone not found", statusCode: StatusCodes.Status404NotFound),
                    RemovePinResult.NotAuthorized => NotAuthorized(),
                    RemovePinResult.PhoneDeactivated => Results.Problem(
                        title: "Phone has been deactivated", statusCode: StatusCodes.Status410Gone),
                };
            })
            .RequireAuthorization(WritePolicy)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status410Gone)
            .WithName("RemovePhonePin")
            .WithDescription("Removes the PIN, leaving the phone open to whoever holds it, and marks it as set up. Same gate as changing the PIN. Idempotent.");

        group.MapPost("phones/{phoneId:guid}/unlock", async (
                Guid phoneId,
                [FromBody] UnlockPhoneRequestDto request,
                IMediator mediator,
                HttpResponse response,
                CancellationToken cancellationToken) =>
            {
                var result = await mediator.Send(
                    new UnlockPhoneCommand(new PhoneDeviceId(phoneId), request.ToActor()),
                    cancellationToken);

                return result switch
                {
                    UnlockPhoneResult.Unlocked => Results.NoContent(),
                    UnlockPhoneResult.WrongPin => Results.Problem(
                        title: "Wrong PIN", statusCode: StatusCodes.Status403Forbidden),
                    UnlockPhoneResult.TooManyAttempts tooMany => TooManyUnlockAttempts(response, tooMany.RetryAfter),
                    UnlockPhoneResult.PhoneNotFound => Results.Problem(
                        title: "Phone not found", statusCode: StatusCodes.Status404NotFound),
                    UnlockPhoneResult.PhoneDeactivated => Results.Problem(
                        title: "Phone has been deactivated", statusCode: StatusCodes.Status410Gone),
                };
            })
            .RequireAuthorization(WritePolicy)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status410Gone)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("UnlockPhone")
            .WithDescription($"Checks a PIN typed on the lock screen. 204 if the phone opens: always for its owner, always when it has no PIN, otherwise only with the right PIN (403). After {PhoneUnlockAttempts.MaxFailures} wrong PINs the phone refuses every non-owner attempt for {PhoneUnlockAttempts.Cooldown.TotalSeconds:0} seconds with a 429 and Retry-After; the owner is never counted or refused.");

        group.MapGet("phones/{phoneId:guid}/apps", async (
                Guid phoneId, IMediator mediator, CancellationToken cancellationToken) =>
            {
                var result = await mediator.Send(new PhoneDeviceLookupQuery(new PhoneDeviceId(phoneId)), cancellationToken);

                return result switch
                {
                    PhoneDeviceLookupResult.Found found => Results.Ok(
                        found.Phone.InstalledApps.Select(PhoneAppDto.Create)),
                    PhoneDeviceLookupResult.NotFound => Results.Problem(
                        title: "Phone not found", statusCode: StatusCodes.Status404NotFound),
                };
            })
            .RequireAuthorization(ReadPolicy)
            .Produces<IEnumerable<PhoneAppDto>>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("ListPhoneApps")
            .WithDescription("Lists the apps installed on a phone, and which of them are system apps that can not be removed.");

        group.MapPut("phones/{phoneId:guid}/apps/{appKey}", async (
                Guid phoneId,
                string appKey,
                [FromBody] PhoneActorRequestDto request,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                if (!TryParseApp(appKey, out var key, out var problem))
                {
                    return problem!;
                }

                var result = await mediator.Send(
                    new InstallAppCommand(new PhoneDeviceId(phoneId), request.ToActor(), key),
                    cancellationToken);

                return result switch
                {
                    InstallAppResult.Installed => Results.NoContent(),
                    InstallAppResult.AlreadyInstalled => Results.NoContent(),
                    InstallAppResult.UnknownApp => Results.Problem(
                        title: "Unknown app", statusCode: StatusCodes.Status400BadRequest),
                    InstallAppResult.PhoneNotFound => Results.Problem(
                        title: "Phone not found", statusCode: StatusCodes.Status404NotFound),
                    InstallAppResult.NotAuthorized => NotAuthorized(),
                    InstallAppResult.PhoneDeactivated => Results.Problem(
                        title: "Phone has been deactivated", statusCode: StatusCodes.Status410Gone),
                };
            })
            .RequireAuthorization(WritePolicy)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status410Gone)
            .WithName("InstallPhoneApp")
            .WithDescription("Installs an app. Every phone can run every app, system apps included — installing one is how a phone provisioned before that app existed receives it. Idempotent.");

        group.MapDelete("phones/{phoneId:guid}/apps/{appKey}", async (
                Guid phoneId,
                string appKey,
                [FromQuery] Guid characterId,
                [FromQuery] string? pin,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                if (!TryParseApp(appKey, out var key, out var problem))
                {
                    return problem!;
                }

                var result = await mediator.Send(
                    new UninstallAppCommand(new PhoneDeviceId(phoneId), new PhoneActor(new CharacterId(characterId), pin), key),
                    cancellationToken);

                return result switch
                {
                    // Uninstalling loses nothing — contacts and threads are the phone's — so a repeat is fine.
                    UninstallAppResult.Uninstalled => Results.NoContent(),
                    UninstallAppResult.NotInstalled => Results.NoContent(),
                    UninstallAppResult.SystemApp => Results.Problem(
                        title: "App is part of the phone's software and can not be uninstalled",
                        statusCode: StatusCodes.Status409Conflict),
                    UninstallAppResult.PhoneNotFound => Results.Problem(
                        title: "Phone not found", statusCode: StatusCodes.Status404NotFound),
                    UninstallAppResult.NotAuthorized => NotAuthorized(),
                };
            })
            .RequireAuthorization(WritePolicy)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("UninstallPhoneApp")
            .WithDescription("Uninstalls a store app. Idempotent, and nothing stored is lost. A system app is refused: it is the phone's own software.");
    }

    private static void MapEnforcement(RouteGroupBuilder group)
    {
        group.MapPost("phones/{phoneId:guid}/suspend", async (
                Guid phoneId,
                [FromBody] SuspendPhoneRequestDto request,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                var result = await mediator.Send(new SuspendPhoneCommand(new PhoneDeviceId(phoneId), request.Reason), cancellationToken);

                return result switch
                {
                    SuspendPhoneResult.Suspended => Results.NoContent(),
                    SuspendPhoneResult.AlreadySuspended => Results.NoContent(),
                    SuspendPhoneResult.PhoneNotFound => Results.Problem(
                        title: "Phone not found", statusCode: StatusCodes.Status404NotFound),
                    SuspendPhoneResult.PhoneDeactivated => Results.Problem(
                        title: "Phone has been deactivated", statusCode: StatusCodes.Status410Gone),
                };
            })
            .RequireAuthorization(EnforcePolicy)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status410Gone)
            .WithName("SuspendPhone")
            .WithDescription("Locks a number from outside its owner's control. It can neither send nor receive, and messages to it are dropped rather than queued. Nothing stored is lost.");

        group.MapPost("phones/{phoneId:guid}/restore", async (
                Guid phoneId, IMediator mediator, CancellationToken cancellationToken) =>
            {
                var result = await mediator.Send(new RestorePhoneCommand(new PhoneDeviceId(phoneId)), cancellationToken);

                return result switch
                {
                    RestorePhoneResult.Restored => Results.NoContent(),
                    RestorePhoneResult.NotSuspended => Results.Problem(
                        title: "Phone is not suspended", statusCode: StatusCodes.Status409Conflict),
                    RestorePhoneResult.PhoneNotFound => Results.Problem(
                        title: "Phone not found", statusCode: StatusCodes.Status404NotFound),
                };
            })
            .RequireAuthorization(EnforcePolicy)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("RestorePhone")
            .WithDescription("Lifts a suspension, handing the number back whole. A deactivated phone stays retired.");
    }

    /// <summary>
    /// One status and one wording for "not the owner" and "wrong PIN" alike — the platform commands'
    /// counterpart to PhoneAccessProblem's NotAuthorized case, and deliberately the same text, so
    /// neither surface can be used to work out whose phone this is.
    /// </summary>
    private static IResult TooManyUnlockAttempts(HttpResponse response, TimeSpan retryAfter)
    {
        response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        return Results.Problem(
            title: "Too many wrong PINs; try again later", statusCode: StatusCodes.Status429TooManyRequests);
    }

    private static IResult NotAuthorized() => Results.Problem(
        title: "Not the phone's owner, and no matching PIN was supplied",
        statusCode: StatusCodes.Status403Forbidden);
}
