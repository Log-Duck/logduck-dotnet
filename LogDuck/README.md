# LogDuck .NET SDK

Official .NET SDK for [LogDuck](https://logduck.com) - an event logging and notification service for developers.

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
    "ApiKey": "your-api-key"
  }
}
```

Register in `Program.cs`:

```csharp
builder.Services.AddLogDuck(builder.Configuration);
```

### Option 2: Programmatic Configuration

Use this when you need to set options dynamically:

```csharp
builder.Services.AddLogDuck(options =>
{
    options.ApiKey = builder.Configuration["LogDuck:ApiKey"]!;
    options.SourcePrefix = builder.Environment.EnvironmentName.ToLower();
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
            Source = "order-service",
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
| `ApiKey` | string | `""` | Your LogDuck API key (required) |
| `SourcePrefix` | string? | `null` | Prefix prepended to all event sources (max 20 characters) |
| `ThrowOnError` | bool | `false` | When `true`, throws `LogDuckException` on errors |

## Source Prefix

Use `SourcePrefix` to tag events by environment. Events with `Source = "order-service"` become `"production:order-service"`.

**Via appsettings.json:**

```json
{
  "LogDuck": {
    "ApiKey": "your-api-key",
    "SourcePrefix": "production"
  }
}
```

**Via code (dynamic):**

```csharp
builder.Services.AddLogDuck(options =>
{
    options.ApiKey = builder.Configuration["LogDuck:ApiKey"]!;
    options.SourcePrefix = builder.Environment.EnvironmentName.ToLower();
});
```

## Error Handling

By default, errors are logged and methods return `null`. Enable `ThrowOnError` to catch exceptions:

```csharp
try
{
    await _logDuck.SendEventAsync(new LogDuckEvent { Type = "event.type", Source = "source" });
}
catch (LogDuckException ex)
{
    Console.WriteLine($"Status: {ex.StatusCode}, Body: {ex.ResponseBody}");
}
```
