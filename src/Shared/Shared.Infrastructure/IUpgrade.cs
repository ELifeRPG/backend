namespace ELifeRPG.Shared.Infrastructure;

/// <summary>
/// One data upgrade that the Upgrader (<c>src/Upgrader</c>) runs before the API starts, for example
/// rebuilding a module's projection documents after an event changed shape. The API never runs
/// upgrades.
///
/// A module owns its upgrades and registers them from its Infrastructure project; the Upgrader only
/// composes and runs them. Every upgrade must be idempotent: it checks whether it is still needed and
/// does nothing otherwise, because the Upgrader runs all of them on every deployment.
/// </summary>
public interface IUpgrade
{
    /// <summary>A short name for logs, e.g. <c>Characters: rebuild documents for CharacterCreated v2</c>.</summary>
    string Name { get; }

    Task RunAsync(CancellationToken cancellationToken);
}
