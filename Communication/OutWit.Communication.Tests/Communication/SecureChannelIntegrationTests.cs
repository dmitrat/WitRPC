using OutWit.Communication.Client;
using OutWit.Communication.Client.Authorization;
using OutWit.Communication.Processors;
using OutWit.Communication.Security;
using OutWit.Communication.Security.Plain;
using OutWit.Communication.Security.Pq;
using OutWit.Communication.Serializers;
using OutWit.Communication.Server;
using OutWit.Communication.Server.Authorization;
using OutWit.Communication.Tests.Mock;
using OutWit.Communication.Tests.Mock.Interfaces;

namespace OutWit.Communication.Tests.Communication
{
    /// <summary>
    /// Protocol 4 end to end, over real transports: the pq-hybrid suites, server identity,
    /// and the refusals that keep an encrypting peer and a plain one from ever talking.
    /// </summary>
    [TestFixture]
    public sealed class SecureChannelIntegrationTests
    {
        #region Constants

        private const string TOKEN = "token";

        private const int DISPOSE_TIMEOUT_MS = 5000;

        private static readonly TimeSpan CONNECT_TIMEOUT = TimeSpan.FromSeconds(10);

        #endregion

        #region Fields

        private readonly List<IDisposable> m_disposables = new();

        #endregion

        #region Initialization

        [TearDown]
        public void TearDown()
        {
            m_disposables.Reverse();
            foreach (var disposable in m_disposables)
            {
                var release = Task.Run(() =>
                {
                    try
                    {
                        disposable.Dispose();
                    }
                    catch (Exception)
                    {
                        // A failure to release must not replace the verdict.
                    }
                });
                release.Wait(DISPOSE_TIMEOUT_MS);
            }

            m_disposables.Clear();
        }

        #endregion

        #region Encrypted Tests

        [TestCase(TransportType.Pipes, PqSuite.SecP384r1MLKEM1024)]
        [TestCase(TransportType.Pipes, PqSuite.X25519MLKEM768)]
        [TestCase(TransportType.MMF, PqSuite.SecP384r1MLKEM1024)]
        [TestCase(TransportType.Tcp, PqSuite.SecP384r1MLKEM1024)]
        [TestCase(TransportType.WebSocket, PqSuite.SecP384r1MLKEM1024)]
        public async Task PqClientConnectsAndIsServedTest(TransportType transport, PqSuite suite)
        {
            string name = $"{nameof(PqClientConnectsAndIsServedTest)}{transport}{suite}";
            var server = Server(transport, name, false, new SecureChannelServerPq());
            server.StartWaitingForConnection();

            var client = Client(transport, name, new SecureChannelClientPq(new PqClientOptions().WithSuite(suite)));

            Assert.That(await client.ConnectAsync(CONNECT_TIMEOUT, CancellationToken.None), Is.True);
            Assert.That(client.SecurityInfo!.Suite, Is.EqualTo(suite.ToString()));
            Assert.That(client.SecurityInfo.ProtocolVersion, Is.EqualTo(4));

            var service = Shared.GetService(client);
            Assert.That(service.RequestData("quantum"), Is.EqualTo("quantum"));
            Assert.That(await service.RequestDataAsync("again"), Is.EqualTo("again"));
        }

        [Test]
        public async Task PinnedServerIdentityIsVerifiedTest()
        {
            string name = nameof(PinnedServerIdentityIsVerifiedTest);
            var identity = ServerIdentity.Generate();

            var server = Server(TransportType.Pipes, name, false,
                new SecureChannelServerPq(new PqServerOptions().WithIdentity(identity)));
            server.StartWaitingForConnection();

            var client = Client(TransportType.Pipes, name,
                new SecureChannelClientPq(new PqClientOptions().RequireServerIdentity(identity.Pin)));

            Assert.That(await client.ConnectAsync(CONNECT_TIMEOUT, CancellationToken.None), Is.True);
            Assert.That(client.SecurityInfo!.IsPeerAuthenticated, Is.True);
            Assert.That(Shared.GetService(client).RequestData("pinned"), Is.EqualTo("pinned"));
        }

