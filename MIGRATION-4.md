# Migrating to WitRPC 4

WitRPC 4 replaces the RSA handshake with a hybrid post-quantum key exchange and makes
encryption a replaceable provider. The wire protocol is [PROTOCOL-4.md](PROTOCOL-4.md); the
reasons and the plan are in [ROADMAP-v4.md](ROADMAP-v4.md).

## What changes for you

| You have | You get |
|---|---|
| `WithEncryption()` on client and server | The same call. It now selects `pq-hybrid`: P-384 + ML-KEM-1024, AES-256-GCM. |
| `WithoutEncryption()` on both sides | The same call. It selects `plain`. Local IPC keeps working with no other change. |
| No encryption call at all (the default) | Still `plain` on both sides, as in 3.x. InterProcess needs no change. |
| `WithEncryptor(...)` / a custom `IEncryptorClient` / `IEncryptorServer` | Gone. Implement `ISecureChannelClient` / `ISecureChannelServer` and pass it to `WithSecurity(...)`. See "Custom encryption". |
| `WithBouncyCastleEncryption()` | Gone, along with the two `*.Encryption.BouncyCastle` packages. Use `WithEncryption()`; BouncyCastle is part of the core now. On a runtime without `AesGcm` the managed AES-GCM is picked automatically. |
| Blazor `ChannelFactory` (`UseEncryption = true`) | No change in code. Use `OutWit.Communication.Client.Blazor` 4.0.1 or later: an app built with SDK 8, 9 or 10 never completes the handshake with 4.0.0. |
| Blazor: `new EncryptorClientWeb(js)` + `WithEncryptor(...)` | `builder.WithBrowserEncryption(js)`. |
| net6.0 / net7.0 targets | Dropped. WitRPC 4 targets net8.0, net9.0, net10.0 and net11.0. |

Both sides must run WitRPC 4, with one exception: a 4.x server can keep accepting 3.x clients
for a while (next section). A 4.x client never talks protocol 3: against a 3.x server it fails
with a log line that says the server must be updated.

## Upgrading a deployment

1. **Servers first.** Update the server to 4.x and, if it has clients you cannot update at the
   same moment, turn on legacy acceptance:

   ```csharp
   options.WithEncryption();
   options.AllowLegacyProtocol3();   // 3.x clients keep working; 4.x clients get protocol 4
   ```

   A 3.x client that encrypts is accepted only by a server that encrypts, a plain one only by a
   plain server. Legacy sessions report `SessionSecurityInfo.IsLegacy = true`, and the server
   logs each one, so you can see who still needs updating.

2. **Then the clients**, at their own pace.

3. **Then turn legacy acceptance off** (remove the call). A 3.x client is then refused with the
   reason "The server speaks protocol 4; update the client to WitRPC 4". Look for it in the
   server log, where it always appears. The client usually logs it too, but over TCP its first
   attempt can end with "Connection was lost before a response arrived" instead: the server
   closes the connection right after the refusal, and the client may notice that first.

A server and its own Blazor UI move together; the UI needs no legacy window except for tabs
left open on the old build.

## Server identity (optional)

A client can require the server to prove a pinned ML-DSA-65 identity. Generate one and keep
the private key as a secret:

```csharp
var identity = ServerIdentity.Generate();
string secret = Convert.ToBase64String(identity.ExportPrivateKey());   // store this
string pin = identity.Pin;                                              // give this to clients
```

Server:

```csharp
options.WithEncryption(pq => pq.WithIdentity(ServerIdentity.Import(secret)));
```

Client:

```csharp
options.WithEncryption(pq => pq.RequireServerIdentity(pin));             // several pins allow rotation
```

Without pins the session is still confidential, including against an attacker who records
traffic for a future quantum computer. It is not authenticated, though, so on a network you
do not trust, run it over TLS (`wss://`, `TcpSecure`) or pin the server.

## Choosing a suite

```csharp
options.WithEncryption(pq => pq.WithSuite(PqSuite.X25519MLKEM768));     // client: what to offer
options.WithEncryption(pq => pq.WithSuites(PqSuite.SecP384r1MLKEM1024)); // server: what to accept
```

The server accepts both suites by default and prefers `SecP384r1MLKEM1024`.

## Seeing what was negotiated

- `WitClient.SecurityInfo`: provider, suite, whether the server was authenticated, session id.
- On the server: `ConnectionInfo.Security`, and `ConnectionContext.Current.Security` inside a
  service method. A service can refuse work on a legacy or plain connection.

## Custom encryption

A provider is a handshake plus a session. The framing, routing, refusals and the rule that no
token or request leaves before the session is complete come from WitRPC.

```csharp
public sealed class MyClient : ISecureChannelClient
{
    public string ProviderId => "com.example.psk";
    public IClientHandshake CreateHandshake() => new MyClientHandshake();
}

public sealed class MyServer : ISecureChannelServer
{
    public string ProviderId => "com.example.psk";
    public bool IsEncrypted => true;
    public IServerHandshake CreateHandshake() => new MyServerHandshake();
}
```

`IClientHandshake.Start()` returns the first step, `HandshakeStep.Reply(body)`; `ProcessAsync`
consumes each reply and returns the next step, until a `HandshakeStep.Complete(session)`. The session implements
`ISecureSession.SealAsync` / `OpenAsync` for every later message. Register with
`options.WithSecurity(new MyClient())` and `options.WithSecurity(new MyServer())`; a server
can accept several providers at once and routes each client by id.

## Removed API

`IEncryptor`, `IEncryptorClient`, `IEncryptorServer`, `IEncryptorServerFactory`,
`EncryptorClientGeneral`, `EncryptorClientPlain`, `EncryptorServerGeneral`,
`EncryptorServerPlain`, `EncryptorServerFactory<T>`, `WithEncryptor(...)`, `RsaUtils`,
`AeadCipher`, `EncryptorClientWeb`, `RSAParametersWeb`, and the two
`OutWit.Communication.*.Encryption.BouncyCastle` packages. The DI method `WithEncryptor<T>()`
is now `WithSecurity<T>()`.
