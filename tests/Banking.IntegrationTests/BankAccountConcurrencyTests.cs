using ELifeRPG.Banking.Infrastructure.Common;
using ELifeRPG.Accounts.Application.Sessions;
using ELifeRPG.Accounts.Domain;
using ELifeRPG.Banking.Application.BankAccounts;
using ELifeRPG.Banking.Application.Banks;
using ELifeRPG.Characters.Application.Characters;
using ELifeRPG.Shared.Kernel;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ELifeRPG.Banking.IntegrationTests;

/// <summary>
/// Requires the local infra stack (`docker compose up -d`) — see README.md. Proves the
/// FetchForUpdateAsync/BankAccountConcurrencyException change actually serializes two concurrent
/// single-module writes against the same account, closing the gap the 2026-08-19 review found:
/// before this change, WithdrawHandler used a plain FindByIdAsync + unversioned Events.Append with
/// no concurrency check at all.
/// </summary>
public sealed class BankAccountConcurrencyTests : IAsyncLifetime
{
    // Deposits record who handed over the cash, but never check it; any character id will do.
    private static readonly CharacterId Depositor = new(Guid.NewGuid());

    private ServiceProvider _provider = null!;

    public Task InitializeAsync()
    {
        _provider = TestServices.BuildProvider();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
    }

    [Fact]
    public async Task TwoConcurrentWithdrawals_AgainstSameAccount_ExactlyOneSucceeds()
    {
        await using var scope = _provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var characterId = await CreateCharacterAsync(mediator);
        var bankId = BankSeed.FederalELifeBankId;
        var openResult = await mediator.Send(new OpenBankAccountCommand(bankId, characterId));
        Assert.True(openResult is OpenBankAccountResult.Opened, $"Expected Opened, got {openResult}");
        var bankAccountId = openResult is OpenBankAccountResult.Opened opened ? opened.BankAccountId : throw new InvalidOperationException("Unreachable.");
        await mediator.Send(new DepositCommand(bankAccountId, Depositor, 100m));

        // Only one 80-unit withdrawal can succeed against a ~100 balance; a race that loses the
        // concurrency check would let both succeed and drive the balance negative.
        var results = await Task.WhenAll(
            Task.Run(async () =>
            {
                await using var innerScope = _provider.CreateAsyncScope();
                var innerMediator = innerScope.ServiceProvider.GetRequiredService<IMediator>();
                return await innerMediator.Send(new WithdrawCommand(bankAccountId, characterId, 80m));
            }),
            Task.Run(async () =>
            {
                await using var innerScope = _provider.CreateAsyncScope();
                var innerMediator = innerScope.ServiceProvider.GetRequiredService<IMediator>();
                return await innerMediator.Send(new WithdrawCommand(bankAccountId, characterId, 80m));
            }));

        var succeeded = results.Count(r => r is WithdrawResult.Withdrawn);
        var conflicted = results.Count(r => r is WithdrawResult.ConcurrentModification or WithdrawResult.InsufficientBalance);

        Assert.Equal(1, succeeded);
        Assert.Equal(1, conflicted);

        var details = await mediator.Send(new BankAccountDetailsQuery(bankAccountId));
        Assert.True(details is BankAccountDetailsResult.Found, $"Expected Found, got {details}");
        if (details is BankAccountDetailsResult.Found found)
        {
            Assert.True(found.BankAccount.Balance >= 0m, "Balance must never go negative.");
        }
    }

    [Fact]
    public async Task CloseRacingAnIncomingTransfer_NeverClosesWithMoneyLeftOrLosesTheTransfer()
    {
        await using var scope = _provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var ownerId = await CreateCharacterAsync(mediator);
        var senderId = await CreateCharacterAsync(mediator);
        var closingAccountId = await OpenAsync(mediator, ownerId);
        var senderAccountId = await OpenAsync(mediator, senderId);
        await mediator.Send(new DepositCommand(closingAccountId, Depositor, 100m));
        await mediator.Send(new DepositCommand(senderAccountId, Depositor, 100m));
        var balanceBefore = await BalanceAsync(mediator, closingAccountId);

        var close = Task.Run(async () =>
        {
            await using var innerScope = _provider.CreateAsyncScope();
            return await innerScope.ServiceProvider.GetRequiredService<IMediator>().Send(
                new CloseBankAccountCommand(closingAccountId, ownerId, ClosingPayout.Cash, null, 100_000m));
        });
        var transfer = Task.Run(async () =>
        {
            await using var innerScope = _provider.CreateAsyncScope();
            return await innerScope.ServiceProvider.GetRequiredService<IMediator>().Send(
                new TransferCommand(senderAccountId, closingAccountId, senderId, 10m));
        });
        var closeResult = await close;
        var transferResult = await transfer;

        var transferred = transferResult is TransferResult.Transferred;
        Assert.True(transferred || transferResult is TransferResult.AccountClosed or TransferResult.ConcurrentModification, $"Unexpected {transferResult}");
        Assert.True(closeResult is CloseBankAccountResult.Closed or CloseBankAccountResult.ConcurrentModification, $"Unexpected {closeResult}");

        var balanceAfter = await BalanceAsync(mediator, closingAccountId);
        if (closeResult is CloseBankAccountResult.Closed closed)
        {
            // The transfer either landed before the close, and was paid out with the rest, or was refused.
            Assert.Equal(0m, balanceAfter);
            Assert.Equal(balanceBefore + (transferred ? 10m : 0m), closed.Amount + closed.Fee);
        }
        else
        {
            Assert.Equal(balanceBefore + (transferred ? 10m : 0m), balanceAfter);
        }
    }

    private static async Task<BankAccountId> OpenAsync(IMediator mediator, CharacterId characterId)
    {
        var result = await mediator.Send(new OpenBankAccountCommand(BankSeed.FederalELifeBankId, characterId));
        return result is OpenBankAccountResult.Opened opened ? opened.BankAccountId : throw new InvalidOperationException($"Expected Opened, got {result}");
    }

    private static async Task<decimal> BalanceAsync(IMediator mediator, BankAccountId bankAccountId)
    {
        var details = await mediator.Send(new BankAccountDetailsQuery(bankAccountId));
        return details is BankAccountDetailsResult.Found found ? found.BankAccount.Balance : throw new InvalidOperationException($"Expected Found, got {details}");
    }

    private async Task<CharacterId> CreateCharacterAsync(IMediator mediator)
    {
        // Accounts come from portal signup now, not from joining the gameserver.
        AccountId accountId;
        using (var scope = _provider.CreateScope())
        {
            accountId = (await TestAccounts.CreateAsync(scope.ServiceProvider)).Id;
        }

        var result = await mediator.Send(new CreateCharacterCommand(accountId, "Test", "Character", "white", "white_01"));
        Assert.True(result is CreateCharacterResult.Created, $"Expected Created, got {result}");
        if (result is not CreateCharacterResult.Created created)
        {
            throw new InvalidOperationException("Unreachable.");
        }

        return created.CharacterId;
    }
}
