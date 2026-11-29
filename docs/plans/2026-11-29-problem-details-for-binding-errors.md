# Problem documents for request-binding errors

## Status — 2026-11-29

**Planned, not started.** Written while doing issue #212 (character name and appearance), where a
missing required property turned out to be the one `400` on `POST /api/characters` without a
problem document.

## Problem

Every rejection that an endpoint produces itself is an RFC 9457 problem document (`Results.Problem`).
Rejections from **request binding** are not:

- a missing `required` property, a JSON value of the wrong type (e.g. the old `"name": "Alice"` string
  where `name` is now an object), malformed JSON, or an unparsable route/query/header value all fail
  inside the framework's `RequestDelegateFactory`, before the handler runs;
- `src/Api/Program.cs` never calls `AddProblemDetails()`, so outside Development those failures
  return a `400` with **an empty body**. In Development the developer exception page answers with a
  plain-text stack trace instead.

Clients therefore have to handle two body formats on the same status code. The Bridge's retry
contract (docs/bridge.md) treats a problem document's `retryable` flag as the decision of whether to
resend. An empty `400` carries no flag, so the client has to know that a missing `retryable` means `false`.
Banking already works around this per endpoint: it binds `Idempotency-Key` as nullable just so a missing
header can get a problem body (see the operation transformer in `Program.cs`).

## Proposal

1. Register `builder.Services.AddProblemDetails()` in `src/Api/Program.cs`. Minimal APIs then write
   binding failures as problem documents through `IProblemDetailsService`, with no endpoint changes.
2. Use `CustomizeProblemDetails` to add a stable `code` (e.g. `invalid_request_body`) and
   `retryable: false` to framework-generated problems. Binding errors are never retryable, and this
   keeps them inside the documented Bridge contract.
3. Keep exception details out of the body in every environment. The `detail` should name the
   offending property path where the framework provides it (the `JsonException` path, e.g. `$.name`),
   not a stack trace.
4. Optionally, once (1) exists, drop Banking's nullable-header workaround and let binding produce the
   problem document. That is a separate, behaviour-preserving cleanup.

## Impact

- **Global**: every endpoint's binding-error body changes from empty to a problem document. Status
  codes do not change.
- **OpenAPI**: unchanged unless endpoints add `.ProducesProblem(400)` where they do not already
  declare it. Declaring it everywhere is worth doing in the same change so generated clients get a
  typed `400`.
- **Bridge / backend-api-client**: no breaking change. A body appears where there was none. The
  Bridge can then drop any special-casing of an empty `400`.
- **Development**: the developer exception page no longer answers binding errors, so the Development
  and production bodies become the same.

## Verification

- An endpoint test per failure kind (missing property, wrong type, malformed JSON, bad route value)
  asserting `application/problem+json`, status `400`, `retryable: false` and the `code`.
- Curl against a host with `ASPNETCORE_ENVIRONMENT=Production` to confirm no stack trace leaks.
- Existing World `SnapshotEndpointContractTests` and Banking idempotency tests still pass.
