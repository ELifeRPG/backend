using ELifeRPG.Banking.Application.Common;
using ELifeRPG.Banking.Domain.Events;
using ELifeRPG.Banking.Domain.Exceptions;

namespace ELifeRPG.Banking.Application.BankAccounts;

public union CloseBankAccountResult(
    CloseBankAccountResult.Closed,
    CloseBankAccountResult.InvalidSource,
    CloseBankAccountResult.InvalidPayout,
    CloseBankAccountResult.SameAccount,
    CloseBankAccountResult.BankAccountNotFound,
    CloseBankAccountResult.TargetBankAccountNotFound,
    CloseBankAccountResult.NotAuthorized,
    CloseBankAccountResult.AccountClosed,
    CloseBankAccountResult.AccountIsShopPayout,
    CloseBankAccountResult.BalanceNegative,
    CloseBankAccountResult.PayoutAboveMaximum,
    CloseBankAccountResult.ConcurrentModification,
    CloseBankAccountResult.KeyReused)
{
    /// <summary>Amount is what was paid out; the account's balance is now zero.</summary>
    public record Closed(BankTransactionId TransactionId, decimal Amount, decimal Fee);

    /// <summary>Source was empty or longer than <see cref="Booking.MaxSourceLength"/> characters.</summary>
    public record InvalidSource;

    /// <summary>The payout fields don't fit the payout kind; Reason says which.</summary>
    public record InvalidPayout(string Reason);

    /// <summary>The target is the account being closed.</summary>
    public record SameAccount;

    public record BankAccountNotFound;

    public record TargetBankAccountNotFound;

    /// <summary>Not the owner, or a company account, which can't be closed yet.</summary>
    public record NotAuthorized;

    /// <summary>The account or the target is already closed.</summary>
    public record AccountClosed;

    /// <summary>The account is a shop's payout account, see <see cref="IShopPayoutAccounts"/>.</summary>
    public record AccountIsShopPayout;

    public record BalanceNegative;

    public record PayoutAboveMaximum;

    public record ConcurrentModification;

    /// <summary>The Idempotency-Key was already used, within its retention, for a request with a different body.</summary>
    public record KeyReused;
}

public enum ClosingPayout
{
    Transfer = 1,
    Cash = 2,
}

/// <summary>
/// Closes a personal account and moves its balance in the same booking: to TargetBankAccountId for
/// <see cref="ClosingPayout.Transfer"/>, or as cash of at most MaxPayout for <see cref="ClosingPayout.Cash"/>.
/// With an IdempotencyKey, see <see cref="DepositCommand"/>.
/// </summary>
public sealed record CloseBankAccountCommand(
    BankAccountId BankAccountId,
    CharacterId CharacterId,
    ClosingPayout Payout,
    BankAccountId? TargetBankAccountId,
    decimal? MaxPayout,
    string? Source = null,
    string? IdempotencyKey = null)
    : IRequest<CloseBankAccountResult>;

