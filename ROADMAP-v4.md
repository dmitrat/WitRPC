# WitRPC 4 roadmap

WitRPC 4.0 moves the handshake off RSA. Sessions are established with a hybrid
post-quantum key exchange, and encryption becomes a replaceable component. The wire
protocol is specified in [PROTOCOL-4.md](PROTOCOL-4.md). This file records the
decisions behind it, the API, the order of work and the rollout across the services
that use WitRPC.

## Why

On 2 December 2026 Amazon, Anthropic, Apple, Cloudflare, Google, Meta, Microsoft, OpenAI
and Oracle asked for the migration to the NIST post-quantum standards to be accelerated. On
5 December OpenAI and Anthropic reported weaknesses "in the underlying mathematics" of some
cryptography in use today, without naming it. The NSA advisory that followed asks for an
inventory of RSA and of every curve other than P-384 and P-521, and points hybrid key
exchange at RFC 10024.

Protocol 3 sends the session key under RSA-2048. Anyone who records that traffic today can
read it once RSA falls, whether to a quantum computer or to something else. Protocol 4
removes that exposure.

## Decisions

| Topic | Decision |
|---|---|
| Key exchange | Hybrid, as in RFC 10024. Default `SecP384r1MLKEM1024` (P-384 ECDH + ML-KEM-1024), also `X25519MLKEM768`. Suite ids travel on the wire, so new suites need no protocol change. |
| Hash, KDF | SHA-384 transcript, HKDF-SHA384 with TLS 1.3 style labels. |
| Records | AES-256-GCM, kept from protocol 3. Per-direction keys and IVs; `Id` and `Type` of the envelope authenticated; byte and record limits per key. |
| Server identity | Optional. ML-DSA-65 signature over the transcript, checked against pinned fingerprints. Our deployments start without pins and rely on wss and WebPKI; pins are switched on edge by edge later. |
| Crypto backend | BouncyCastle.Cryptography 2.7.0 for ECDH, X25519, ML-KEM and ML-DSA on every platform. .NET 10 `MLKem` is not available in the browser, on macOS or in the default `aspnet:10.0` image, and .NET 10 has no X25519. AES-GCM stays on `System.Security.Cryptography.AesGcm`, or Web Crypto in the browser. |
| Extensibility | Encryption is a provider: a named handshake plus a session that seals and opens records. Built in: `pq-hybrid`, `plain`, server-only `legacy-3`. Custom providers plug in the same way. |
| Local IPC | Kept as it is. Builder defaults stay `plain`, as in 3.x, so InterProcess, Pipes and MMF apps keep working without configuration. `plain` must be chosen on both sides and is never a fallback. |
| Compatibility | A 4.x client speaks protocol 4 only and never falls back. A 4.x server accepts protocol 3 only when `legacy-3` is enabled explicitly, for a migration window. |
| Versions | Every package becomes 4.0.0. Targets: net8.0, net9.0, net10.0, net11.0 (net6.0 and net7.0 are dropped). |
| Retired | `OutWit.Communication.Client.Encryption.BouncyCastle` and `...Server.Encryption.BouncyCastle`. BouncyCastle is now part of the core, and nothing used these packages. The 3.x packages are deprecated on NuGet with a pointer to 4.0. |
| Public claim | Made on witrpc.io once 4.0 is released, worded narrowly (section "Claim"). The specification is published; an external review runs in parallel. |

## Feasibility (measured 2026-12-08)

BouncyCastle 2.7.0, a full exchange (client key generation, server encapsulation and ECDH,
client decapsulation and ECDH), both sides in one process:

| Runtime | SecP384r1MLKEM1024 | X25519MLKEM768 | ML-DSA-65 sign / verify |
|---|---|---|---|
| .NET 10, JIT, Windows x64 | 12.6 ms | 1.3 ms | 2.3 / 0.5 ms |
| .NET 10, NativeAOT | 8.7 ms | 0.5 ms | 0.7 / 0.2 ms |
| Blazor WebAssembly (interpreter), Chrome 158 | 72.6 ms | 5.4 ms | 4.2 / 1.9 ms |

- NativeAOT publishes with no trimming or AOT warnings; a test executable including
  BouncyCastle is 2.8 MB.
- In Blazor, BouncyCastle is 5.1 MB untrimmed because the package is not marked trimmable.
  With `TrimmableAssembly` it is 686 KB (207 KB with Brotli). The Blazor package sets this
  through `buildTransitive`.
- Handshake size: 1665 bytes each way for the default suite, plus 5.3 KB when the server
  sends an identity.

All of these costs are paid once per connection; message throughput is unchanged.

## API

Namespace `OutWit.Communication.Security` (as implemented on branch `v4`).

```csharp
public interface ISecureChannelClient            // one per client configuration
{
    string ProviderId { get; }
    IClientHandshake CreateHandshake();          // fresh state for every connection attempt
}

public interface ISecureChannelServer            // one per accepted provider
{
    string ProviderId { get; }
    IServerHandshake CreateHandshake();          // fresh state for every connection epoch
}

public interface IClientHandshake : IDisposable
{
    byte[] Start();                                               // Hello body
    ValueTask<HandshakeStep> ProcessAsync(byte[] body, CancellationToken ct);
}

public interface IServerHandshake : IDisposable
{
    ValueTask<HandshakeStep> ProcessAsync(byte[] body, CancellationToken ct);
}

public sealed class HandshakeStep                // what to send, and whether we are done
{
    public byte[]? Send { get; }
    public bool ExpectsReply { get; }
    public ISecureSession? Session { get; }      // set when the handshake is complete
    public string? Failure { get; }              // set when it failed
}

public interface ISecureSession : IDisposable
{
    SessionSecurityInfo Info { get; }
    ValueTask<byte[]?> SealAsync(WitMessageType type, Guid id, byte[]? data, CancellationToken ct);
    ValueTask<byte[]?> OpenAsync(WitMessageType type, Guid id, byte[]? record, CancellationToken ct);
}

public interface IAeadBackend                    // AES-256-GCM: AesGcm, Web Crypto, managed
{
    IAeadKey CreateKey(byte[] key);
}
```

