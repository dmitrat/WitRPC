using System.Diagnostics;
using OutWit.Communication.Client;
using OutWit.Communication.Client.Reconnection;
using OutWit.Communication.Server;
using OutWit.Communication.Tests.Mock;

namespace OutWit.Communication.Tests.Communication
{
    /// <summary>
    /// What the client says of its connection at the edges: lost in the instant before it would count as
    /// made, and closed on purpose.
    /// </summary>
    [TestFixture]
    public sealed class WitClientConnectionStateTests
    {
        #region Constants

        private const string HANDSHAKE_ENDS = "Authorization completed";

        private static readonly TimeSpan PATIENCE = TimeSpan.FromSeconds(15);

        #endregion

        #region Fields

        private WitServer m_server = null!;
        private MockLoggerActing m_log = null!;
        private string m_name = null!;

        #endregion

        #region Setup

        [SetUp]
        public void SetUp()
        {
            m_name = $"{TestContext.CurrentContext.Test.MethodName}_{Guid.NewGuid():N}";
            m_log = new MockLoggerActing(HANDSHAKE_ENDS);
            Serve();
        }

        [TearDown]
        public void TearDown()
        {
            m_server.StopWaitingForConnection();
            m_server.Dispose();
        }

        #endregion

        #region Tests

        [Test]
        public async Task AConnectionLostAtTheEndOfItsHandshakeIsNoConnectionTest()
        {
            using var client = Client(isReconnecting: false);
            using var lost = new SemaphoreSlim(0);
            client.Disconnected += _ => lost.Release();
            m_log.Act = () => DropAndWait(lost);

            var isConnected = await client.ConnectAsync(PATIENCE, CancellationToken.None);

            Assert.That(isConnected, Is.False);
            Assert.That(client.ConnectionState, Is.EqualTo(ReconnectionState.Disconnected));
        }

        [Test]
        public async Task AReconnectLostAtTheEndOfItsHandshakeIsTriedAgainTest()
        {
            using var client = Client(isReconnecting: true);
            using var lost = new SemaphoreSlim(0);
            using var reconnected = new SemaphoreSlim(0);
            client.Disconnected += _ => lost.Release();
            client.Reconnected += _ => reconnected.Release();
            Assert.That(await client.ConnectAsync(PATIENCE, CancellationToken.None), Is.True);

            var drops = 0;
            m_log.Act = () =>
            {
                if (Interlocked.Increment(ref drops) == 1)
                    DropAndWait(lost);
            };
            Drop();
            Assert.That(await lost.WaitAsync(PATIENCE), Is.True);

            Assert.That(await reconnected.WaitAsync(PATIENCE), Is.True);
            Assert.That(drops, Is.EqualTo(2), "the first attempt was lost, the second one came through");
            Assert.That(Shared.GetServiceDynamic(client).RequestData("here"), Is.EqualTo("here"));
            await client.Disconnect();
        }

        [Test]
        public async Task AClientThatDisconnectsDoesNotComeBackTest()
        {
            using var client = Client(isReconnecting: true);
            var reconnects = 0;
            client.Reconnecting += (_, _, _) => Interlocked.Increment(ref reconnects);
            Assert.That(await client.ConnectAsync(PATIENCE, CancellationToken.None), Is.True);

            await client.Disconnect();
            await Task.Delay(TimeSpan.FromSeconds(1));

            Assert.That(reconnects, Is.Zero);
            Assert.That(client.ConnectionState, Is.EqualTo(ReconnectionState.Disconnected));

            Assert.That(await client.ConnectAsync(PATIENCE, CancellationToken.None), Is.True, "it connects again when it is asked to");
            await client.Disconnect();
        }

        #endregion

        #region Tools

        private void Serve()
        {
            m_server = Shared.GetServer(TransportType.Pipes, SerializerType.Json, 2, m_name);
            m_server.StartWaitingForConnection();
        }

        private void Drop()
        {
            m_server.StopWaitingForConnection();
            m_server.Dispose();
            Serve();
        }

        private void DropAndWait(SemaphoreSlim lost)
        {
            Drop();
            Assert.That(lost.Wait(PATIENCE), Is.True, "the client sees the loss");
        }

        private WitClient Client(bool isReconnecting)
        {
            return Shared.GetClientWithReconnection(TransportType.Pipes, SerializerType.Json, m_name, options =>
            {
                options.Enabled = isReconnecting;
                options.MaxAttempts = 0;
                options.InitialDelay = TimeSpan.FromMilliseconds(100);
                options.BackoffMultiplier = 1;
            }, m_log);
        }

        #endregion
    }
}
