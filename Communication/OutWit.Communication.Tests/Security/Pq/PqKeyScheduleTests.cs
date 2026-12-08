using System.Security.Cryptography;
using OutWit.Communication.Security.Pq;

namespace OutWit.Communication.Tests.Security.Pq
{
    /// <summary>
    /// The HKDF-SHA384 the key schedule is built on, checked against .NET's own HKDF, and the
    /// properties of the schedule itself.
    /// </summary>
    [TestFixture]
    public sealed class PqKeyScheduleTests
    {
        #region HKDF Tests

        [Test]
        public void ExtractMatchesDotNetHkdfTest()
        {
            var ikm = RandomNumberGenerator.GetBytes(80);
            var salt = RandomNumberGenerator.GetBytes(48);

            Assert.That(PqKeySchedule.Extract(salt, ikm), Is.EqualTo(HKDF.Extract(HashAlgorithmName.SHA384, ikm, salt)));
        }

        [TestCase(12)]
        [TestCase(32)]
        [TestCase(48)]
        [TestCase(100)]
        public void ExpandMatchesDotNetHkdfTest(int length)
        {
            var prk = RandomNumberGenerator.GetBytes(48);
            var info = RandomNumberGenerator.GetBytes(30);

            Assert.That(PqKeySchedule.Expand(prk, info, length),
                Is.EqualTo(HKDF.Expand(HashAlgorithmName.SHA384, prk, length, info)));
        }

        [Test]
        public void ExpandLabelUsesTheTls13LayoutTest()
        {
            var secret = RandomNumberGenerator.GetBytes(48);
            var context = new byte[] { 9, 8, 7 };

            // u16 length, vec8 "witrpc4 key", vec8 context
            var info = new byte[] { 0, 32, 11 }
                .Concat("witrpc4 key"u8.ToArray())
                .Concat(new byte[] { 3, 9, 8, 7 })
                .ToArray();

            Assert.That(PqKeySchedule.ExpandLabel(secret, "key", context, 32),
                Is.EqualTo(HKDF.Expand(HashAlgorithmName.SHA384, secret, 32, info)));
        }

        #endregion

        #region Schedule Tests

        [Test]
        public void SameInputsGiveSameKeysOnBothSidesTest()
        {
            var ss = RandomNumberGenerator.GetBytes(80);
            var ch = RandomNumberGenerator.GetBytes(1700);
            var sh = RandomNumberGenerator.GetBytes(1700);
            var id = new byte[] { 0 };

            using var a = new PqKeySchedule(ss, ch, sh);
            using var b = new PqKeySchedule(ss, ch, sh);

            var sf = a.ServerFinished(id);
            Assert.That(b.ServerFinished(id), Is.EqualTo(sf));

            var cf = a.ClientFinished(id, sf);
            Assert.That(b.ClientFinished(id, sf), Is.EqualTo(cf));

            var ka = a.DeriveTraffic(id, sf, cf);
            var kb = b.DeriveTraffic(id, sf, cf);

            Assert.That(kb.ClientKey, Is.EqualTo(ka.ClientKey));
            Assert.That(kb.ServerIv, Is.EqualTo(ka.ServerIv));
            Assert.That(kb.SessionId, Is.EqualTo(ka.SessionId));
            Assert.That(ka.ClientKey, Is.Not.EqualTo(ka.ServerKey));
            Assert.That(ka.ClientIv, Is.Not.EqualTo(ka.ServerIv));
        }

        [Test]
        public void AnyTranscriptChangeChangesTheKeysTest()
        {
            var ss = RandomNumberGenerator.GetBytes(80);
            var ch = RandomNumberGenerator.GetBytes(100);
            var sh = RandomNumberGenerator.GetBytes(100);
            var id = new byte[] { 0 };

            using var original = new PqKeySchedule(ss, ch, sh);
            var originalFinished = original.ServerFinished(id);

            var changed = (byte[])ch.Clone();
            changed[50] ^= 1;
            using var tampered = new PqKeySchedule(ss, changed, sh);

            Assert.That(tampered.ServerFinished(id), Is.Not.EqualTo(originalFinished));
            Assert.That(original.ServerFinished(new byte[] { 1 }), Is.Not.EqualTo(originalFinished));
        }

        #endregion
    }
}
