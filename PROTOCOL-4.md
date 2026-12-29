# WitRPC Protocol 4

**Status:** draft for WitRPC 4.0. Normative for the 4.0 implementation; open to
external review. Changes after 4.0.0 ship as a new provider version, not as an edit
of this text.

Protocol 4 replaces the RSA key transport of protocol 3 with a pluggable
secure-channel layer. Its default provider establishes every session with a hybrid
post-quantum key exchange standardized for TLS 1.3 (RFC 10024): ECDH on P-384
together with ML-KEM-1024 (FIPS 203), or X25519 together with ML-KEM-768. Messages
are then protected with AES-256-GCM. The server can prove its identity with an
ML-DSA-65 signature (FIPS 204) that the client checks against a pinned key.

The key words MUST, MUST NOT, SHOULD and MAY are to be read as in RFC 2119.

## 1. Layers

```
WitMessage envelope (Id, Type, Data)       unchanged from protocol 3
  └─ security framing (section 2)          handshake messages, Type = Initialization
       └─ provider (sections 3–5)          runs its handshake, then owns a session
            └─ record protection           seals and opens Data of every later message
```

The envelope is the same object protocol 3 sends. What changes is the meaning of
`Data`: on an `Initialization` message it carries a handshake frame, and on every other
message it carries a record produced by the session.

A provider is a named implementation of one handshake and one record format. WitRPC 4.0
ships three:

| Provider id | Purpose | Sides |
|---|---|---|
| `pq-hybrid` | Default. Hybrid post-quantum key exchange, AES-256-GCM records, optional server identity. | client, server |
| `plain` | No protection. For trusted local IPC and tests. Must be configured on both sides. | client, server |
| `legacy-3` | Accepts protocol-3 clients during a migration window. Never offered by a 4.x client. | server only |

Any other id names a custom provider (section 6).

Integers are big-endian. `u8`, `u16` and `u32` are unsigned. `vec8`, `vec16` and `vec32`
are byte strings with a length prefix of that size.

## 2. Security framing

### 2.1 Handshake frame

The `Data` of every `Initialization` message is one frame:

```
magic      4 bytes   0x57 0x49 0x54 0x34 ("WIT4")
kind       u8        1 = Hello, 2 = Continue, 3 = Refusal
provider   vec8      ASCII provider id, 1..64 bytes, [a-z0-9.-]
body       vec32     at most 65 536 bytes
```

A receiver MUST reject a frame that is shorter than its declared lengths, has trailing
bytes, exceeds the size limit, or carries an unknown `kind`. A protocol-3 payload never
begins with the magic (JSON starts with `{`, MemoryPack and the binary serializers with a
member count or tag byte), so the server tells the two protocols apart by the first four
bytes.

### 2.2 Exchange

- The client opens with a `Hello` frame naming its provider. The message `Id` is fresh.
- The server answers a frame that expects a reply with a frame of its own, in a message
  carrying the **same `Id`**. Whether a frame expects a reply is defined by the provider.
- Further frames in either direction are `Continue` frames for the same provider.
- `Refusal` (server to client only) ends the handshake. Its body is:

```
reason     vec16     UTF-8 text for diagnostics, at most 1024 bytes
accepted   u8 count, then count × vec8 provider ids the server accepts
```

A refusal is never encrypted and never contains secret material. A client MUST NOT treat
a refusal, a timeout or a malformed answer as permission to use a weaker provider: a 4.x
client is configured with exactly one provider and fails if that provider fails.

### 2.3 Server routing

On a `Hello`, the server selects the configured provider with the same id. When none
matches, it sends a `Refusal` listing the ids it accepts and closes the connection. When
the payload does not start with the magic and `legacy-3` is enabled, the server hands it
to `legacy-3` (section 5); otherwise it answers with a protocol-3 style refusal that a
3.x client can display ("the server speaks protocol 4") and closes.

### 2.4 Connection states

```
Connected ──Hello──▶ Handshaking ──provider complete──▶ Secure ──authorization──▶ Authorized
```

- Before `Secure`, the server accepts only `Initialization` messages. Anything else closes
  the connection.
- In `Secure`, an `Authorization` message is accepted; in `Authorized`, requests are.
- Every message other than `Initialization` sent after `Secure` MUST go through the
  session. A message that fails to open closes the connection; there is no recovery inside
  a session.
- An `Initialization` message after `Secure` closes the connection, unless the transport
  declares that it can reinitialize. In that case the server destroys the session, the
  principal and the invocation cache, returns to `Connected`, and treats the frame as a
  new `Hello`. Nothing from the old session survives into the new one.
- The server closes a connection that has not reached `Secure` within the handshake
  timeout (default 30 s) or after 8 handshake frames.

The client sends its access token only after its provider reports the session complete,
which for `pq-hybrid` includes verifying the server's `Finished` and, when configured, its
identity.

## 3. Provider `pq-hybrid`

### 3.1 Suites

