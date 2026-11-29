using System.Text.Json;
using ELifeRPG.Phone.Application.Common;
using ELifeRPG.Phone.Domain.Devices;
using Microsoft.Extensions.Caching.Distributed;

namespace ELifeRPG.Phone.Infrastructure.Common;

/// <summary>
/// Valkey through <see cref="IDistributedCache"/>. The entry's own expiry does the forgetting, so
/// nothing ever has to sweep stale counters.
/// </summary>
public sealed class DistributedCachePhoneUnlockAttemptsRepository(IDistributedCache cache) : IPhoneUnlockAttemptsRepository
{
    public async ValueTask<PhoneUnlockAttempts?> FindAsync(PhoneDeviceId phoneId, CancellationToken cancellationToken)
    {
        var bytes = await cache.GetAsync(Key(phoneId), cancellationToken);
        return bytes is null ? null : JsonSerializer.Deserialize<PhoneUnlockAttempts>(bytes);
    }

    public async ValueTask StoreAsync(PhoneDeviceId phoneId, PhoneUnlockAttempts attempts, CancellationToken cancellationToken) =>
        await cache.SetAsync(
            Key(phoneId),
            JsonSerializer.SerializeToUtf8Bytes(attempts),
            new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = PhoneUnlockAttempts.Cooldown },
            cancellationToken);

    public async ValueTask ClearAsync(PhoneDeviceId phoneId, CancellationToken cancellationToken) =>
        await cache.RemoveAsync(Key(phoneId), cancellationToken);

    private static string Key(PhoneDeviceId phoneId) => $"phone:unlock:{phoneId.Value}";
}