        [Test]
        public async Task WrongServerIdentityDoesNotConnectTest()
        {
            string name = nameof(WrongServerIdentityDoesNotConnectTest);

            var server = Server(TransportType.Pipes, name, false,
                new SecureChannelServerPq(new PqServerOptions().WithIdentity(ServerIdentity.Generate())));
            server.StartWaitingForConnection();

            var client = Client(TransportType.Pipes, name,
                new SecureChannelClientPq(new PqClientOptions().RequireServerIdentity(ServerIdentity.Generate().Pin)));

            Assert.That(await client.ConnectAsync(CONNECT_TIMEOUT, CancellationToken.None), Is.False);
            Assert.That(client.SecurityInfo, Is.Null);
        }

        #endregion

        #region Plain Tests

        [Test]
        public async Task PlainOnBothSidesConnectsTest()
        {
            string name = nameof(PlainOnBothSidesConnectsTest);
            var server = Server(TransportType.Pipes, name, false, new SecureChannelServerPlain());
            server.StartWaitingForConnection();

            var client = Client(TransportType.Pipes, name, new SecureChannelClientPlain());

            Assert.That(await client.ConnectAsync(CONNECT_TIMEOUT, CancellationToken.None), Is.True);
            Assert.That(client.SecurityInfo!.IsEncrypted, Is.False);
            Assert.That(Shared.GetService(client).RequestData("local"), Is.EqualTo("local"));
        }

        [Test]
        public async Task PlainClientIsRefusedByAnEncryptingServerTest()
        {
            string name = nameof(PlainClientIsRefusedByAnEncryptingServerTest);
            var server = Server(TransportType.Pipes, name, false, new SecureChannelServerPq());
            server.StartWaitingForConnection();

            var client = Client(TransportType.Pipes, name, new SecureChannelClientPlain());

            Assert.That(await client.ConnectAsync(CONNECT_TIMEOUT, CancellationToken.None), Is.False);
        }

        [Test]
        public async Task EncryptingClientIsRefusedByAPlainServerTest()
        {
            string name = nameof(EncryptingClientIsRefusedByAPlainServerTest);
            var server = Server(TransportType.Pipes, name, false, new SecureChannelServerPlain());
            server.StartWaitingForConnection();

            var client = Client(TransportType.Pipes, name, new SecureChannelClientPq());

            Assert.That(await client.ConnectAsync(CONNECT_TIMEOUT, CancellationToken.None), Is.False);
        }

        [Test]
        public async Task ServerAcceptingBothServesBothTest()
        {
            string name = nameof(ServerAcceptingBothServesBothTest);
            var server = Server(TransportType.WebSocket, name, false, new SecureChannelServerPq(), new SecureChannelServerPlain());
            server.StartWaitingForConnection();

            var pq = Client(TransportType.WebSocket, name, new SecureChannelClientPq());
            Assert.That(await pq.ConnectAsync(CONNECT_TIMEOUT, CancellationToken.None), Is.True);
            Assert.That(pq.SecurityInfo!.ProviderId, Is.EqualTo(SecureChannelIds.PQ_HYBRID));

            var plain = Client(TransportType.WebSocket, name, new SecureChannelClientPlain());
            Assert.That(await plain.ConnectAsync(CONNECT_TIMEOUT, CancellationToken.None), Is.True);
            Assert.That(plain.SecurityInfo!.ProviderId, Is.EqualTo(SecureChannelIds.PLAIN));
        }

        #endregion

        #region Tools

        private WitServer Server(TransportType transport, string name, bool allowLegacy, params ISecureChannelServer[] providers)
        {
            var server = new WitServer(Shared.GetServerTransport(transport, 4, name), providers, allowLegacy,
                new AccessTokenValidatorStatic(TOKEN), new MessageSerializerJson(), new MessageSerializerMemoryPack(),
                new RequestProcessor<IService>(new MockService()), null, null, null, null, null, int.MaxValue,
                TimeSpan.FromSeconds(30), null);

            m_disposables.Add(server);
            return server;
        }

        private WitClient Client(TransportType transport, string name, ISecureChannelClient provider)
        {
            var client = new WitClient(Shared.GetClientTransport(transport, name), provider,
                new AccessTokenProviderStatic(TOKEN), new MessageSerializerJson(), new MessageSerializerMemoryPack(),
                null, TimeSpan.FromSeconds(10));

            m_disposables.Add(client);
            return client;
        }

        #endregion
    }
}
