namespace ELifeRPG.Banking.Domain.Events;

/// <summary>
/// The account's last booking: it pays out <see cref="Amount"/>, charges <see cref="Fee"/> and leaves the
/// account closed at a zero balance. <see cref="TargetBankAccountId"/> is the account the payout went to,
/// or null when it was paid out as cash. The target's side of a transfer is a plain
/// <see cref="BankAccountTransferredIn"/> sharing the same booking.
/// </summary>
public sealed record BankAccountClosed(
    BankAccountId Id,
    decimal Amount,
    decimal Fee,
    BankAccountId? TargetBankAccountId,
    CharacterId CharacterId,
    Booking Booking);
