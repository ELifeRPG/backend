namespace ELifeRPG.Phone.Domain.Devices;

/// <summary><paramref name="Pin"/> is null when the owner acts.</summary>
public sealed record PhoneActor(CharacterId CharacterId, string? Pin = null);
