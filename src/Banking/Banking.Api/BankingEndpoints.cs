using ELifeRPG.Banking.Api.BankAccounts;
using ELifeRPG.Banking.Api.Common;
using ELifeRPG.Banking.Application.Common;
using ELifeRPG.Banking.Api.Banks;
using ELifeRPG.Banking.Application.Companies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

// ReSharper disable once CheckNamespace
namespace Microsoft.AspNetCore.Builder;

public static class BankingModule
{
    public const string BankingWriteScope = "gameserver:banking:write";
    private const string BankingWritePolicy = "Banking.Write";

    public static IServiceCollection AddBankingModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddBankingInfrastructure(configuration);
        services.AddScoped<ICurrentGameServerClientId, HttpContextCurrentGameServerClientId>();
        services.AddScoped<ICurrentGameServer, RegistryCurrentGameServer>();

        services.AddAuthorizationBuilder()
            .AddPolicy(BankingWritePolicy, policy => policy.RequireAssertion(context => HasScope(context, BankingWriteScope)));

        return services;
    }

    public static WebApplication MapBankingModule(this WebApplication app)
    {
        var group = app.MapGroup("api").WithTags("Banking");

        group.MapGet("banks", async (
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                var banks = await mediator.Send(new BanksQuery(), cancellationToken);
                return Results.Ok(banks.Select(BankDto.Create).ToList());
            })
            .RequireAuthorization(BankingWritePolicy)
            .Produces<List<BankDto>>()
            .WithName("ListBanks")
            .WithDescription("Lists banks.");

        group.MapPost("banks/{bankId:guid}/accounts", async (
                Guid bankId,
                [FromBody] OpenBankAccountRequestDto request,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                if (request is { CharacterId: not null, CompanyId: not null } or { CharacterId: null, CompanyId: null })
                {
                    return Results.Problem(
                        title: "Exactly one of characterId or companyId must be provided",
                        statusCode: StatusCodes.Status400BadRequest);
                }

                if (request.CharacterId is not null)
                {
                    var result = await mediator.Send(request.ToPersonalCommand(bankId), cancellationToken);

                    return result switch
                    {
                        OpenBankAccountResult.Opened opened => Results.Ok(BankAccountDto.Create(opened.BankAccount, companyName: null)),
                        OpenBankAccountResult.BankNotFound => Results.Problem(title: "Bank not found", statusCode: StatusCodes.Status404NotFound),
                        OpenBankAccountResult.CharacterNotFound => Results.Problem(title: "Character not found", statusCode: StatusCodes.Status404NotFound),
                        OpenBankAccountResult.NumberExhausted => NumberExhaustedProblem(),
                    };
                }

                var corporateResult = await mediator.Send(request.ToCorporateCommand(bankId), cancellationToken);

                return corporateResult switch
                {
                    OpenCorporateBankAccountResult.Opened opened => Results.Ok(BankAccountDto.Create(
                        opened.BankAccount,
                        await CompanyNames.FindAsync(opened.BankAccount, mediator, cancellationToken))),
                    OpenCorporateBankAccountResult.BankNotFound => Results.Problem(title: "Bank not found", statusCode: StatusCodes.Status404NotFound),
                    OpenCorporateBankAccountResult.CompanyNotFound => Results.Problem(title: "Company not found", statusCode: StatusCodes.Status404NotFound),
                    OpenCorporateBankAccountResult.NumberExhausted => NumberExhaustedProblem(),
                };
            })
            .RequireAuthorization(BankingWritePolicy)
            .Produces<BankAccountDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .WithName("OpenBankAccount")
            .WithDescription("Opens a bank account for a character (Personal) or a company (Corporate) — provide exactly one of characterId/companyId.");

        group.MapGet("characters/{characterId:guid}/bank-accounts", async (
                Guid characterId,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                var accounts = await mediator.Send(new BankAccountsByCharacterQuery(new CharacterId(characterId)), cancellationToken);
                return Results.Ok(accounts.Select(x => BankAccountDto.Create(x, companyName: null)).ToList());
            })
            .RequireAuthorization(BankingWritePolicy)
            .Produces<List<BankAccountDto>>()
            .WithName("ListCharacterBankAccounts")
            .WithDescription("Lists a character's personal bank accounts.");

        group.MapGet("companies/{companyId:guid}/bank-accounts", async (
                Guid companyId,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                var accounts = await mediator.Send(new BankAccountsByCompanyQuery(new CompanyId(companyId)), cancellationToken);
                var companyName = await CompanyNames.FindAsync(new CompanyId(companyId), mediator, cancellationToken);
                return Results.Ok(accounts.Select(x => BankAccountDto.Create(x, companyName)).ToList());
            })
            .RequireAuthorization(BankingWritePolicy)
            .Produces<List<BankAccountDto>>()
            .WithName("ListCompanyBankAccounts")
            .WithDescription("Lists a company's corporate bank accounts.");

        // The collection, filtered. managedBy is required for now: there is no use for an unfiltered
        // list of every account in the hive.
        group.MapGet("bank-accounts", async (
                [FromQuery] Guid? managedBy,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                if (managedBy is null)
                {
                    return Results.Problem(
                        title: "managedBy is required",
                        statusCode: StatusCodes.Status400BadRequest);
                }

                var accounts = await mediator.Send(new BankAccountsManagedByCharacterQuery(new CharacterId(managedBy.Value)), cancellationToken);
                return Results.Ok(accounts.Select(x => BankAccountDto.Create(x.BankAccount, x.CompanyName)).ToList());
            })
            .RequireAuthorization(BankingWritePolicy)
            .Produces<List<BankAccountDto>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .WithName("ListBankAccounts")
            .WithDescription("Lists the bank accounts the character in managedBy (required) may withdraw from: their personal accounts, plus the accounts of every company in which their position includes ManageFinances. The same rule decides whether a withdrawal or transfer is authorized.");

        // Its own route rather than a filter on the collection: it returns a reduced view for whoever
        // typed the number, not the account itself. A list because the number is free text a player
        // typed, and "no account holds it" is an empty result, not a missing resource. Nullable so a
        // missing number gets the same problem response as an invalid one.
        group.MapGet("bank-accounts/lookup-id", async (
                [FromQuery] string? number,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                var result = await mediator.Send(new BankAccountByNumberQuery(number ?? string.Empty), cancellationToken);

                return result switch
                {
                    BankAccountByNumberResult.Found found => Results.Ok(new List<BankAccountLookupDto> { BankAccountLookupDto.Create(found.BankAccount) }),
                    BankAccountByNumberResult.NotFound => Results.Ok(new List<BankAccountLookupDto>()),
                    BankAccountByNumberResult.InvalidNumber => Results.Problem(
                        title: "Not a valid account number; check the layout and check digits",
                        statusCode: StatusCodes.Status400BadRequest),
                };
            })
            .RequireAuthorization(BankingWritePolicy)
            .Produces<List<BankAccountLookupDto>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .WithName("ListBankAccountsByNumber")
            .WithDescription("Finds the bank account holding an account number (required; spaces and letter case are ignored): one element, or empty if no account holds it. Rejects a missing number or invalid check digits without looking it up.");

        group.MapGet("bank-accounts/{bankAccountId:guid}", async (
                Guid bankAccountId,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                var result = await mediator.Send(new BankAccountDetailsQuery(new BankAccountId(bankAccountId)), cancellationToken);

                return result switch
                {
                    BankAccountDetailsResult.Found found => Results.Ok(BankAccountDto.Create(
                        found.BankAccount,
                        await CompanyNames.FindAsync(found.BankAccount, mediator, cancellationToken))),
                    BankAccountDetailsResult.NotFound => Results.Problem(title: "Bank account not found", statusCode: StatusCodes.Status404NotFound),
                };
            })
            .RequireAuthorization(BankingWritePolicy)
            .Produces<BankAccountDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetBankAccount")
            .WithDescription("Gets bank account details.");

        group.MapGet("bank-accounts/{bankAccountId:guid}/transactions", async (
                Guid bankAccountId,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                var result = await mediator.Send(new BankAccountTransactionHistoryQuery(new BankAccountId(bankAccountId)), cancellationToken);

                return result switch
                {
                    BankAccountTransactionHistoryResult.Found found => Results.Ok(found.Transactions.Select(BankAccountTransactionDto.Create).ToList()),
                    BankAccountTransactionHistoryResult.BankAccountNotFound => Results.Problem(
                        title: "Bank account not found",
                        statusCode: StatusCodes.Status404NotFound),
                };
            })
            .RequireAuthorization(BankingWritePolicy)
            .Produces<List<BankAccountTransactionDto>>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("ListBankAccountTransactions")
            .WithDescription("Lists a bank account's most recent transactions (deposits, withdrawals, transfers), newest first.");

        group.MapPut("bank-accounts/{bankAccountId:guid}/deposit", async (
                Guid bankAccountId,
                [FromBody] DepositRequestDto request,
                [FromHeader(Name = IdempotencyKeyHeader)] string? idempotencyKey,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                if (!BookingReceipt.IsValidKey(idempotencyKey))
                {
                    return InvalidIdempotencyKeyProblem();
                }

                var result = await mediator.Send(request.ToCommand(bankAccountId, idempotencyKey!), cancellationToken);

                return result switch
                {
                    DepositResult.Deposited deposited => Results.Ok(new TransactionResultDto
                    {
                        TransactionId = deposited.TransactionId.Value,
                        Amount = deposited.Amount,
                        Fee = deposited.Fee,
                        NewBalance = deposited.NewBalance,
                    }),
                    DepositResult.InvalidSource => Results.Problem(
                        title: "Source must be 1 to 128 characters",
                        statusCode: StatusCodes.Status400BadRequest),
                    DepositResult.MissingCharacter => Results.Problem(
                        title: "characterId is required",
                        statusCode: StatusCodes.Status400BadRequest),
                    DepositResult.InvalidAmount => Results.Problem(
                        title: "Amount must be positive and in whole cents",
                        statusCode: StatusCodes.Status400BadRequest),
                    DepositResult.BankAccountNotFound => Results.Problem(title: "Bank account not found", statusCode: StatusCodes.Status404NotFound),
                    DepositResult.ConcurrentModification => ConcurrentModificationProblem(),
                    DepositResult.AccountClosed => AccountClosedProblem(),
                    DepositResult.KeyReused => IdempotencyKeyReusedProblem(),
                };
            })
            .RequireAuthorization(BankingWritePolicy)
            .Produces<TransactionResultDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .WithName("DepositToBankAccount")
            .WithDescription("Deposits cash into a bank account.");

        group.MapPut("bank-accounts/{bankAccountId:guid}/withdraw", async (
                Guid bankAccountId,
                [FromBody] WithdrawRequestDto request,
                [FromHeader(Name = IdempotencyKeyHeader)] string? idempotencyKey,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                if (!BookingReceipt.IsValidKey(idempotencyKey))
                {
                    return InvalidIdempotencyKeyProblem();
                }

                var result = await mediator.Send(request.ToCommand(bankAccountId, idempotencyKey!), cancellationToken);

                return result switch
                {
                    WithdrawResult.Withdrawn withdrawn => Results.Ok(new TransactionResultDto
                    {
                        TransactionId = withdrawn.TransactionId.Value,
                        Amount = withdrawn.Amount,
                        Fee = withdrawn.Fee,
                        NewBalance = withdrawn.NewBalance,
                    }),
                    WithdrawResult.InvalidSource => Results.Problem(
                        title: "Source must be 1 to 128 characters",
                        statusCode: StatusCodes.Status400BadRequest),
                    WithdrawResult.InvalidAmount => Results.Problem(
                        title: "Amount must be positive and in whole cents",
                        statusCode: StatusCodes.Status400BadRequest),
                    WithdrawResult.BankAccountNotFound => Results.Problem(title: "Bank account not found", statusCode: StatusCodes.Status404NotFound),
                    WithdrawResult.NotAuthorized => Results.Problem(
                        title: "Not authorized to transact on this account",
                        statusCode: StatusCodes.Status403Forbidden),
                    WithdrawResult.InsufficientBalance => InsufficientBalanceProblem(),
                    WithdrawResult.AccountClosed => AccountClosedProblem(),
                    WithdrawResult.ConcurrentModification => ConcurrentModificationProblem(),
                    WithdrawResult.KeyReused => IdempotencyKeyReusedProblem(),
                };
            })
            .RequireAuthorization(BankingWritePolicy)
            .Produces<TransactionResultDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .WithName("WithdrawFromBankAccount")
            .WithDescription("Withdraws cash from a bank account, e.g. for an ATM.");

        group.MapPut("bank-accounts/{bankAccountId:guid}/transaction", async (
                Guid bankAccountId,
                [FromBody] TransferRequestDto request,
                [FromHeader(Name = IdempotencyKeyHeader)] string? idempotencyKey,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                if (!BookingReceipt.IsValidKey(idempotencyKey))
                {
                    return InvalidIdempotencyKeyProblem();
                }

                var result = await mediator.Send(request.ToCommand(bankAccountId, idempotencyKey!), cancellationToken);

                return result switch
                {
                    TransferResult.Transferred transferred => Results.Ok(new TransactionResultDto
                    {
                        TransactionId = transferred.TransactionId.Value,
                        Amount = transferred.Amount,
                        Fee = transferred.Fee,
                        NewBalance = transferred.NewBalance,
                    }),
                    TransferResult.InvalidSource => Results.Problem(
                        title: "Source must be 1 to 128 characters",
                        statusCode: StatusCodes.Status400BadRequest),
                    TransferResult.InvalidAmount => Results.Problem(
                        title: "Amount must be positive and in whole cents",
                        statusCode: StatusCodes.Status400BadRequest),
                    TransferResult.SameAccount => Results.Problem(
                        title: "Can not transfer to the same bank account",
                        statusCode: StatusCodes.Status400BadRequest),
                    TransferResult.BankAccountNotFound => Results.Problem(title: "Bank account not found", statusCode: StatusCodes.Status404NotFound),
                    TransferResult.TargetBankAccountNotFound => Results.Problem(
                        title: "Target bank account not found",
                        statusCode: StatusCodes.Status404NotFound),
                    TransferResult.NotAuthorized => Results.Problem(
                        title: "Not authorized to transact on this account",
                        statusCode: StatusCodes.Status403Forbidden),
                    TransferResult.InsufficientBalance => InsufficientBalanceProblem(),
                    TransferResult.AccountClosed => AccountClosedProblem(),
                    TransferResult.ConcurrentModification => ConcurrentModificationProblem(),
                    TransferResult.KeyReused => IdempotencyKeyReusedProblem(),
                };
            })
            .RequireAuthorization(BankingWritePolicy)
            .Produces<TransactionResultDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .WithName("TransferBankAccountFunds")
            .WithDescription("Transfers cash to another bank account.");

        group.MapPut("bank-accounts/{bankAccountId:guid}/close", async (
                Guid bankAccountId,
                [FromBody] CloseBankAccountRequestDto request,
                [FromHeader(Name = IdempotencyKeyHeader)] string? idempotencyKey,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                if (!BookingReceipt.IsValidKey(idempotencyKey))
                {
                    return InvalidIdempotencyKeyProblem();
                }

                var result = await mediator.Send(request.ToCommand(bankAccountId, idempotencyKey!), cancellationToken);

                return result switch
                {
                    CloseBankAccountResult.Closed closed => Results.Ok(new TransactionResultDto
                    {
                        TransactionId = closed.TransactionId.Value,
                        Amount = closed.Amount,
                        Fee = closed.Fee,
                        NewBalance = 0m,
                    }),
                    CloseBankAccountResult.InvalidSource => Results.Problem(
                        title: "Source must be 1 to 128 characters",
                        statusCode: StatusCodes.Status400BadRequest),
                    CloseBankAccountResult.InvalidPayout invalid => Results.Problem(
                        title: invalid.Reason,
                        statusCode: StatusCodes.Status400BadRequest),
                    CloseBankAccountResult.SameAccount => Results.Problem(
                        title: "Can not transfer to the same bank account",
                        statusCode: StatusCodes.Status400BadRequest),
                    CloseBankAccountResult.BankAccountNotFound => Results.Problem(title: "Bank account not found", statusCode: StatusCodes.Status404NotFound),
                    CloseBankAccountResult.TargetBankAccountNotFound => Results.Problem(
                        title: "Target bank account not found",
                        statusCode: StatusCodes.Status404NotFound),
                    CloseBankAccountResult.NotAuthorized => Results.Problem(
                        title: "Only the owner can close a personal account; company accounts can't be closed yet",
                        statusCode: StatusCodes.Status403Forbidden),
                    CloseBankAccountResult.AccountClosed => AccountClosedProblem(),
                    CloseBankAccountResult.AccountIsShopPayout => AccountIsShopPayoutProblem(),
                    CloseBankAccountResult.BalanceNegative => BalanceNegativeProblem(),
                    CloseBankAccountResult.PayoutAboveMaximum => PayoutAboveMaxProblem(),
                    CloseBankAccountResult.ConcurrentModification => ConcurrentModificationProblem(),
                    CloseBankAccountResult.KeyReused => IdempotencyKeyReusedProblem(),
                };
            })
            .RequireAuthorization(BankingWritePolicy)
            .Produces<TransactionResultDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .WithName("CloseBankAccount")
            .WithDescription("Closes a personal bank account and, in the same booking, pays out its balance minus the fee: by transfer to targetBankAccountId (payout \"transfer\") or as whole tolars of cash up to maxPayout (payout \"cash\"). amount is the payout; the account ends at a zero balance and refuses every later booking.");

        group.MapPut("bank-accounts/{bankAccountId:guid}/purchase-company-shares", async (
                Guid bankAccountId,
                [FromBody] PurchaseCompanySharesRequestDto request,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                var result = await mediator.Send(request.ToCommand(bankAccountId), cancellationToken);

                return result switch
                {
                    PurchaseCompanySharesResult.Purchased purchased => Results.Ok(new TransactionResultDto
                    {
                        TransactionId = purchased.TransactionId.Value,
                        Amount = purchased.TotalPaid,
                        Fee = purchased.Fee,
                        NewBalance = purchased.NewBalance,
                    }),
                    PurchaseCompanySharesResult.BankAccountNotFound => Results.Problem(title: "Bank account not found", statusCode: StatusCodes.Status404NotFound),
                    PurchaseCompanySharesResult.CompanyNotFound => Results.Problem(title: "Company not found", statusCode: StatusCodes.Status404NotFound),
                    PurchaseCompanySharesResult.NotAuthorized => Results.Problem(
                        title: "Not authorized to transact on this account",
                        statusCode: StatusCodes.Status403Forbidden),
                    PurchaseCompanySharesResult.InsufficientBalance => InsufficientBalanceProblem(),
                    PurchaseCompanySharesResult.AccountClosed => AccountClosedProblem(),
                    PurchaseCompanySharesResult.InvalidQuantity => Results.Problem(
                        title: "Quantity must be positive",
                        statusCode: StatusCodes.Status400BadRequest),
                    PurchaseCompanySharesResult.InvalidPrice => Results.Problem(
                        title: "Price per share must be positive and in whole cents",
                        statusCode: StatusCodes.Status400BadRequest),
                };
            })
            .RequireAuthorization(BankingWritePolicy)
            .Produces<TransactionResultDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("PurchaseCompanyShares")
            .WithDescription("Debits a bank account and issues company shares to the acting character, atomically across the Banking and Companies modules.");

        return app;
    }

    // `code` and `retryable` let the Bridge decide without parsing the title, the same contract the
    // World module's problems follow (docs/bridge.md). Both 409s on the booking endpoints mean nothing
    // was booked; only a lost race is worth resending.
    internal static IResult InsufficientBalanceProblem() => Results.Problem(
        title: "Insufficient balance",
        statusCode: StatusCodes.Status409Conflict,
        extensions: new Dictionary<string, object?> { ["code"] = "insufficient_balance", ["retryable"] = false });

    internal static IResult AccountClosedProblem() => Results.Problem(
        title: "The bank account is closed",
        statusCode: StatusCodes.Status409Conflict,
        extensions: new Dictionary<string, object?> { ["code"] = "account_closed", ["retryable"] = false });

    internal static IResult AccountIsShopPayoutProblem() => Results.Problem(
        title: "The account is a shop's payout account and can't be closed",
        statusCode: StatusCodes.Status409Conflict,
        extensions: new Dictionary<string, object?> { ["code"] = "account_is_shop_payout", ["retryable"] = false });

    internal static IResult BalanceNegativeProblem() => Results.Problem(
        title: "The account has a negative balance; settle the debt before closing it",
        statusCode: StatusCodes.Status409Conflict,
        extensions: new Dictionary<string, object?> { ["code"] = "balance_negative", ["retryable"] = false });

    internal static IResult PayoutAboveMaxProblem() => Results.Problem(
        title: "The cash payout is above maxPayout",
        statusCode: StatusCodes.Status409Conflict,
        extensions: new Dictionary<string, object?> { ["code"] = "payout_above_max", ["retryable"] = false });

    internal static IResult ConcurrentModificationProblem() => Results.Problem(
        title: "Another operation already committed against this account",
        statusCode: StatusCodes.Status409Conflict,
        extensions: new Dictionary<string, object?> { ["code"] = "concurrent_modification", ["retryable"] = true });

    /// <summary>
    /// Read by the endpoint itself so a missing key gets a problem body rather than the framework's
    /// empty 400. That leaves the parameter optional in the OpenAPI document, so Program.cs marks it
    /// required there.
    /// </summary>
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    internal static IResult InvalidIdempotencyKeyProblem() => Results.Problem(
        title: $"The {IdempotencyKeyHeader} header is required, 1 to {BookingReceipt.MaxKeyLength} characters",
        statusCode: StatusCodes.Status400BadRequest);

    // Same contract as the 409s above. Resending won't help: the key already stands for another request.
    internal static IResult IdempotencyKeyReusedProblem() => Results.Problem(
        title: $"This {IdempotencyKeyHeader} was already used for a different request",
        statusCode: StatusCodes.Status422UnprocessableEntity,
        extensions: new Dictionary<string, object?> { ["code"] = "idempotency_key_reused", ["retryable"] = false });

    private static IResult NumberExhaustedProblem() => Results.Problem(
        title: "Could not issue a unique account number; try again",
        statusCode: StatusCodes.Status503ServiceUnavailable);

    private static bool HasScope(Microsoft.AspNetCore.Authorization.AuthorizationHandlerContext context, string scope)
        => (context.User.FindFirst("scope")?.Value ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Contains(scope);
}
