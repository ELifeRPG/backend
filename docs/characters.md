# Characters

Creating and listing characters, plus per-character session tracking (`SessionActive`/`SessionStartedAt`/`SessionEndedAt`) — see [MIGRATION.md §6](../MIGRATION.md#6-migration-plan-feature-2--characters) for the module and how session tracking was added on top of it.

Character data is hive-wide — a character created via one gameserver's Bridge token is visible from every other gameserver in the same deployment, the same way accounts (see [Accounts](./accounts.md)) already are. One deployment is one hive of servers, one server is one map, and `Character.CurrentServerId` records which server a character is currently on.

Needs `$BRIDGE_TOKEN` and an `$ACCOUNT_ID` — see [Getting an `accountId`](./accounts.md#getting-an-accountid). Note that `session-bootstrap` is *not* where an `accountId` comes from: identity is portal-first, so it returns `accountId: null` and a link PIN for a Bohemia ID nobody has linked yet. The calling gameserver must also already be registered — see [Game server registry](./accounts.md#game-server-registry) — since `POST /api/characters` resolves `ICurrentGameServer` and 500s for an unregistered `client_id`.

`POST /api/characters` (and `GET /api/accounts/{accountId}/characters`) require the `gameserver:characters:write` scope (also granted to `gameserver-dev`):

```sh
curl -X POST http://localhost:5100/api/characters \
  -H "Authorization: Bearer $BRIDGE_TOKEN" -H "Content-Type: application/json" \
  -d "{\"accountId\":\"$ACCOUNT_ID\",\"name\":{\"first\":\"Max\",\"last\":\"Mustermann\"},\"appearance\":{\"skinTone\":\"white\",\"head\":\"white_02\"}}"
```

The response, and every item of `GET /api/accounts/{accountId}/characters`, carries the same `name` and `appearance` objects. All four strings are required and never `null`, in the request, the stored data and every response.

Name and appearance are set at creation and are **immutable**: there is no `PUT`/`PATCH`. A later rename or barber feature would add `PUT /api/characters/{id}/name` or `PUT /api/characters/{id}/appearance`, each replacing the whole object.

Invalid values return a `400` problem document titled `Invalid name` or `Invalid appearance`, with the reason in `detail`, and store nothing. A request that is missing `name` or `appearance`, or still sends the old `name` string, is rejected by JSON binding with a plain `400` and no problem document. Switching that to problem documents is planned in [docs/plans/2026-11-29-problem-details-for-binding-errors.md](./plans/2026-11-29-problem-details-for-binding-errors.md).

**Characters created before this change cannot be read.** Their stored `Name` is a plain string, and reading one fails, so listing an account that still has one returns a `500`. There is no migration because no real characters exist yet. Reset dev and test databases that hold such characters.

## Name

`name.first` is 2–30 characters and `name.last` is 3–30 characters (counted as `string.Length`, i.e. UTF-16 code units). Missing, `null`, empty, whitespace-only, leading or trailing whitespace, or an out-of-range length is rejected.

Values are stored exactly as sent: nothing trims or re-cases them. Leading and trailing whitespace is refused rather than trimmed, so `Max` and `Max ` can never become two names that look the same. Duplicate names are allowed.

Later name parts (for example a title the player picks) go inside `name` as optional fields. Titles earned in the game (a degree, a rank) are not name data and belong to the module that grants them. Rules live in `CharacterName` (`src/Characters/Characters.Domain/CharacterName.cs`).

## Appearance

`appearance.skinTone` and `appearance.head` are **stable ids defined by the mod** (e.g. `white`, `white_02`). They are not engine prefab paths or config indexes. The mod maps each id to a prefab, so moving or renaming a prefab only changes that mapping and never breaks a stored character. An index would break silently as soon as the mod's list changed order.

The backend treats the ids as opaque. It checks only that each is present (not empty or whitespace-only) and at most 64 characters, does not check them against any list, and returns them byte for byte. Rules live in `CharacterAppearance` (`src/Characters/Characters.Domain/CharacterAppearance.cs`).

## Sessions

A character's session is distinct from the account-level connection the Bridge tracks (see [Bridge](./bridge.md)) — it starts when a player actually *selects* that character in-game, not just when they connect.

```sh
curl -X POST http://localhost:5100/api/characters/$CHARACTER_ID/sessions \
  -H "Authorization: Bearer $BRIDGE_TOKEN"

curl -X DELETE http://localhost:5100/api/characters/$CHARACTER_ID/sessions \
  -H "Authorization: Bearer $BRIDGE_TOKEN"
```

Both are idempotent by design, not guarded: starting a session that's already active just supersedes it (new `SessionStartedAt`, `SessionEndedAt` cleared) rather than throwing. This is deliberate — there's no cleanup yet for a character left "active" by an ungraceful gameserver crash/restart, so a stale flag must not permanently block that character from reselecting. See `Character.StartSession()`'s doc comment (`src/Characters/Characters.Domain/Character.cs`) for the full reasoning, including the not-yet-built alternative (reconciling stale sessions by gameserver instance identity on Bridge startup).

`GET /api/accounts/{accountId}/characters` includes the session fields in its response, so you can observe the effect:

```sh
curl http://localhost:5100/api/accounts/$ACCOUNT_ID/characters -H "Authorization: Bearer $BRIDGE_TOKEN"
```
