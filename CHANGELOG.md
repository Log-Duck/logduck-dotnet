# Changelog

All notable changes to this package are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/).

## [0.1.0] - 2026-12-23

The first beta. Until 1.1.0, a new minor version may contain breaking changes; this file lists them. Higher-numbered releases were pre-launch builds and are withdrawn; nothing in this version is kept for them.

### Added

- `LogDuckClient`, registered with `AddLogDuck`: sends an event to LogDuck. One retry on a 5xx, a network failure or a short rate limit, under one `Idempotency-Key`.
- Errors are logged and `SendEventAsync` returns `null`, or `LogDuckException` is thrown with `ThrowOnError`. It carries the server's status, `Code` and message, and `RetryAfter` on a 429.
- `UserId` on an event, with a default in the options, and where the user is: `UserIp`, or `UserCountry`, `UserRegion` and `UserCity`, or `UserLatitude` and `UserLongitude`.
- Checks the event against the server's rules before sending it: field lengths, the type's characters, 56 KiB of `Data` and 64 KiB in all.
- A send never blocks longer than `Timeout + MaxRetryDelay`, retry included (40 seconds by default).
- The API key is sent over https only (http for localhost), never written to a log, and with `AddLogDuck` never sent to a redirect's target.
- .NET 10 or later.

[0.1.0]: https://github.com/Log-Duck/logduck-dotnet/releases/tag/v0.1.0
