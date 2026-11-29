using ELifeRPG.Accounts.Application.Sessions;
using ELifeRPG.Accounts.Domain;
using ELifeRPG.Accounts.Domain.Events;
using ELifeRPG.Characters.Application.Characters;
using ELifeRPG.Characters.Application.Common;
using ELifeRPG.Characters.Domain;
using ELifeRPG.Shared.Kernel;
using Marten;
using Mediator;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ELifeRPG.Characters.IntegrationTests;

/// <summary>
/// Requires the local infra stack (`docker compose up -d`) and the devcontainer connected to its
/// network — see README.md. Not run as part of a normal `dotnet test` against an empty environment.
/// </summary>
public sealed class CreateCharacterCommandTests : IAsyncLifetime
{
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
    public async Task Handle_ForActiveAccount_CreatesCharacter()
    {
        // CreateScope()/Dispose() throws here: MartenCharacterRepository (scoped) only implements
        // IAsyncDisposable, and the sync ServiceProviderEngineScope.Dispose() path rejects that.
        await using var scope = _provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var accountId = await CreateActiveAccountAsync();

        var result = await mediator.Send(ValidCommand(accountId));

        Assert.True(result is CreateCharacterResult.Created, $"Expected Created, got {result}");
    }

    [Fact]
    public async Task Handle_ForUnknownAccount_ReturnsAccountNotFound()
    {
        // CreateScope()/Dispose() throws here: MartenCharacterRepository (scoped) only implements
        // IAsyncDisposable, and the sync ServiceProviderEngineScope.Dispose() path rejects that.
        await using var scope = _provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var unknownAccountId = new AccountId(Guid.NewGuid());

        var result = await mediator.Send(ValidCommand(unknownAccountId));

        Assert.True(result is CreateCharacterResult.AccountNotFound, $"Expected AccountNotFound, got {result}");
    }

    [Fact]
    public async Task Handle_ForLockedAccount_ReturnsAccountLocked()
    {
        // CreateScope()/Dispose() throws here: MartenCharacterRepository (scoped) only implements
        // IAsyncDisposable, and the sync ServiceProviderEngineScope.Dispose() path rejects that.
        await using var scope = _provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var accountId = await CreateActiveAccountAsync();

        var accountSession = scope.ServiceProvider.GetRequiredService<IDocumentSession>();
        accountSession.Events.Append(accountId.Value, new AccountLocked(accountId));
        await accountSession.SaveChangesAsync();

        var result = await mediator.Send(ValidCommand(accountId));

        Assert.True(result is CreateCharacterResult.AccountLocked, $"Expected AccountLocked, got {result}");
    }

    [Fact]
    public async Task Handle_CharactersQuery_ReturnsCreatedCharactersForAccount()
    {
        // CreateScope()/Dispose() throws here: MartenCharacterRepository (scoped) only implements
        // IAsyncDisposable, and the sync ServiceProviderEngineScope.Dispose() path rejects that.
        await using var scope = _provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var accountId = await CreateActiveAccountAsync();

        var created = await mediator.Send(ValidCommand(accountId));
        Assert.True(created is CreateCharacterResult.Created, $"Expected Created, got {created}");

        var characters = await mediator.Send(new CharactersQuery(accountId));

        Assert.Contains(characters, character => character.AccountId == accountId);
    }

    [Fact]
    public async Task Handle_CharacterCreatedUnderOneServer_IsVisibleFromAnotherServer()
    {
        // Hive model: servers are maps in one shared world, so a character created via one
        // gameserver must be reachable from another. This asserts the exact opposite of the
        // pre-hive behaviour.
        var accountId = await CreateAccountAsync();

        CharacterId characterId;
        await using (var scope = _provider.CreateAsyncScope())
        {
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            var result = await mediator.Send(ValidCommand(accountId), CancellationToken.None);
            Assert.True(result is CreateCharacterResult.Created, $"Expected Created, got {result}");
            if (result is not CreateCharacterResult.Created createdCharacter)
            {
                throw new InvalidOperationException("Unreachable.");
            }

            characterId = createdCharacter.CharacterId;

            var lookupFromCreatingServer = await mediator.Send(new CharacterLookupQuery(characterId), CancellationToken.None);
            Assert.True(lookupFromCreatingServer is CharacterLookupResult.Found, $"Expected Found from the creating server, got {lookupFromCreatingServer}");
        }

        await using var otherProvider = TestServices.BuildProvider("gameserver-two");
        await using var otherScope = otherProvider.CreateAsyncScope();
        var otherMediator = otherScope.ServiceProvider.GetRequiredService<IMediator>();

        var lookupFromOtherServer = await otherMediator.Send(new CharacterLookupQuery(characterId), CancellationToken.None);

        Assert.True(lookupFromOtherServer is CharacterLookupResult.Found, $"Expected Found from another server, got {lookupFromOtherServer}");
    }

    [Fact]
    public async Task Handle_StampsTheCreatingServerOntoTheCharacter()
    {
        var accountId = await CreateAccountAsync();

        await using var scope = _provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var currentServer = scope.ServiceProvider.GetRequiredService<ICurrentGameServer>();
        var expectedServerId = await currentServer.GetIdAsync(CancellationToken.None);

        var result = await mediator.Send(ValidCommand(accountId), CancellationToken.None);
        Assert.True(result is CreateCharacterResult.Created, $"Expected Created, got {result}");
        if (result is not CreateCharacterResult.Created created)
        {
            throw new InvalidOperationException("Unreachable.");
        }

        var characters = await mediator.Send(new CharactersQuery(accountId), CancellationToken.None);
        var stamped = characters.Single(x => x.Id == created.CharacterId);

        Assert.Equal(expectedServerId, stamped.CurrentServerId);
    }

