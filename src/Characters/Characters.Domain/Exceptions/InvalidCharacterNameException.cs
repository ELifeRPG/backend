namespace ELifeRPG.Characters.Domain.Exceptions;

public sealed class InvalidCharacterNameException(string message) : InvalidOperationException(message);
