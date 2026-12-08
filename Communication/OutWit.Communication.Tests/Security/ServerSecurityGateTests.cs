using System.Security.Cryptography;
using OutWit.Communication.Interfaces;
using OutWit.Communication.Messages;
using OutWit.Communication.Model;
using OutWit.Communication.Requests;
using OutWit.Communication.Responses;
using OutWit.Communication.Security;
using OutWit.Communication.Security.Plain;
using OutWit.Communication.Security.Pq;
using OutWit.Communication.Serializers;
using OutWit.Communication.Server.Connections;
using OutWit.Communication.Server.Security;
using OutWit.Communication.Server.Security.Legacy;

namespace OutWit.Communication.Tests.Security
{
    /// <summary>
    /// The server's handling of initialization messages (PROTOCOL-4.md, sections 2.3 and 2.4):
    /// routing, refusals, legacy protocol 3, state, and epochs.
    /// </summary>
    [TestFixture]
    public sealed class ServerSecurityGateTests
    {
        #region Routing Tests

        [Test]
        public async Task PlainHelloIsAcceptedByAPlainServerTest()
        {
            var gate = Gate(new SecureChannelServerPlain());
            var connection = new ConnectionInfo(new StubTransport(false));

            var (reply, close) = await gate.HandleAsync(connection, Hello("plain", Array.Empty<byte>()));

            Assert.That(close, Is.False);
            Assert.That(HandshakeFrame.Decode(reply!.Data).Kind, Is.EqualTo(HandshakeFrameKind.Continue));
            Assert.That(connection.State, Is.EqualTo(ConnectionState.Initialized));
            Assert.That(connection.Security!.IsEncrypted, Is.False);
        }

        [Test]
        public async Task UnknownProviderIsRefusedWithTheAcceptedListTest()
        {
            var gate = Gate(new SecureChannelServerPq());
            var connection = new ConnectionInfo(new StubTransport(false));

            var (reply, close) = await gate.HandleAsync(connection, Hello("plain", Array.Empty<byte>()));

            Assert.That(close, Is.True);
            var frame = HandshakeFrame.Decode(reply!.Data);
            Assert.That(frame.Kind, Is.EqualTo(HandshakeFrameKind.Refusal));
            Assert.That(HandshakeRefusal.Decode(frame.Body).Accepted, Is.EqualTo(new[] { "pq-hybrid" }));
            Assert.That(connection.Session, Is.Null);
        }

        [Test]
        public async Task HandshakeMustStartWithHelloTest()
        {
            var gate = Gate(new SecureChannelServerPlain());
            var connection = new ConnectionInfo(new StubTransport(false));
            var message = Message(new HandshakeFrame(HandshakeFrameKind.Continue, "plain", Array.Empty<byte>()).Encode());

            var (reply, close) = await gate.HandleAsync(connection, message);

            Assert.That(close, Is.True);
            Assert.That(reply, Is.Null);
        }

        [Test]
        public async Task MalformedFrameClosesTest()
        {
            var gate = Gate(new SecureChannelServerPlain());
            var connection = new ConnectionInfo(new StubTransport(false));
            var bytes = new HandshakeFrame(HandshakeFrameKind.Hello, "plain", Array.Empty<byte>()).Encode();

            var (_, close) = await gate.HandleAsync(connection, Message(bytes.Take(bytes.Length - 1).ToArray()));

            Assert.That(close, Is.True);
        }

        [Test]
        public async Task InitializationAfterTheSessionClosesTest()
        {
            var gate = Gate(new SecureChannelServerPlain());
            var connection = new ConnectionInfo(new StubTransport(false));
            await gate.HandleAsync(connection, Hello("plain", Array.Empty<byte>()));

            var (_, close) = await gate.HandleAsync(connection, Hello("plain", Array.Empty<byte>()));

            Assert.That(close, Is.True);
        }

        [Test]
        public async Task ReinitializationStartsAFreshEpochTest()
        {
            var gate = Gate(new SecureChannelServerPlain());
            var connection = new ConnectionInfo(new StubTransport(true));
            await gate.HandleAsync(connection, Hello("plain", Array.Empty<byte>()));
            var first = connection.Session;
            connection.CacheResponse(Guid.NewGuid(), new byte[] { 1 });

            var (_, close) = await gate.HandleAsync(connection, Hello("plain", Array.Empty<byte>()));

            Assert.That(close, Is.False);
            Assert.That(connection.Session, Is.Not.SameAs(first));
            Assert.That(connection.State, Is.EqualTo(ConnectionState.Initialized));
        }

