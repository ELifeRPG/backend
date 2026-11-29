using ELifeRPG.Phone.Application.Apps.Messages;
using ELifeRPG.Phone.Application.Common;
using ELifeRPG.Phone.Application.Devices;
using ELifeRPG.Phone.Domain.Apps;
using ELifeRPG.Phone.Domain.Devices;
using ELifeRPG.Shared.Kernel;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Sdk;

namespace ELifeRPG.Phone.IntegrationTests;

/// <summary>
/// Requires the local infra stack. Covers the platform command layer: provisioning, the PIN, power,
/// apps and enforcement. Blocking lives with the Messages app now, so its tests do too.
/// </summary>
public sealed class PlatformCommandTests : IAsyncLifetime
{
    private const string Pin = "1234";

    private ServiceProvider _provider = null!;

    public Task InitializeAsync()
    {
        _provider = TestServices.BuildProvider();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _provider.DisposeAsync();

    /// <summary>
    /// A union result's `is` pattern only binds against its static type, so the match happens at the
    /// call site and this just reports it — same idiom as the Shops and Items integration tests.
    /// </summary>
    private static void ExpectCase(bool matched, string expected, object actual) =>
        Assert.True(matched, $"Expected {expected}, got {actual}");

    private async Task<T> Send<T>(IRequest<T> request)
    {
        await using var scope = _provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IMediator>().Send(request, CancellationToken.None);
    }

    private async Task<(PhoneDeviceId Id, PhoneNumber Number)> ProvisionPhone(CharacterId owner, string? pin = Pin)
    {
        var result = await Send(new ProvisionPhoneCommand(owner, pin));
        return result is ProvisionPhoneResult.Provisioned provisioned
            ? (provisioned.PhoneId, provisioned.Number)
            : throw new XunitException($"Expected Provisioned, got {result}");
    }

    private async Task<PhoneDevice> Load(PhoneDeviceId phoneId)
    {
        var lookup = await Send(new PhoneDeviceLookupQuery(phoneId));
        return lookup is PhoneDeviceLookupResult.Found found
            ? found.Phone
            : throw new XunitException($"Expected Found, got {lookup}");
    }

    [Fact]
    public async Task ProvisionPhone_ShipsWithItsSystemAppsAndPoweredOff()
    {
        var owner = new CharacterId(Guid.NewGuid());
        var phone = await ProvisionPhone(owner);

        var loaded = await Load(phone.Id);

        Assert.False(loaded.IsPoweredOn);
        Assert.Equal(PhoneStatus.Active, loaded.Status);
        Assert.Equal(owner, loaded.RegisteredTo);
        Assert.Equal(phone.Number, loaded.Number);
        foreach (var definition in AppCatalog.SystemApps)
        {
            Assert.True(loaded.HasApp(definition.Key), $"AppKey.{definition.Key} should ship installed.");
        }

        // The store's whole purpose: these arrive by a player's choice, not with the handset.
        foreach (var definition in AppCatalog.StoreApps)
        {
            Assert.False(loaded.HasApp(definition.Key), $"AppKey.{definition.Key} should not ship installed.");
        }
    }

    [Fact]
    public async Task ProvisionPhone_IssuesDistinctNumbersAndBothAreTheCharactersOwn()
    {
        // A character may hold several phones, each with its own number — the replacement for
        // holding several SIMs.
        var owner = new CharacterId(Guid.NewGuid());

        var first = await ProvisionPhone(owner);
        var second = await ProvisionPhone(owner);

        Assert.NotEqual(first.Number, second.Number);
        Assert.Equal(2, (await Send(new CharacterPhonesQuery(owner))).Count);
    }

    [Fact]
    public async Task ProvisionPhone_WithAnUnusablePin_IsRejected()
    {
        var result = await Send(new ProvisionPhoneCommand(new CharacterId(Guid.NewGuid()), "12"));

        ExpectCase(result is ProvisionPhoneResult.InvalidPin, "InvalidPin", result);
    }

    // --- The PIN, which is what replaced the biolock ----------------------------------------

    [Fact]
    public async Task SetPhonePower_ByAnotherCharacterWithTheCorrectPin_IsAllowed()
    {
        // The whole point of dropping the biolock: possession plus the PIN is enough, so a handset
        // that changes hands is worth something.
        var phone = await ProvisionPhone(new CharacterId(Guid.NewGuid()), pin: "4711");
        var stranger = new PhoneActor(new CharacterId(Guid.NewGuid()), "4711");

        var result = await Send(new SetPhonePowerCommand(phone.Id, stranger, true));

        ExpectCase(result is SetPhonePowerResult.PowerChanged, "PowerChanged", result);
    }

    [Fact]
    public async Task SetPhonePower_ByAnotherCharacterWithTheWrongPin_IsRefused()
    {
        var phone = await ProvisionPhone(new CharacterId(Guid.NewGuid()), pin: "4711");
        var stranger = new PhoneActor(new CharacterId(Guid.NewGuid()), "0000");

        var result = await Send(new SetPhonePowerCommand(phone.Id, stranger, true));

        ExpectCase(result is SetPhonePowerResult.NotAuthorized, "NotAuthorized", result);
    }

    [Fact]
    public async Task SetPhonePower_ByAnotherCharacterWithNoPinAtAll_IsRefused()
    {
        var phone = await ProvisionPhone(new CharacterId(Guid.NewGuid()));
        var stranger = new PhoneActor(new CharacterId(Guid.NewGuid()));

        var result = await Send(new SetPhonePowerCommand(phone.Id, stranger, true));

        ExpectCase(result is SetPhonePowerResult.NotAuthorized, "NotAuthorized", result);
    }

    [Fact]
    public async Task SetPhonePower_ByTheOwnerWithoutAPin_IsAllowed()
    {
        // The owner's client never sends one; ownership is the fast path past the PIN.
        var owner = new CharacterId(Guid.NewGuid());
        var phone = await ProvisionPhone(owner);

        var result = await Send(new SetPhonePowerCommand(phone.Id, new PhoneActor(owner), true));

        ExpectCase(result is SetPhonePowerResult.PowerChanged, "PowerChanged", result);
    }

    [Fact]
    public async Task ChangePin_ByAHolderWithTheCurrentPin_LocksTheOldOneOut()
    {
        var phone = await ProvisionPhone(new CharacterId(Guid.NewGuid()), pin: "4711");
        var stranger = new CharacterId(Guid.NewGuid());

        var changed = await Send(new ChangePinCommand(phone.Id, new PhoneActor(stranger, "4711"), "9876"));
        ExpectCase(changed is ChangePinResult.Changed, "Changed", changed);

        var withNewPin = await Send(new SetPhonePowerCommand(phone.Id, new PhoneActor(stranger, "9876"), true));
        ExpectCase(withNewPin is SetPhonePowerResult.PowerChanged, "PowerChanged", withNewPin);

        var withOldPin = await Send(new SetPhonePowerCommand(phone.Id, new PhoneActor(stranger, "4711"), false));
        ExpectCase(withOldPin is SetPhonePowerResult.NotAuthorized, "NotAuthorized", withOldPin);
    }

    [Fact]
    public async Task ChangePin_ToAnUnusablePin_IsRejected()
    {
        var owner = new CharacterId(Guid.NewGuid());
        var phone = await ProvisionPhone(owner);

        var result = await Send(new ChangePinCommand(phone.Id, new PhoneActor(owner), "abcd"));

        ExpectCase(result is ChangePinResult.InvalidPin, "InvalidPin", result);
    }

    [Fact]
    public async Task ChangePin_ByTheOwnerWithoutTheCurrentPin_IsAllowed()
    {
        // What the mod's "Forgot PIN?" and first-launch setup rely on.
        var owner = new CharacterId(Guid.NewGuid());
        var phone = await ProvisionPhone(owner, pin: "4711");

        var result = await Send(new ChangePinCommand(phone.Id, new PhoneActor(owner), "9876"));

        ExpectCase(result is ChangePinResult.Changed, "Changed", result);
        Assert.True((await Load(phone.Id)).SetupCompleted);
    }

    // --- No PIN, and setup ------------------------------------------------------------------

    [Fact]
    public async Task ProvisionPhone_WithoutAPin_StartsOpenAndNotSetUp()
    {
        var phone = await ProvisionPhone(new CharacterId(Guid.NewGuid()), pin: null);

        var loaded = await Load(phone.Id);
        Assert.False(loaded.HasPin);
        Assert.False(loaded.SetupCompleted);

        var stranger = new PhoneActor(new CharacterId(Guid.NewGuid()));
        var result = await Send(new SetPhonePowerCommand(phone.Id, stranger, true));
        ExpectCase(result is SetPhonePowerResult.PowerChanged, "PowerChanged", result);
    }

    [Fact]
    public async Task RemovePin_OpensThePhoneToAnyoneAndMarksItSetUp()
    {
        var owner = new CharacterId(Guid.NewGuid());
        var phone = await ProvisionPhone(owner, pin: "4711");

        var removed = await Send(new RemovePinCommand(phone.Id, new PhoneActor(owner)));
        ExpectCase(removed is RemovePinResult.Removed, "Removed", removed);

        var loaded = await Load(phone.Id);
        Assert.False(loaded.HasPin);
        Assert.True(loaded.SetupCompleted);

        var stranger = new PhoneActor(new CharacterId(Guid.NewGuid()));
        var power = await Send(new SetPhonePowerCommand(phone.Id, stranger, true));
        ExpectCase(power is SetPhonePowerResult.PowerChanged, "PowerChanged", power);

        // Idempotent, so a retried request still succeeds.
        var again = await Send(new RemovePinCommand(phone.Id, new PhoneActor(owner)));
        ExpectCase(again is RemovePinResult.Removed, "Removed", again);
    }

    [Fact]
    public async Task RemovePin_ByAStrangerWithTheWrongPin_IsRefused()
    {
        var phone = await ProvisionPhone(new CharacterId(Guid.NewGuid()), pin: "4711");

        var result = await Send(new RemovePinCommand(phone.Id, new PhoneActor(new CharacterId(Guid.NewGuid()), "0000")));

        ExpectCase(result is RemovePinResult.NotAuthorized, "NotAuthorized", result);
        Assert.True((await Load(phone.Id)).HasPin);
    }

    // --- Unlock, and its attempt limit (needs Valkey) ----------------------------------------

    [Fact]
    public async Task UnlockPhone_ChecksTheStrangersPin()
    {
        var phone = await ProvisionPhone(new CharacterId(Guid.NewGuid()), pin: "4711");
        var stranger = new CharacterId(Guid.NewGuid());

        var wrong = await Send(new UnlockPhoneCommand(phone.Id, new PhoneActor(stranger, "0000")));
        ExpectCase(wrong is UnlockPhoneResult.WrongPin, "WrongPin", wrong);

        var right = await Send(new UnlockPhoneCommand(phone.Id, new PhoneActor(stranger, "4711")));
        ExpectCase(right is UnlockPhoneResult.Unlocked, "Unlocked", right);
    }

    [Fact]
    public async Task UnlockPhone_WithoutAPin_OpensForAnyone()
    {
        var phone = await ProvisionPhone(new CharacterId(Guid.NewGuid()), pin: null);

        var result = await Send(new UnlockPhoneCommand(phone.Id, new PhoneActor(new CharacterId(Guid.NewGuid()))));

        ExpectCase(result is UnlockPhoneResult.Unlocked, "Unlocked", result);
    }

    [Fact]
    public async Task UnlockPhone_AfterTooManyWrongPins_RefusesEvenTheRightOne_ButNeverTheOwner()
    {
        var owner = new CharacterId(Guid.NewGuid());
        var phone = await ProvisionPhone(owner, pin: "4711");

        // Different characters on purpose: the limit is per phone, so switching characters buys
        // no extra guesses.
        for (var i = 0; i < PhoneUnlockAttempts.MaxFailures; i++)
        {
            var wrong = await Send(new UnlockPhoneCommand(phone.Id, new PhoneActor(new CharacterId(Guid.NewGuid()), "0000")));
            ExpectCase(wrong is UnlockPhoneResult.WrongPin, "WrongPin", wrong);
        }

        var right = await Send(new UnlockPhoneCommand(phone.Id, new PhoneActor(new CharacterId(Guid.NewGuid()), "4711")));
        Assert.True(right is UnlockPhoneResult.TooManyAttempts { RetryAfter.TotalSeconds: > 0 }, $"Expected TooManyAttempts, got {right}");

        var byOwner = await Send(new UnlockPhoneCommand(phone.Id, new PhoneActor(owner)));
        ExpectCase(byOwner is UnlockPhoneResult.Unlocked, "Unlocked", byOwner);
    }

    [Fact]
    public async Task UnlockPhone_AfterThePinIsRemovedDuringALockout_OpensForAnyone()
    {
        // A phone with no PIN is open to whoever holds it, so a lockout left over from guessing the
        // old PIN must not outlive the PIN itself.
        var owner = new CharacterId(Guid.NewGuid());
        var phone = await ProvisionPhone(owner, pin: "4711");
        for (var i = 0; i < PhoneUnlockAttempts.MaxFailures; i++)
        {
            await Send(new UnlockPhoneCommand(phone.Id, new PhoneActor(new CharacterId(Guid.NewGuid()), "0000")));
        }

        var removed = await Send(new RemovePinCommand(phone.Id, new PhoneActor(owner)));
        ExpectCase(removed is RemovePinResult.Removed, "Removed", removed);

        var result = await Send(new UnlockPhoneCommand(phone.Id, new PhoneActor(new CharacterId(Guid.NewGuid()))));
        ExpectCase(result is UnlockPhoneResult.Unlocked, "Unlocked", result);
    }

    // --- Power and apps ---------------------------------------------------------------------

    [Fact]
    public async Task SetPhonePower_TogglesThenReportsARepeatAsAlreadyInState()
    {
        var owner = new CharacterId(Guid.NewGuid());
        var phone = await ProvisionPhone(owner);

        var first = await Send(new SetPhonePowerCommand(phone.Id, new PhoneActor(owner), true));
        ExpectCase(first is SetPhonePowerResult.PowerChanged, "PowerChanged", first);

        // A bridge retrying after a dropped response is ordinary, not an error.
        var repeat = await Send(new SetPhonePowerCommand(phone.Id, new PhoneActor(owner), true));
        ExpectCase(repeat is SetPhonePowerResult.AlreadyInState, "AlreadyInState", repeat);
    }

    [Fact]
    public async Task InstallStoreApp_ThenUninstall_ThenReinstall_IsAllowed()
    {
        // The full lifecycle a store app has and a system app does not. Bank does not ship with the
        // handset, so this starts from absent.
        var owner = new CharacterId(Guid.NewGuid());
        var phone = await ProvisionPhone(owner);
        var actor = new PhoneActor(owner);

        var installed = await Send(new InstallAppCommand(phone.Id, actor, AppKey.Bank));
        ExpectCase(installed is InstallAppResult.Installed, "Installed", installed);

        var uninstalled = await Send(new UninstallAppCommand(phone.Id, actor, AppKey.Bank));
        ExpectCase(uninstalled is UninstallAppResult.Uninstalled, "Uninstalled", uninstalled);

        var repeat = await Send(new UninstallAppCommand(phone.Id, actor, AppKey.Bank));
        ExpectCase(repeat is UninstallAppResult.NotInstalled, "NotInstalled", repeat);

        var reinstalled = await Send(new InstallAppCommand(phone.Id, actor, AppKey.Bank));
        ExpectCase(reinstalled is InstallAppResult.Installed, "Installed", reinstalled);
    }

    [Fact]
    public async Task UninstallApp_ForASystemApp_IsRefused()
    {
        var owner = new CharacterId(Guid.NewGuid());
        var phone = await ProvisionPhone(owner);
        var actor = new PhoneActor(owner);

        var result = await Send(new UninstallAppCommand(phone.Id, actor, AppKey.Settings));

        ExpectCase(result is UninstallAppResult.SystemApp, "SystemApp", result);
        Assert.True((await Load(phone.Id)).HasApp(AppKey.Settings));
    }

    [Fact]
    public async Task InstallApp_ForASystemApp_StaysAllowed()
    {
        // Deliberate: this is the only route by which a phone provisioned before an app existed ever
        // receives it, so refusing it would strand every phone older than the app.
        var owner = new CharacterId(Guid.NewGuid());
        var phone = await ProvisionPhone(owner);

        var result = await Send(new InstallAppCommand(phone.Id, new PhoneActor(owner), AppKey.Settings));

        ExpectCase(result is InstallAppResult.AlreadyInstalled, "AlreadyInstalled", result);
    }

    // --- Preferences ------------------------------------------------------------------------

    private async Task<PhonePreferences> LoadPreferences(PhoneDeviceId phoneId)
    {
        var lookup = await Send(new PhoneDeviceLookupQuery(phoneId));
        return lookup is PhoneDeviceLookupResult.Found found
            ? found.Preferences
            : throw new XunitException($"Expected Found, got {lookup}");
    }

    [Fact]
    public async Task Preferences_OfAFreshPhone_AreTheEmptyDefaults()
    {
        var phone = await ProvisionPhone(new CharacterId(Guid.NewGuid()));

        var preferences = await LoadPreferences(phone.Id);

        Assert.Equal(0, preferences.LayoutVersion);
        Assert.Equal(string.Empty, preferences.HomeLayout);
        Assert.Equal(string.Empty, preferences.Wallpaper);
        Assert.False(preferences.DoNotDisturb);
    }

    [Fact]
    public async Task UpdatePreferences_IsPartial_AndSurvivesAReload()
    {
        // What the issue is for: a phone rebuilt after a game server restart comes back as it was left.
        var owner = new CharacterId(Guid.NewGuid());
        var phone = await ProvisionPhone(owner);
        var actor = new PhoneActor(owner);

        var first = await Send(new UpdatePhonePreferencesCommand(phone.Id, actor, 1, "layout", "Night", null));
        ExpectCase(first is UpdatePhonePreferencesResult.Updated, "Updated", first);
        var second = await Send(new UpdatePhonePreferencesCommand(phone.Id, actor, null, null, null, true));
        ExpectCase(second is UpdatePhonePreferencesResult.Updated, "Updated", second);

        var preferences = await LoadPreferences(phone.Id);
        Assert.Equal(1, preferences.LayoutVersion);
        Assert.Equal("layout", preferences.HomeLayout);
        Assert.Equal("Night", preferences.Wallpaper);
        Assert.True(preferences.DoNotDisturb);
    }

    [Fact]
    public async Task UpdatePreferences_ByAnotherCharacter_TakesThePin()
    {
        var phone = await ProvisionPhone(new CharacterId(Guid.NewGuid()), pin: "4711");
        var stranger = new CharacterId(Guid.NewGuid());

        var refused = await Send(new UpdatePhonePreferencesCommand(phone.Id, new PhoneActor(stranger, "0000"), null, null, null, true));
        ExpectCase(refused is UpdatePhonePreferencesResult.NotAuthorized, "NotAuthorized", refused);
        Assert.False((await LoadPreferences(phone.Id)).DoNotDisturb);

        var allowed = await Send(new UpdatePhonePreferencesCommand(phone.Id, new PhoneActor(stranger, "4711"), null, null, null, true));
        ExpectCase(allowed is UpdatePhonePreferencesResult.Updated, "Updated", allowed);
        Assert.True((await LoadPreferences(phone.Id)).DoNotDisturb);
    }

    [Fact]
    public async Task UpdatePreferences_WithALayoutOverTheLimit_IsRejected()
    {
        var owner = new CharacterId(Guid.NewGuid());
        var phone = await ProvisionPhone(owner);

        var result = await Send(new UpdatePhonePreferencesCommand(
            phone.Id, new PhoneActor(owner), 1, new string('x', PhonePreferences.MaxHomeLayoutLength + 1), null, null));

        ExpectCase(result is UpdatePhonePreferencesResult.Invalid, "Invalid", result);
    }

    [Fact]
    public async Task UpdatePreferences_OfAnUnknownPhone_IsNotFound()
    {
        var result = await Send(new UpdatePhonePreferencesCommand(
            new PhoneDeviceId(Guid.NewGuid()), new PhoneActor(new CharacterId(Guid.NewGuid())), null, null, null, true));

        ExpectCase(result is UpdatePhonePreferencesResult.PhoneNotFound, "PhoneNotFound", result);
    }

    [Fact]
    public async Task CharacterPhones_CarryEachPhonesOwnPreferences()
    {
        // The list pairs preferences in one batched load; a phone without a document gets defaults.
        var owner = new CharacterId(Guid.NewGuid());
        var customised = await ProvisionPhone(owner);
        var untouched = await ProvisionPhone(owner);
        await Send(new UpdatePhonePreferencesCommand(customised.Id, new PhoneActor(owner), null, null, "Night", null));

        var phones = await Send(new CharacterPhonesQuery(owner));

        Assert.Equal("Night", phones.Single(details => details.Phone.Id == customised.Id).Preferences.Wallpaper);
        Assert.Equal(string.Empty, phones.Single(details => details.Phone.Id == untouched.Id).Preferences.Wallpaper);
    }

    // --- Enforcement ------------------------------------------------------------------------

    [Fact]
    public async Task SuspendPhone_NeedsNoOwnerConsentAndSurvivesARestoreIntact()
    {
        // Enforcement acts against the owner by design, so there is no acting character and no PIN —
        // and a restore has to return the number with its blocklist untouched.
        var owner = new CharacterId(Guid.NewGuid());
        var actor = new PhoneActor(owner);
        var phone = await ProvisionPhone(owner);
        var nuisance = (await ProvisionPhone(new CharacterId(Guid.NewGuid()))).Number;

        // Powered on first, and the result checked: blocking is a Messages command now, so on a
        // phone straight out of provisioning it would be refused rather than silently do nothing.
        await Send(new SetPhonePowerCommand(phone.Id, actor, true));
        var blocked = await Send(new BlockNumberCommand(phone.Id, nuisance));
        ExpectCase(blocked is BlockNumberResult.Blocked, "Blocked", blocked);

        var suspended = await Send(new SuspendPhoneCommand(phone.Id, "Police order"));
        ExpectCase(suspended is SuspendPhoneResult.Suspended, "Suspended", suspended);

        var again = await Send(new SuspendPhoneCommand(phone.Id, "Police order"));
        ExpectCase(again is SuspendPhoneResult.AlreadySuspended, "AlreadySuspended", again);

        var restored = await Send(new RestorePhoneCommand(phone.Id));
        ExpectCase(restored is RestorePhoneResult.Restored, "Restored", restored);

        var restoredAgain = await Send(new RestorePhoneCommand(phone.Id));
        ExpectCase(restoredAgain is RestorePhoneResult.NotSuspended, "NotSuspended", restoredAgain);

        var loaded = await Load(phone.Id);
        Assert.Equal(PhoneStatus.Active, loaded.Status);
        Assert.True(loaded.IsBlocked(nuisance));
    }

    [Fact]
    public async Task SuspendedPhone_RefusesEveryAppCommandButKeepsItsState()
    {
        var owner = new CharacterId(Guid.NewGuid());
        var phone = await ProvisionPhone(owner);
        var actor = new PhoneActor(owner);
        await Send(new SetPhonePowerCommand(phone.Id, actor, true));
        await Send(new SuspendPhoneCommand(phone.Id, "Police order"));

        var result = await Send(new ThreadsQuery(phone.Id));
        if (result is not ThreadsResult.AccessDenied denied)
        {
            throw new XunitException($"Expected AccessDenied, got {result}");
        }

        ExpectCase(denied.Reason is PhoneAccessResult.PhoneSuspended, "PhoneSuspended", denied.Reason);
        Assert.True((await Load(phone.Id)).IsPoweredOn);
    }
}
