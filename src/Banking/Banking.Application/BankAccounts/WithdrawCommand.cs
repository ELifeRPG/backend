using ELifeRPG.Banking.Application.Common;
using ELifeRPG.Banking.Domain.Events;
using ELifeRPG.Banking.Domain.Exceptions;
using ELifeRPG.Companies.Application.Companies;
using ELifeRPG.Companies.Domain;

namespace ELifeRPG.Banking.Application.BankAccounts;

public union WithdrawResult(
    WithdrawResult.Withdrawn,
    WithdrawResult.InvalidAmount,
    WithdrawResult.InvalidSource,
    WithdrawResult.BankAccountNotFound,
    WithdrawResult.NotAuthorized,
    WithdrawResult.InsufficientBalance,
    WithdrawResult.AccountClosed,
    WithdrawResult.ConcurrentModification,
    WithdrawResult.KeyReused)
{
    public record Withdrawn(BankTransactionId TransactionId, decimal Amount, decimal Fee, decimal NewBalance);

    /// <summary>Amount was not strictly positive or not in whole cents.</summary>
    public record InvalidAmount;

    /// <summary>Source was empty or longer than <see cref="Booking.MaxSourceLength"/> characters.</summary>
    public record InvalidSource;

    public record BankAccountNotFound;

    public record NotAuthorized;

    public record InsufficientBalance;

    /// <summary>The account is closed; see <see cref="ELifeRPG.Banking.Application.BankAccounts.CloseBankAccountCommand"/>.</summary>
    public record AccountClosed;

    public record ConcurrentModification;

    /// <summary>The Idempotency-Key was already used, within its retention, for a request with a different body.</summary>
    public record KeyReused;
}

/// <summary>With an IdempotencyKey, see <see cref="DepositCommand"/>.</summary>
public sealed record WithdrawCommand(BankAccountId BankAccountId, CharacterId CharacterId, decimal Amount, string? Source = null, string? IdempotencyKey = null)
    : IRequest<WithdrawResult>;

public sealed class WithdrawHandler(IBankAccountRepository bankAccountRepository, IMediator mediator, ICurrentGameServer currentGameServer, TimeProvider timeProvider)
    : IRequestHandler<WithdrawCommand, WithdrawResult>
{
    public async ValueTask<WithdrawResult> Handle(WithdrawCommand request, CancellationToken cancellationToken)
    {
        if (!Money.IsValidAmount(request.Amount))
        {
            return new WithdrawResult.InvalidAmount();
        }

        if (!Booking.IsValidSource(request.Source))
        {
            return new WithdrawResult.InvalidSource();
        }

        var gameServerId = await currentGameServer.GetIdAsync(cancellationToken);
        var idempotent = IdempotentBooking.For(
            request.IdempotencyKey, gameServerId, "withdraw",
            request.BankAccountId.Value, request.CharacterId.Value, request.Amount, request.Source);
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
            return new WithdrawResult.BankAccountNotFound();
        }

        var booking = Booking.New(gameServerId, request.Source);
        var isAuthorized = await BankAccountAuthorization.IsAuthorizedAsync(bankAccount, request.CharacterId, mediator, cancellationToken);

        BankAccountWithdrawn domainEvent;
        try
        {
            domainEvent = bankAccount.Withdraw(booking, request.CharacterId, isAuthorized, request.Amount);
        }
        catch (BankAccountClosedException)
        {
            return new WithdrawResult.AccountClosed();
        }
        catch (BankAccountAuthorizationException)
        {
            return new WithdrawResult.NotAuthorized();
        }
        catch (InsufficientBalanceException)
        {
            return new WithdrawResult.InsufficientBalance();
        }

        bankAccountRepository.Append(request.BankAccountId, domainEvent);
        idempotent?.Record(bankAccountRepository, timeProvider, expiredReceiptExists, booking.TransactionId, domainEvent.Amount, domainEvent.Fee, bankAccount.Balance);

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

            return new WithdrawResult.ConcurrentModification();
        }

        return new WithdrawResult.Withdrawn(booking.TransactionId, domainEvent.Amount, domainEvent.Fee, bankAccount.Balance);
    }

    private static WithdrawResult Replay(IdempotentBooking idempotent, BookingReceipt receipt)
        => idempotent.Matches(receipt)
            ? new WithdrawResult.Withdrawn(receipt.TransactionId, receipt.Amount, receipt.Fee, receipt.NewBalance)
            : new WithdrawResult.KeyReused();
}