        [Test]
        public void ProvidersAreValidatedTest()
        {
            Assert.That(() => Gate(), Throws.ArgumentException);
            Assert.That(() => Gate(new SecureChannelServerPlain(), new SecureChannelServerPlain()), Throws.ArgumentException);
        }

        #endregion

        #region Legacy Tests

        [Test]
        public async Task ProtocolThreeClientIsRefusedByDefaultTest()
        {
            var gate = Gate(new SecureChannelServerPq());
            var connection = new ConnectionInfo(new StubTransport(false));
            using var rsa = RSA.Create(2048);

            var (reply, close) = await gate.HandleAsync(connection, Message(LegacyHello(rsa)));

            Assert.That(close, Is.True);
            var response = SERIALIZER.Deserialize<WitResponseInitialization>(rsa.Decrypt(reply!.Data!, RSAEncryptionPadding.OaepSHA256))!;
            Assert.That(response.ErrorMessage, Does.Contain("update the client"));
        }

        [Test]
        public async Task ProtocolThreeClientIsAcceptedWhenAllowedTest()
        {
            var gate = new ServerSecurityGate(new ISecureChannelServer[] { new SecureChannelServerPq() }, true, SERIALIZER, null);
            var connection = new ConnectionInfo(new StubTransport(false));
            using var rsa = RSA.Create(2048);

            var (reply, close) = await gate.HandleAsync(connection, Message(LegacyHello(rsa)));

            Assert.That(close, Is.False);
            Assert.That(connection.Security!.IsLegacy, Is.True);
            Assert.That(connection.State, Is.EqualTo(ConnectionState.Initialized));

            var response = SERIALIZER.Deserialize<WitResponseInitialization>(rsa.Decrypt(reply!.Data!, RSAEncryptionPadding.OaepSHA256))!;
            Assert.That(response.SymmetricKey, Has.Length.EqualTo(32));
        }

        [Test]
        public async Task ProtocolThreeInTheMiddleOfAHandshakeClosesTest()
        {
            var gate = new ServerSecurityGate(new ISecureChannelServer[] { new SecureChannelServerPq() }, true, SERIALIZER, null);
            var connection = new ConnectionInfo(new StubTransport(false));
            var client = new ClientHandshakePq(new PqClientOptions());
            await gate.HandleAsync(connection, Hello("pq-hybrid", client.Start().Send!));
            using var rsa = RSA.Create(2048);

            var (_, close) = await gate.HandleAsync(connection, Message(LegacyHello(rsa)));

            Assert.That(close, Is.True);
        }

        #endregion

        #region Tools

        private static readonly MessageSerializerMemoryPack SERIALIZER = new();

        private static ServerSecurityGate Gate(params ISecureChannelServer[] providers)
        {
            return new ServerSecurityGate(providers, false, SERIALIZER, null);
        }

        private static WitMessage Hello(string provider, byte[] body)
        {
            return Message(new HandshakeFrame(HandshakeFrameKind.Hello, provider, body).Encode());
        }

        private static WitMessage Message(byte[] data)
        {
            return new WitMessage { Id = Guid.NewGuid(), Type = WitMessageType.Initialization, Data = data };
        }

        private static byte[] LegacyHello(RSA rsa)
        {
            return SERIALIZER.Serialize(new WitRequestInitialization
            {
                PublicKey = rsa.ExportParameters(false).ToBytes(),
                ProtocolVersion = WitProtocol.LEGACY_VERSION
            });
        }

        private sealed class StubTransport : ITransportServer
        {
            public StubTransport(bool canReinitialize)
            {
                CanReinitialize = canReinitialize;
            }

            public event TransportDataEventHandler Callback = delegate { };

            public event TransportEventHandler Disconnected = delegate { };

            public Guid Id { get; } = Guid.NewGuid();

            public bool CanReinitialize { get; }

            public Task<bool> InitializeConnectionAsync(CancellationToken token)
            {
                return Task.FromResult(true);
            }

            public Task SendBytesAsync(byte[] data)
            {
                return Task.CompletedTask;
            }

            public void Dispose()
            {
            }
        }

        #endregion
    }
}
