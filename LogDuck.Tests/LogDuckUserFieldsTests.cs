using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Xunit;

namespace LogDuck.Tests;

/// <summary>The event type check, the user ID and its default, and where the end user is.</summary>
public class LogDuckUserFieldsTests
{
    private static (LogDuckClient Client, MockHttpHandler Handler, LogDuckOptions Options) Create(string? defaultUserId = null)
    {
        var handler = new MockHttpHandler(HttpStatusCode.OK, """{"success":true,"eventId":"e1"}""");
        var options = new LogDuckOptions
        {
            ApiKey = "ld_test_key", Source = "test-service", ThrowOnError = true, UserId = defaultUserId
        };
        return (new LogDuckClient(new HttpClient(handler), Options.Create(options)), handler, options);
    }

    private static LogDuckEvent Event(Action<LogDuckEvent>? configure = null)
    {
        var logEvent = new LogDuckEvent { Type = "order.placed" };
        configure?.Invoke(logEvent);
        return logEvent;
    }

    private static async Task<JsonElement> SentBody(LogDuckEvent logEvent, string? defaultUserId = null)
    {
        var (client, handler, _) = Create(defaultUserId);
        await client.SendEventAsync(logEvent, TestContext.Current.CancellationToken);
        return JsonDocument.Parse(handler.LastRequestBody!).RootElement;
    }

