using ELifeRPG.Characters.Application.Common;
using ELifeRPG.Characters.Domain;
using ELifeRPG.Characters.Infrastructure.Common;
using ELifeRPG.Characters.Infrastructure.Skills;
using ELifeRPG.Characters.Infrastructure.Upcasters;
using ELifeRPG.Characters.Infrastructure.Upgrades;
using ELifeRPG.Shared.Infrastructure;
using ELifeRPG.Shared.Integration.Abstractions;
using Marten;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;

// ReSharper disable once CheckNamespace
namespace Microsoft.Extensions.DependencyInjection;

public static class CharacterInfrastructureExtensions
{
    public static IServiceCollection AddCharacterInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddMartenStore<ICharactersStore>(options =>
        {
            options.UseSystemTextJsonWithPrivateSetters();
            options.RegisterStronglyTypedIds(typeof(ELifeRPG.Characters.Domain.Skills.CharacterSkillsId));
            options.Connection(configuration.GetConnectionString("CharacterDatabase")!);
            options.Events.DatabaseSchemaName = "characters";
            options.DatabaseSchemaName = "characters";
            options.Projections.Add<CharacterProjection>(JasperFx.Events.Projections.ProjectionLifecycle.Inline);
            options.Projections.Add<CharacterSkillsProjection>(JasperFx.Events.Projections.ProjectionLifecycle.Inline);
            options.Events.Upcast(new CharacterCreatedV1ToV2Upcaster());
        });

        services.TryAddScoped<ICharacterRepository, MartenCharacterRepository>();
        services.TryAddScoped<ICharacterSkillsRepository, MartenCharacterSkillsRepository>();
        services.TryAddScoped<ITransactionParticipant<ICharacterSkillsRepository>, MartenCharacterSkillsParticipant>();

        return services;
    }

    /// <summary>
    /// The Characters module's data upgrades, run by the Upgrader before the API starts. Needs
    /// <see cref="AddCharacterInfrastructure"/> as well.
    /// </summary>
    public static IServiceCollection AddCharacterUpgrades(this IServiceCollection services)
    {
        services.AddSingleton<IUpgrade, CharacterDocumentUpgrade>();
        return services;
    }
}
