using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using OutWit.Communication.Client;
using OutWit.Communication.Client.Authorization;
using OutWit.Communication.Client.Reconnection;
using OutWit.Communication.Client.Tcp;
using OutWit.Communication.Client.WebSocket;
using OutWit.Communication.Security.Pq;
using OutWit.Communication.Serializers;
using OutWit.Communication.Tests.Mock;

namespace OutWit.Communication.Tests.Communication
{
    /// <summary>
    /// A cancelled token ends a connect at whatever step it stands: the connection itself, the handshake,
    /// the wait for a token, the close before a reconnect. Nothing of the attempt stays open.
    /// </summary>
    [TestFixture]
    public sealed class ConnectCancellationTests
    {
        #region Constants

        // What an attempt would wait without a cancel, far longer than a test may take.
        private static readonly TimeSpan TIMEOUT = TimeSpan.FromMinutes(2);

        private static readonly TimeSpan PATIENCE = TimeSpan.FromSeconds(15);

        private static readonly TimeSpan PROMPT = TimeSpan.FromSeconds(3);

        #endregion

        #region Fields

        private TcpListener m_silent = null!;
        private string m_name = null!;

        #endregion

        #region Setup

        [SetUp]
        public void SetUp()
        {
            m_name = $"{TestContext.CurrentContext.Test.MethodName}_{Guid.NewGuid():N}";
            m_silent = new TcpListener(IPAddress.Loopback, 0);
            m_silent.Start();
        }

        [TearDown]
        public void TearDown()
        {
            m_silent.Dispose();
        }

        #endregion

        #region Connect Tests

        [Test]
        public async Task ACancelEndsAWebSocketUpgradeNobodyAnswersTest()
        {
            using var transport = new WebSocketClientTransport(ToSilentServer());
            using var cts = new CancellationTokenSource();

            var connect = transport.ConnectAsync(TIMEOUT, cts.Token);
            using var accepted = await m_silent.AcceptTcpClientAsync().WaitAsync(PATIENCE);
            await CancelAndExpectTheEndAsync(connect, cts);

            await ExpectClosedAsync(accepted);
        }

        [Test]
        public async Task TheTimeoutStillEndsAWebSocketUpgradeNobodyAnswersTest()
        {
            using var transport = new WebSocketClientTransport(ToSilentServer());

            var isConnected = await transport.ConnectAsync(TimeSpan.FromMilliseconds(500), CancellationToken.None).WaitAsync(PATIENCE);

            Assert.That(isConnected, Is.False);
        }

        [Test]
        public async Task ACancelEndsATlsHandshakeNobodyAnswersTest()
        {
            using var transport = new TcpSecureClientTransport(new TcpSecureClientTransportOptions
            {
                Host = IPAddress.Loopback.ToString(),
                Port = SilentPort,
                TargetHost = "localhost"
            });
            using var cts = new CancellationTokenSource();

            var connect = Task.Run(() => transport.ConnectAsync(TIMEOUT, cts.Token));
            using var accepted = await m_silent.AcceptTcpClientAsync().WaitAsync(PATIENCE);
            await CancelAndExpectTheEndAsync(connect, cts);

            await ExpectClosedAsync(accepted);
        }

        [TestCase(TransportType.WebSocket)]
        [TestCase(TransportType.Tcp)]
        [TestCase(TransportType.Pipes)]
        [TestCase(TransportType.MMF)]
        public async Task ACancelEndsAHandshakeNobodyAnswersTest(TransportType transportType)
        {
            var hello = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var gone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            // A server that takes the connection and what comes over it, and never says anything.
            using var server = Shared.GetServerTransport(transportType, 1, m_name);
            server.NewClientConnected += transport =>
            {
                transport.Callback += (_, _) => hello.TrySetResult();
                transport.Disconnected += _ => gone.TrySetResult();
            };
            server.StartWaitingForConnection(null);

            using var client = Shared.GetClient(transportType, SerializerType.Json, m_name);
            using var cts = new CancellationTokenSource();

            var connect = client.ConnectAsync(TIMEOUT, cts.Token);
            await hello.Task.WaitAsync(PATIENCE);
            await CancelAndExpectTheEndAsync(connect, cts);

            Assert.That(client.ConnectionState, Is.EqualTo(ReconnectionState.Disconnected));
            await gone.Task.WaitAsync(PATIENCE);
        }

        [Test]
        public async Task ACancelEndsTheWaitForATokenTest()
        {
            var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var server = Shared.GetServer(TransportType.WebSocket, SerializerType.Json, 2, m_name);
            server.StartWaitingForConnection();

            using var client = new WitClient(Shared.GetClientTransport(TransportType.WebSocket, m_name),
                new SecureChannelClientPq(),
                new AccessTokenProviderCallback(() =>
                {
                    asked.TrySetResult();
                    return new TaskCompletionSource<string>().Task;
                }),
                Shared.GetSerializer(SerializerType.Json), new MessageSerializerMemoryPack(), null, null);
            using var cts = new CancellationTokenSource();

            var connect = client.ConnectAsync(TIMEOUT, cts.Token);
            await asked.Task.WaitAsync(PATIENCE);
            await CancelAndExpectTheEndAsync(connect, cts);

            server.StopWaitingForConnection();
        }

