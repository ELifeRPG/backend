using ELifeRPG.Phone.Domain.Apps.Contacts.Events;
using ELifeRPG.Phone.Domain.Apps.Messages.Events;
using ELifeRPG.Phone.Domain.Apps.Phone;
using ELifeRPG.Phone.Domain.Apps.Phone.Events;
using ELifeRPG.Phone.Domain.Devices.Events;

namespace ELifeRPG.Phone.Application.Common;

/// <summary>
/// One repository for the whole device, because there is one aggregate: the number, the PIN, the
/// blocklist, power and apps all live on it.
/// </summary>
public interface IPhoneDeviceRepository
{
    ValueTask<PhoneDevice?> FindByIdAsync(PhoneDeviceId phoneId, CancellationToken cancellationToken);

    /// <summary>
    /// The send path's routing step. Backed by a unique index on the canonical number, so an unknown
    /// number costs one indexed lookup rather than a scan.
    /// </summary>
    ValueTask<PhoneDevice?> FindByNumberAsync(PhoneNumber number, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<PhoneDevice>> FindByCharacterAsync(CharacterId characterId, CancellationToken cancellationToken);

    void StartStream(PhoneDevice phone, PhoneDeviceProvisioned domainEvent);

    void Append(PhoneDeviceId phoneId, object domainEvent);

    ValueTask SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// A missing document means the phone still has its defaults — the callers fall back to
/// <see cref="PhonePreferences.Default"/> rather than anything being written at provisioning.
/// </summary>
public interface IPhonePreferencesRepository
{
    ValueTask<PhonePreferences?> FindAsync(PhoneDeviceId phoneId, CancellationToken cancellationToken);

    /// <summary>Only the phones that have a document come back; the rest are on their defaults.</summary>
    ValueTask<IReadOnlyList<PhonePreferences>> FindManyAsync(IReadOnlyList<PhoneDeviceId> phoneIds, CancellationToken cancellationToken);

    void Store(PhonePreferences preferences);

    ValueTask SaveChangesAsync(CancellationToken cancellationToken);
}

public interface IContactBookRepository
{
    ValueTask<ContactBook?> FindByPhoneAsync(PhoneDeviceId phoneId, CancellationToken cancellationToken);

    void StartStream(ContactBook book, ContactBookOpened domainEvent);

    void Append(ContactBookId bookId, object domainEvent);

    ValueTask SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Owns thread streams *and* pending deliveries on one session on purpose: a send fans out across
/// the sender's thread and every recipient's thread, and a half-delivered message — present in the
/// sender's history, missing from the recipient's — is the one outcome the send flow must never
/// produce. One session, one SaveChangesAsync, one commit.
/// </summary>
public interface IMessageThreadRepository
{
    ValueTask<MessageThread?> FindByIdAsync(MessageThreadId threadId, CancellationToken cancellationToken);

    ValueTask<MessageThread?> FindByKeyAsync(PhoneDeviceId phoneId, string threadKey, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<MessageThread>> FindByPhoneAsync(PhoneDeviceId phoneId, CancellationToken cancellationToken);

    void StartStream(MessageThread thread, MessageThreadStarted domainEvent);

    void Append(MessageThreadId threadId, object domainEvent);

    ValueTask<IReadOnlyList<PendingDelivery>> FindPendingForPhoneAsync(PhoneDeviceId phoneId, CancellationToken cancellationToken);

    void StorePending(PendingDelivery delivery);

    void DeletePending(Guid deliveryId);

    ValueTask SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The platform notification queue. Shares the module's ambient <c>IPhoneSession</c> like every
/// other Phone repository, so an app can publish a notification on the same commit as the append
/// that caused it — see <see cref="Apps.Messages.SendMessageCommand"/>.
///
/// <c>Delete</c> and <c>DeleteForGroup</c> both take <paramref name="phoneId" /> deliberately: they
/// scope the bulk delete to one phone's own rows, so an id supplied by the caller can never reach
/// (and clear) another phone's queue.
/// </summary>
public interface IPhoneNotificationRepository
{
    /// <summary>Oldest first, matching the order a client should render banners in.</summary>
    ValueTask<IReadOnlyList<PhoneNotification>> FindForPhoneAsync(PhoneDeviceId phoneId, AppKey? appKey, CancellationToken cancellationToken);

    void Store(PhoneNotification notification);

    void Delete(PhoneDeviceId phoneId, IReadOnlyList<Guid> ids);

    /// <summary>
    /// Everything in one (phone, app, group) — used when a thread is marked read, since reading a
    /// conversation clears its banners even though acking a poll deliberately does not.
    /// </summary>
    void DeleteForGroup(PhoneDeviceId phoneId, AppKey appKey, string groupKey);

    ValueTask SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The dialer's calls. One stream per call, so a call log is history rather than a mutable row.
/// </summary>
public interface IPhoneCallRepository
{
    ValueTask<PhoneCall?> FindByIdAsync(PhoneCallId callId, CancellationToken cancellationToken);

    /// <summary>
    /// The non-terminal call either leg of this phone is on, if any — what makes a phone busy. Both
    /// directions, because a phone already ringing someone else can not take an incoming call either.
    /// </summary>
    ValueTask<PhoneCall?> FindActiveForPhoneAsync(PhoneDeviceId phoneId, CancellationToken cancellationToken);

    /// <summary>
    /// The ring poll, and the one read on this table that happens every couple of seconds per phone:
    /// calls ringing <i>this</i> phone, oldest first. Filtered on the flat
    /// <see cref="PhoneCall.CalleePhoneIdValue"/> and <see cref="PhoneCall.State"/> so the database
    /// does the work rather than loading a phone's whole call history to filter in memory.
    /// </summary>
    ValueTask<IReadOnlyList<PhoneCall>> FindRingingForPhoneAsync(PhoneDeviceId phoneId, CancellationToken cancellationToken);

    void StartStream(PhoneCall call, CallPlaced domainEvent);

    void Append(PhoneCallId callId, object domainEvent);

    ValueTask SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Deliberately separate from <see cref="IMessageThreadRepository"/>: the throttle counter does not
/// need to commit atomically with delivery. If the count lands and the send then fails, the caller
/// has spent one message's worth of quota — which fails closed, the safe direction for a throttle.
/// </summary>
public interface IPhoneSendWindowRepository
{
    ValueTask<PhoneSendWindow?> FindAsync(PhoneDeviceId phoneId, CancellationToken cancellationToken);

    ValueTask StoreAsync(PhoneSendWindow window, CancellationToken cancellationToken);
}

/// <summary>
/// Backed by the distributed cache, not Marten. The read-then-write is not atomic, so concurrent
/// wrong guesses can each be counted from the same starting point and get a few extra tries in.
/// That is acceptable for a game prop's lock screen; closing it would mean an atomic increment on
/// the cache server itself.
/// </summary>
public interface IPhoneUnlockAttemptsRepository
{
    ValueTask<PhoneUnlockAttempts?> FindAsync(PhoneDeviceId phoneId, CancellationToken cancellationToken);

    /// <summary>Kept for <see cref="PhoneUnlockAttempts.Cooldown"/> after this write, then forgotten.</summary>
    ValueTask StoreAsync(PhoneDeviceId phoneId, PhoneUnlockAttempts attempts, CancellationToken cancellationToken);

    ValueTask ClearAsync(PhoneDeviceId phoneId, CancellationToken cancellationToken);
}

/// <summary>
/// Read-only sweeps for the staff moderation surface. Separate from the player-facing repositories
/// because these deliberately ignore ownership and the guard chain — that is the point of a
/// moderation view — and nothing in the app paths should be able to reach them by accident.
/// </summary>
public interface IPhoneModerationRepository
{
    ValueTask<IReadOnlyList<PhoneDevice>> SearchPhonesAsync(string? numberFragment, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<MessageThread>> ListThreadsForPhoneAsync(PhoneDeviceId phoneId, CancellationToken cancellationToken);
}
