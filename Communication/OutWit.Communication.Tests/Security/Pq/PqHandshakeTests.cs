using OutWit.Communication.Messages;
using OutWit.Communication.Security;
using OutWit.Communication.Security.Aead;
using OutWit.Communication.Security.Pq;

namespace OutWit.Communication.Tests.Security.Pq
{
    /// <summary>
    /// The pq-hybrid handshake between the two providers, in memory: suites, server preference,
    /// identity pins, and a man in the middle who changes any byte, strips an offer or replays.
    /// </summary>
    [TestFixture]
    public sealed class PqHandshakeTests
    {
        #region Agreement Tests

        [TestCase(PqSuite.SecP384r1MLKEM1024)]
        [TestCase(PqSuite.X25519MLKEM768)]
        public async Task HandshakeEstablishesMatchingSessionsTest(PqSuite suite)
        {
            var (client, server) = await HandshakeAsync(new PqClientOptions().WithSuite(suite), new PqServerOptions());

            Assert.That(client.Info.Suite, Is.EqualTo(suite.ToString()));
            Assert.That(server.Info.Suite, Is.EqualTo(suite.ToString()));
            Assert.That(client.Info.SessionId, Is.EqualTo(server.Info.SessionId).And.Not.Empty);
            Assert.That(client.Info.IsEncrypted, Is.True);
            Assert.That(client.Info.IsPeerAuthenticated, Is.False);

            await AssertRoundTripsAsync(client, server);
        }

        [Test]
        public async Task DefaultSuiteIsP384MlKem1024Test()
        {
            var (client, _) = await HandshakeAsync(new PqClientOptions(), new PqServerOptions());

            Assert.That(client.Info.Suite, Is.EqualTo(nameof(PqSuite.SecP384r1MLKEM1024)));
        }

        [Test]
        public async Task ServerPreferenceDecidesTest()
        {
            var clientOptions = new PqClientOptions().WithSuite(PqSuite.X25519MLKEM768, PqSuite.SecP384r1MLKEM1024);
            var serverOptions = new PqServerOptions().WithSuites(PqSuite.SecP384r1MLKEM1024, PqSuite.X25519MLKEM768);

            var (client, _) = await HandshakeAsync(clientOptions, serverOptions);

            Assert.That(client.Info.Suite, Is.EqualTo(nameof(PqSuite.SecP384r1MLKEM1024)));
        }

        [Test]
        public async Task NoCommonSuiteFailsTest()
        {
            using var client = new ClientHandshakePq(new PqClientOptions().WithSuite(PqSuite.X25519MLKEM768));
            using var server = new ServerHandshakePq(new PqServerOptions().WithSuites(PqSuite.SecP384r1MLKEM1024));

            var step = await server.ProcessAsync(client.Start().Send!, CancellationToken.None);

            Assert.That(step.Failure, Does.Contain("No common suite"));
        }

        [Test]
        public async Task DifferentAeadBackendsInteroperateTest()
        {
            var (client, server) = await HandshakeAsync(
                new PqClientOptions().WithAeadBackend(AeadBackendManaged.INSTANCE),
                new PqServerOptions().WithAeadBackend(AeadBackendDotNet.INSTANCE));

            await AssertRoundTripsAsync(client, server);
        }

        #endregion

        #region Identity Tests

        [Test]
        public async Task PinnedIdentityIsVerifiedTest()
        {
            var identity = ServerIdentity.Generate();

            var (client, server) = await HandshakeAsync(
                new PqClientOptions().RequireServerIdentity(identity.Pin),
                new PqServerOptions().WithIdentity(identity));

            Assert.That(client.Info.IsPeerAuthenticated, Is.True);
            Assert.That(client.Info.PeerIdentity, Is.EqualTo(identity.Pin));
            Assert.That(server.Info.IsPeerAuthenticated, Is.False);
        }

        [Test]
        public async Task WrongIdentityFailsTest()
        {
            var expected = ServerIdentity.Generate();
            var impostor = ServerIdentity.Generate();

            var failure = await FailingHandshakeAsync(
                new PqClientOptions().RequireServerIdentity(expected.Pin),
                new PqServerOptions().WithIdentity(impostor));

            Assert.That(failure, Does.Contain("matches no configured pin"));
        }

        [Test]
        public async Task MissingIdentityFailsWhenRequiredTest()
        {
            var failure = await FailingHandshakeAsync(
                new PqClientOptions().RequireServerIdentity(ServerIdentity.Generate().Pin),
                new PqServerOptions());

            Assert.That(failure, Does.Contain("did not prove its identity"));
        }

