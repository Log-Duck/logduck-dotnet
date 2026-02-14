# LogDuck .NET SDK

Official .NET SDK for [LogDuck](https://logduck.com) - an event logging and notification service for developers.

Supports .NET 8, .NET 9, and .NET 10.

## Installation

```bash
dotnet add package LogDuck
```

## Setup

### Option 1: Configuration File (Recommended)

Add to `appsettings.json`:

```json
{
  "LogDuck": {
    "ApiKey": "ld_your_api_key",
    "Source": "my-backend-service"
  }
}
```

Register in `Program.cs`:

```csharp
builder.Services.AddLogDuck(builder.Configuration);
```

### Option 2: Programmatic Configuration

```csharp
builder.Services.AddLogDuck(options =>
{
    options.ApiKey = builder.Configuration["LogDuck:ApiKey"]!;
    options.Source = "order-service";
});
```

## Usage

Inject `ILogDuckClient` and send events:

```csharp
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
            Subject = $"Order #{order.Id} completed",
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
| `ApiKey` | string | `""` | Your LogDuck API key (required, must start with `ld_`) |
| `Source` | string | `""` | Identifies your app/service (required, max 200 chars) |
| `ThrowOnError` | bool | `false` | When `true`, throws `LogDuckException` on errors |
| `RetryEnabled` | bool | `true` | Retries once on transient errors (5xx, network failures) |
| `Timeout` | TimeSpan | 30s | HTTP request timeout |

## Retry Behavior

By default, the SDK retries once with a 1-second delay on transient errors (5xx responses, network failures). Client errors (4xx) are not retried.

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

By default, errors are logged and methods return `null`. Enable `ThrowOnError` to catch exceptions:

```csharp
builder.Services.AddLogDuck(options =>
{
    options.ApiKey = "ld_your_api_key";
    options.Source = "my-service";
    options.ThrowOnError = true;
});

try
{
    await _logDuck.SendEventAsync(new LogDuckEvent { Type = "event.type" });
}
catch (LogDuckException ex)
{
    Console.WriteLine($"Status: {ex.StatusCode}, Body: {ex.ResponseBody}");
}
```

## Validation

The SDK validates events before sending:

| Field | Constraint |
|-------|-----------|
| `Type` | Required, max 100 characters |
| `Source` (from config) | Required, max 200 characters |
| `Subject` | Max 500 characters |
| `SessionId` | Max 256 characters |
| `Emoji` | Max 10 characters |

Use `ValidateConfiguration()` to check your setup at startup:

```csharp
var logDuck = serviceProvider.GetRequiredService<ILogDuckClient>();
if (!logDuck.ValidateConfiguration())
{
    // Handle misconfiguration
}
```
