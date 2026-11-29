using ELifeRPG.Characters.Domain;
using ELifeRPG.Characters.Infrastructure.Common;
using ELifeRPG.Characters.Infrastructure.Upcasters;
using ELifeRPG.Shared.Infrastructure;
using Marten;
using Weasel.Postgresql.Tables;

namespace ELifeRPG.Characters.Infrastructure.Upgrades;

/// <summary>
/// Rebuilds the stored character documents after <see cref="CharacterCreatedV1ToV2Upcaster"/> was
/// introduced (issue #212). The upcaster only changes how events are read; documents written before
/// that still hold <c>"Name": "…"</c> and no <c>Appearance</c>, and the API cannot read them.
/// Rebuilding <see cref="CharacterProjection"/> replays every stream through the upcaster and
/// rewrites them.
///
/// Run by the Upgrader before the API starts. It first checks whether any document lacks
/// <c>Appearance</c>, so once an environment is upgraded it does nothing. Delete this class and the
/// upcaster once every environment has been upgraded.
/// </summary>
public sealed class CharacterDocumentUpgrade(ICharactersStore store) : IUpgrade
{
    public string Name => "Characters: rebuild character documents for CharacterCreated v2";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (!await HasOutdatedDocumentsAsync(cancellationToken))
        {
            return;
        }

        using var daemon = await store.BuildProjectionDaemonAsync();
        await daemon.RebuildProjectionAsync<CharacterProjection>(cancellationToken);
    }

    private async Task<bool> HasOutdatedDocumentsAsync(CancellationToken cancellationToken)
    {
        await using var session = store.QuerySession();
        var table = ((StoreOptions)store.Options).Storage
            .FindFeature(typeof(Character))
            .Objects.OfType<Table>().Single()
            .Identifier.QualifiedName;

        // A fresh database has no table yet; Marten creates it on first use.
        var exists = await session.QueryAsync<bool>(
            "select to_regclass(?) is not null",
            cancellationToken,
            table);
        if (!exists.Single())
        {
            return false;
        }

        var outdated = await session.QueryAsync<bool>(
            $"select exists (select 1 from {table} where data -> 'Appearance' is null)",
            cancellationToken);
        return outdated.Single();
    }
}
