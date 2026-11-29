namespace ELifeRPG.Banking.Domain.Exceptions;

public sealed class PayoutAboveMaximumException(string message) : InvalidOperationException(message);
