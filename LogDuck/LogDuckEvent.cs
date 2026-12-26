namespace LogDuck;

/// <summary>
/// Represents an event to send to LogDuck.
/// </summary>
public class LogDuckEvent
{
    /// <summary>
    /// Event type identifier (required). Example: "user.signup", "order.completed".
    /// Letters, digits, underscores and dots, starting with a letter; the server lowercases it.
    /// Max 100 characters.
    /// </summary>
    public required string Type { get; set; }

    /// <summary>
    /// What the event is about: the thing it happened to, as an identifier, e.g.
    /// <c>order_9127</c>. Events are filtered by it, and goal steps can be joined on it. The person
    /// who acted goes in <see cref="UserId"/>, and what happened in <see cref="Message"/>.
    /// Max 500 characters.
    /// </summary>
    public string? Subject { get; set; }

    /// <summary>
    /// Session identifier for correlating related events. Max 256 characters.
    /// </summary>
    /// <remarks>
    /// Sent as <c>sessionid</c>. A CloudEvents extension attribute name must be
    /// lowercase alphanumeric, so the wire name differs from the C# property.
    /// </remarks>
    public string? SessionId { get; set; }

    /// <summary>
    /// Human-readable summary of the event. Max 500 characters.
    /// </summary>
    /// <remarks>
    /// This is what a push notification shows. Without it the notification body
    /// falls back to listing the first few <see cref="Data"/> keys.
    /// </remarks>
    public string? Message { get; set; }

    /// <summary>
    /// Event timestamp. If not set, the server uses the current time.
    /// </summary>
    public DateTimeOffset? Time { get; set; }

    /// <summary>
    /// Arbitrary event data payload. Max 57,344 bytes as compact UTF-8 JSON.
    /// </summary>
    public Dictionary<string, object?>? Data { get; set; }

    /// <summary>
    /// Emoji displayed with the event in the dashboard. Max 32 characters. The server drops a
    /// value that is not an emoji.
    /// </summary>
    public string? Emoji { get; set; }

    /// <summary>
    /// The end user who acted, as your own identifier for them, e.g. <c>user_42</c>; use an opaque
    /// ID rather than an email address. Overrides
    /// <see cref="LogDuckOptions.UserId"/>; an empty string sends no user ID at all.
    /// Max 128 characters.
    /// </summary>
    public string? UserId { get; set; }

    /// <summary>
    /// The end user's IPv4 or IPv6 address, for a backend that sends events on their behalf. Leave
    /// it out in an app on the user's own device: LogDuck already sees that address.
    /// </summary>
    /// <remarks>
    /// Without it, or one of the fields below, the event is placed where your server is. LogDuck
    /// looks the location up and does not store the address. The fields below win over it.
    /// </remarks>
    public string? UserIp { get; set; }

    /// <summary>
    /// The end user's country as an ISO 3166-1 alpha-2 code, e.g. <c>NO</c>. Required with
    /// <see cref="UserRegion"/> or <see cref="UserCity"/>.
    /// </summary>
    public string? UserCountry { get; set; }

    /// <summary>The end user's state, province or region, by name. Max 100 characters.</summary>
    public string? UserRegion { get; set; }

    /// <summary>The end user's city, by name. Max 100 characters.</summary>
    public string? UserCity { get; set; }

    /// <summary>
    /// The end user's latitude in decimal degrees, -90 to 90. Set it together with
    /// <see cref="UserLongitude"/>. Sent rounded to 2 decimals, about 1 km.
    /// </summary>
    public double? UserLatitude { get; set; }

    /// <summary>
    /// The end user's longitude in decimal degrees, -180 to 180. Set it together with
    /// <see cref="UserLatitude"/>. Sent rounded to 2 decimals.
    /// </summary>
    public double? UserLongitude { get; set; }
}
