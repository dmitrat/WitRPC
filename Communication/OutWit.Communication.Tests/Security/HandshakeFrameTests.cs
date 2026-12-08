using OutWit.Communication.Exceptions;
using OutWit.Communication.Security;

namespace OutWit.Communication.Tests.Security
{
    /// <summary>
    /// The protocol-4 handshake frame (PROTOCOL-4.md, section 2.1): what a peer that has not
    /// proven anything yet can send, and what is refused before any cryptography runs.
    /// </summary>
    [TestFixture]
    public sealed class HandshakeFrameTests
    {
        #region Round Trip Tests

        [Test]
        public void FrameRoundTripsTest()
        {
            var frame = new HandshakeFrame(HandshakeFrameKind.Hello, "pq-hybrid", new byte[] { 1, 2, 3, 4 });

            var decoded = HandshakeFrame.Decode(frame.Encode());

            Assert.That(decoded.Is(frame), Is.True);
            Assert.That(HandshakeFrame.HasMagic(frame.Encode()), Is.True);
        }

        [Test]
        public void RefusalRoundTripsTest()
        {
            var refusal = new HandshakeRefusal("no", new[] { "plain", "pq-hybrid" });

            var decoded = HandshakeRefusal.Decode(refusal.Encode());

            Assert.That(decoded.Is(refusal), Is.True);
            Assert.That(decoded.ToString(), Does.Contain("plain, pq-hybrid"));
        }

        [Test]
        public void LongRefusalReasonIsTruncatedTest()
        {
            var refusal = new HandshakeRefusal(new string('x', 5000), Array.Empty<string>());

            var decoded = HandshakeRefusal.Decode(refusal.Encode());

            Assert.That(decoded.Reason, Has.Length.EqualTo(1024));
        }

        #endregion

        #region Rejection Tests

        [Test]
        public void ProtocolThreePayloadHasNoMagicTest()
        {
            Assert.That(HandshakeFrame.HasMagic(new byte[] { (byte)'{', 1, 2, 3, 4 }), Is.False);
            Assert.That(HandshakeFrame.HasMagic(null), Is.False);
            Assert.That(HandshakeFrame.HasMagic(new byte[] { 0x57, 0x49 }), Is.False);
        }

        [Test]
        public void UnknownKindIsRejectedTest()
        {
            var bytes = new HandshakeFrame(HandshakeFrameKind.Hello, "plain", Array.Empty<byte>()).Encode();
            bytes[4] = 9;

            Assert.That(() => HandshakeFrame.Decode(bytes), Throws.TypeOf<WitExceptionHandshake>());
        }

        [TestCase("")]
        [TestCase("Upper")]
        [TestCase("with space")]
        [TestCase("slash/id")]
        public void InvalidProviderIdIsRejectedTest(string provider)
        {
            Assert.That(HandshakeFrame.IsValidProvider(provider), Is.False);
            Assert.That(() => new HandshakeFrame(HandshakeFrameKind.Hello, provider, Array.Empty<byte>()).Encode(),
                Throws.TypeOf<WitExceptionHandshake>());
        }

        [Test]
        public void TrailingBytesAreRejectedTest()
        {
            var bytes = new HandshakeFrame(HandshakeFrameKind.Hello, "plain", new byte[] { 7 }).Encode();
            Array.Resize(ref bytes, bytes.Length + 1);

            Assert.That(() => HandshakeFrame.Decode(bytes), Throws.TypeOf<WitExceptionHandshake>());
        }

        [Test]
        public void TruncatedFrameIsRejectedTest()
        {
            var bytes = new HandshakeFrame(HandshakeFrameKind.Hello, "plain", new byte[] { 7, 8, 9 }).Encode();

            for (int length = 4; length < bytes.Length; length++)
            {
                var truncated = bytes.Take(length).ToArray();
                Assert.That(() => HandshakeFrame.Decode(truncated), Throws.TypeOf<WitExceptionHandshake>(), $"length {length}");
            }
        }

        [Test]
        public void OversizedBodyIsRejectedBeforeAllocationTest()
        {
            // A declared body length of 4 GB must be refused from the length field alone.
            var bytes = new HandshakeWriter()
                .WriteBytes(new byte[] { 0x57, 0x49, 0x54, 0x34 })
                .WriteU8((byte)HandshakeFrameKind.Hello)
                .WriteAscii8("plain")
                .WriteU32(uint.MaxValue)
                .ToArray();

            Assert.That(() => HandshakeFrame.Decode(bytes), Throws.TypeOf<WitExceptionHandshake>());
        }

        #endregion
    }
}
