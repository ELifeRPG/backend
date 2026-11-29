using ELifeRPG.Banking.Application.Common;

namespace ELifeRPG.Shops.Application.Common;

/// <summary>Tells Banking which accounts shops pay into, so it refuses to close them.</summary>
public sealed class ShopPayoutAccounts(IShopRepository shopRepository) : IShopPayoutAccounts
{
    public ValueTask<bool> IsPayoutAccountAsync(BankAccountId bankAccountId, CancellationToken cancellationToken)
        => shopRepository.AnyWithPayoutAccountAsync(bankAccountId, cancellationToken);
}
