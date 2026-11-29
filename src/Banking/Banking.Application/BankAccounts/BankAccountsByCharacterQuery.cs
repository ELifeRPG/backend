using ELifeRPG.Banking.Application.Common;

namespace ELifeRPG.Banking.Application.BankAccounts;

/// <summary>The character's open personal accounts. A closed account leaves the list, so the ATM and phone stop offering it.</summary>
public sealed record BankAccountsByCharacterQuery(CharacterId CharacterId) : IRequest<IReadOnlyList<BankAccount>>;

public sealed class BankAccountsByCharacterHandler(IBankAccountRepository bankAccountRepository)
    : IRequestHandler<BankAccountsByCharacterQuery, IReadOnlyList<BankAccount>>
{
    public async ValueTask<IReadOnlyList<BankAccount>> Handle(BankAccountsByCharacterQuery request, CancellationToken cancellationToken)
        => (await bankAccountRepository.FindByCharacterIdAsync(request.CharacterId, cancellationToken))
            .Where(x => !x.IsClosed)
            .ToList();
}
