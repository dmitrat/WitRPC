# OutWit.Communication.Client.Blazor

## Overview

**OutWit.Communication.Client.Blazor** is a Blazor WebAssembly channel factory for **WitRPC** communication over WebSocket.
It bridges the gap between the browser environment and the WitRPC server by handling:

- **Post-quantum encryption** -- WitRPC 4's `pq-hybrid` handshake (P-384 + ML-KEM-1024) in managed code and AES-256-GCM through the Web Crypto API (optional, enabled by default)
- **Automatic reconnection** with exponential backoff after disconnects
- **Retry policies** for transient failures (server errors, timeouts, I/O)
- **Authentication integration** -- reconnects on sign-in, disconnects on sign-out (optional)
- **One-line DI registration** with optional configuration

All of this is exposed through a single `IChannelFactory` interface that lazily establishes a WebSocket connection and hands back typed service proxies.

#### Install

```ps1
Install-Package OutWit.Communication.Client.Blazor
```

or

```bash
dotnet add package OutWit.Communication.Client.Blazor
```

## Target Frameworks

`net10.0` · `net9.0` · `net8.0`

## Getting Started

### 1. Register Services

In `Program.cs`, call `AddWitRpcChannel()` on the service collection. The method registers `ChannelTokenProvider` and `IChannelFactory` in a single call:

```csharp
using OutWit.Communication.Client.Blazor;

// Minimal -- all defaults (encryption + reconnect + retry enabled)
builder.Services.AddWitRpcChannel();

// Custom endpoint and timeout
builder.Services.AddWitRpcChannel(options =>
{
    options.ApiPath = "api";          // WebSocket endpoint path (default: "api")
    options.TimeoutSeconds = 15;      // Connection & request timeout (default: 10)
});
```

#### Connecting to an External Server

By default, the WebSocket URL is derived from `NavigationManager.BaseUri` (same origin as the Blazor app).
To connect to a different server, set `BaseUrl`:

```csharp
builder.Services.AddWitRpcChannel(options =>
{
    options.BaseUrl = "https://api.example.com";  // external WitRPC server
    options.ApiPath = "rpc";                       // -> wss://api.example.com/rpc
});
```

#### Disabling Encryption

Encryption is enabled by default. To disable it (e.g. for development or when TLS is sufficient):

```csharp
builder.Services.AddWitRpcChannel(options =>
{
    options.UseEncryption = false;  // plain: the server must accept plain clients as well
});
```

#### Tuning Reconnect & Retry

Both policies are enabled by default with sensible values. Override individual settings as needed:

```csharp
builder.Services.AddWitRpcChannel(options =>
{
    options.Reconnect!.MaxAttempts = 5;              // give up after 5 attempts (0 = unlimited)
    options.Reconnect!.InitialDelay = TimeSpan.FromSeconds(2);

    options.Retry!.MaxRetries = 5;
    options.Retry!.MaxDelay = TimeSpan.FromSeconds(30);
});
```

#### Disabling Reconnect and/or Retry

Set the corresponding property to `null` to disable a policy entirely:

```csharp
builder.Services.AddWitRpcChannel(options =>
{
    options.Reconnect = null;   // no auto-reconnect
    options.Retry = null;       // no per-call retries
});
```

You can disable them independently -- for example, keep auto-reconnect but disable retries:

```csharp
builder.Services.AddWitRpcChannel(options =>
{
    options.Retry = null;  // retries off, reconnect stays with defaults
});
```

#### Minimal Configuration (No Encryption, No Auth, No Resilience)

For the simplest possible setup -- useful during development:

```csharp
builder.Services.AddWitRpcChannel(options =>
{
    options.UseEncryption = false;
    options.Reconnect = null;
    options.Retry = null;
});
```

> **Note**: Blazor's `IAccessTokenProvider` and `AuthenticationStateProvider` are resolved optionally.
> If they are not registered in the DI container (i.e. no Blazor auth packages), the factory works
> without authentication -- no exceptions are thrown.

#### Advanced Builder Customization

For settings not covered by the typed options, use the `ConfigureClient` escape hatch.
It is invoked **after** all typed settings have been applied, so it can override or extend anything:

```csharp
builder.Services.AddWitRpcChannel(options =>
{
    options.ConfigureClient = builder =>
    {
        builder.WithJson();           // switch serialization from MemoryPack to JSON
    };
});
```

The registered service lifetimes are:

| Service | Lifetime | Why |
|---------|----------|-----|
| `ChannelFactoryOptions` | Singleton | Immutable configuration, shared across scopes |
| `ChannelTokenProvider` | Scoped | Bridges the scoped Blazor `IAccessTokenProvider` |
| `IChannelFactory` ? `ChannelFactory` | Scoped | Manages one WebSocket connection per circuit |

