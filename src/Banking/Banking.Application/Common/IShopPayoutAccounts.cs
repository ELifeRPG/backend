namespace ELifeRPG.Banking.Application.Common;

/// <summary>
/// Whether a bank account is the payout account of a shop. A shop's payout account can't be changed yet,
/// so closing it would leave the shop unable to sell; CloseBankAccountHandler refuses that close.
///
/// Implemented by Shops, which depends on Banking, so Banking can't query it directly. Banking takes every
/// registered implementation and treats none (Banking running without Shops, as in its own tests) as
/// "not a payout account".
/// </summary>
public interface IShopPayoutAccounts
{
    ValueTask<bool> IsPayoutAccountAsync(BankAccountId bankAccountId, CancellationToken cancellationToken);
}
