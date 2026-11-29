using ELifeRPG.Banking.Api.BankAccounts;
using ELifeRPG.Banking.Application.BankAccounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Xunit;

namespace ELifeRPG.Banking.IntegrationTests;

/// <summary>
/// The 409s on the booking endpoints tell the Bridge whether resending can help. Pure functions, so
/// no provider or database; they live here because Banking.Api grants this assembly InternalsVisibleTo.
/// </summary>
public sealed class BankingEndpointContractTests
{
    [Fact]
    public void InsufficientBalance_IsNotRetryable()
    {
        var problem = Assert.IsType<ProblemHttpResult>(BankingModule.InsufficientBalanceProblem()).ProblemDetails;

        Assert.Equal(StatusCodes.Status409Conflict, problem.Status);
        Assert.Equal("insufficient_balance", problem.Extensions["code"]);
        Assert.Equal(false, problem.Extensions["retryable"]);
    }

    [Fact]
    public void ConcurrentModification_IsRetryable()
    {
        var problem = Assert.IsType<ProblemHttpResult>(BankingModule.ConcurrentModificationProblem()).ProblemDetails;

        Assert.Equal(StatusCodes.Status409Conflict, problem.Status);
        Assert.Equal("concurrent_modification", problem.Extensions["code"]);
        Assert.Equal(true, problem.Extensions["retryable"]);
    }

    [Fact]
    public void IdempotencyKeyReused_Is422AndNotRetryable()
    {
        var result = Assert.IsType<ProblemHttpResult>(BankingModule.IdempotencyKeyReusedProblem());

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, result.StatusCode);
        Assert.Equal("idempotency_key_reused", result.ProblemDetails.Extensions["code"]);
        Assert.Equal(false, result.ProblemDetails.Extensions["retryable"]);
    }

    [Fact]
    public void InvalidIdempotencyKey_Is400()
    {
        var result = Assert.IsType<ProblemHttpResult>(BankingModule.InvalidIdempotencyKeyProblem());

        Assert.Equal(StatusCodes.Status400BadRequest, result.StatusCode);
    }

    [Fact]
    public void AccountClosed_IsNotRetryable()
    {
        var problem = Assert.IsType<ProblemHttpResult>(BankingModule.AccountClosedProblem()).ProblemDetails;

        Assert.Equal(StatusCodes.Status409Conflict, problem.Status);
        Assert.Equal("account_closed", problem.Extensions["code"]);
        Assert.Equal(false, problem.Extensions["retryable"]);
    }

    [Theory]
    [InlineData("payout_above_max")]
    [InlineData("balance_negative")]
    [InlineData("account_is_shop_payout")]
    public void CloseRefusals_AreNotRetryable(string code)
    {
        var result = code switch
        {
            "payout_above_max" => BankingModule.PayoutAboveMaxProblem(),
            "balance_negative" => BankingModule.BalanceNegativeProblem(),
            _ => BankingModule.AccountIsShopPayoutProblem(),
        };
        var problem = Assert.IsType<ProblemHttpResult>(result).ProblemDetails;

        Assert.Equal(StatusCodes.Status409Conflict, problem.Status);
        Assert.Equal(code, problem.Extensions["code"]);
        Assert.Equal(false, problem.Extensions["retryable"]);
    }

    [Theory]
    [InlineData("Cash", ClosingPayout.Cash)]
    [InlineData("transfer", ClosingPayout.Transfer)]
    [InlineData("1", default(ClosingPayout))]
    [InlineData("wire", default(ClosingPayout))]
    public void ClosePayout_ParsesMemberNamesInAnyCase_NeverOrdinals(string payout, ClosingPayout expected)
    {
        var request = new CloseBankAccountRequestDto { CharacterId = Guid.NewGuid(), Payout = payout };

        Assert.Equal(expected, request.ToCommand(Guid.NewGuid(), "key").Payout);
    }
}
