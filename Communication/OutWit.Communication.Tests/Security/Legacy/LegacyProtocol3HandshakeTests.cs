using System.Security.Cryptography;
using OutWit.Communication.Messages;
using OutWit.Communication.Model;
using OutWit.Communication.Requests;
using OutWit.Communication.Responses;
using OutWit.Communication.Serializers;
using OutWit.Communication.Server.Security.Legacy;

namespace OutWit.Communication.Tests.Security.Legacy
{
    /// <summary>
    /// The server side of protocol 3 as the legacy-3 provider speaks it, against a client that
    /// does exactly what a 3.x client does on the wire.
    /// </summary>
    [TestFixture]
    public sealed class LegacyProtocol3HandshakeTests
    {
        #region Accept Tests

        [Test]
        public async Task EncryptingClientIsAcceptedAndBothDirectionsWorkTest()
        {
            var serializer = new MessageSerializerMemoryPack();
            using var rsa = RSA.Create(2048);

            var request = Hello(serializer, rsa.ExportParameters(false).ToBytes());
            var result = LegacyProtocol3Handshake.Accept(request, serializer, acceptsEncrypted: true, acceptsPlain: false);

            Assert.That(result.Session, Is.Not.Null);
            Assert.That(result.Session!.Info.IsLegacy, Is.True);
            Assert.That(result.Session.Info.IsEncrypted, Is.True);
            Assert.That(result.Session.Info.ProtocolVersion, Is.EqualTo(WitProtocol.LEGACY_VERSION));

            var response = serializer.Deserialize<WitResponseInitialization>(
                rsa.Decrypt(result.Reply, RSAEncryptionPadding.OaepSHA256))!;

            Assert.That(response.ErrorMessage, Is.Null);

            var (clientToServer, serverToClient) = LegacyAeadCipher.DeriveKeys(response.SymmetricKey!, response.Vector!);
            using var clientSend = new LegacyAeadCipher(clientToServer, LegacyAeadCipher.DIRECTION_CLIENT_TO_SERVER);
            using var clientReceive = new LegacyAeadCipher(serverToClient, LegacyAeadCipher.DIRECTION_SERVER_TO_CLIENT);

            var request1 = RandomNumberGenerator.GetBytes(300);
            var opened = await result.Session.OpenAsync(WitMessageType.Request, Guid.NewGuid(), clientSend.Seal(request1), CancellationToken.None);
            Assert.That(opened, Is.EqualTo(request1));

            var reply1 = RandomNumberGenerator.GetBytes(200);
            var sealedReply = await result.Session.SealAsync(WitMessageType.Request, Guid.NewGuid(), reply1, CancellationToken.None);
            Assert.That(clientReceive.Open(sealedReply!), Is.EqualTo(reply1));

            result.Session.Dispose();
        }

        [Test]
        public void PlainClientIsAcceptedOnlyByAPlainServerTest()
        {
            var serializer = new MessageSerializerMemoryPack();
            var request = Hello(serializer, new byte[] { 0 });

            var accepted = LegacyProtocol3Handshake.Accept(request, serializer, acceptsEncrypted: false, acceptsPlain: true);
            Assert.That(accepted.Session, Is.Not.Null);
            Assert.That(accepted.Session!.Info.IsEncrypted, Is.False);

            var refused = LegacyProtocol3Handshake.Accept(request, serializer, acceptsEncrypted: true, acceptsPlain: false);
            Assert.That(refused.Session, Is.Null);
            Assert.That(serializer.Deserialize<WitResponseInitialization>(refused.Reply)!.ErrorMessage, Does.Contain("requires encryption"));
        }

        #endregion

        #region Refusal Tests

        [Test]
        public void MalformedKeyIsRefusedNotServedInTheClearTest()
        {
            var serializer = new MessageSerializerMemoryPack();
            var request = Hello(serializer, RandomNumberGenerator.GetBytes(48));

            var result = LegacyProtocol3Handshake.Accept(request, serializer, acceptsEncrypted: true, acceptsPlain: false);

            Assert.That(result.Session, Is.Null);

            var response = serializer.Deserialize<WitResponseInitialization>(result.Reply)!;
            Assert.That(response.SymmetricKey, Is.Null);
            Assert.That(response.Vector, Is.Null);
            Assert.That(response.ErrorMessage, Is.Not.Null);
        }

        [Test]
        public void RefusalWhenLegacyIsOffIsReadableByAThreeXClientTest()
        {
            var serializer = new MessageSerializerMemoryPack();
            using var rsa = RSA.Create(2048);
            var request = Hello(serializer, rsa.ExportParameters(false).ToBytes());

            var result = LegacyProtocol3Handshake.RefuseUpgrade(request, serializer);

            Assert.That(result.Session, Is.Null);

            var response = serializer.Deserialize<WitResponseInitialization>(
                rsa.Decrypt(result.Reply, RSAEncryptionPadding.OaepSHA256))!;
            Assert.That(response.ErrorMessage, Does.Contain($"protocol {WitProtocol.VERSION}"));
        }

        [Test]
        public void WrongVersionIsRefusedTest()
        {
            var serializer = new MessageSerializerMemoryPack();
            var request = serializer.Serialize(new WitRequestInitialization { PublicKey = new byte[] { 0 }, ProtocolVersion = 2 });

            var result = LegacyProtocol3Handshake.Accept(request, serializer, acceptsEncrypted: true, acceptsPlain: true);

            Assert.That(result.Session, Is.Null);
        }

        #endregion

        #region Tools

        private static byte[] Hello(MessageSerializerMemoryPack serializer, byte[] publicKey)
        {
            return serializer.Serialize(new WitRequestInitialization
            {
                PublicKey = publicKey,
                ProtocolVersion = WitProtocol.LEGACY_VERSION
            });
        }

        #endregion
    }
}