        [Test]
        public async Task IdentityIsIgnoredWithoutPinsTest()
        {
            var (client, _) = await HandshakeAsync(new PqClientOptions(),
                new PqServerOptions().WithIdentity(ServerIdentity.Generate()));

            Assert.That(client.Info.IsPeerAuthenticated, Is.False);
        }

        [Test]
        public void IdentityExportsAndImportsTest()
        {
            var identity = ServerIdentity.Generate();

            var restored = ServerIdentity.Import(Convert.ToBase64String(identity.ExportPrivateKey()));

            Assert.That(restored.Pin, Is.EqualTo(identity.Pin));
            Assert.That(ServerIdentity.IsValidPin(identity.Pin), Is.True);
            Assert.That(() => new PqClientOptions().RequireServerIdentity("sha256:abc"), Throws.ArgumentException);
        }

        [Test]
        public async Task SignatureFromAnotherHandshakeIsRejectedTest()
        {
            // A recorded ServerHello identity, replayed into a fresh handshake, signs the wrong H1.
            var identity = ServerIdentity.Generate();
            var clientOptions = new PqClientOptions().RequireServerIdentity(identity.Pin);
            var serverOptions = new PqServerOptions().WithIdentity(identity);

            using var client1 = new ClientHandshakePq(clientOptions);
            using var server1 = new ServerHandshakePq(serverOptions);
            var recorded = PqServerHello.Decode((await server1.ProcessAsync(client1.Start().Send!, CancellationToken.None)).Send!);

            using var client2 = new ClientHandshakePq(clientOptions);
            using var server2 = new ServerHandshakePq(new PqServerOptions());
            var fresh = (await server2.ProcessAsync(client2.Start().Send!, CancellationToken.None)).Send!;
            var freshHello = PqServerHello.Decode(fresh);

            var spliced = PqServerHello.Encode(freshHello.Core,
                PqServerHello.EncodeIdentity(recorded.IdentityPublicKey, recorded.IdentitySignature), freshHello.Finished);

            var step = await client2.ProcessAsync(spliced, CancellationToken.None);

            Assert.That(step.Failure, Does.Contain("signature does not verify"));
        }

        #endregion

        #region Man-In-The-Middle Tests

        [Test]
        public async Task ModifiedServerHelloFailsAtTheClientTest()
        {
            var serverHello = await CaptureServerHelloAsync(out var _);
            int tried = 0;

            for (int position = 0; position < serverHello.Length; position += 41)
            {
                var (client, server) = (new ClientHandshakePq(new PqClientOptions()), new ServerHandshakePq(new PqServerOptions()));
                var reply = (await server.ProcessAsync(client.Start().Send!, CancellationToken.None)).Send!;
                reply[position % reply.Length] ^= 0x01;

                var step = await client.ProcessAsync(reply, CancellationToken.None);

                Assert.That(step.Session, Is.Null, $"byte {position}");
                Assert.That(step.Failure, Is.Not.Null, $"byte {position}");
                client.Dispose();
                server.Dispose();
                tried++;
            }

            Assert.That(tried, Is.GreaterThan(10));
        }

        [Test]
        public async Task ModifiedClientHelloFailsAtTheClientTest()
        {
            using var client = new ClientHandshakePq(new PqClientOptions());
            using var server = new ServerHandshakePq(new PqServerOptions());

            var hello = client.Start().Send!;
            hello[10] ^= 0x01;   // inside client_random: still a valid hello for the server

            var reply = await server.ProcessAsync(hello, CancellationToken.None);
            Assert.That(reply.Failure, Is.Null);

            var step = await client.ProcessAsync(reply.Send!, CancellationToken.None);

            Assert.That(step.Failure, Does.Contain("Finished does not verify"));
        }

        [Test]
        public async Task StrippingTheStrongerOfferIsDetectedTest()
        {
            using var client = new ClientHandshakePq(new PqClientOptions()
                .WithSuite(PqSuite.SecP384r1MLKEM1024, PqSuite.X25519MLKEM768));
            using var server = new ServerHandshakePq(new PqServerOptions());

            var hello = PqClientHello.Decode(client.Start().Send!);
            var stripped = new PqClientHello(hello.Random, hello.Flags,
                hello.Offers.Where(offer => offer.Suite == (ushort)PqSuite.X25519MLKEM768).ToList(), hello.Extensions);

            var reply = await server.ProcessAsync(stripped.Encode(), CancellationToken.None);
            Assert.That(reply.Failure, Is.Null, "the server alone cannot tell");

            var step = await client.ProcessAsync(reply.Send!, CancellationToken.None);

            Assert.That(step.Session, Is.Null);
            Assert.That(step.Failure, Does.Contain("Finished does not verify"));
        }