| Suite id | Name | Client share | Server share | Shared secret |
|---|---|---|---|---|
| `0x11ED` | SecP384r1MLKEM1024 | P-384 point (97) ‖ ML-KEM-1024 ek (1568) = 1665 | P-384 point (97) ‖ ML-KEM-1024 ct (1568) = 1665 | ECDH x (48) ‖ ML-KEM ss (32) = 80 |
| `0x11EC` | X25519MLKEM768 | ML-KEM-768 ek (1184) ‖ X25519 (32) = 1216 | ML-KEM-768 ct (1088) ‖ X25519 (32) = 1120 | ML-KEM ss (32) ‖ X25519 (32) = 64 |

Ids, share layouts and the order of the shared-secret parts are those of RFC 10024 (the
P-384 group puts ECDH first, the X25519 group puts ML-KEM first). P-384 points are
uncompressed (`0x04 ‖ x ‖ y`). The ECDH shared secret is the 48-byte x-coordinate.

`SecP384r1MLKEM1024` is the default. Every suite uses SHA-384 for the transcript and the key
schedule and AES-256-GCM for records.

### 3.2 Messages

**ClientHello** (`Hello` frame, expects a reply):

```
version        u16      4
client_random  32 bytes
flags          u8       bit 0: the client requires server identity (informational)
offers         u8 count (1..4), then count × { suite u16, share vec16 }
extensions     vec16    list of { type u16, data vec16 }; none defined in 4.0
```

The default client offers one suite. Each offered share is generated fresh for this
handshake.

**ServerHello** (`Continue` frame, no reply expected; the client answers with ClientFinished):

```
version        u16      4
server_random  32 bytes
suite          u16      one of the offered suites
share          vec16
extensions     vec16
--- end of SH_core
identity       u8 scheme: 0 = none, 1 = ML-DSA-65
               if 1: public_key vec16 (1952), signature vec16 (3309)
finished       48 bytes
```

`SH_core` is the body from `version` through `extensions`.

**ClientFinished** (`Continue` frame, no reply expected):

```
finished       48 bytes
```

Unknown extension types are ignored. Extensions are covered by the transcript.

### 3.3 Server processing

1. Parse the ClientHello. Reject (Refusal, close) on `version != 4`, no offers, more than four
   offers, or duplicate suites.
2. Select the first suite in the **server's** preference list that the client offered with a
   share of the exact length for that suite. When there is none, refuse with "no common
   suite" and list nothing secret.
3. Validate the client share and compute the shared secret:
   - P-384: the point MUST decode, lie on the curve and not be the point at infinity.
   - X25519: an all-zero shared secret MUST be rejected.
   - ML-KEM: the encapsulation key MUST pass the FIPS 203 input check (length and modulus).
     Encapsulate to it and send the ciphertext. The server's share uses a fresh ephemeral key.
4. Run the key schedule (3.5), sign if an identity is configured, and send ServerHello.
5. Wait for ClientFinished and compare it with the expected value in constant time. On a
   match the session is `Secure`; otherwise refuse ("the client's Finished does not verify")
   and close.

### 3.4 Client processing

1. Reject a ServerHello whose suite was not offered, whose share has the wrong length, or
   whose ECDH/X25519 part fails the checks in 3.3. Decapsulate the ML-KEM ciphertext
   (decapsulation never signals failure; a wrong ciphertext shows up at `finished`).
2. Run the key schedule.
3. Identity:
   - When the client has pins, `scheme` MUST be 1, the pin of `public_key` (3.7) MUST be in
     the configured set, and the signature MUST verify. Otherwise the handshake fails.
   - When the client has no pins, the identity is not checked and the session reports the
     peer as not authenticated.
4. Verify `finished` in constant time.
5. Send ClientFinished. The session is now usable by the client.

### 3.5 Transcript and key schedule

`H` is SHA-384, `HashLen = 48`. HKDF is RFC 5869 with SHA-384. Labels follow the TLS 1.3
`HkdfLabel` layout with the prefix `"witrpc4 "`:

```
ExpandLabel(Secret, Label, Context, L) =
    HKDF-Expand(Secret, u16 L ‖ u8 len(P) ‖ P ‖ u8 len(Context) ‖ Context, L)
    where P = "witrpc4 " ‖ Label
```

`F_CH` is the complete ClientHello frame (magic through body), so the provider id and every
offer are bound. `ID` is the identity field exactly as sent (one byte `0` when absent).

