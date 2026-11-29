namespace ELifeRPG.Banking.Api.BankAccounts;

public sealed record CloseBankAccountRequestDto
{
    public required Guid CharacterId { get; init; }

    /// <summary>Where the balance goes: <c>transfer</c> to targetBankAccountId, or <c>cash</c> of at most maxPayout.</summary>
    public required string Payout { get; init; }

    /// <summary>For a transfer: a different, open account, at this bank or any other.</summary>
    public Guid? TargetBankAccountId { get; init; }

    /// <summary>For cash: the most the game server can hand over right now, in tolars with at most two decimals (100000 is Ŧ100,000). A larger payout is refused.</summary>
    public decimal? MaxPayout { get; init; }

    /// <summary>Optional free-form origin of the booking, such as the clerk's id; up to 128 characters. Shown on the ledger row.</summary>
    public string? Source { get; init; }

    /// <summary>An unknown payout maps to an undefined value, which the handler refuses with 400.</summary>
    public CloseBankAccountCommand ToCommand(Guid bankAccountId, string idempotencyKey) => new(
        new BankAccountId(bankAccountId),
        new CharacterId(CharacterId),
        Payout switch
        {
            "transfer" => ClosingPayout.Transfer,
            "cash" => ClosingPayout.Cash,
            _ => default,
        },
        TargetBankAccountId is { } target ? new BankAccountId(target) : null,
        MaxPayout,
        Source,
        idempotencyKey);
}
