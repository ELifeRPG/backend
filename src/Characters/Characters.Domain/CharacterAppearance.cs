using ELifeRPG.Characters.Domain.Exceptions;

namespace ELifeRPG.Characters.Domain;

/// <summary>
/// The look a player picked on the create screen, as stable ids the mod defines (e.g. skin tone
/// <c>white</c>, head <c>white_02</c>). The ids are deliberately not engine prefab paths: the mod
/// maps each id to a prefab, so a moved or renamed prefab changes only that mapping and never
/// breaks a stored character.
///
/// The backend treats the ids as opaque. It checks that each is present and at most
/// <see cref="MaxLength"/> characters, does not check them against any list, and returns them
/// byte for byte.
///
/// <see cref="Create"/> is the validating entry point; the positional constructor stays
/// unvalidated for deserialization, as on <see cref="CharacterName"/>.
/// </summary>
public sealed record CharacterAppearance(string SkinTone, string Head)
{
    public const int MaxLength = 64;

    public static CharacterAppearance Create(string? skinTone, string? head)
    {
        Validate(skinTone, "skinTone");
        Validate(head, "head");
        return new CharacterAppearance(skinTone!, head!);
    }

    private static void Validate(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidCharacterAppearanceException($"{field} is required.");
        }

        if (value.Length > MaxLength)
        {
            throw new InvalidCharacterAppearanceException($"{field} must be at most {MaxLength} characters long.");
        }
    }
}