```
ss          = shared secret of the selected suite (3.1)
H1          = H(F_CH ‖ SH_core)
early       = HKDF-Extract(salt = 0^48, IKM = ss)
hs          = ExpandLabel(early, "hs", H1, 48)
s_fin_key   = ExpandLabel(hs, "s finished", "", 48)
c_fin_key   = ExpandLabel(hs, "c finished", "", 48)

signature   = ML-DSA-65.Sign(sk, M = H1, ctx = "witrpc4 server identity")   (FIPS 204, hedged)

H2          = H(F_CH ‖ SH_core ‖ ID)
s_finished  = HMAC-SHA384(s_fin_key, H2)
H3          = H(F_CH ‖ SH_core ‖ ID ‖ s_finished)
c_finished  = HMAC-SHA384(c_fin_key, H3)
H4          = H(F_CH ‖ SH_core ‖ ID ‖ s_finished ‖ c_finished)

master      = HKDF-Extract(salt = ExpandLabel(hs, "derived", "", 48), IKM = 0^48)
c_ap        = ExpandLabel(master, "c ap traffic", H3, 48)
s_ap        = ExpandLabel(master, "s ap traffic", H3, 48)
key_c, iv_c = ExpandLabel(c_ap, "key", "", 32), ExpandLabel(c_ap, "iv", "", 12)
key_s, iv_s = ExpandLabel(s_ap, "key", "", 32), ExpandLabel(s_ap, "iv", "", 12)
session_id  = ExpandLabel(master, "session id", H4, 16)
```

The handshake never transmits a key or a secret. Raw KEM and ECDH outputs never key AES
directly. `session_id` is a non-secret identifier for logs and diagnostics. Implementations
erase `ss`, `early`, `hs`, `master`, the finished keys and the ephemeral private keys as soon
as they are no longer needed.

### 3.6 Records

Each direction has its own key, IV and a 64-bit counter that starts at 0. The client sends
with `key_c`/`iv_c` and the server with `key_s`/`iv_s`.

```
record     = counter (8, big-endian) ‖ tag (16) ‖ ciphertext
nonce      = iv XOR (0^4 ‖ counter as 8 big-endian bytes)
aad        = "WIT4" ‖ direction u8 (1 = client to server, 2 = server to client)
             ‖ type u8 (WitMessageType) ‖ id (16 bytes, RFC 9562 byte order)
plaintext  = flags u8 (bit 0: Data present) ‖ Data
```

- The record always exists: a message whose `Data` is null is sealed with the flag cleared,
  so no message after `Secure` travels unprotected.
- The receiver requires `counter` to equal the next expected value. A replayed, dropped,
  reordered or modified record fails, and the failure closes the connection.
- A counter is consumed when a record is sealed, whether or not the send then succeeds. A
  record that may not have been delivered is never re-sealed under the same counter; the
  connection is closed instead.
- Per direction and key, a sender seals at most 2^36 bytes of plaintext and at most 2^32
  records. Reaching either limit closes the connection; the client reconnects with a fresh
  handshake. (2^36 bytes is 2^32 AES blocks, which keeps the GCM distinguishing advantage
  near 2^-65.)

### 3.7 Server identity

An identity is an ML-DSA-65 key pair. Its pin is

```
"mldsa65:" ‖ base64url-without-padding(SHA-384(public_key))
```

A client may hold several pins so that a key can be rotated by adding the new pin before
the server switches. The identity signature authenticates the server; it does not
authenticate the client. Clients are authorized afterwards by the application's token, as
in protocol 3.

## 4. Provider `plain`

Hello body and reply body are empty: one round trip, after which both sides are `Secure`
and records are the `Data` itself. A server accepts `plain` only when it is configured to;
a server configured with `pq-hybrid` refuses a `plain` client and the reverse. The two
sides therefore always agree on whether traffic is protected.

## 5. Provider `legacy-3` (server only)

Enabled explicitly on a server that must keep serving 3.x clients during a migration. It
speaks protocol 3 unchanged on the wire (RSA-2048 OAEP-SHA256 key transport, AES-256-GCM
records with the protocol-3 associated data), with two corrections that do not change the
wire format:

- A client public key that does not parse refuses the handshake; it never results in the key
  being sent unencrypted.
- Every initialization gets a fresh encryptor.

Sessions report `IsLegacy = true`. A 4.x client never sends protocol 3.

## 6. Custom providers

A custom provider implements the client and server handshake interfaces and a session that
seals and opens records. It chooses its own id (use reverse-DNS style, e.g. `com.example.psk`;
`pq-hybrid`, `plain` and `legacy-*` are reserved), its own frame bodies and its own record
format. It inherits the framing, the state machine, the routing and the refusal rules of
section 2: in particular, it cannot make a server send application data before its session is
complete.

## 7. What protocol 4 does not claim

- **Authentication is classical where it is not configured.** Without pins, the session is
  confidential against a passive attacker, including one who records traffic for a future
  quantum computer, but the client has not verified who the server is; that is TLS's job
  on such deployments.
- **Tokens and certificates are unchanged.** OIDC/JWT signatures and TLS certificates in
  front of WitRPC are outside this protocol.
- **Metadata is authenticated, not hidden.** `Id` and `Type` are bound to each record but
  readable on the wire.
- **Endpoints are trusted.** Nothing here protects data from the process that receives it.

## 8. Test vectors

`PROTOCOL-4-vectors.json` (generated by the test suite from fixed seeds) lists, per suite,
the ephemeral keys, both frames, the transcript hashes, every derived secret and three records
in each direction, all of the same message: numbers 0, 1 and `late_record_number`, which takes two
bytes, so that the nonce is covered too. Each implementation MUST reproduce them byte for byte.
