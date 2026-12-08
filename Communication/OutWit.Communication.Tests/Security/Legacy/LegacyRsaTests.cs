using System;
using System.Security.Cryptography;
using OutWit.Communication.Server.Security.Legacy;

namespace OutWit.Communication.Tests.Security.Legacy
{
    [TestFixture]
    public class LegacyRsaTests
    {
        [Test]
        public void RsaParametersSerializationTest()
        {
            using var rsa = RSA.Create();

            rsa.KeySize = 2048;

            var key = rsa.ExportParameters(true);

            var bytes = key.ToBytes();
            Assert.That(bytes, Is.Not.Empty);

            RSAParameters key1 = bytes.ToRsaParameters()!.Value;
            Assert.That(key.D, Is.EqualTo(key1.D));
            Assert.That(key.DP, Is.EqualTo(key1.DP));
            Assert.That(key.DQ, Is.EqualTo(key1.DQ));
            Assert.That(key.Exponent, Is.EqualTo(key1.Exponent));
            Assert.That(key.InverseQ, Is.EqualTo(key1.InverseQ));
            Assert.That(key.Modulus, Is.EqualTo(key1.Modulus));
            Assert.That(key.P, Is.EqualTo(key1.P));
            Assert.That(key.Q, Is.EqualTo(key1.Q));

            key = rsa.ExportParameters(false);

            bytes = key.ToBytes();
            Assert.That(bytes, Is.Not.Empty);
        }

        [Test]
        public void EncryptWithoutAKeyFailsClosedTest()
        {
            // Protocol 3 returned the input unchanged for a key that did not parse, which put the
            // session key on the wire in the clear. The legacy provider refuses instead.
            var data = new byte[] { 1, 2, 3 };

            Assert.That(() => data.EncryptRsa(null), Throws.InstanceOf<CryptographicException>());
            Assert.That(new byte[] { 0 }.ToRsaParameters(), Is.Null);
        }
    }
}
