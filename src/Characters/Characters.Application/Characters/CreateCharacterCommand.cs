using ELifeRPG.Accounts.Application.Accounts;
using ELifeRPG.Accounts.Domain;
using ELifeRPG.Characters.Application.Common;
using ELifeRPG.Characters.Domain.Events;
using ELifeRPG.Characters.Domain.Exceptions;

namespace ELifeRPG.Characters.Application.Characters;

public union CreateCharacterResult(
    CreateCharacterResult.Created,
    CreateCharacterResult.AccountNotFound,
    CreateCharacterResult.AccountLocked,
    CreateCharacterResult.InvalidName,
    CreateCharacterResult.InvalidAppearance)
{
    public record Created(CharacterId CharacterId, CharacterName Name, CharacterAppearance Appearance);

    public record InvalidName(string Reason);

    public record InvalidAppearance(string Reason);

    public record AccountNotFound;

    public record AccountLocked;
}

/// <summary>
/// Carries the name and appearance as the caller sent them. The handler validates them through
/// <see cref="CharacterName.Create"/> and <see cref="CharacterAppearance.Create"/> before anything
/// else, so an invalid request costs no account or server lookup.
/// </summary>
public sealed record CreateCharacterCommand(
    AccountId AccountId,
    string FirstName,
    string LastName,
    string SkinTone,
    string Head) : IRequest<CreateCharacterResult>;

public sealed class CreateCharacterHandler(ICharacterRepository characterRepository, IMediator mediator, ICurrentGameServer currentGameServer)
    : IRequestHandler<CreateCharacterCommand, CreateCharacterResult>
{
    public async ValueTask<CreateCharacterResult> Handle(CreateCharacterCommand request, CancellationToken cancellationToken)
    {
        CharacterName name;
        CharacterAppearance appearance;
        try
        {
            name = CharacterName.Create(request.FirstName, request.LastName);
            appearance = CharacterAppearance.Create(request.SkinTone, request.Head);
        }
        catch (InvalidCharacterNameException exception)
        {
            return new CreateCharacterResult.InvalidName(exception.Message);
        }
        catch (InvalidCharacterAppearanceException exception)
        {
            return new CreateCharacterResult.InvalidAppearance(exception.Message);
        }

        var accountLookup = await mediator.Send(new AccountLookupQuery(request.AccountId), cancellationToken);

        if (accountLookup is AccountLookupResult.NotFound)
        {
            return new CreateCharacterResult.AccountNotFound();
        }

        if (accountLookup is AccountLookupResult.Found { Status: AccountStatus.Locked })
        {
            return new CreateCharacterResult.AccountLocked();
        }

        var characterId = new CharacterId(Guid.NewGuid());
        var serverId = await currentGameServer.GetIdAsync(cancellationToken);
        var domainEvent = new CharacterCreated(characterId, request.AccountId, name, appearance, serverId);
        var character = Character.Create(domainEvent);

        characterRepository.StartStream(character, domainEvent);
        await characterRepository.SaveChangesAsync(cancellationToken);

        return new CreateCharacterResult.Created(characterId, name, appearance);
    }
}
