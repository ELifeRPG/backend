namespace ELifeRPG.Characters.Api.Characters;

public sealed record CharacterNameDto
{
    public required string First { get; init; }

    public required string Last { get; init; }

    public static CharacterNameDto Create(CharacterName source) => new()
    {
        First = source.First,
        Last = source.Last,
    };
}
