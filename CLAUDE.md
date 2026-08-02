# .NET SDK — logduck-dotnet-nuget-package/

NuGet package for posting events to LogDuck from .NET applications. v2.0.

## Target Frameworks

net8.0, net9.0, net10.0

## Key Files

| File | Purpose |
|------|---------|
| `LogDuck/ILogDuckClient.cs` | Client interface |
| `LogDuck/LogDuckClient.cs` | Implementation (validation, retry, idempotency) |
| `LogDuck/LogDuckOptions.cs` | Config: ApiKey, Source, RetryEnabled, MaxRetryDelay, Timeout, ThrowOnError |
| `LogDuck/LogDuckEvent.cs` | Event model |
| `LogDuck/LogDuckResponse.cs` | Response model |
| `LogDuck/LogDuckException.cs` | Exception type |
| `LogDuck/ServiceCollectionExtensions.cs` | `AddLogDuck()` DI extension |
| `LogDuck.Tests/LogDuckClientTests.cs` | xUnit tests |

## Behavior

- **Source**: Set once in `LogDuckOptions`, identifies the calling app/service. Included in every event.
- **Retry**: 1 retry on transient failures — 5xx and network errors (1s delay), and rate limits (429), which wait for the period the server gives in `Retry-After`. No retry on other 4xx.
- **Rate limits (429)**: The ingestion endpoint limits each API key per minute. A 429 is retried once, honouring `Retry-After`, but never for longer than `MaxRetryDelay` (default 10s) — a logging SDK must not block its caller for a full rate-limit window, which can be 60s. When the wait would exceed the cap the client gives up immediately, and the failure carries `LogDuckException.RetryAfter` so the app can queue the event rather than lose it.
- **Idempotency**: UUID `Idempotency-Key` header per request, same key across retries. Server deduplicates via Firestore doc ID.
- **Error handling**: Silent by default — on error `SendEventAsync` returns `null` and logs a warning (no error object in the response). Set `ThrowOnError = true` to throw `LogDuckException`.
- **Validation**: `ValidateConfiguration()` checks API key present + `ld_` prefix, and Source present + ≤200 chars. `SendEventAsync` also validates the event before sending.

## Models

- **`LogDuckEvent`**: `Type` (required, ≤100), `Subject` (≤500), `SessionId` (≤256), `Time` (defaults to server time if unset), `Data` (`Dictionary<string,object?>`), `Metadata` (`Dictionary<string,object?>`), `Emoji` (≤10). `Source` is not on the event — it comes from `LogDuckOptions`.
- **`LogDuckResponse`**: `Success`, `EventId`, `Time`.
- **`LogDuckException`**: `StatusCode`, `ResponseBody`, `RetryAfter` (set on 429 — how long the server asked us to wait).

## Logging

Warnings/errors go to the injected `ILogger<LogDuckClient>` when available, otherwise fall back to `Debug.WriteLine`.

## DI Registration

Two overloads, both registering the typed client via `AddHttpClient`:

```csharp
// Action<LogDuckOptions>
services.AddLogDuck(options => {
    options.ApiKey = "ld_prod_...";
    options.Source = "my-service";
});

// IConfiguration — binds the "LogDuck" config section
services.AddLogDuck(builder.Configuration);
```

Registers `ILogDuckClient` as transient (typed client via `AddHttpClient`, backed by pooled handlers from `IHttpClientFactory`).

## Commands

```bash
dotnet build
dotnet test                # xUnit from LogDuck.Tests/
dotnet pack -c Release     # Create NuGet package
```

## Releasing

CI publishes to nuget.org; nothing is uploaded by hand. Bump `<Version>` in
`LogDuck/LogDuck.csproj`, commit, then tag the commit:

```bash
git tag dotnet-v2.1.0 && git push origin dotnet-v2.1.0
```

`dotnet-sdk-publish.yml` fails the release rather than shipping a surprise if the
tag and the csproj disagree, or if that version already exists on nuget.org —
NuGet versions can be unlisted but never replaced, so a mistake is permanent.
