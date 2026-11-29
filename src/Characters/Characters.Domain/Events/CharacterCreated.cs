namespace ELifeRPG.Characters.Domain.Events;

public sealed record CharacterCreated(
    CharacterId Id,
    AccountId AccountId,
    CharacterName Name,
    CharacterAppearance Appearance,
    GameServerId CurrentServerId);
