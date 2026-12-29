using System.Text.Json;
using System.Text.Json.Nodes;
using Org.BouncyCastle.Security;
using OutWit.Communication.Messages;
using OutWit.Communication.Security;
using OutWit.Communication.Security.Aead;
using OutWit.Communication.Security.Pq;

namespace OutWit.Communication.Tests.Security.Pq
{
    /// <summary>
    /// The known-answer vectors of PROTOCOL-4.md, section 8, in <c>PROTOCOL-4-vectors.json</c> at
    /// the repository root. Each vector runs a handshake from fixed seeds and records every value
    /// another implementation must reproduce from the shared secret and the frames: the Finished
    /// values, the traffic keys and IVs, the session id and three records in each direction: the
    /// first, the second and one whose number takes two bytes. The first alone says nothing of the
    /// nonce, because its number is 0 and the IV stays as it is.
    /// Set WITRPC_REGENERATE_VECTORS=1 to rewrite the file after a deliberate change.
    /// </summary>
    [TestFixture]
    public sealed class PqVectorTests
    {
        #region Constants

        private const string FILE_NAME = "PROTOCOL-4-vectors.json";

        /// <summary>
        /// 0x0102, counted from 0: its two bytes differ, so their order shows too.
        /// </summary>
        private const int LATE_RECORD = 258;

        private static readonly Guid MESSAGE_ID = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");

        private static readonly byte[] MESSAGE = "WitRPC 4"u8.ToArray();

        #endregion

        #region Tests

        [Test]
        public async Task VectorsReproduceTest()
        {
            var generated = new JsonObject
            {
                ["description"] = "WitRPC protocol 4, pq-hybrid known-answer vectors (PROTOCOL-4.md, section 8). " +
                                  "Byte strings are lowercase hex. Each vector comes from a handshake with fixed seeds; " +
                                  "reproduce the key schedule and the records from shared_secret and the frames.",
                ["vectors"] = new JsonArray(
                    await VectorAsync(PqSuite.SecP384r1MLKEM1024, 1),
                    await VectorAsync(PqSuite.X25519MLKEM768, 2))
            };

            string path = Path.Combine(FindRepositoryRoot(), FILE_NAME);
            string text = generated.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";

            if (Environment.GetEnvironmentVariable("WITRPC_REGENERATE_VECTORS") == "1" || !File.Exists(path))
            {
                File.WriteAllText(path, text);
                Assert.Inconclusive($"Vectors written to {path}; commit them and run again.");
            }

            Assert.That(text.Replace("\r\n", "\n"), Is.EqualTo(File.ReadAllText(path).Replace("\r\n", "\n")),
                "The handshake no longer reproduces PROTOCOL-4-vectors.json");
        }

        #endregion

        #region Tools

        private static async Task<JsonObject> VectorAsync(PqSuite suite, byte seed)
        {
            using var client = new ClientHandshakePq(new PqClientOptions().WithSuite(suite), Seeded(seed));
            using var server = new ServerHandshakePq(new PqServerOptions(), Seeded((byte)(seed + 100)));

            var helloBody = client.Start().Send!;
            var helloFrame = new HandshakeFrame(HandshakeFrameKind.Hello, SecureChannelIds.PQ_HYBRID, helloBody).Encode();

            var serverHelloBody = (await server.ProcessAsync(helloBody, CancellationToken.None)).Send!;
            var finish = await client.ProcessAsync(serverHelloBody, CancellationToken.None);
            var done = await server.ProcessAsync(finish.Send!, CancellationToken.None);

            var serverHello = PqServerHello.Decode(serverHelloBody);
            var clientHello = PqClientHello.Decode(helloBody);

            // Replay the client's seeded stream: client_random first, then the key share.
            var stream = Seeded(seed);
            stream.NextBytes(new byte[PqClientHello.RANDOM_LENGTH]);
            var share = new PqClientKeyShare(suite, stream);
            Assert.That(share.Share, Is.EqualTo(clientHello.Offers[0].Share), "the seeded stream replays the client share");

            // The shared secret, recomputed from the seeded client share and the server's answer.
            byte[] sharedSecret = share.Complete(serverHello.Share);

            using var schedule = new PqKeySchedule(sharedSecret, helloFrame, serverHello.Core);
            var keys = schedule.DeriveTraffic(serverHello.Identity, serverHello.Finished, finish.Send!);

            var clientRecords = await SealAsync(finish.Session!, done.Session!);
            var serverRecords = await SealAsync(done.Session!, finish.Session!);

            return new JsonObject
            {
                ["suite"] = suite.ToString(),
                ["suite_id"] = $"0x{(ushort)suite:X4}",
                ["client_hello_frame"] = Hex(helloFrame),
                ["server_hello_body"] = Hex(serverHelloBody),
                ["shared_secret"] = Hex(sharedSecret),
                ["h1"] = Hex(schedule.H1),
                ["server_finished"] = Hex(serverHello.Finished),
                ["client_finished"] = Hex(finish.Send!),
                ["client_key"] = Hex(keys.ClientKey),
                ["client_iv"] = Hex(keys.ClientIv),
                ["server_key"] = Hex(keys.ServerKey),
                ["server_iv"] = Hex(keys.ServerIv),
                ["session_id"] = Hex(keys.SessionId),
                ["message_type"] = (int)WitMessageType.Request,
                ["message_id"] = MESSAGE_ID.ToString(),
                ["message_data"] = Hex(MESSAGE),
                ["client_first_record"] = Hex(clientRecords[0]),
                ["server_first_record"] = Hex(serverRecords[0]),
                ["client_second_record"] = Hex(clientRecords[1]),
                ["server_second_record"] = Hex(serverRecords[1]),
                ["late_record_number"] = LATE_RECORD,
                ["client_late_record"] = Hex(clientRecords[LATE_RECORD]),
                ["server_late_record"] = Hex(serverRecords[LATE_RECORD])
            };
        }

        /// <summary>
        /// Seals the message once for every record number up to <see cref="LATE_RECORD"/> and opens
        /// each at the other end.
        /// </summary>
        private static async Task<IReadOnlyList<byte[]>> SealAsync(ISecureSession sender, ISecureSession receiver)
        {
            var records = new List<byte[]>();

            for (int i = 0; i <= LATE_RECORD; i++)
            {
                var record = await sender.SealAsync(WitMessageType.Request, MESSAGE_ID, MESSAGE, CancellationToken.None);
                Assert.That(await receiver.OpenAsync(WitMessageType.Request, MESSAGE_ID, record, CancellationToken.None), Is.EqualTo(MESSAGE));
                records.Add(record!);
            }

            return records;
        }

        private static SecureRandom Seeded(byte seed)
        {
            var random = SecureRandom.GetInstance("SHA256PRNG", false);
            random.SetSeed(Enumerable.Repeat(seed, 32).ToArray());
            return random;
        }

        private static string Hex(byte[] value)
        {
            return Convert.ToHexString(value).ToLowerInvariant();
        }

        private static string FindRepositoryRoot()
        {
            var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName, "PROTOCOL-4.md")))
                directory = directory.Parent;

            return directory?.FullName ?? throw new InvalidOperationException("PROTOCOL-4.md not found above the test directory");
        }

        #endregion
    }
}
