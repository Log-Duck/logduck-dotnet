# LogDuck .NET SDK

Official .NET SDK for [LogDuck](https://logduck.com) - an event logging and notification service for developers.

## Installation

```bash
dotnet add package LogDuck
```

## Dependency Injection Setup

Register LogDuck in your `Program.cs`:

```csharp
builder.Services.AddLogDuck(options =>
{
    options.ApiKey = builder.Configuration["LogDuck:ApiKey"]!;
});
```

Add your API key to `appsettings.json`:

```json
{
  "LogDuck": {
    "ApiKey": "your-api-key"
  }
}
```

Then inject `ILogDuckClient` into your services:

```csharp
public class MyService
{
    private readonly ILogDuckClient _logDuck;

    public MyService(ILogDuckClient logDuck)
    {
        _logDuck = logDuck;
    }
}
```

## Quick Start

### With Dependency Injection (Recommended)

```csharp
// Program.cs
builder.Services.AddLogDuck(options =>
{
    options.ApiKey = builder.Configuration["LogDuck:ApiKey"]!;
});

// In your service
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
            Source = "order-service",
            Data = new Dictionary<string, object?>
            {
                ["orderId"] = order.Id,
                ["amount"] = order.Total,
                ["customer"] = order.CustomerEmail
            }
        });
    }
}
```

### Direct Instantiation

```csharp
using LogDuck;
using Microsoft.Extensions.Options;

var options = Options.Create(new LogDuckOptions
{
    ApiKey = "your-api-key"
});

using var httpClient = new HttpClient();
var client = new LogDuckClient(httpClient, options);

await client.SendEventAsync(new LogDuckEvent
{
    Type = "user.signup",
    Source = "my-app",
    Data = new Dictionary<string, object?>
    {
        ["userId"] = "123",
        ["plan"] = "premium"
    }
});
```

## Configuration Options

| Option | Type | Default | Description |
|--------|------|---------|-------------|
| `ApiKey` | string | `""` | Your LogDuck API key (required) |
| `SourcePrefix` | string? | `null` | Prefix prepended to all event sources (max 20 characters) |
| `ThrowOnError` | bool | `false` | When `true`, throws `LogDuckException` on errors. When `false`, logs errors and returns `null`. |

## Source Prefix

Use `SourcePrefix` to automatically prepend a value to all event sources. This is useful for distinguishing events from different environments:

```csharp
builder.Services.AddLogDuck(options =>
{
    options.ApiKey = builder.Configuration["LogDuck:ApiKey"]!;
    options.SourcePrefix = builder.Environment.EnvironmentName.ToLower(); // "production", "staging", etc.
});
```

With this configuration, an event with `Source = "order-service"` becomes `"production:order-service"`.

You can also configure it via `appsettings.json`:

```json
{
  "LogDuck": {
    "ApiKey": "your-api-key",
    "SourcePrefix": "production"
  }
}
```

## Sending Events

```csharp
await client.SendEventAsync(new LogDuckEvent
{
    Type = "subscription.upgraded",
    Source = "billing-service",
    Subject = "user-456",
    Data = new Dictionary<string, object?>
    {
        ["plan"] = "enterprise",
        ["seats"] = 50
    },
    Emoji = "rocket"
});
```

## Error Handling

By default, errors are logged and methods return `null`. Enable `ThrowOnError` to catch exceptions:

```csharp
builder.Services.AddLogDuck(options =>
{
    options.ApiKey = "your-api-key";
    options.ThrowOnError = true;
});

try
{
    await client.SendEventAsync(new LogDuckEvent { Type = "event.type", Source = "source" });
}
catch (LogDuckException ex)
{
    Console.WriteLine($"Status: {ex.StatusCode}, Body: {ex.ResponseBody}");
}
```
