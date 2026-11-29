namespace ELifeRPG.Characters.Api.Characters;

public sealed record CreateCharacterRequestDto
{
    public required Guid AccountId { get; init; }

    public required CharacterNameDto Name { get; init; }

    public required CharacterAppearanceDto Appearance { get; init; }

    // `required` only rejects a missing property: System.Text.Json still binds an explicit JSON
    // null into these non-nullable members. Mapping null to empty sends it into the handler's
    // validation, so `"name": null` is a 400 problem document rather than a NullReferenceException.
    public CreateCharacterCommand ToCommand() => new(
        new AccountId(AccountId),
        Name?.First ?? string.Empty,
        Name?.Last ?? string.Empty,
        Appearance?.SkinTone ?? string.Empty,
        Appearance?.Head ?? string.Empty);
}
