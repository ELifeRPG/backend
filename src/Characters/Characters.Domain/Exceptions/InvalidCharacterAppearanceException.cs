namespace ELifeRPG.Characters.Domain.Exceptions;

public sealed class InvalidCharacterAppearanceException(string message) : InvalidOperationException(message);
