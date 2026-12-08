using System.Security.Cryptography;
using Org.BouncyCastle.Security;
using OutWit.Communication.Exceptions;
using OutWit.Communication.Security.Pq;

namespace OutWit.Communication.Tests.Security.Pq
{
    /// <summary>
    /// The hybrid suites (RFC 10024 layouts) and the validation of what a peer sends.
    /// </summary>
    [TestFixture]
    public sealed class PqKeyExchangeTests
    {
        #region Agreement Tests

        [TestCase(PqSuite.SecP384r1MLKEM1024, 1665, 1665, 80)]
        [TestCase(PqSuite.X25519MLKEM768, 1216, 1120, 64)]
        public void BothSidesAgreeTest(PqSuite suite, int clientShare, int serverShare, int secret)
        {
            var random = new SecureRandom();
            var client = new PqClientKeyShare(suite, random);

            byte[] serverSecret = PqKeyExchange.Respond(suite, client.Share, random, out byte[] response);
            byte[] clientSecret = client.Complete(response);

            Assert.That(client.Share, Has.Length.EqualTo(clientShare));
            Assert.That(response, Has.Length.EqualTo(serverShare));
            Assert.That(clientSecret, Has.Length.EqualTo(secret));
            Assert.That(clientSecret, Is.EqualTo(serverSecret));
        }

        [Test]
        public void KeyShareIsSingleUseTest()
        {
            var random = new SecureRandom();
            var client = new PqClientKeyShare(PqSuite.X25519MLKEM768, random);
            PqKeyExchange.Respond(PqSuite.X25519MLKEM768, client.Share, random, out byte[] response);

            client.Complete(response);

            Assert.That(() => client.Complete(response), Throws.InvalidOperationException);
        }

        #endregion

        #region Validation Tests

        [Test]
        public void InvalidP384PointIsRejectedTest()
        {
            var random = new SecureRandom();
            var share = new PqClientKeyShare(PqSuite.SecP384r1MLKEM1024, random).Share;
            share[50] ^= 0xFF;

            Assert.That(() => PqKeyExchange.Respond(PqSuite.SecP384r1MLKEM1024, share, random, out _),
                Throws.TypeOf<WitExceptionHandshake>());
        }

        [Test]
        public void CompressedP384PointIsRejectedTest()
        {
            var random = new SecureRandom();
            var share = new PqClientKeyShare(PqSuite.SecP384r1MLKEM1024, random).Share;
            share[0] = 0x02;

            Assert.That(() => PqKeyExchange.Respond(PqSuite.SecP384r1MLKEM1024, share, random, out _),
                Throws.TypeOf<WitExceptionHandshake>());
        }

        [Test]
        public void LowOrderX25519PointIsRejectedTest()
        {
            var random = new SecureRandom();
            var share = new PqClientKeyShare(PqSuite.X25519MLKEM768, random).Share;

            // The all-zero u-coordinate is a low-order point: the agreement would be all zero.
            Array.Clear(share, share.Length - 32, 32);

            Assert.That(() => PqKeyExchange.Respond(PqSuite.X25519MLKEM768, share, random, out _),
                Throws.TypeOf<WitExceptionHandshake>());
        }

        [Test]
        public void EncapsulationKeyFailingTheModulusCheckIsRejectedTest()
        {
            var random = new SecureRandom();
            var share = new PqClientKeyShare(PqSuite.X25519MLKEM768, random).Share;

            // The first 12-bit coefficient becomes 0xFFF, above q = 3329.
            share[0] = 0xFF;
            share[1] |= 0x0F;

            Assert.That(() => PqKeyExchange.Respond(PqSuite.X25519MLKEM768, share, random, out _),
                Throws.TypeOf<WitExceptionHandshake>());
        }

        [TestCase(PqSuite.SecP384r1MLKEM1024)]
        [TestCase(PqSuite.X25519MLKEM768)]
        public void WrongShareLengthIsRejectedTest(PqSuite suite)
        {
            var share = RandomNumberGenerator.GetBytes(PqSuites.ClientShareLength(suite) - 1);

            Assert.That(() => PqKeyExchange.Respond(suite, share, new SecureRandom(), out _),
                Throws.TypeOf<WitExceptionHandshake>());
        }

        #endregion
    }
}
