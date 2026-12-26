# Changelog

All notable changes to this package are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/).

## [0.1.0] - 2026-12-23

The first beta. Until 1.1.0, a new minor version may contain breaking changes; this file lists them. The higher-numbered releases below came before it. They were pre-launch and are being retired from the registry, and their numbers can't be reused.

### Added

- `LogDuckEvent.UserId`, the end user who acted, and `LogDuckOptions.UserId`, a default for events that set none.
- Where the end user is: `UserIp`, `UserCountry`, `UserRegion`, `UserCity`, `UserLatitude` and `UserLongitude`.
- `LogDuckOptions.BaseUrl` (default `https://api.logduck.com`).
- `LogDuckException.Code`, the server's error code (e.g. `VALIDATION_ERROR`, `EVENT_CAP_EXCEEDED`).
  A body refused locally for its size carries `PAYLOAD_TOO_LARGE`, as the server's 413 does.
- Client-side size limits: `Data` up to 57,344 bytes and the whole request up to 65,536 bytes as UTF-8 JSON.

### Changed

- An event type the server would refuse, such as `order-placed`, is refused before it is sent.
- Targets .NET 10 only; .NET 8 and 9 are end of life. Runs on .NET 10 and later.
- A 429 with `EVENT_CAP_EXCEEDED` (the project's monthly cap) fails at once, without retry or wait.
  `RetryAfter` is the server's `Retry-After` when sent, otherwise `null` rather than 60 seconds.
- Error messages are the server's own when the response has one. Fallback texts for 401 and 403 now
  match what those statuses mean.
- A whole send, retry included, takes at most `Timeout + MaxRetryDelay`.
- Non-ASCII text is sent as UTF-8 instead of `\u` escapes.
- Doubles and floats in `Data` are written as JavaScript writes them (`100000000000000000000`, not
  `1E+20`), so the size checked here is the size the server checks.
- `BaseUrl` must be `https`; plain `http` is accepted only for `localhost`, `127.0.0.1` and `::1`.
- The API key is trimmed. An empty key, or one with a control character, fails every send locally
  and `ValidateConfiguration()` reports it.
- `AddLogDuck` registers its `HttpClient` without a `Timeout` of its own, so `Timeout` above
  100 seconds, or infinite, is no longer cut at 100 seconds. A shorter `Timeout` on an `HttpClient`
  you pass in yourself is logged as a warning.
- `AddLogDuck` registers its `HttpClient` with redirects off, so the API key is never passed on to
  another address.
- Microsoft.Extensions.* dependencies start at 10.0.0.

### Fixed

- Cancelling the caller's token throws `OperationCanceledException`; it used to return `null` or
  report a network failure.
- The client no longer changes the `HttpClient` it is given. Two clients on one `HttpClient` sent
  the API key twice and were refused.
- A `null` event or unserialisable `Data` takes the normal failure path instead of throwing with
  `ThrowOnError` off.
- An API key ending in a newline put the bare newline on the wire, which ended the request headers
  early.
- A 1xx or 3xx response is no longer retried.
- An `IOException` or `SocketException` from the HTTP pipeline is a network failure (retried, then
  503) instead of a 500 that was not retried.

## 3.0.0 - 2026-08-04

- **Breaking:** flat CloudEvents wire names (`sessionId` is sent as `sessionid`); `metadata` removed.
- Added `Message`, the text a push notification shows.

## 2.0.1 - 2026-08-02

- 429 responses are retried once after `Retry-After` when it fits inside the new `MaxRetryDelay`;
  `LogDuckException.RetryAfter` added. First release from this repository.

## 2.0.0 - 2026-02-15

- Targets .NET 8, 9 and 10. One retry on 5xx and network failures under an `Idempotency-Key`,
  client-side validation, and `ThrowOnError`.

## 1.0.0 - 2026-02-02

- First release, for .NET 10.

2.0.0 and 1.0.0 were published before this repository existed and have no tags here.

[0.1.0]: https://github.com/Log-Duck/logduck-dotnet/releases/tag/v0.1.0
