using ELifeRPG.Characters.Api.Characters;
using ELifeRPG.Characters.Api.Common;
using ELifeRPG.Characters.Application.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

// ReSharper disable once CheckNamespace
namespace Microsoft.AspNetCore.Builder;

public static class CharacterModule
{
    public const string CharactersWriteScope = "gameserver:characters:write";
    public const string SkillsWriteScope = "gameserver:skills:write";
    public const string SkillsManageScope = "gameserver:skills:manage";
    private const string CharactersWritePolicy = "Characters.Write";
    internal const string SkillsWritePolicy = "Skills.Write";
    internal const string SkillsManagePolicy = "Skills.Manage";

    public static IServiceCollection AddCharacterModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddCharacterInfrastructure(configuration);
        services.AddScoped<ICurrentGameServerClientId, HttpContextCurrentGameServerClientId>();
        services.AddScoped<ICurrentGameServer, RegistryCurrentGameServer>();

        services.AddAuthorizationBuilder()
            .AddPolicy(CharactersWritePolicy, policy => policy.RequireAssertion(context =>
                (context.User.FindFirst("scope")?.Value ?? string.Empty)
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Contains(CharactersWriteScope)))
            .AddPolicy(SkillsWritePolicy, policy => policy.RequireAssertion(context =>
                (context.User.FindFirst("scope")?.Value ?? string.Empty)
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Contains(SkillsWriteScope)))
            .AddPolicy(SkillsManagePolicy, policy => policy.RequireAssertion(context =>
                (context.User.FindFirst("scope")?.Value ?? string.Empty)
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Contains(SkillsManageScope)));

        return services;
    }

    public static WebApplication MapCharacterModule(this WebApplication app)
    {
        var group = app.MapGroup("api").WithTags("Characters");

        group.MapPost("characters", async (
                [FromBody] CreateCharacterRequestDto request,
                IMediator mediator,
                ICurrentGameServer currentGameServer,
                CancellationToken cancellationToken) =>
            {
                var result = await mediator.Send(request.ToCommand(), cancellationToken);

                return result switch
                {
                    // RegistryCurrentGameServer caches per scope, so this is a repeat of the
                    // handler's own lookup, not a second registry round-trip.
                    CreateCharacterResult.Created created => Results.Ok(CharacterDto.Create(
                        created, await currentGameServer.GetIdAsync(cancellationToken))),
                    CreateCharacterResult.InvalidName invalid => Results.Problem(
                        title: "Invalid name",
                        detail: invalid.Reason,
                        statusCode: StatusCodes.Status400BadRequest),
                    CreateCharacterResult.InvalidAppearance invalid => Results.Problem(
                        title: "Invalid appearance",
                        detail: invalid.Reason,
                        statusCode: StatusCodes.Status400BadRequest),
                    CreateCharacterResult.AccountNotFound => Results.Problem(
                        title: "Account not found",
                        statusCode: StatusCodes.Status404NotFound),
                    CreateCharacterResult.AccountLocked => Results.Problem(
                        title: "Account locked",
                        detail: "This account is currently locked. Contact the server owner.",
                        statusCode: StatusCodes.Status403Forbidden),
                };
            })
            .RequireAuthorization(CharactersWritePolicy)
            .Produces<CharacterDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("CreateCharacter")
            .WithDescription("Creates a new character for an account. Name and appearance are set here and are immutable afterwards; an invalid name or appearance is a 400 problem document.");

        group.MapGet("accounts/{accountId:guid}/characters", async (
                Guid accountId,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                var characters = await mediator.Send(new CharactersQuery(new AccountId(accountId)), cancellationToken);
                return Results.Ok(characters.Select(CharacterDto.Create).ToList());
            })
            .RequireAuthorization(CharactersWritePolicy)
            .Produces<List<CharacterDto>>()
            .WithName("ListAccountCharacters")
            .WithDescription("Lists characters for an account.");

        group.MapPost("characters/{characterId:guid}/sessions", async (
                Guid characterId,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                var result = await mediator.Send(new StartCharacterSessionCommand(new CharacterId(characterId)), cancellationToken);

                return result switch
                {
                    StartCharacterSessionResult.Started => Results.Ok(),
                    StartCharacterSessionResult.CharacterNotFound => Results.Problem(
                        title: "Character not found",
                        statusCode: StatusCodes.Status404NotFound),
                };
            })
            .RequireAuthorization(CharactersWritePolicy)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("StartCharacterSession")
            .WithDescription("Starts a character's in-game session, e.g. when a player selects this character. Starting again while already active simply supersedes the previous session — there's no gameserver-crash/restart cleanup yet, so a stale active flag must not permanently block reselecting.");

        group.MapDelete("characters/{characterId:guid}/sessions", async (
                Guid characterId,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                var result = await mediator.Send(new EndCharacterSessionCommand(new CharacterId(characterId)), cancellationToken);

                return result switch
                {
                    EndCharacterSessionResult.Ended => Results.Ok(),
                    EndCharacterSessionResult.CharacterNotFound => Results.Problem(
                        title: "Character not found",
                        statusCode: StatusCodes.Status404NotFound),
                };
            })
            .RequireAuthorization(CharactersWritePolicy)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("EndCharacterSession")
            .WithDescription("Ends a character's in-game session, e.g. on player disconnect.");

        group.MapSkillsEndpoints();

        return app;
    }
}