        [Test]
        public async Task AClientConnectsAfterACancelledAttemptTest()
        {
            using var server = Shared.GetServer(TransportType.WebSocket, SerializerType.Json, 2, m_name);
            server.StartWaitingForConnection();
            using var client = Shared.GetClient(TransportType.WebSocket, SerializerType.Json, m_name);

            Assert.That(await client.ConnectAsync(TIMEOUT, new CancellationToken(canceled: true)), Is.False);
            Assert.That(await client.ConnectAsync(PATIENCE, CancellationToken.None), Is.True);
            Assert.That(Shared.GetServiceDynamic(client).RequestData("here"), Is.EqualTo("here"));

            await client.Disconnect();
            server.StopWaitingForConnection();
        }

        #endregion

        #region Reconnect Tests

        [Test]
        public async Task StoppingAReconnectionEndsItsAttemptTest()
        {
            var server = Shared.GetServer(TransportType.WebSocket, SerializerType.Json, 2, m_name);
            server.StartWaitingForConnection();
            using var client = Shared.GetClientWithReconnection(TransportType.WebSocket, SerializerType.Json, m_name, options =>
            {
                options.Enabled = true;
                options.MaxAttempts = 0;
                options.InitialDelay = TimeSpan.FromMilliseconds(100);
                options.BackoffMultiplier = 1;
            });
            Assert.That(await client.ConnectAsync(TIMEOUT, CancellationToken.None), Is.True);

            // In the server's place stands one that takes the connection and never answers.
            server.StopWaitingForConnection();
            server.Dispose();
            using var silent = await ListenAsync(Shared.PortFor($"WebSocket:{m_name}"));
            using var accepted = await silent.AcceptTcpClientAsync().WaitAsync(PATIENCE);
            await client.StopReconnectionAsync();

            await ExpectClosedAsync(accepted);
            Assert.That(() => client.ConnectionState, Is.EqualTo(ReconnectionState.Disconnected).After(3000, 50));
        }

        [Test]
        public async Task ACancelledReconnectDoesNotWaitForTheCloseTest()
        {
            using var server = Shared.GetServer(TransportType.WebSocket, SerializerType.Json, 2, m_name);
            server.StartWaitingForConnection();
            using var line = new MockLineRelay(Shared.PortFor($"WebSocket:{m_name}"));
            using var client = new WitClient(new WebSocketClientTransport(new WebSocketClientTransportOptions
                {
                    Url = $"ws://localhost:{line.Port}/{m_name}/",
                    BufferSize = 4096
                }),
                new SecureChannelClientPq(), new AccessTokenProviderStatic("token"),
                Shared.GetSerializer(SerializerType.Json), new MessageSerializerMemoryPack(), null, null);
            Assert.That(await client.ConnectAsync(PATIENCE, CancellationToken.None), Is.True);

            // Nobody answers the close any more, which would take five seconds by itself.
            line.Silence();
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
            var watch = Stopwatch.StartNew();

            Assert.That(async () => await client.ReconnectAsync(TIMEOUT, cts.Token), Throws.InstanceOf<OperationCanceledException>());
            Assert.That(watch.Elapsed, Is.LessThan(PROMPT));
            Assert.That(client.ConnectionState, Is.EqualTo(ReconnectionState.Disconnected));

            server.StopWaitingForConnection();
        }

        #endregion

        #region Tools

        private static async Task CancelAndExpectTheEndAsync(Task<bool> connect, CancellationTokenSource cts)
        {
            Assert.That(connect.IsCompleted, Is.False, "it waits for an answer");

            var watch = Stopwatch.StartNew();
            await cts.CancelAsync();
            var isConnected = await connect.WaitAsync(PATIENCE);

            Assert.That(isConnected, Is.False);
            Assert.That(watch.Elapsed, Is.LessThan(PROMPT));
        }

        // The other end of a closed connection reads its end, or that it was cut.
        private static async Task ExpectClosedAsync(TcpClient accepted)
        {
            var buffer = new byte[4096];
            try
            {
                while (await accepted.GetStream().ReadAsync(buffer).AsTask().WaitAsync(PATIENCE) > 0)
                {
                }
            }
            catch (IOException)
            {
            }
        }

        private WebSocketClientTransportOptions ToSilentServer()
        {
            return new WebSocketClientTransportOptions { Url = $"ws://127.0.0.1:{SilentPort}/", BufferSize = 4096 };
        }

        // The port of a server that was just closed comes free a moment later.
        private static async Task<TcpListener> ListenAsync(int port)
        {
            var until = DateTime.UtcNow + PATIENCE;
            while (true)
            {
                var listener = new TcpListener(IPAddress.Loopback, port);
                try
                {
                    listener.Start();
                    return listener;
                }
                catch (SocketException) when (DateTime.UtcNow < until)
                {
                    listener.Dispose();
                    await Task.Delay(50);
                }
            }
        }

        #endregion

        #region Properties

        private int SilentPort => ((IPEndPoint)m_silent.LocalEndpoint).Port;

        #endregion
    }
}