public sealed class CloseBankAccountHandler(
    IBankAccountRepository bankAccountRepository,
    IMediator mediator,
    ICurrentGameServer currentGameServer,
    TimeProvider timeProvider,
    IEnumerable<IShopPayoutAccounts> shopPayoutAccounts)
    : IRequestHandler<CloseBankAccountCommand, CloseBankAccountResult>
{
    public async ValueTask<CloseBankAccountResult> Handle(CloseBankAccountCommand request, CancellationToken cancellationToken)
    {
        if (!Booking.IsValidSource(request.Source))
        {
            return new CloseBankAccountResult.InvalidSource();
        }

        var refusal = Refusal(request);
        if (refusal.HasValue)
        {
            return refusal.Value;
        }

        var gameServerId = await currentGameServer.GetIdAsync(cancellationToken);
        var idempotent = IdempotentBooking.For(
            request.IdempotencyKey, gameServerId, "close",
            request.BankAccountId.Value, request.CharacterId.Value, request.Payout.ToString(),
            request.TargetBankAccountId?.Value, request.MaxPayout, request.Source);
        var expiredReceiptExists = false;
        if (idempotent is not null)
        {
            (var prior, expiredReceiptExists) = await idempotent.LookUpAsync(bankAccountRepository, timeProvider, cancellationToken);
            if (prior is not null)
            {
                return Replay(idempotent, prior);
            }
        }

        var bankAccount = await bankAccountRepository.FetchForUpdateAsync(request.BankAccountId, cancellationToken);
        if (bankAccount is null)
        {
            return new CloseBankAccountResult.BankAccountNotFound();
        }

        BankAccount? targetAccount = null;
        if (request.TargetBankAccountId is { } targetId)
        {
            targetAccount = await bankAccountRepository.FetchForUpdateAsync(targetId, cancellationToken);
            if (targetAccount is null)
            {
                return new CloseBankAccountResult.TargetBankAccountNotFound();
            }
        }

        var booking = Booking.New(gameServerId, request.Source);
        var isAuthorized = await BankAccountAuthorization.IsAuthorizedAsync(bankAccount, request.CharacterId, mediator, cancellationToken);

        BankAccountClosed closedEvent;
        try
        {
            closedEvent = targetAccount is not null
                ? bankAccount.CloseByTransfer(booking, request.CharacterId, isAuthorized, targetAccount)
                : bankAccount.CloseWithCash(booking, request.CharacterId, isAuthorized, request.MaxPayout!.Value);
        }
        catch (BankAccountClosedException)
        {
            return new CloseBankAccountResult.AccountClosed();
        }
        catch (BankAccountAuthorizationException)
        {
            return new CloseBankAccountResult.NotAuthorized();
        }
        catch (NegativeBalanceException)
        {
            return new CloseBankAccountResult.BalanceNegative();
        }
        catch (PayoutAboveMaximumException)
        {
            return new CloseBankAccountResult.PayoutAboveMaximum();
        }

        // Checked once the close itself would succeed, so a non-owner still gets NotAuthorized. Nothing is
        // saved yet, so returning here books nothing.
        foreach (var shops in shopPayoutAccounts)
        {
            if (await shops.IsPayoutAccountAsync(request.BankAccountId, cancellationToken))
            {
                return new CloseBankAccountResult.AccountIsShopPayout();
            }
        }

        bankAccountRepository.Append(request.BankAccountId, closedEvent);
        if (targetAccount is not null && closedEvent.Amount > 0)
        {
            bankAccountRepository.Append(targetAccount.Id, targetAccount.ReceiveTransfer(booking, request.BankAccountId, closedEvent.Amount));
        }

        idempotent?.Record(bankAccountRepository, timeProvider, expiredReceiptExists, booking.TransactionId, closedEvent.Amount, closedEvent.Fee, bankAccount.Balance);

        try
        {
            await bankAccountRepository.SaveChangesAsync(cancellationToken);
        }
        catch (BankAccountConcurrencyException)
        {
            if (idempotent is not null
                && await idempotent.LookUpAsync(bankAccountRepository, timeProvider, cancellationToken) is ({ } racer, _))
            {
                return Replay(idempotent, racer);
            }

            return new CloseBankAccountResult.ConcurrentModification();
        }

        return new CloseBankAccountResult.Closed(booking.TransactionId, closedEvent.Amount, closedEvent.Fee);
    }

    /// <summary>The refusal to send when the payout fields don't fit the payout kind; null when they do.</summary>
    private static CloseBankAccountResult? Refusal(CloseBankAccountCommand request)
    {
        switch (request.Payout)
        {
            case ClosingPayout.Transfer when request.TargetBankAccountId is null:
                return new CloseBankAccountResult.InvalidPayout("A transfer payout needs targetBankAccountId");
            case ClosingPayout.Transfer when request.MaxPayout is not null:
                return new CloseBankAccountResult.InvalidPayout("maxPayout only applies to a cash payout");
            case ClosingPayout.Transfer when request.TargetBankAccountId == request.BankAccountId:
                return new CloseBankAccountResult.SameAccount();
            case ClosingPayout.Cash when request.TargetBankAccountId is not null:
                return new CloseBankAccountResult.InvalidPayout("targetBankAccountId only applies to a transfer payout");
            case ClosingPayout.Cash when request.MaxPayout is not { } max || max < 0 || !Money.IsWholeCents(max):
                return new CloseBankAccountResult.InvalidPayout("A cash payout needs maxPayout, zero or more and in whole cents");
            case ClosingPayout.Transfer or ClosingPayout.Cash:
                return null;
            default:
                return new CloseBankAccountResult.InvalidPayout(WireEnum.MustBeOneOf<ClosingPayout>("payout"));
        }
    }

    private static CloseBankAccountResult Replay(IdempotentBooking idempotent, BookingReceipt receipt)
        => idempotent.Matches(receipt)
            ? new CloseBankAccountResult.Closed(receipt.TransactionId, receipt.Amount, receipt.Fee)
            : new CloseBankAccountResult.KeyReused();
}
