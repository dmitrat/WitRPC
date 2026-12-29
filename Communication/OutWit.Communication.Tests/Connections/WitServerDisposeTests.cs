using OutWit.Communication.Interfaces;
using OutWit.Communication.Processors;
using OutWit.Communication.Security;
using OutWit.Communication.Security.Plain;
using OutWit.Communication.Serializers;
using OutWit.Communication.Server;
using OutWit.Communication.Server.Authorization;
using OutWit.Communication.Tests.Mock;
using OutWit.Communication.Tests.Mock.Interfaces;
using OutWit.Communication.Tests.Mock.Transports;

namespace OutWit.Communication.Tests.Connections
{
    /// <summary>
    /// A server that goes takes every client with it, the one its listener accepts at that very
    /// moment too. The server used to stop hearing of new clients before it stopped the listener,
    /// so such a client was in no list and stayed connected to nobody.
    /// </summary>
    [TestFixture]
    public sealed class WitServerDisposeTests
    {
        #region Constants

        private const int ROUNDS = 25;

        private static readonly TimeSpan PATIENCE = TimeSpan.FromSeconds(5);

        #endregion

        #region Tests

        [Test]
        public void ClientAcceptedWhileTheListenerStopsIsClosedTest()
        {
            var factory = new MockTransportServerFactory();
            var server = new WitServer(factory, new ISecureChannelServer[] { new SecureChannelServerPlain() },
                new AccessTokenValidatorPlain(), new MessageSerializerJson(), new MessageSerializerMemoryPack(),
                new RequestProcessor<IService>(new MockService()), null, null, null, null, null);
            server.StartWaitingForConnection();

            MockTransportServer? late = null;
            factory.Stopping += () => late = factory.Connect();
            server.Dispose();

            Assert.That(late, Is.Not.Null);
            Assert.That(late!.IsDisposed, Is.True);
        }

        /// <summary>
        /// The same over every real transport: the client connects and the server goes at once.
        /// </summary>
        [TestCase(TransportType.MMF)]
        [TestCase(TransportType.Pipes)]
        [TestCase(TransportType.Tcp)]
        [TestCase(TransportType.WebSocket)]
        public async Task ClientOfAServerDisposedAtOnceIsToldTest(TransportType transportType)
        {
            int connected = 0;
            int left = 0;

            for (int i = 0; i < ROUNDS; i++)
            {
                var name = $"{nameof(ClientOfAServerDisposedAtOnceIsToldTest)}_{transportType}_{i}";
                var server = Shared.GetServerBasic(transportType, SerializerType.Json, 1, name);
                server.StartWaitingForConnection();

                using var transport = Shared.GetClientTransport(transportType, name);
                var gone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                transport.Disconnected += _ => gone.TrySetResult();

                bool isConnected = await transport.ConnectAsync(PATIENCE, CancellationToken.None);
                server.Dispose();

                if (!isConnected)
                    continue;

                connected++;
                if (await Task.WhenAny(gone.Task, Task.Delay(PATIENCE)) != gone.Task)
                    left++;
            }

            Assert.That(connected, Is.GreaterThan(0));
            Assert.That(left, Is.Zero, $"{left} of {connected} clients were not told");
        }

        #endregion
    }
}
