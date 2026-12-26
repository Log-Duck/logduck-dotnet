# LogDuck .NET SDK

Official .NET SDK for [LogDuck](https://logduck.com) - an event logging and notification service for developers.

Supports .NET 10 and later. Trimmed and Native AOT apps are not supported: `Data` is serialised by reflection.

> **Beta.** The API may still change: until 1.1.0, a new minor version may contain
> breaking changes. The [changelog](https://github.com/Log-Duck/logduck-dotnet/blob/main/CHANGELOG.md) lists them.

## Installation

```bash
dotnet add package LogDuck
```

Create an API key in your project settings — see [Authentication](https://logduck.com/docs#authentication).

## Setup

### Option 1: Configuration File (Recommended)

Add to `appsettings.json`:

```json
{
  "LogDuck": {
    "Source": "my-backend-service"
  }
}
```

Keep the API key out of that file, which usually ends up in source control. In development, use user secrets; in production, set the environment variable `LogDuck__ApiKey`:

```bash
dotnet user-secrets init
dotnet user-secrets set "LogDuck:ApiKey" "ld_your_api_key"
```

Register in `Program.cs`:

```csharp
using LogDuck;

builder.Services.AddLogDuck(builder.Configuration);
```

### Option 2: Programmatic Configuration

```csharp
using LogDuck;

builder.Services.AddLogDuck(options =>
{
    options.ApiKey = builder.Configuration["LogDuck:ApiKey"]!;
    options.Source = "order-service";
});
```

## Usage

Inject `ILogDuckClient` and send events:

```csharp
using LogDuck;

public class OrderService
{
    private readonly ILogDuckClient _logDuck;

    public OrderService(ILogDuckClient logDuck)
    {
        _logDuck = logDuck;
    }

    public async Task ProcessOrder(Order order)
    {
        await _logDuck.SendEventAsync(new LogDuckEvent
        {
            Type = "order.completed",
            Subject = $"order_{order.Id}",
            Message = $"Order #{order.Id} completed",
            Data = new Dictionary<string, object?>
            {
                ["orderId"] = order.Id,
                ["amount"] = order.Total
            }
        });
    }
}
```

## Configuration Options

| Option | Type | Default | Description |
|--------|------|---------|-------------|
| `ApiKey` | string | `""` | Your LogDuck API key (required, must start with `ld_`). Surrounding whitespace, such as the newline at the end of a secret file, is trimmed |
| `Source` | string | `""` | Identifies your app/service (required, max 200 chars) |
| `UserId` | string? | `null` | User ID for events that set none of their own (max 128 chars), see [The end user](#the-end-user) |
| `ThrowOnError` | bool | `false` | When `true`, throws `LogDuckException` on errors |
| `RetryEnabled` | bool | `true` | Retries once on transient errors (5xx, network failures, timeouts, 429) |
| `MaxRetryDelay` | TimeSpan | 10s | Longest the client will wait before retrying a rate-limited (429) request |
| `Timeout` | TimeSpan | 30s | Time limit for one attempt. In a configuration file write `"00:00:30"`: `30` means 30 days. Zero, a negative value, or a day or more is reported as invalid and 30 seconds is used |
| `BaseUrl` | string | `https://api.logduck.com` | API base URL; `/v1/events` is appended. Must be `https`; plain `http` is accepted only for `localhost`, `127.0.0.1` and `::1` |

The client sets the URL, headers and timeout on each request and never changes the `HttpClient` it is given, so that `HttpClient` can be shared. That `HttpClient`'s own `Timeout` still applies on top of `Timeout` above: `AddLogDuck` turns it off for the client it registers, and if you construct `LogDuckClient` with an `HttpClient` of your own whose `Timeout` is shorter (100 seconds unless you set it), the client logs a warning. `AddLogDuck` also turns off redirects, so the API key is never passed on to another address; do the same (`AllowAutoRedirect = false`) on a handler of your own. It also takes off a resilience handler that your app adds to every `HttpClient`, as Aspire's defaults do, because the SDK does its own retry.

## The end user

An event can say who acted and where they are:

```csharp
await _logDuck.SendEventAsync(new LogDuckEvent
{
    Type = "order.completed",
    Subject = "order_1234",   // what it happened to
    UserId = "user_42",       // who did it
    UserIp = "203.0.113.7"    // where they are
});
```

**`UserId`** is your own ID for the person. Use an opaque ID, not an email address. In an app with one signed-in user, set `LogDuckOptions.UserId` instead: it applies to every event that sets none of its own, and a change takes effect on the next send. An empty `UserId` on an event sends no user ID. Leave the option unset on a server that handles several users.

**Where the user is.** An event from your server is otherwise placed where the server is. Send one of these:

- `UserIp`: the user's address, for example the first address in `X-Forwarded-For`, without a port. LogDuck looks up the location and does not store the address. It is personal data, so your privacy notice should say that you send it. Leave it out in an app on the user's own device, where LogDuck already sees the address.
- `UserCountry` (two-letter code), with `UserRegion` and `UserCity` by name. Add the region when the city's name is not unique in its country.
- `UserLatitude` and `UserLongitude`, together. They are rounded to 2 decimals, about 1 km, before they are sent.

If you set any of the last two, `UserIp` is ignored.

## Retry Behavior

| Response | Behaviour |
|----------|-----------|
| 5xx, network failure, timeout | Retried once after 1 second |
| 429 | Retried once after the server's `Retry-After`, but only if that fits inside `MaxRetryDelay` |
| 429 `EVENT_CAP_EXCEEDED` | Never retried — the project's monthly cap clears only when the billing cycle resets |
| Any other 4xx, or a 1xx/3xx | Never retried — it will fail identically the second time |

A send never blocks longer than `Timeout + MaxRetryDelay` (40 seconds by default), retry and wait included. Each attempt is limited to `Timeout` and to what is left of that total, and a retry is skipped when its wait would not end inside it.

The server rate-limits each API key in fixed one-minute windows, so `Retry-After` can be as much as 60 seconds. Blocking your caller that long is rarely acceptable, so beyond `MaxRetryDelay` the client gives up immediately and puts the remaining wait on `LogDuckException.RetryAfter`, letting you queue the event instead of losing it.

Each request includes an `Idempotency-Key` header (auto-generated UUID). The same key is sent on retries so the server can deduplicate. **This header is required** — if you're using the HTTP API directly, you must set it yourself. The value can be any string matching `^[a-zA-Z0-9_-]{16,36}$` (e.g. UUID v4, nanoid). We recommend UUID v4:

```
POST /v1/events
X-API-Key: ld_your_api_key
Idempotency-Key: your-unique-request-id
```

Disable retries if needed:

```csharp
builder.Services.AddLogDuck(options =>
{
    options.ApiKey = "ld_your_api_key";
    options.Source = "my-service";
    options.RetryEnabled = false;
});
```

## Error Handling

By default, errors are logged and methods return `null`; this covers invalid input and data that cannot be serialised as well as server and network failures. A client you construct without a logger fails silently. Enable `ThrowOnError` to get a `LogDuckException` instead. Cancelling the `CancellationToken` you pass always throws `OperationCanceledException`.

`LogDuckException` carries `StatusCode`, `Code` (the server's error code, or `null` when the failure did not come from the server), `RetryAfter` and `ResponseBody`. For a 4xx the message is the server's own when it sends one.

| Status | `Code` | Meaning |
|--------|--------|---------|
| 400 | `VALIDATION_ERROR` | The event is invalid; the message says which field |
| 401 | `AUTHENTICATION_ERROR` | API key missing, invalid, expired or revoked |
| 403 | `AUTHORIZATION_ERROR` | The project or environment is archived, or the key does not allow this origin |
| 413 | `PAYLOAD_TOO_LARGE` | Request body over 64 KiB |
| 429 | `RATE_LIMIT_ERROR` | Too many events this minute; `RetryAfter` says how long to wait |
| 429 | `EVENT_CAP_EXCEEDED` | The project's monthly event cap is reached; `RetryAfter` is the time to the reset when known, otherwise `null` |
| `null` | `null` | No response: a network failure or a timeout |

Validation failures caught before sending are reported as 400 with `Code` `null`, except an oversized body, which is reported as 413 with `Code` `PAYLOAD_TOO_LARGE`, as the server does, so one check handles both. So is invalid configuration — a missing API key or one with a character that is not printable ASCII, a missing `Source`, or a `BaseUrl` that is not allowed — which is never sent or retried. Messages and logs never contain the key.

```csharp
builder.Services.AddLogDuck(options =>
{
    options.ApiKey = "ld_your_api_key";
    options.Source = "my-service";
    options.ThrowOnError = true;
});

// _logDuck is the injected ILogDuckClient — see Usage above.
// Time is set here so that an event sent later still says when it happened.
var orderCompleted = new LogDuckEvent { Type = "order.completed", Time = DateTimeOffset.UtcNow };
try
{
    await _logDuck.SendEventAsync(orderCompleted);
}
catch (LogDuckException ex)
{
    if (ex.Code == "RATE_LIMIT_ERROR" && ex.RetryAfter is { } retryAfter)
    {
        // Rate limited for longer than the client will wait.
        // Queue it rather than lose it — this queue is yours, not the SDK's.
        _pendingEvents.Enqueue((orderCompleted, DateTimeOffset.UtcNow + retryAfter));
    }

    Console.WriteLine($"Status: {ex.StatusCode}, Body: {ex.ResponseBody}");
}
```

## Validation

The SDK validates events before sending:

| Field | Constraint |
|-------|-----------|
| `Type` | Required, max 100 characters; letters, digits, `_` and `.`, starting with a letter |
| `Source` (from config) | Required, max 200 characters |
| `Subject` | Max 500 characters |
| `SessionId` | Max 256 characters |
| `Message` | Max 500 characters |
| `Emoji` | Max 32 characters |
| `Data` | Max 57,344 bytes as compact UTF-8 JSON |
| `UserId` | Max 128 characters |
| `UserIp` | Not blank; the server checks the format |
| `UserCountry` | Two letters; required with `UserRegion` or `UserCity` |
| `UserRegion`, `UserCity` | Not blank, max 100 characters |
| `UserLatitude`, `UserLongitude` | Set together; -90 to 90 and -180 to 180 |
| Whole request | Max 65,536 bytes; reported as 413 |

Lengths count UTF-16 code units (`string.Length`), as the server does.

**`Data` must be valid JSON.** An event is refused before it is sent when `Data` contains `NaN`, an infinity, a cycle or a type that cannot be serialised. Send an integer above 2^53 as a string: the server reads JSON numbers as doubles and would round it. The server answers 400 to an empty field name in `Data`, one that starts and ends with two underscores, more than 20 levels, and field names of over 1,300 bytes together.

Use `ValidateConfiguration()` to check your setup at startup:

```csharp
var logDuck = serviceProvider.GetRequiredService<ILogDuckClient>();
if (!logDuck.ValidateConfiguration())
{
    // Handle misconfiguration
}
```

**Wire names.** The event is a CloudEvents 1.0 document, and a CloudEvents
extension attribute name must be lowercase alphanumeric. `SessionId` is
therefore sent as `sessionid`, and `UserLatitude` and `UserLongitude` as
`userlat` and `userlon`. Every other property maps to its own lowercase name. You only need this if you are comparing against the raw HTTP API.

**`Message` is what a push notification shows.** Without it the notification
body falls back to listing the first few `Data` keys, which reads like
`orderId: 1234, amount: 4999` rather than "Order #1234 completed".

**Naming `Type`:** letters, digits, `_` and `.`, starting with a letter. So `order.placed` and `user.signup_completed` are fine; `order-placed` is refused before it is sent. The server lowercases the type. Dots are the conventional separator.

## What the server adds

Every event comes back with more on it than you sent. LogDuck resolves the
request itself and stores the result as flat fields you cannot set — an event
can never claim an origin that is not its own:

| Field | |
|---|---|
| `sourcetype` | Whether the API key is a server or client key |
| `requestip`, `requestagent` | The address and User-Agent the request came from (server keys only) |
| `requestdevice`, `requestbrowser`, `requestuaversion` | Device class, browser family and classifier version (client keys only, in place of the User-Agent) |
| `requestcountry`, `requestcontinent` | ISO 3166-1 alpha-2, and one of `AF`/`AN`/`AS`/`EU`/`NA`/`OC`/`SA` |
| `requestregion` | First-level subdivision — state, province or region — by name |
| `requestcity`, `requestcityid` | City name, and its GeoNames id, which tells Portland, Oregon from Portland, Maine |
| `requestlat`, `requestlon` | The city's approximate centre, as decimal-degree strings |
| `requesttimezone` | IANA name, e.g. `Europe/Brussels` |

A country resolves for nearly every routable address; a city for rather fewer.
Region and city are independent, so an address can resolve to one without the
other — do not guard one on the other. The last four are present **only**
alongside a city, and absent rather than guessed: the database answers them for
a country-only lookup too, from the country's centroid, which for anywhere
larger than a small country is wrong for most of the people in it.

These locate a city, not a device — the underlying accuracy radius is typically
5–200 km. If you need finer, resolve it yourself and put it in the event's data.

## Using the API without the SDK

The SDK is a convenience, not a requirement — `POST /v1/events` is a plain JSON endpoint over HTTPS, usable from any language or from `curl`:

```bash
curl -X POST https://api.logduck.com/v1/events \
  -H "X-API-Key: ld_your_api_key" \
  -H "Idempotency-Key: $(uuidgen)" \
  -H "Content-Type: application/json" \
  -d '{"type":"order.completed","source":"my-service","subject":"order_1234","message":"Order #1234 completed"}'
```

Full request and response reference: **[logduck.com/docs#api-reference](https://logduck.com/docs#api-reference)**.

Going direct means you take on what the SDK handles: generating a valid `Idempotency-Key` per event and reusing it across retries, honouring `Retry-After` on a 429, and deciding which failures are worth retrying.

## Development

```bash
dotnet build
dotnet test
dotnet pack LogDuck/LogDuck.csproj -c Release
```

The tests run on .NET 10, and on .NET 11 as well when the 11 SDK is installed.

Releases are published by CI. Bump `<Version>` in `LogDuck/LogDuck.csproj`,
commit, then tag that commit:

```bash
git tag vX.Y.Z && git push origin vX.Y.Z
```

`publish.yml` refuses the release if the tag and the csproj disagree, or if that
version is already on nuget.org — NuGet versions can be unlisted but never
replaced, so a mistake there is permanent.

## License

MIT
