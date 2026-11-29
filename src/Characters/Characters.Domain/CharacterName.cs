using ELifeRPG.Characters.Domain.Exceptions;

namespace ELifeRPG.Characters.Domain;

/// <summary>
/// A character's name, stored exactly as the player typed it: nothing trims or re-cases it.
/// Invalid input is rejected instead of corrected, so whatever is stored is what was sent.
///
/// <see cref="Create"/> is the validating entry point for new names. The positional constructor
/// does no validation on purpose: it is what Marten calls when it deserializes stored events and
/// documents, and a replay must never throw on data that was accepted when it was written.
///
/// Later name parts (e.g. a player-chosen title) are added here as optional members. Titles earned
/// in game (a degree, a rank) are not name data and belong to the module that grants them.
/// </summary>
public sealed record CharacterName(string First, string Last)
{
    public const int FirstMinLength = 2;
    public const int FirstMaxLength = 30;
    public const int LastMinLength = 3;
    public const int LastMaxLength = 30;

    public static CharacterName Create(string? first, string? last)
    {
        Validate(first, "first", FirstMinLength, FirstMaxLength);
        Validate(last, "last", LastMinLength, LastMaxLength);
        return new CharacterName(first!, last!);
    }

    private static void Validate(string? value, string part, int minLength, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidCharacterNameException($"The {part} name is required.");
        }

        if (char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[^1]))
        {
            throw new InvalidCharacterNameException($"The {part} name must not start or end with whitespace.");
        }

        if (value.Length < minLength || value.Length > maxLength)
        {
            throw new InvalidCharacterNameException($"The {part} name must be between {minLength} and {maxLength} characters long.");
        }
    }
}
