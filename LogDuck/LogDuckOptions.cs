namespace LogDuck;

public class LogDuckOptions
{
    public string ApiKey { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = "https://api.logduck.com";
    public string ApiVersion { get; set; } = "v1";
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// When false (default), errors are logged via ILogger and methods return null.
    /// When true, errors throw LogDuckException.
    /// </summary>
    public bool ThrowOnError { get; set; } = false;
}