`SessionSecurityInfo` reports the provider, the suite, whether traffic is encrypted, whether
the peer was authenticated and by which pin, whether the session is legacy, and the session
id. It is available as `WitClient.SecurityInfo` and, on the server, as
`ConnectionInfo.Security` and `ConnectionContext.Security`. The AEAD backends live in
`OutWit.Communication.Security.Aead`, the `pq-hybrid` types in
`OutWit.Communication.Security.Pq`.

Builders:

```csharp
// Client
options.WithEncryption();                                    // pq-hybrid, default suite
options.WithEncryption(pq => pq
    .WithSuite(PqSuite.X25519MLKEM768)
    .RequireServerIdentity("mldsa65:..."));
options.WithoutEncryption();                                 // plain
options.WithSecurity(myProvider);                            // custom

// Server
options.WithEncryption(pq => pq
    .WithIdentity(ServerIdentity.Import(privateKey))
    .AllowLegacyProtocol3());
options.WithoutEncryption();
options.WithSecurity(providerA, providerB);                  // several, routed by id

// Blazor: ChannelFactoryOptions.UseEncryption stays (default true) and now means pq-hybrid
// over Web Crypto. Apps that build clients by hand call options.WithBrowserEncryption(js).
```

`IEncryptor`, `IEncryptorClient`, `IEncryptorServer`, `IEncryptorServerFactory`,
`WithEncryptor(...)`, the `Encryptor*General`/`Plain` classes, `EncryptorClientWeb` and
`RsaUtils` leave the public API. The protocol-3 RSA code lives on inside the server's
`legacy-3` provider.

## Work plan

Each step lands on branch `v4` with its tests; nothing is published before step 6.

1. **Framing and state machine.** Handshake frames, routing, refusals, connection states,
   epochs and timeouts in `WitClient`/`WitServer`. Provider interfaces. The `plain` provider.
   The existing suites pass on `plain`.
2. **`pq-hybrid`.** Suites, key schedule, records, limits, identity and pins, the `AesGcm`
   backend and a managed BouncyCastle backend. Known-answer vectors from fixed seeds
   (`PROTOCOL-4-vectors.json`). Tests: tampering with every field, downgrade attempts,
   wrong identity, invalid shares, replay and reorder, null `Data`, key-limit exhaustion,
   reinitialization epochs, and both backends talking to each other.
3. **`legacy-3`.** Protocol 3 on the server behind an explicit switch, with the two
   corrections. A 3.x client from NuGet against a 4.x server, in a test.
4. **Blazor.** Web Crypto AEAD backend, `WithBrowserEncryption`, trimming props, the
   stale-script probe for the new interop surface, and a real-browser test (Playwright
   with system Chrome) against a 4.x server.
5. **Everything else.** Builders and DI on both sides, InterProcess, examples, benchmarks
   (3.x against 4.x: handshake latency, steady throughput, reconnect storms), READMEs,
   `MIGRATION-4.md`, `CHANGELOG.md`, net11.0 and the removal of net6/7.
6. **Release 4.0.0**: tags, publish workflow, NuGet deprecation of the retired packages.

## Rollout

Every production edge is WebSocket behind Caddy, with encryption on both sides. Order:

1. **WitIdentity** first, with `legacy-3` on. Five browser UIs and the S2S clients of the
   gateway and the portal call it, and they move later.
2. **WitForms, WitAnalytics, WitLicense.** Each server moves together with its own WASM UI
   and that UI's Identity channel. `legacy-3` stays on for a day, for tabs left open on the
   old WASM.
3. **WitCloud.** The gateway turns `legacy-3` on and keeps it longest, because its clients
   update on other people's schedules: volunteer nodes (signed appcast), the native SDK
   bundled into Blender and ParaView, plugins on SDK 2.x, external SDK users and federation
   peers. Then Cloud.UI, a node client release, a major SDK release, the native SDK and the
   plugin rebuilds.
4. **Portal** last: host, client and `Portal.Cloud`.
5. **Retiring protocol 3.** Identity turns `legacy-3` off once steps 1 to 4 are deployed. The
   gateway turns it off when the legacy-session count reaches zero, or at a date announced
   to node operators.

## Release gates

- Both suites established and verified between every pair of backends (`AesGcm`, managed,
  Web Crypto) and on every transport, from net8.0 to net11.0, under NativeAOT and in a real
  browser.
- Vectors reproduced byte for byte; every negative test from step 2 passes.
- No silent downgrade: a 4.x client against a 3.x server, or a `plain` peer against an
  encrypting one, fails with a readable error.
- No token or application data leaves before the session is complete.
- Benchmarks published; no material regression in steady-state throughput.

## Claim

After the release, witrpc.io says prominently, and only this:

> WitRPC 4 establishes every encrypted connection with a hybrid post-quantum key exchange
> (P-384 + ML-KEM-1024, FIPS 203) and protects messages with AES-256-GCM.

Not "quantum-proof", not "post-quantum authentication", not "certified". The specification
is linked from the same place.

## Later

- Pins on our own edges: each server gets an identity, and clients get its fingerprint
  (Blazor from the host's configuration, nodes and the SDK built in).
- Hybrid TLS: verify what Caddy negotiates on each host, and document Schannel's
  `X25519_MLKEM768` switch for Windows nodes.
- External review of PROTOCOL-4.md.
- Post-quantum signatures for tokens and controller releases: a separate project.
