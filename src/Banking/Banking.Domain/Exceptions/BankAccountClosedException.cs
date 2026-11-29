namespace ELifeRPG.Banking.Domain.Exceptions;

public sealed class BankAccountClosedException(string message) : InvalidOperationException(message);
