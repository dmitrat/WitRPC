using System.Security.Cryptography;
using OutWit.Communication.Exceptions;
using OutWit.Communication.Server.Security.Legacy;

namespace OutWit.Communication.Tests.Security.Legacy
{
    /// <summary>
    /// The protocol-3 message channel, kept for the server's legacy-3 provider: AES-256-GCM per direction with a strict
    /// counter. Tampering, replay and reordering must be rejected loudly --
    /// the exact guarantees the audit found missing in the CBC-without-MAC path.
    /// </summary>
    [TestFixture]
    public sealed class LegacyAeadCipherTests
    {
        #region Cipher Tests

        [Test]
        public void RoundTripTest()
        {
            var (send, receive) = CreatePair();
            using (send)
            using (receive)
            {
                var data = RandomNumberGenerator.GetBytes(1024);

                var frame = send.Seal(data);
                var restored = receive.Open(frame);

                Assert.That(restored, Is.EqualTo(data));
            }
        }

        [Test]
        public void SequenceOfMessagesRoundTripsTest()
        {
            var (send, receive) = CreatePair();
            using (send)
            using (receive)
            {
                for (int i = 0; i < 20; i++)
                {
                    var data = RandomNumberGenerator.GetBytes(64 + i);
                    Assert.That(receive.Open(send.Seal(data)), Is.EqualTo(data));
                }
            }
        }

        [Test]
        public void TamperedFrameIsRejectedTest()
        {
            var (send, receive) = CreatePair();
            using (send)
            using (receive)
            {
                var frame = send.Seal(RandomNumberGenerator.GetBytes(256));
                frame[^1] ^= 0x01;

                Assert.That(() => receive.Open(frame), Throws.TypeOf<WitExceptionEncryption>());
            }
        }

        [Test]
        public void ReplayedFrameIsRejectedTest()
        {
            var (send, receive) = CreatePair();
            using (send)
            using (receive)
            {
                var frame = send.Seal(RandomNumberGenerator.GetBytes(128));

                Assert.That(receive.Open(frame), Is.Not.Null);
                Assert.That(() => receive.Open(frame), Throws.TypeOf<WitExceptionEncryption>());
            }
        }

        [Test]
        public void ReorderedFramesAreRejectedTest()
        {
            var (send, receive) = CreatePair();
            using (send)
            using (receive)
            {
                var first = send.Seal(RandomNumberGenerator.GetBytes(128));
                var second = send.Seal(RandomNumberGenerator.GetBytes(128));

                Assert.That(() => receive.Open(second), Throws.TypeOf<WitExceptionEncryption>());

                // The stream is not poisoned by the attempt: the expected frame
                // still opens.
                Assert.That(receive.Open(first), Is.Not.Null);
            }
        }

        [Test]
        public void CrossDirectionFrameIsRejectedTest()
        {
            var master = RandomNumberGenerator.GetBytes(LegacyAeadCipher.KEY_SIZE);
            var salt = RandomNumberGenerator.GetBytes(LegacyAeadCipher.SALT_SIZE);
            var (clientToServer, _) = LegacyAeadCipher.DeriveKeys(master, salt);

            // The same key bytes, but the wrong direction in the associated
            // data: a frame must never authenticate across directions.
            using var send = new LegacyAeadCipher(clientToServer, LegacyAeadCipher.DIRECTION_CLIENT_TO_SERVER);
            using var wrongDirection = new LegacyAeadCipher(clientToServer, LegacyAeadCipher.DIRECTION_SERVER_TO_CLIENT);

            var frame = send.Seal(RandomNumberGenerator.GetBytes(64));

            Assert.That(() => wrongDirection.Open(frame), Throws.TypeOf<WitExceptionEncryption>());
        }

        [Test]
        public void DerivedKeysDifferPerDirectionTest()
        {
            var master = RandomNumberGenerator.GetBytes(LegacyAeadCipher.KEY_SIZE);
            var salt = RandomNumberGenerator.GetBytes(LegacyAeadCipher.SALT_SIZE);

            var (clientToServer, serverToClient) = LegacyAeadCipher.DeriveKeys(master, salt);

            Assert.That(clientToServer, Is.Not.EqualTo(serverToClient));
            Assert.That(clientToServer, Has.Length.EqualTo(LegacyAeadCipher.KEY_SIZE));
        }

        #endregion

        #region Helpers

        private static (LegacyAeadCipher Send, LegacyAeadCipher Receive) CreatePair()
        {
            var master = RandomNumberGenerator.GetBytes(LegacyAeadCipher.KEY_SIZE);
            var salt = RandomNumberGenerator.GetBytes(LegacyAeadCipher.SALT_SIZE);

            var (clientToServer, _) = LegacyAeadCipher.DeriveKeys(master, salt);

            return (
                new LegacyAeadCipher(clientToServer, LegacyAeadCipher.DIRECTION_CLIENT_TO_SERVER),
                new LegacyAeadCipher(clientToServer, LegacyAeadCipher.DIRECTION_CLIENT_TO_SERVER));
        }

        #endregion
    }
}