> Encryption state is not registered in DI. When `UseEncryption = true`, every connection runs its own handshake with fresh ephemeral keys, so no key material is shared between connections or tabs.

### 2. Obtain a Service Proxy

Inject `IChannelFactory` into any component or service and call `GetServiceAsync<T>()`. The factory lazily connects on first use:

```csharp
@inject IChannelFactory ChannelFactory

@code {
    private IMyService? _service;

    protected override async Task OnInitializedAsync()
    {
        _service = await ChannelFactory.GetServiceAsync<IMyService>();
    }

    private async Task DoWork()
    {
        var result = await _service!.SomethingAsync();
    }
}
```

### 3. Force Reconnection

If you need to re-establish the connection (e.g. after a configuration change or server restart):

```csharp
await ChannelFactory.ReconnectAsync();
```

This tears down the existing `WitClient`, creates a new one with fresh encryption keys (if enabled), and reconnects.

## Connection Lifecycle

`ChannelFactory` manages the WebSocket connection through a `SemaphoreSlim` gate to ensure thread safety.

```
                 GetServiceAsync<T>()
                        |
                        v
              +--------------------+
              | Client == null?    |----- no ----> return proxy
              +--------------------+
                     | yes
                     v
              +----------------+
              |  m_gate.Wait   |     (semaphore -- one connect at a time)
              +----------------+
                     |
              +------------------------+
              |  WitClientBuilder      |
              |    .Build(options)     |
              |  -- WebSocket(url)     |     ws:// or wss:// from BaseUrl ?? NavigationManager
              |  -- MemoryPack         |     binary serialization
              |  -- Encryption         |     WithBrowserEncryption (pq-hybrid) or plain
              |  -- TokenProvider      |     ChannelTokenProvider
              |  -- AutoReconnect      |     configurable or null to disable
              |  -- RetryPolicy        |     configurable or null to disable
              +------------------------+
                     |
              +------------------------+
              |  client.ConnectAsync   |     handshake, then authorization
              +------------------------+
                     |
              +--------------------+
              |  m_gate.Release    |
              +--------------------+
```

The WebSocket URL is derived from `Options.BaseUrl` (if set) or `NavigationManager.BaseUri` (same origin):

```
https://example.com/           ->  wss://example.com/api       (BaseUrl = null, same origin)
http://localhost:5000/         ->  ws://localhost:5000/api      (BaseUrl = null, same origin)
https://api.example.com        ->  wss://api.example.com/api   (BaseUrl = "https://api.example.com")
```

## Authentication Integration

`ChannelFactory` subscribes to `AuthenticationStateProvider.AuthenticationStateChanged` during construction (only if `AuthenticationStateProvider` is available in DI):

| Event | Action |
|-------|--------|
| User signs in (`IsAuthenticated == true`) | Calls `ReconnectAsync()` -- tears down old connection, creates new one with fresh token |
| User signs out (`IsAuthenticated == false`) | Disconnects and sets `Client = null` |
| Factory disposed | Unsubscribes from the event, disconnects, disposes semaphore |

`ChannelTokenProvider` obtains access tokens from Blazor's `IAccessTokenProvider` and makes them available to the WitRPC transport layer:

```csharp
// Internally:
var result = await TokenProvider.RequestAccessToken(new AccessTokenRequestOptions());
if (result.TryGetToken(out var token))
    return token.Value;
```

If `IAccessTokenProvider` is not registered (no Blazor auth), an empty string is returned.
If the token request fails, an empty string is returned and an error is logged.

## Resilience

Both policies are **enabled by default** (`new()`) and can be individually disabled by setting the corresponding property to `null`.

### Auto-Reconnect (`ChannelReconnectOptions`)

Fires whenever the underlying WebSocket disconnects unexpectedly.

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `MaxAttempts` | `int` | `0` (unlimited) | Maximum reconnection attempts. `0` = unlimited. |
| `InitialDelay` | `TimeSpan` | 1 s | Delay before the first reconnection attempt. |
| `MaxDelay` | `TimeSpan` | 2 min | Upper bound for the backoff delay. |
| `BackoffMultiplier` | `double` | 2.0 | Multiplier applied after each failed attempt. |
| `ReconnectOnDisconnect` | `bool` | `true` | Auto-reconnect after unexpected disconnect. |

Disable: `options.Reconnect = null;`

### Retry Policy (`ChannelRetryOptions`)

Individual RPC calls are retried on transient, client-local failures — `Timeout` (the call did not come back in time) and `TransportError` (the connection failed mid-call). A service fault (`InternalServerError`) is **never retried by default**: re-running failed business logic must be an explicit decision.

