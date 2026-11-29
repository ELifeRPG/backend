using ELifeRPG.Shared.Kernel;
using ELifeRPG.Accounts.Domain;

namespace ELifeRPG.Accounts.Api.Whitelist;

public sealed record WhitelistApplicationDto
{
    public required Guid WhitelistApplicationId { get; init; }

    public required Guid AccountId { get; init; }

    public required string ApplicationText { get; init; }

    [WireEnum(typeof(WhitelistApplicationStatus))]

    public required string Status { get; init; }

    public static WhitelistApplicationDto Create(WhitelistApplication source) => new()
    {
        WhitelistApplicationId = source.Id.Value,
        AccountId = source.AccountId.Value,
        ApplicationText = source.ApplicationText,
        Status = source.Status.ToString(),
    };
}