    [Fact]
    public async Task Handle_ForNonexistentCharacter_ReturnsNotFound()
    {
        // CreateScope()/Dispose() throws here: MartenCharacterRepository (scoped) only implements
        // IAsyncDisposable, and the sync ServiceProviderEngineScope.Dispose() path rejects that.
        await using var scope = _provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var nonexistentCharacterId = new CharacterId(Guid.NewGuid());

        var lookup = await mediator.Send(new CharacterLookupQuery(nonexistentCharacterId), CancellationToken.None);

        Assert.True(lookup is CharacterLookupResult.NotFound, $"Expected NotFound, got {lookup}");
    }

    [Fact]
    public async Task Handle_StoresNameAndAppearanceExactlyAsSent()
    {
        await using var scope = _provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var accountId = await CreateActiveAccountAsync();

        var result = await mediator.Send(new CreateCharacterCommand(accountId, "jürgen", "Müller-Lüdenscheidt", "White", "white_02"));
        if (result is not CreateCharacterResult.Created created)
        {
            throw new Xunit.Sdk.XunitException($"Expected Created, got {result}");
        }

        var stored = (await mediator.Send(new CharactersQuery(accountId))).Single(x => x.Id == created.CharacterId);

        Assert.Equal("jürgen", stored.Name.First);
        Assert.Equal("Müller-Lüdenscheidt", stored.Name.Last);
        Assert.Equal("White", stored.Appearance.SkinTone);
        Assert.Equal("white_02", stored.Appearance.Head);
        Assert.Equal(stored.Name, created.Name);
        Assert.Equal(stored.Appearance, created.Appearance);
    }

    [Theory]
    [InlineData(CharacterName.FirstMinLength, CharacterName.LastMinLength, 1)]
    [InlineData(CharacterName.FirstMaxLength, CharacterName.LastMaxLength, CharacterAppearance.MaxLength)]
    public async Task Handle_AtLengthBoundaries_CreatesCharacter(int firstLength, int lastLength, int idLength)
    {
        await using var scope = _provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var accountId = await CreateActiveAccountAsync();
        var id = new string('a', idLength);

        var result = await mediator.Send(new CreateCharacterCommand(
            accountId, new string('a', firstLength), new string('a', lastLength), id, id));

        Assert.True(result is CreateCharacterResult.Created, $"Expected Created, got {result}");
    }

    [Theory]
    [InlineData(CharacterName.FirstMinLength - 1, CharacterName.LastMinLength)]
    [InlineData(CharacterName.FirstMaxLength + 1, CharacterName.LastMinLength)]
    [InlineData(CharacterName.FirstMinLength, CharacterName.LastMinLength - 1)]
    [InlineData(CharacterName.FirstMinLength, CharacterName.LastMaxLength + 1)]
    public async Task Handle_WithNameOutOfRange_ReturnsInvalidNameAndStoresNothing(int firstLength, int lastLength)
    {
        await using var scope = _provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var accountId = await CreateActiveAccountAsync();

        var result = await mediator.Send(new CreateCharacterCommand(
            accountId, new string('a', firstLength), new string('a', lastLength), "white", "white_02"));

        Assert.True(result is CreateCharacterResult.InvalidName, $"Expected InvalidName, got {result}");
        Assert.Empty(await mediator.Send(new CharactersQuery(accountId)));
    }

    [Theory]
    [InlineData("", "white_02")]
    [InlineData("white", " ")]
    [InlineData("white", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public async Task Handle_WithInvalidAppearance_ReturnsInvalidAppearanceAndStoresNothing(string skinTone, string head)
    {
        await using var scope = _provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var accountId = await CreateActiveAccountAsync();

        var result = await mediator.Send(new CreateCharacterCommand(accountId, "Max", "Mustermann", skinTone, head));

        Assert.True(result is CreateCharacterResult.InvalidAppearance, $"Expected InvalidAppearance, got {result}");
        Assert.Empty(await mediator.Send(new CharactersQuery(accountId)));
    }

    [Fact]
    public async Task Handle_WithInvalidName_IsRejectedBeforeTheAccountLookup()
    {
        await using var scope = _provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

        var result = await mediator.Send(new CreateCharacterCommand(new AccountId(Guid.NewGuid()), " Max", "Mustermann", "white", "white_02"));

        Assert.True(result is CreateCharacterResult.InvalidName, $"Expected InvalidName, got {result}");
    }

    [Fact]
    public async Task Handle_TwoCharactersWithTheSameName_BothSucceed()
    {
        await using var scope = _provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var accountId = await CreateActiveAccountAsync();

        var first = await mediator.Send(ValidCommand(accountId));
        var second = await mediator.Send(ValidCommand(accountId));

        Assert.True(first is CreateCharacterResult.Created, $"Expected Created, got {first}");
        Assert.True(second is CreateCharacterResult.Created, $"Expected Created, got {second}");
    }

    private static CreateCharacterCommand ValidCommand(AccountId accountId)
        => new(accountId, "Max", "Mustermann", "white", "white_02");

    private async Task<AccountId> CreateAccountAsync()
    {
        // CreateScope()/Dispose() throws here: MartenCharacterRepository (scoped) only implements
        // IAsyncDisposable, and the sync ServiceProviderEngineScope.Dispose() path rejects that.
        await using var scope = _provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        return await CreateActiveAccountAsync();
    }

    // Accounts come from portal signup now, not from joining the gameserver:
    // CreateSessionCommand no longer creates one. See TestAccounts.
    private async Task<AccountId> CreateActiveAccountAsync()
    {
        using var scope = _provider.CreateScope();
        return (await TestAccounts.CreateAsync(scope.ServiceProvider)).Id;
    }
}