    private static async Task<string> Refusal(LogDuckEvent logEvent, string? defaultUserId = null)
    {
        var (client, handler, _) = Create(defaultUserId);
        var error = await Assert.ThrowsAsync<LogDuckException>(
            () => client.SendEventAsync(logEvent, TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Null(error.Code);
        Assert.Equal(0, handler.CallCount);
        return error.Message;
    }

    [Theory]
    [InlineData("order-placed")]
    [InlineData("order placed")]
    [InlineData("2fa.enabled")]
    [InlineData(".order")]
    [InlineData("_order")]
    [InlineData("ordre.fullført")]
    [InlineData("order.placed\n")]
    [InlineData(" order.placed")]
    public async Task RefusesATypeTheServerWouldRefuse(string type) =>
        Assert.Contains("must start with a letter", await Refusal(new LogDuckEvent { Type = type }));

    [Theory]
    [InlineData("order.placed")]
    [InlineData("Order.Placed")]
    [InlineData("a")]
    [InlineData("user_signup.v2")]
    public async Task SendsAValidTypeAsWritten(string type) =>
        Assert.Equal(type, (await SentBody(new LogDuckEvent { Type = type })).GetProperty("type").GetString());

    [Fact]
    public async Task SendsEveryUserFieldUnderItsWireName()
    {
        var body = await SentBody(Event(e =>
        {
            e.UserId = "user_42";
            e.UserIp = "203.0.113.7";
            e.UserCountry = "NO";
            e.UserRegion = "Vestland";
            e.UserCity = "Bergen";
            e.UserLatitude = 60.392050;
            e.UserLongitude = -5.3221;
        }));

        Assert.Equal("user_42", body.GetProperty("userid").GetString());
        Assert.Equal("203.0.113.7", body.GetProperty("userip").GetString());
        Assert.Equal("NO", body.GetProperty("usercountry").GetString());
        Assert.Equal("Vestland", body.GetProperty("userregion").GetString());
        Assert.Equal("Bergen", body.GetProperty("usercity").GetString());
        // Strings, rounded, so an exact position never leaves the process.
        Assert.Equal("60.39", body.GetProperty("userlat").GetString());
        Assert.Equal("-5.32", body.GetProperty("userlon").GetString());
    }

    [Fact]
    public async Task SendsNoUserFieldThatIsNotSet() =>
        Assert.Equal(["type", "source"], (await SentBody(Event())).EnumerateObject().Select(p => p.Name));

    [Theory]
    [InlineData(null, "default", "default")]
    [InlineData("event", "default", "event")]
    [InlineData("event", null, "event")]
    [InlineData("", "default", null)]
    [InlineData(null, "", null)]
    public async Task TheEventsUserIdWinsOverTheDefault(string? own, string? fallback, string? sent)
    {
        var body = await SentBody(Event(e => e.UserId = own), fallback);
        Assert.Equal(sent, body.TryGetProperty("userid", out var value) ? value.GetString() : null);
    }

    [Fact]
    public async Task AChangedDefaultAppliesToTheNextSend()
    {
        var (client, handler, options) = Create();

        options.UserId = "user_42";
        await client.SendEventAsync(Event(), TestContext.Current.CancellationToken);
        Assert.Contains("\"userid\":\"user_42\"", handler.LastRequestBody);

        options.UserId = null;
        await client.SendEventAsync(Event(), TestContext.Current.CancellationToken);
        Assert.DoesNotContain("userid", handler.LastRequestBody);
    }

    [Fact]
    public async Task RefusesAUserIdOver128Characters()
    {
        var tooLong = new string('x', 129);
        Assert.Equal("UserId exceeds 128 characters", await Refusal(Event(e => e.UserId = tooLong)));
        Assert.Contains("in the options", await Refusal(Event(), tooLong));

        // The event's own ID is what would be sent, so the default does not matter.
        await SentBody(Event(e => e.UserId = new string('x', 128)), tooLong);
    }

    [Fact]
    public void ValidateConfiguration_ReportsADefaultUserIdOver128Characters()
    {
        Assert.False(Create(new string('x', 129)).Client.ValidateConfiguration());
        Assert.True(Create("user_42").Client.ValidateConfiguration());
    }

    [Theory]
    [InlineData("NOR")]
    [InlineData("N")]
    [InlineData("")]
    [InlineData("N0")]
    [InlineData("ÅL")]
    [InlineData("NO\n")]
    public async Task RefusesACountryThatIsNotTwoLetters(string country) =>
        Assert.StartsWith("UserCountry must be", await Refusal(Event(e => e.UserCountry = country)));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("\u200B\u2060")]
    public async Task RefusesABlankIpOrPlaceName(string blank)
    {
        // Zero-width characters are not white space, so the server is what refuses them in an IP.
        if (string.IsNullOrWhiteSpace(blank))
            Assert.StartsWith("UserIp must not be blank", await Refusal(Event(e => e.UserIp = blank)));
        Assert.StartsWith("UserRegion must not be blank",
            await Refusal(Event(e => { e.UserCountry = "NO"; e.UserRegion = blank; })));
        Assert.StartsWith("UserCity must not be blank",
            await Refusal(Event(e => { e.UserCountry = "NO"; e.UserCity = blank; })));
    }

    [Fact]
    public async Task MeasuresAPlaceNameAfterTrimmingIt()
    {
        var hundred = new string('x', 100);
        await SentBody(Event(e => { e.UserCountry = "NO"; e.UserCity = $" {hundred} "; }));
        Assert.Equal("UserCity exceeds 100 characters",
            await Refusal(Event(e => { e.UserCountry = "NO"; e.UserCity = hundred + "x"; })));
    }

    [Fact]
    public async Task ARegionOrCityNeedsACountry()
    {
        Assert.Equal("UserCountry is required with UserCity", await Refusal(Event(e => e.UserCity = "Bergen")));
        Assert.Equal("UserCountry is required with UserRegion", await Refusal(Event(e => e.UserRegion = "Vestland")));
    }

    [Theory]
    [InlineData(60.39, null, "must be set together")]
    [InlineData(null, 5.32, "must be set together")]
    [InlineData(90.001, 5.32, "UserLatitude must be between")]
    [InlineData(double.NaN, 5.32, "UserLatitude must be between")]
    [InlineData(60.39, -180.001, "UserLongitude must be between")]
    [InlineData(60.39, double.PositiveInfinity, "UserLongitude must be between")]
    public async Task RefusesACoordinateTheServerWouldRefuse(double? latitude, double? longitude, string message) =>
        Assert.Contains(message, await Refusal(Event(e => { e.UserLatitude = latitude; e.UserLongitude = longitude; })));

    [Fact]
    public async Task CoordinatesDoNotDependOnTheCurrentCulture()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new("nb-NO");
            var body = await SentBody(Event(e => { e.UserLatitude = -90; e.UserLongitude = 180; }));
            Assert.Equal("-90.00", body.GetProperty("userlat").GetString());
            Assert.Equal("180.00", body.GetProperty("userlon").GetString());
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }
}