Retries also apply only to methods you declare idempotent. With no declarations the policy is inert — a command never silently runs twice:

```csharp
options.Retry!.IdempotentMethods = new[] { nameof(IMyService.GetStatus), nameof(IMyService.ListItems) };
// or, deliberately: options.Retry!.RetryAllMethods = true;
```

A retried call keeps its `InvocationId`, so a 3.0 server that already executed the first attempt answers the retry from its de-duplication cache instead of executing the method again.

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `MaxRetries` | `int` | 3 | Maximum retry attempts before giving up. |
| `InitialDelay` | `TimeSpan` | 500 ms | Delay before the first retry. |
| `MaxDelay` | `TimeSpan` | 10 s | Upper bound for the backoff delay. |
| `BackoffMultiplier` | `double` | 2.0 | Multiplier applied after each failed retry (exponential backoff). |
| `IdempotentMethods` | `string[]` | empty | Methods declared safe to re-execute; only these are retried. |
| `RetryAllMethods` | `bool` | `false` | Escape hatch: opts every method into retry. |

Disable: `options.Retry = null;`

## Encryption

Encryption is controlled by `UseEncryption` (default: `true`). When enabled, the factory calls
`WithBrowserEncryption`: WitRPC 4's `pq-hybrid` provider with a Web Crypto record backend. When
disabled, the client uses `plain`, and the server must be configured to accept it.

1. **Handshake (managed code).** The client generates fresh ephemeral keys for the hybrid suite
   (P-384 ECDH and ML-KEM-1024 by default) with BouncyCastle, which runs in WebAssembly. The server
   answers with its own share and the ML-KEM ciphertext; both sides derive the session keys with
   HKDF-SHA384 over the full transcript and confirm them with Finished MACs before any token is
   sent. Nothing secret travels on the wire.
2. **Records (Web Crypto).** Every later message is sealed with **AES-256-GCM** through
   `crypto.subtle`, one key per direction, with the message type and id bound as associated data
   and a strict counter: a replayed, reordered or modified message closes the connection.
3. **Server identity (optional).** Pin the server's ML-DSA-65 identity so the client refuses any
   other server:

   ```csharp
   builder.Services.AddWitRpcChannel(options =>
   {
       options.ConfigureEncryption = pq => pq.RequireServerIdentity("mldsa65:...");
   });
   ```

