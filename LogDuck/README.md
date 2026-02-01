# LogDuck .NET SDK

Official .NET SDK for [LogDuck](https://logduck.com) - an event logging and notification service for developers.

## Installation

```bash
dotnet add package LogDuck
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
        await _logDuck.SendEventAsync("order.completed", "order-service", new Dictionary<string, object?>
        {
            ["orderId"] = order.Id,
            ["amount"] = order.Total,
            ["customer"] = order.CustomerEmail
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

await client.SendEventAsync("user.signup", "my-app", new Dictionary<string, object?>
{
    ["userId"] = "123",
    ["plan"] = "premium"
});
```

## Configuration Options

| Option | Type | Default | Description |
|--------|------|---------|-------------|
| `ApiKey` | string | `""` | Your LogDuck API key (required) |
| `BaseUrl` | string | `https://api.logduck.com` | API base URL |
| `Timeout` | TimeSpan | 30 seconds | HTTP request timeout |
| `ThrowOnError` | bool | `false` | When `true`, throws `LogDuckException` on errors. When `false`, logs errors and returns `null`. |

## Sending Events

```csharp
// Simple event
await client.SendEventAsync("user.login", "auth-service");

// Event with data
await client.SendEventAsync("payment.received", "billing", new Dictionary<string, object?>
{
    ["amount"] = 99.99,
    ["currency"] = "USD"
});

// Full event object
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
    await client.SendEventAsync("event.type", "source");
}
catch (LogDuckException ex)
{
    Console.WriteLine($"Status: {ex.StatusCode}, Body: {ex.ResponseBody}");
}
```

## Links

- [LogDuck Dashboard](https://logduck.com)
- [Documentation](https://logduck.com/docs)
- [GitHub](https://github.com/hunderi/LogDuck)
