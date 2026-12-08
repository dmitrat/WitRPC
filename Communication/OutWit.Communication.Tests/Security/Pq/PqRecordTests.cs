using OutWit.Communication.Exceptions;
using OutWit.Communication.Messages;
using OutWit.Communication.Security.Aead;
using OutWit.Communication.Security.Pq;

namespace OutWit.Communication.Tests.Security.Pq
{
    /// <summary>
    /// pq-hybrid records (PROTOCOL-4.md, section 3.6): what a man in the middle can no longer
    /// do once the session exists, null data, and the usage limits.
    /// </summary>
    [TestFixture]
    public sealed class PqRecordTests
    {
        #region Integrity Tests

        [Test]
        public async Task NullDataRoundTripsAndIsStillProtectedTest()
        {
            var (client, server) = await PqHandshakeTests.HandshakeAsync(new PqClientOptions(), new PqServerOptions());
            var id = Guid.NewGuid();

            var record = await client.SealAsync(WitMessageType.Authorization, id, null, CancellationToken.None);

            Assert.That(record, Is.Not.Null);
            Assert.That(record!.Length, Is.GreaterThan(24));
            Assert.That(await server.OpenAsync(WitMessageType.Authorization, id, record, CancellationToken.None), Is.Null);
        }

        [Test]
        public async Task MissingRecordIsRejectedTest()
        {
            var (_, server) = await PqHandshakeTests.HandshakeAsync(new PqClientOptions(), new PqServerOptions());

            Assert.That(async () => await server.OpenAsync(WitMessageType.Request, Guid.NewGuid(), null, CancellationToken.None),
                Throws.TypeOf<WitExceptionEncryption>());
        }

        [Test]
        public async Task EveryFlippedByteIsRejectedTest()
        {
            var options = new PqClientOptions().WithSuite(PqSuite.X25519MLKEM768);
            var id = Guid.NewGuid();
            int length = (await (await PqHandshakeTests.HandshakeAsync(options, new PqServerOptions())).Client
                .SealAsync(WitMessageType.Request, id, new byte[40], CancellationToken.None))!.Length;

            for (int position = 0; position < length; position++)
            {
                var (client, server) = await PqHandshakeTests.HandshakeAsync(options, new PqServerOptions());
                var record = (await client.SealAsync(WitMessageType.Request, id, new byte[40], CancellationToken.None))!;
                record[position] ^= 0x01;

                Assert.That(async () => await server.OpenAsync(WitMessageType.Request, id, record, CancellationToken.None),
                    Throws.TypeOf<WitExceptionEncryption>(), $"byte {position}");
            }
        }

        [Test]
        public async Task ChangedTypeOrIdIsRejectedTest()
        {
            var id = Guid.NewGuid();

            var (client, server) = await PqHandshakeTests.HandshakeAsync(new PqClientOptions(), new PqServerOptions());
            var record = await client.SealAsync(WitMessageType.Request, id, new byte[] { 1 }, CancellationToken.None);

            Assert.That(async () => await server.OpenAsync(WitMessageType.Callback, id, record, CancellationToken.None),
                Throws.TypeOf<WitExceptionEncryption>(), "type");

            var (client2, server2) = await PqHandshakeTests.HandshakeAsync(new PqClientOptions(), new PqServerOptions());
            var record2 = await client2.SealAsync(WitMessageType.Request, id, new byte[] { 1 }, CancellationToken.None);

            Assert.That(async () => await server2.OpenAsync(WitMessageType.Request, Guid.NewGuid(), record2, CancellationToken.None),
                Throws.TypeOf<WitExceptionEncryption>(), "id");
        }

        [Test]
        public async Task ReplayAndReorderAreRejectedTest()
        {
            var id = Guid.NewGuid();

            var (client, server) = await PqHandshakeTests.HandshakeAsync(new PqClientOptions(), new PqServerOptions());
            await client.SealAsync(WitMessageType.Request, id, new byte[] { 1 }, CancellationToken.None);
            var second = await client.SealAsync(WitMessageType.Request, id, new byte[] { 2 }, CancellationToken.None);

            Assert.That(async () => await server.OpenAsync(WitMessageType.Request, id, second, CancellationToken.None),
                Throws.TypeOf<WitExceptionEncryption>(), "reordered");

            var (client2, server2) = await PqHandshakeTests.HandshakeAsync(new PqClientOptions(), new PqServerOptions());
            var once = await client2.SealAsync(WitMessageType.Request, id, new byte[] { 1 }, CancellationToken.None);
            await server2.OpenAsync(WitMessageType.Request, id, once, CancellationToken.None);

            Assert.That(async () => await server2.OpenAsync(WitMessageType.Request, id, once, CancellationToken.None),
                Throws.TypeOf<WitExceptionEncryption>(), "replayed");
        }

