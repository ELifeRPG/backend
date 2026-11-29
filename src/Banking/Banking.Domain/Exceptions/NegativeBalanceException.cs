namespace ELifeRPG.Banking.Domain.Exceptions;

public sealed class NegativeBalanceException(string message) : InvalidOperationException(message);
