namespace ELifeRPG.Characters.Api.Characters;

public sealed record CharacterAppearanceDto
{
    public required string SkinTone { get; init; }

    public required string Head { get; init; }

    public static CharacterAppearanceDto Create(CharacterAppearance source) => new()
    {
        SkinTone = source.SkinTone,
        Head = source.Head,
    };
}
