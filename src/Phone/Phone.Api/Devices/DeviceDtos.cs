using ELifeRPG.Phone.Application.Common;
using ELifeRPG.Phone.Application.Devices;

namespace ELifeRPG.Phone.Api.Devices;

/// <summary>
/// Note what is absent: <c>Pin</c>. It is never returned by any read, moderation included — a read
/// endpoint that echoed it would hand every holder of `phone:read` the key to every handset.
/// <paramref name="HasPin"/> and <paramref name="SetupCompleted"/> say only whether there is one and
/// whether the owner has chosen yet, which is what a restored phone needs to decide between the lock
/// screen, the setup screen, or neither.
/// </summary>
public sealed record PhoneDto(
    Guid Id,
    string Number,
    Guid RegisteredTo,
    string Status,
    bool IsPoweredOn,
    bool HasPin,
    bool SetupCompleted,
    IReadOnlyList<string> BlockedNumbers,
    IReadOnlyList<string> InstalledApps,
    PhonePreferencesDto Preferences)
{
    public static PhoneDto Create(PhoneDevice source, PhonePreferences preferences) => new(
        source.Id.Value,
        source.Number.Value,
        source.RegisteredTo.Value,
        source.Status.ToString(),
        source.IsPoweredOn,
        source.HasPin,
        source.SetupCompleted,
        [.. source.BlockedNumbers.Select(number => number.Value)],
        [.. source.InstalledApps.Select(app => app.Key.ToString())],
        PhonePreferencesDto.Create(preferences));

    public static PhoneDto Create(PhoneDetails source) => Create(source.Phone, source.Preferences);
}

/// <summary>
/// Opaque to the backend: <c>homeLayout</c> and <c>wallpaper</c> are the mod's own formats, stored
/// as-is. Empty values mean "use the mod's defaults", which is what a new phone starts with.
/// </summary>
public sealed record PhonePreferencesDto(int LayoutVersion, string HomeLayout, string Wallpaper, bool DoNotDisturb)
{
    public static PhonePreferencesDto Create(PhonePreferences source) =>
        new(source.LayoutVersion, source.HomeLayout, source.Wallpaper, source.DoNotDisturb);
}

/// <summary>
/// Omitted (null) fields are left unchanged; send <c>""</c> to clear one back to the mod's default.
/// <c>homeLayout</c> and <c>layoutVersion</c> must be sent together.
/// </summary>
public sealed record UpdatePhonePreferencesRequestDto(
    Guid CharacterId,
    string? Pin = null,
    int? LayoutVersion = null,
    string? HomeLayout = null,
    string? Wallpaper = null,
    bool? DoNotDisturb = null)
{
    public UpdatePhonePreferencesCommand ToCommand(PhoneDeviceId phoneId) =>
        new(phoneId, new PhoneActor(new CharacterId(CharacterId), Pin), LayoutVersion, HomeLayout, Wallpaper, DoNotDisturb);
}

/// <summary><paramref name="Pin"/> may be omitted or empty for a phone with no PIN.</summary>
public sealed record ProvisionPhoneRequestDto(Guid CharacterId, string? Pin = null)
{
    public ProvisionPhoneCommand ToCommand() => new(new CharacterId(CharacterId), Pin);
}

public sealed record ProvisionPhoneResponseDto(Guid PhoneId, string Number);

/// <summary>
/// <paramref name="CharacterId"/> is the acting character, carried in the body rather than read from
/// the JWT — the module-wide rule, and what lets the NPC service drive a phone through these same
/// endpoints.
///
/// <paramref name="Pin"/> is omitted by the phone's own owner, whose client has no need to send it,
/// and supplied by anyone else holding the handset. It replaces the biolock: possession plus the PIN
/// is what authorizes, rather than being bound to the device at provisioning.
///
/// Named for the phone rather than the generic "acting character" this used to be called: Companies
/// ships its own <c>ActingCharacterRequestDto</c>, and the OpenAPI generator keys schema components
/// on a DTO's *short* type name, silently folding two identically-named DTOs into one (ARCHITECTURE
/// §9c). That is harmless while both sides are structurally identical — the documented
/// GrantedInstanceDto/SkillXpGrantDto pairs are — but this one grew a Pin that Companies' has no
/// reason to. Before the rename the published spec carried Companies' shape for these endpoints, so
/// a generated client could not have sent a PIN at all.
/// </summary>
public sealed record PhoneActorRequestDto(Guid CharacterId, string? Pin = null)
{
    public PhoneActor ToActor() => new(new CharacterId(CharacterId), Pin);
}

public sealed record SetPhonePowerRequestDto(Guid CharacterId, bool IsPoweredOn, string? Pin = null)
{
    public PhoneActor ToActor() => new(new CharacterId(CharacterId), Pin);
}

public sealed record ChangePinRequestDto(Guid CharacterId, string NewPin, string? Pin = null)
{
    public PhoneActor ToActor() => new(new CharacterId(CharacterId), Pin);
}

/// <summary>Named for the phone for the same OpenAPI reason as <see cref="PhoneActorRequestDto"/>.</summary>
public sealed record UnlockPhoneRequestDto(Guid CharacterId, string? Pin = null)
{
    public PhoneActor ToActor() => new(new CharacterId(CharacterId), Pin);
}

/// <summary>Reason is recorded on the event so an enforcement action is auditable after the fact.</summary>
public sealed record SuspendPhoneRequestDto(string Reason);

/// <summary>
/// An installed app as a client sees it. A named type rather than an anonymous object because the
/// OpenAPI document only describes what has a schema — an anonymous shape reaches a generated client
/// as an untyped stream, which makes the response unusable to every consumer but curl.
/// </summary>
public sealed record PhoneAppDto(string Key, string DisplayName, bool IsSystemApp)
{
    public static PhoneAppDto Create(InstalledApp source)
    {
        var definition = AppCatalog.Get(source.Key);
        return new PhoneAppDto(definition.Key.ToString(), definition.DisplayName, definition.IsSystemApp);
    }
}

/// <inheritdoc cref="PhoneAppDto"/>
public sealed record SetPhonePowerResponseDto(bool IsPoweredOn);
