# .NET SDK — logduck-dotnet-nuget-package/

NuGet package for posting events to LogDuck from .NET applications. v2.0.

## Target Frameworks

net8.0, net9.0, net10.0

## Key Files

| File | Purpose |
|------|---------|
| `LogDuck/ILogDuckClient.cs` | Client interface |
| `LogDuck/LogDuckClient.cs` | Implementation (validation, retry, idempotency) |
| `LogDuck/LogDuckOptions.cs` | Config: ApiKey, Source, RetryEnabled, Timeout, ThrowOnError |
| `LogDuck/LogDuckEvent.cs` | Event model |
| `LogDuck/LogDuckResponse.cs` | Response model |
| `LogDuck/LogDuckException.cs` | Exception type |
| `LogDuck/ServiceCollectionExtensions.cs` | `AddLogDuck()` DI extension |
| `LogDuck.Tests/LogDuckClientTests.cs` | xUnit tests |

## Behavior

- **Source**: Set once in `LogDuckOptions`, identifies the calling app/service. Included in every event.
- **Retry**: 1 retry with 1s delay on 5xx/network errors. No retry on 4xx.
- **Idempotency**: UUID `Idempotency-Key` header per request, same key across retries. Server deduplicates via Firestore doc ID.
- **Error handling**: Silent by default — on error `SendEventAsync` returns `null` and logs a warning (no error object in the response). Set `ThrowOnError = true` to throw `LogDuckException`.
- **Validation**: `ValidateConfiguration()` checks API key present + `ld_` prefix, and Source present + ≤200 chars. `SendEventAsync` also validates the event before sending.

## Models

- **`LogDuckEvent`**: `Type` (required, ≤100), `Subject` (≤500), `SessionId` (≤256), `Time` (defaults to server time if unset), `Data` (`Dictionary<string,object?>`), `Metadata` (`Dictionary<string,object?>`), `Emoji` (≤10). `Source` is not on the event — it comes from `LogDuckOptions`.
- **`LogDuckResponse`**: `Success`, `EventId`, `Time`.
- **`LogDuckException`**: `StatusCode`, `ResponseBody`.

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
