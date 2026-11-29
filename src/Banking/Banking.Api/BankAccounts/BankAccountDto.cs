using ELifeRPG.Shared.Kernel;
using ELifeRPG.Banking.Domain;

namespace ELifeRPG.Banking.Api.BankAccounts;

public sealed record BankAccountDto
{
    public required Guid BankAccountId { get; init; }

    public required Guid BankId { get; init; }

    [WireEnum(typeof(BankAccountType))]

    public required string Type { get; init; }

    public required Guid? CharacterId { get; init; }

    public required Guid? CompanyId { get; init; }

    /// <summary>The owning company's name for a company account; null for a personal account.</summary>
    public required string? CompanyName { get; init; }

    public required string Number { get; init; }

    public required decimal Balance { get; init; }

    /// <summary>
    /// The fee terms copied from the bank when the account was opened — the ones this account is
    /// actually charged, even after the bank's own terms change. Fee = base + amount × multiplier,
    /// rounded to whole cents as documented on <c>Money</c>.
    /// </summary>
    public required decimal TransactionFeeBase { get; init; }

    public required decimal TransactionFeeMultiplier { get; init; }

    /// <summary>A closed account refuses every booking. It no longer appears in a character's account lists.</summary>
    public required bool Closed { get; init; }

    public static BankAccountDto Create(BankAccount source, string? companyName) => new()
    {
        BankAccountId = source.Id.Value,
        BankId = source.BankId.Value,
        Type = source.Type.ToString(),
        CharacterId = source.OwnerCharacterId?.Value,
        CompanyId = source.OwnerCompanyId?.Value,
        CompanyName = companyName,
        Number = source.Number,
        Balance = source.Balance,
        TransactionFeeBase = source.TransactionFeeBase,
        TransactionFeeMultiplier = source.TransactionFeeMultiplier,
        Closed = source.IsClosed,
    };
}
