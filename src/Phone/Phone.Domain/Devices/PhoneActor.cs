namespace ELifeRPG.Phone.Domain.Devices;

/// <summary>
/// Who is acting on a phone, and what they offered to prove they may.
///
/// <paramref name="Pin"/> is null for the ordinary case — the owner's own handset, where the backend
/// never needs to see it. It is supplied when someone else is holding the phone. Whether that is
/// enough is <see cref="PhoneDevice.Unlock"/>'s call.
/// </summary>
public sealed record PhoneActor(CharacterId CharacterId, string? Pin = null);