        [Test]
        public async Task RecordFromTheOtherDirectionIsRejectedTest()
        {
            var (client, _) = await PqHandshakeTests.HandshakeAsync(new PqClientOptions(), new PqServerOptions());
            var id = Guid.NewGuid();

            var own = await client.SealAsync(WitMessageType.Request, id, new byte[] { 1 }, CancellationToken.None);

            // Reflected back at the client that sealed it.
            Assert.That(async () => await client.OpenAsync(WitMessageType.Request, id, own, CancellationToken.None),
                Throws.TypeOf<WitExceptionEncryption>());
        }

        [Test]
        public async Task FailureIsTerminalTest()
        {
            var (client, server) = await PqHandshakeTests.HandshakeAsync(new PqClientOptions(), new PqServerOptions());
            var id = Guid.NewGuid();
            var good = (await client.SealAsync(WitMessageType.Request, id, new byte[] { 1 }, CancellationToken.None))!;
            var bad = (byte[])good.Clone();
            bad[^1] ^= 0x01;

            Assert.That(async () => await server.OpenAsync(WitMessageType.Request, id, bad, CancellationToken.None),
                Throws.TypeOf<WitExceptionEncryption>());

            // The genuine record cannot rescue a session that already failed.
            Assert.That(async () => await server.OpenAsync(WitMessageType.Request, id, good, CancellationToken.None),
                Throws.TypeOf<WitExceptionEncryption>());
        }

        #endregion

        #region Limit Tests

        [Test]
        public async Task RecordLimitIsEnforcedTest()
        {
            var protector = new PqRecordProtector(AeadBackendManaged.INSTANCE.CreateKey(new byte[32]), new byte[12],
                PqRecordProtector.DIRECTION_CLIENT_TO_SERVER, maxRecords: 3, maxBytes: long.MaxValue);

            for (int i = 0; i < 3; i++)
                await protector.SealAsync(WitMessageType.Request, Guid.Empty, new byte[] { 1 });

            Assert.That(async () => await protector.SealAsync(WitMessageType.Request, Guid.Empty, new byte[] { 1 }),
                Throws.TypeOf<WitExceptionEncryption>().With.Message.Contains("usage limit"));
        }

        [Test]
        public async Task ByteLimitIsEnforcedTest()
        {
            var protector = new PqRecordProtector(AeadBackendManaged.INSTANCE.CreateKey(new byte[32]), new byte[12],
                PqRecordProtector.DIRECTION_CLIENT_TO_SERVER, maxRecords: ulong.MaxValue, maxBytes: 100);

            await protector.SealAsync(WitMessageType.Request, Guid.Empty, new byte[60]);

            Assert.That(async () => await protector.SealAsync(WitMessageType.Request, Guid.Empty, new byte[60]),
                Throws.TypeOf<WitExceptionEncryption>().With.Message.Contains("usage limit"));
        }

        [Test]
        public void GuidBytesFollowRfc9562OrderTest()
        {
            var id = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");

            Assert.That(PqRecordProtector.GuidBytes(id), Is.EqualTo(new byte[]
            {
                0x00, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0xaa, 0xbb, 0xcc, 0xdd, 0xee, 0xff
            }));
        }

        [Test]
        public void AeadBackendsProduceTheSameBytesTest()
        {
            var key = new byte[32];
            Random.Shared.NextBytes(key);
            var nonce = new byte[12];
            var aad = new byte[] { 1, 2, 3 };
            var data = new byte[77];
            Random.Shared.NextBytes(data);

            using var platform = AeadBackendDotNet.INSTANCE.CreateKey(key);
            using var managed = AeadBackendManaged.INSTANCE.CreateKey(key);

            var a = platform.SealAsync(nonce, aad, data).AsTask().Result;
            var b = managed.SealAsync(nonce, aad, data).AsTask().Result;

            Assert.That(a, Is.EqualTo(b));
            Assert.That(managed.OpenAsync(nonce, aad, a).AsTask().Result, Is.EqualTo(data));
        }

        #endregion
    }
}