        [Test]
        public async Task ModifiedClientFinishedFailsAtTheServerTest()
        {
            using var client = new ClientHandshakePq(new PqClientOptions());
            using var server = new ServerHandshakePq(new PqServerOptions());

            var reply = await server.ProcessAsync(client.Start().Send!, CancellationToken.None);
            var finish = await client.ProcessAsync(reply.Send!, CancellationToken.None);
            finish.Send![0] ^= 0x01;

            var step = await server.ProcessAsync(finish.Send, CancellationToken.None);

            Assert.That(step.Session, Is.Null);
            Assert.That(step.Failure, Does.Contain("client's Finished"));
        }

        [Test]
        public async Task ExtraHandshakeStepIsRejectedTest()
        {
            using var client = new ClientHandshakePq(new PqClientOptions());
            using var server = new ServerHandshakePq(new PqServerOptions());

            var reply = await server.ProcessAsync(client.Start().Send!, CancellationToken.None);
            var finish = await client.ProcessAsync(reply.Send!, CancellationToken.None);
            await server.ProcessAsync(finish.Send!, CancellationToken.None);

            var again = await server.ProcessAsync(finish.Send!, CancellationToken.None);
            var clientAgain = await client.ProcessAsync(reply.Send!, CancellationToken.None);

            Assert.That(again.Failure, Is.Not.Null);
            Assert.That(clientAgain.Failure, Is.Not.Null);
        }

        #endregion

        #region Tools

        internal static async Task<(ISecureSession Client, ISecureSession Server)> HandshakeAsync(
            PqClientOptions clientOptions, PqServerOptions serverOptions)
        {
            using var client = new ClientHandshakePq(clientOptions);
            using var server = new ServerHandshakePq(serverOptions);

            var hello = client.Start();
            Assert.That(hello.ExpectsReply, Is.True);

            var reply = await server.ProcessAsync(hello.Send!, CancellationToken.None);
            Assert.That(reply.Failure, Is.Null);
            Assert.That(reply.Session, Is.Null);

            var finish = await client.ProcessAsync(reply.Send!, CancellationToken.None);
            Assert.That(finish.Failure, Is.Null);
            Assert.That(finish.Session, Is.Not.Null);
            Assert.That(finish.ExpectsReply, Is.False);

            var done = await server.ProcessAsync(finish.Send!, CancellationToken.None);
            Assert.That(done.Failure, Is.Null);
            Assert.That(done.Session, Is.Not.Null);
            Assert.That(done.Send, Is.Null);

            return (finish.Session!, done.Session!);
        }

        private static async Task<string> FailingHandshakeAsync(PqClientOptions clientOptions, PqServerOptions serverOptions)
        {
            using var client = new ClientHandshakePq(clientOptions);
            using var server = new ServerHandshakePq(serverOptions);

            var reply = await server.ProcessAsync(client.Start().Send!, CancellationToken.None);
            var step = await client.ProcessAsync(reply.Send!, CancellationToken.None);

            Assert.That(step.Session, Is.Null);
            return step.Failure!;
        }

        private static Task<byte[]> CaptureServerHelloAsync(out ClientHandshakePq client)
        {
            client = new ClientHandshakePq(new PqClientOptions());
            var server = new ServerHandshakePq(new PqServerOptions());
            return server.ProcessAsync(client.Start().Send!, CancellationToken.None).AsTask().ContinueWith(t => t.Result.Send!);
        }

        internal static async Task AssertRoundTripsAsync(ISecureSession client, ISecureSession server)
        {
            for (int i = 0; i < 3; i++)
            {
                var id = Guid.NewGuid();
                var request = new byte[100 + i];
                Random.Shared.NextBytes(request);

                var record = await client.SealAsync(WitMessageType.Request, id, request, CancellationToken.None);
                Assert.That(await server.OpenAsync(WitMessageType.Request, id, record, CancellationToken.None), Is.EqualTo(request));

                var response = new byte[50 + i];
                Random.Shared.NextBytes(response);

                var back = await server.SealAsync(WitMessageType.Request, id, response, CancellationToken.None);
                Assert.That(await client.OpenAsync(WitMessageType.Request, id, back, CancellationToken.None), Is.EqualTo(response));
            }
        }

        #endregion
    }
}
