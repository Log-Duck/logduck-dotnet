# Changelog

All notable changes to this package are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/).

## [1.1.0] - Unreleased

1.1.0 starts the version line LogDuck launches with. The earlier 2.x and 3.x releases were pre-launch and are being retired from the registry; their history is kept below.

### Added

- `LogDuckOptions.BaseUrl` (default `https://api.logduck.com`).
- `LogDuckException.Code`, the server's error code (e.g. `VALIDATION_ERROR`, `EVENT_CAP_EXCEEDED`).
- Client-side size limits: `Data` up to 57,344 bytes and the whole request up to 65,536 bytes as UTF-8 JSON.

### Changed

- Targets .NET 10 only; .NET 8 and 9 are end of life. Runs on .NET 10 and later.
- A 429 with `EVENT_CAP_EXCEEDED` (the project's monthly cap) fails at once, without retry or wait.
  `RetryAfter` is the server's `Retry-After` when sent, otherwise `null` rather than 60 seconds.
- Error messages are the server's own when the response has one. Fallback texts for 401 and 403 now
  match what those statuses mean.
- A whole send, retry included, takes at most `Timeout + MaxRetryDelay`.
- Non-ASCII text is sent as UTF-8 instead of `\u` escapes.

### Fixed

- Cancelling the caller's token throws `OperationCanceledException`; it used to return `null` or
  report a network failure.
- The client no longer changes the `HttpClient` it is given. Two clients on one `HttpClient` sent
  the API key twice and were refused.
- A `null` event or unserialisable `Data` takes the normal failure path instead of throwing with
  `ThrowOnError` off.

## [3.0.0] - 2026-08-04

- **Breaking:** flat CloudEvents wire names (`sessionId` is sent as `sessionid`); `metadata` removed.
- Added `Message`, the text a push notification shows.

## [2.0.1] - 2026-08-02

- 429 responses are retried once after `Retry-After` when it fits inside the new `MaxRetryDelay`;
  `LogDuckException.RetryAfter` added. First release from this repository.

## [2.0.0] - 2026-02-15

- Targets .NET 8, 9 and 10. One retry on 5xx and network failures under an `Idempotency-Key`,
  client-side validation, and `ThrowOnError`.

## [1.0.0] - 2026-02-02

- First release, for .NET 10.

[Unreleased]: https://github.com/Log-Duck/logduck-dotnet/compare/v3.0.0...HEAD
[3.0.0]: https://github.com/Log-Duck/logduck-dotnet/compare/v2.0.1...v3.0.0
[2.0.1]: https://github.com/Log-Duck/logduck-dotnet/releases/tag/v2.0.1
