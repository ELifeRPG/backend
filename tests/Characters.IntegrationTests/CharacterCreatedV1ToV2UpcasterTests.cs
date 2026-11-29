using System.Text.Json;
using ELifeRPG.Characters.Application.Characters;
using ELifeRPG.Characters.Domain;
using ELifeRPG.Characters.Infrastructure.Common;
using ELifeRPG.Characters.Infrastructure.Upcasters;
using ELifeRPG.Characters.Infrastructure.Upgrades;
using ELifeRPG.Shared.Kernel;
using Marten;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace ELifeRPG.Characters.IntegrationTests;

/// <summary>
/// The pure v1 → v2 mapping, then the same path against Postgres: a v1 event written under the
/// real <c>character_created</c> type name is read back through the upcaster, and
/// <see cref="CharacterDocumentUpgrade"/> rebuilds the documents from it.
///
/// The database tests rebuild every character document in the shared test database, so they run in
/// a collection that is not parallelised with the other tests in this assembly.
/// </summary>
[Collection(CharacterDocumentRebuildCollection.Name)]
public sealed class CharacterCreatedV1ToV2UpcasterTests
{
    private static readonly Guid AccountGuid = Guid.NewGuid();
    private static readonly Guid ServerGuid = Guid.NewGuid();

    [Theory]
    [InlineData("Max Mustermann", "Max", "Mustermann")]
    [InlineData("Corporate Bank Test Character", "Corporate Bank Test", "Character")]
    [InlineData("Alice", "Alice", CharacterCreatedV1ToV2Upcaster.UnknownLastName)]
    [InlineData("  Max   Peter  Mustermann ", "Max Peter", "Mustermann")]
    [InlineData("", CharacterCreatedV1ToV2Upcaster.UnknownLastName, CharacterCreatedV1ToV2Upcaster.UnknownLastName)]
    public void Map_V1_SplitsNameOnTheLastWord(string v1Name, string first, string last)
    {
        var mapped = CharacterCreatedV1ToV2Upcaster.Map(V1Json(Guid.NewGuid(), v1Name));

        Assert.Equal(new CharacterName(first, last), mapped.Name);
    }

    [Fact]
    public void Map_V1_UsesDefaultAppearanceAndKeepsIds()
    {
        var id = Guid.NewGuid();

        var mapped = CharacterCreatedV1ToV2Upcaster.Map(V1Json(id, "Max Mustermann"));

        Assert.Equal(new CharacterAppearance("default", "default"), mapped.Appearance);
        Assert.Equal(new CharacterId(id), mapped.Id);
        Assert.Equal(new AccountId(AccountGuid), mapped.AccountId);
        Assert.Equal(new GameServerId(ServerGuid), mapped.CurrentServerId);
    }

    [Fact]
    public void Map_V1WithoutCurrentServerId_LeavesItDefault()
    {
        using var json = JsonDocument.Parse($$"""{"Id": "{{Guid.NewGuid()}}", "Name": "Max Mustermann", "AccountId": "{{AccountGuid}}"}""");

        var mapped = CharacterCreatedV1ToV2Upcaster.Map(json.RootElement);

        Assert.Equal(default, mapped.CurrentServerId);
    }

    [Fact]
    public void Map_V2_IsReadUnchanged()
    {
        var id = Guid.NewGuid();
        using var json = JsonDocument.Parse($$"""
            {"Id": "{{id}}", "Name": {"Last": "Müller", "First": "jürgen"}, "AccountId": "{{AccountGuid}}",
             "Appearance": {"Head": "white_02", "SkinTone": "White"}, "CurrentServerId": "{{ServerGuid}}"}
            """);

        var mapped = CharacterCreatedV1ToV2Upcaster.Map(json.RootElement);

        Assert.Equal(new CharacterName("jürgen", "Müller"), mapped.Name);
        Assert.Equal(new CharacterAppearance("White", "white_02"), mapped.Appearance);
        Assert.Equal(new CharacterId(id), mapped.Id);
    }

