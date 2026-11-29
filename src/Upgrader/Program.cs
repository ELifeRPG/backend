using ELifeRPG.Shared.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// Runs every module's data upgrades (IUpgrade) in registration order, then exits. Deployed next to
// the API and started before it: a non-zero exit code means the API must not start. Every upgrade is
// idempotent, so running this on every deployment is safe. See ARCHITECTURE.md, "Convention: event
// schema changes are upcast".
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddCharacterInfrastructure(builder.Configuration);
builder.Services.AddCharacterUpgrades();

using var host = builder.Build();
var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("ELifeRPG.Upgrader");
var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;

foreach (var upgrade in host.Services.GetServices<IUpgrade>())
{
    logger.LogInformation("Running upgrade {Upgrade}", upgrade.Name);
    try
    {
        await upgrade.RunAsync(stopping);
    }
    catch (Exception exception)
    {
        logger.LogCritical(exception, "Upgrade {Upgrade} failed; the API must not start", upgrade.Name);
        return 1;
    }

    logger.LogInformation("Finished upgrade {Upgrade}", upgrade.Name);
}

logger.LogInformation("All upgrades finished");
return 0;
