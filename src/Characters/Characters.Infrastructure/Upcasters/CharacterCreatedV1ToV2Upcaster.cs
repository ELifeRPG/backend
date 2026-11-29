using System.Text.Json;
using ELifeRPG.Characters.Domain;
using ELifeRPG.Characters.Domain.Events;
using ELifeRPG.Shared.Kernel;
using Marten.Services.Json.Transformations.SystemTextJson;

namespace ELifeRPG.Characters.Infrastructure.Upcasters;

/// <summary>
/// Reads every stored <c>character_created</c> event, old shape or new, as the current
/// <see cref="CharacterCreated"/>. Issue #212 changed the event in place:
/// <list type="bullet">
/// <item>v1: <c>{ Id, AccountId, Name: "Max Mustermann", CurrentServerId }</c></item>
/// <item>v2: <c>{ Id, AccountId, Name: { First, Last }, Appearance: { SkinTone, Head }, CurrentServerId }</c></item>
/// </list>
/// Both versions share one stored type name and Marten allows one upcaster per type name, so this
/// class tells them apart by the JSON shape of <c>Name</c> and reads v2 as it is. Stored events are
/// never rewritten.
///
/// v1 → v2 mapping:
/// <list type="bullet">
/// <item>Name: the last word becomes <c>Last</c> and the words before it become <c>First</c>. A single
/// word becomes <c>First</c>, with <see cref="UnknownLastName"/> as <c>Last</c>.</item>
/// <item>Appearance: v1 had none, so both ids are <see cref="DefaultAppearanceId"/>, which the mod maps
/// to the skin and head every character spawned with before appearance was stored.</item>
/// <item>A missing <c>CurrentServerId</c> (events written before 2026-08-22) stays
/// <c>default</c>, as documented on <see cref="Character.CurrentServerId"/>.</item>
/// </list>
/// This is the replay path, so nothing is validated: it uses the value objects' positional
/// constructors, not <c>Create</c>. Upcasting fixes only reading the events; the stored character
/// documents are rebuilt from them by <c>CharacterDocumentUpgrade</c>.
/// </summary>
public sealed class CharacterCreatedV1ToV2Upcaster : EventUpcaster<CharacterCreated>
{
    public const string UnknownLastName = "Unknown";

    public const string DefaultAppearanceId = "default";

    protected override CharacterCreated Upcast(JsonDocument oldEventJson) => Map(oldEventJson.RootElement);

    public static CharacterCreated Map(JsonElement json)
    {
        var id = new CharacterId(json.GetProperty(nameof(CharacterCreated.Id)).GetGuid());
        var accountId = new AccountId(json.GetProperty(nameof(CharacterCreated.AccountId)).GetGuid());
        var serverId = json.TryGetProperty(nameof(CharacterCreated.CurrentServerId), out var server) && server.ValueKind == JsonValueKind.String
            ? new GameServerId(server.GetGuid())
            : default;

        var name = json.GetProperty(nameof(CharacterCreated.Name));
        if (name.ValueKind == JsonValueKind.String)
        {
            return new CharacterCreated(
                id,
                accountId,
                SplitV1Name(name.GetString()!),
                new CharacterAppearance(DefaultAppearanceId, DefaultAppearanceId),
                serverId);
        }

        var appearance = json.GetProperty(nameof(CharacterCreated.Appearance));
        return new CharacterCreated(
            id,
            accountId,
            new CharacterName(
                name.GetProperty(nameof(CharacterName.First)).GetString()!,
                name.GetProperty(nameof(CharacterName.Last)).GetString()!),
            new CharacterAppearance(
                appearance.GetProperty(nameof(CharacterAppearance.SkinTone)).GetString()!,
                appearance.GetProperty(nameof(CharacterAppearance.Head)).GetString()!),
            serverId);
    }

    private static CharacterName SplitV1Name(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        return words.Length switch
        {
            0 => new CharacterName(UnknownLastName, UnknownLastName),
            1 => new CharacterName(words[0], UnknownLastName),
            _ => new CharacterName(string.Join(' ', words[..^1]), words[^1]),
        };
    }
}
