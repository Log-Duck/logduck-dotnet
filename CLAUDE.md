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
- **Error handling**: Silent by default (returns error in response). Set `ThrowOnError = true` to throw `LogDuckException`.

## DI Registration

```csharp
services.AddLogDuck(options => {
    options.ApiKey = "ld_prod_...";
    options.Source = "my-service";
});
```

Registers `ILogDuckClient` as singleton with `HttpClient` via `IHttpClientFactory`.

## Commands

```bash
dotnet build
dotnet test                # xUnit from LogDuck.Tests/
dotnet pack -c Release     # Create NuGet package
```