    [Fact]
    public async Task AggregateStream_OverAStoredV1Event_ReturnsTheUpcastCharacter()
    {
        await using var provider = TestServices.BuildProvider();
        var characterId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        await AppendV1EventAsync(characterId, accountId, "Legacy Test Character");

        await using var session = provider.GetRequiredService<ICharactersStore>().LightweightSession();
        var character = await session.Events.AggregateStreamAsync<Character>(characterId);

        Assert.NotNull(character);
        Assert.Equal(new CharacterName("Legacy Test", "Character"), character.Name);
        Assert.Equal(new CharacterAppearance("default", "default"), character.Appearance);
        Assert.Equal(new AccountId(accountId), character.AccountId);
    }

    [Fact]
    public async Task DocumentUpgrade_RebuildsOutdatedDocumentsFromUpcastEvents()
    {
        await using var provider = TestServices.BuildProvider();
        var store = provider.GetRequiredService<ICharactersStore>();
        Guid accountId;
        using (var accountScope = provider.CreateScope())
        {
            accountId = (await TestAccounts.CreateAsync(accountScope.ServiceProvider)).Id.Value;
        }

        var legacyId = Guid.NewGuid();
        await AppendV1EventAsync(legacyId, accountId, "Alice");

        // A current character on the same account, whose document is then stripped back to the old
        // shape: this is what makes the upgrade's "any outdated document?" check fire.
        CharacterId currentId;
        await using (var scope = provider.CreateAsyncScope())
        {
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            var created = await mediator.Send(new CreateCharacterCommand(new AccountId(accountId), "Max", "Mustermann", "white", "white_02"));
            if (created is not CreateCharacterResult.Created c)
            {
                throw new Xunit.Sdk.XunitException($"Expected Created, got {created}");
            }

            currentId = c.CharacterId;
        }

        await using (var connection = new NpgsqlConnection(TestServices.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                "update characters.mt_doc_character set data = data - 'Appearance' where id = $1", connection);
            command.Parameters.AddWithValue(currentId.Value);
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }

        await new CharacterDocumentUpgrade(store).RunAsync(CancellationToken.None);

        await using var queryScope = provider.CreateAsyncScope();
        var characters = await queryScope.ServiceProvider.GetRequiredService<IMediator>()
            .Send(new CharactersQuery(new AccountId(accountId)));

        var legacy = Assert.Single(characters, x => x.Id == new CharacterId(legacyId));
        Assert.Equal(new CharacterName("Alice", CharacterCreatedV1ToV2Upcaster.UnknownLastName), legacy.Name);
        Assert.Equal(new CharacterAppearance("default", "default"), legacy.Appearance);

        var current = Assert.Single(characters, x => x.Id == currentId);
        Assert.Equal(new CharacterName("Max", "Mustermann"), current.Name);
        Assert.Equal(new CharacterAppearance("white", "white_02"), current.Appearance);
    }

    private static JsonElement V1Json(Guid id, string name)
        => JsonDocument.Parse($$"""
            {"Id": "{{id}}", "Name": {{JsonSerializer.Serialize(name)}}, "AccountId": "{{AccountGuid}}", "CurrentServerId": "{{ServerGuid}}"}
            """).RootElement;

    /// <summary>
    /// Writes a v1 event exactly as the code before issue #212 did: a separate store on the same
    /// schema, with the old event shape mapped to the real type name and no projection.
    /// </summary>
    private static async Task AppendV1EventAsync(Guid characterId, Guid accountId, string name)
    {
        using var legacyStore = DocumentStore.For(options =>
        {
            options.Connection(TestServices.ConnectionString);
            options.Events.DatabaseSchemaName = "characters";
            options.DatabaseSchemaName = "characters";
            options.Events.MapEventType<V1CharacterCreated>("character_created");
        });

        await using var session = legacyStore.LightweightSession();
        session.Events.StartStream(characterId, new V1CharacterCreated(characterId, accountId, name, ServerGuid));
        await session.SaveChangesAsync();
    }

    private sealed record V1CharacterCreated(Guid Id, Guid AccountId, string Name, Guid CurrentServerId);
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class CharacterDocumentRebuildCollection
{
    public const string Name = "CharacterDocumentRebuild";
}