The handshake costs about 40 ms of client work in the browser, once per connection. The package
marks BouncyCastle as trimmable for the app (`buildTransitive`), so a published app carries about
0.7 MB of it (0.2 MB with Brotli) rather than 5 MB. The protocol is specified in
[PROTOCOL-4.md](https://github.com/dmitrat/WitRPC/blob/main/PROTOCOL-4.md).

> **Defence in depth:** in production the WebSocket connection should still run over `wss://`
> (TLS). Without a pinned identity the session is confidential, but the server is authenticated
> only by TLS.

## JavaScript Interop

The library ships `wwwroot/js/cryptoInterop.js` which is automatically available as a static web asset. It exposes the following functions on `window.cryptoInterop`:

| Function | Parameters | Returns | Description |
|----------|------------|---------|-------------|
| `encryptAesGcm` | `base64Key`, `base64Nonce`, `base64Aad`, `base64Data` | `string` (Base64, tag appended) | AES-256-GCM seal |
| `decryptAesGcm` | `base64Key`, `base64Nonce`, `base64Aad`, `base64Data` | `string` (Base64) | AES-256-GCM open; throws `OperationError` on a bad tag |

> **Note**: The script uses `window.crypto.subtle` which requires a [secure context](https://developer.mozilla.org/en-US/docs/Web/Security/Secure_Contexts) (HTTPS or localhost). These functions are only called when `UseEncryption = true`. The script is stateless: the key travels with every call.

> **Stale browser caches.** The script sits at a stable path, and a host that sends no `Cache-Control` for `_content/*` lets a returning browser keep an old copy. `AeadBackendWebCrypto` checks for the AES-GCM functions before its first use and, when they are missing, imports the module again under a versioned URL (`cryptoInterop.js?v=<package version>`), so a stale tab heals itself on the next connect.

## Configuration Reference

`ChannelFactoryOptions` provides the following settings:

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `ApiPath` | `string` | `"api"` | WebSocket endpoint path relative to the application base URL. Leading `/` is trimmed automatically. |
| `TimeoutSeconds` | `int` | `10` | Timeout in seconds for both the initial connection and individual RPC requests. |
| `UseEncryption` | `bool` | `true` | Whether to use `pq-hybrid` (post-quantum handshake, AES-256-GCM via Web Crypto). Set to `false` for `plain`. |
| `ConfigureEncryption` | `Action<PqClientOptions>?` | `null` | Further `pq-hybrid` settings, e.g. `RequireServerIdentity(pin)` or `WithSuite(...)`. |
| `Reconnect` | `ChannelReconnectOptions?` | `new()` | Auto-reconnect policy. Set to `null` to disable. See [Auto-Reconnect](#auto-reconnect-channelreconnectoptions). |
| `Retry` | `ChannelRetryOptions?` | `new()` | Per-call retry policy. Set to `null` to disable. See [Retry Policy](#retry-policy-channelretryoptions). |
| `ConfigureClient` | `Action<WitClientBuilderOptions>?` | `null` | Escape hatch for advanced builder customization. Called **after** all typed settings. |

## API Reference

### `IChannelFactory`

| Member | Returns | Description |
|--------|---------|-------------|
| `GetServiceAsync<T>()` | `Task<T>` | Returns a typed service proxy. Establishes connection on first call. Throws `InvalidOperationException` if connection cannot be established. |
| `ReconnectAsync()` | `Task` | Disconnects the current client and creates a new connection with fresh encryption keys (if enabled). |
| `DisposeAsync()` | `ValueTask` | Unsubscribes from auth events, disconnects, and disposes internal resources. Safe to call multiple times. |

### `WithBrowserEncryption`

`WitClientBuilderOptions.WithBrowserEncryption(IJSRuntime js, Action<PqClientOptions>? configure = null)`
selects `pq-hybrid` with the Web Crypto record backend, for clients an app builds itself (the
`ChannelFactory` calls it on its own).

### `AeadBackendWebCrypto`

| Member | Returns | Description |
|--------|---------|-------------|
| `CreateKey(key)` | `IAeadKey` | An AES-256-GCM key whose seal and open run in `crypto.subtle`. |
| `EnsureInteropAsync()` | `Task` | Re-imports `cryptoInterop.js` under a versioned URL when the browser holds a stale copy. Called before the first use. |

### `ChannelTokenProvider`

| Member | Returns | Description |
|--------|---------|-------------|
| `GetToken()` | `Task<string>` | Requests an access token from Blazor's `IAccessTokenProvider`. Returns empty string if provider is not registered or if the request fails. |

## Architecture

```
+-----------------------------------------------------+
|  Blazor WebAssembly Application                     |
|                                                     |
|    builder.Services.AddWitRpcChannel(options => ...) |
|    var svc = await factory.GetServiceAsync<T>();     |
+-----------------------------------------------------+
|  IChannelFactory -> ChannelFactory (sealed)          |
|    +-- NavigationManager  (base URI -> ws:// / wss://)|
|    +-- AuthenticationStateProvider? (sign-in/out)    |
|    +-- IJSRuntime  (Web Crypto API interop)          |
|    +-- ChannelTokenProvider  (bearer access tokens)  |
|    +-- ChannelFactoryOptions  (ApiPath, Timeout,     |
|    |     UseEncryption, Reconnect, Retry,             |
|    |     ConfigureClient)                             |
|    +-- ILogger<ChannelFactory>  (structured logs)    |
|    |                                                  |
+-----------------------------------------------------+
|  Encryption Layer  (when UseEncryption = true)       |
|    pq-hybrid handshake  (managed, BouncyCastle)     |
|    AeadBackendWebCrypto <-> cryptoInterop.js        |
+-----------------------------------------------------+
|  Transport                                          |
|    OutWit.Communication.Client.WebSocket (NuGet)    |
|    WitClientBuilder  ->  WitClient                   |
|    MemoryPack serialization                         |
|    Auto-reconnect + Retry policies                  |
+-----------------------------------------------------+
```

## Dependencies

The package depends on the following (version shown is for `net10.0`; lower TFMs use matching versions):

| Package | Version (net10.0) | Purpose |
|---------|-------------------|---------|
| `Microsoft.AspNetCore.Components.WebAssembly` | 10.0.2 | Blazor WASM runtime, `NavigationManager`, `IJSRuntime` |
| `Microsoft.AspNetCore.Components.WebAssembly.Authentication` | 10.0.2 | `IAccessTokenProvider`, `AuthenticationStateProvider` |
| `OutWit.Communication.Client.WebSocket` | (project ref) | WitRPC client transport -- `WitClientBuilder`, `WitClient`, resilience policies |

## Attribution

OutWit.Communication.Client.Blazor is part of the **OutWit** ecosystem.  
Copyright (c) 2020-2026 Dmitry Ratner.

## Trademarks

"OutWit" is a trademark of Dmitry Ratner.

## License

Licensed under [Apache-2.0](LICENSE).
