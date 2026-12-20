using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using OutWit.Communication.Client.WebSocket;
using OutWit.Communication.Exceptions;
using OutWit.Communication.Interfaces;
using OutWit.Communication.Model;
using OutWit.Communication.Server.WebSocket;
using OutWit.Communication.Tests.Mock;

namespace OutWit.Communication.Tests.Transports
{
    /// <summary>
    /// The WebSocket client on a line that died without a word: the loss is noticed and reported, a send
    /// is refused instead of swallowed, a close ends. And a line that is only full is left alone.
    /// </summary>
    [TestFixture]
    public sealed class WebSocketDeadLineTests
    {
        #region Constants

        private static readonly TimeSpan PATIENCE = TimeSpan.FromSeconds(30);

        #endregion

        #region Fields

        private WebSocketServerTransportFactory m_server = null!;
        private MockLineRelay m_line = null!;
        private TaskCompletionSource<int> m_received = null!;
        private TaskCompletionSource m_lost = null!;

        #endregion

        #region Setup

        [SetUp]
        public void SetUp()
        {
            m_received = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            m_lost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            int port = FreePort();
            m_server = new WebSocketServerTransportFactory(new WebSocketServerTransportOptions
            {
                Host = (HostInfo?)$"http://127.0.0.1:{port}/line/",
                MaxNumberOfClients = 1,
                BufferSize = 4096
            });
            m_server.NewClientConnected += transport => transport.Callback += (_, data) => m_received.TrySetResult(data.Length);
            m_server.StartWaitingForConnection(null);

            m_line = new MockLineRelay(port);
        }

        [TearDown]
        public void TearDown()
        {
            m_line.Dispose();
            m_server.Dispose();
        }

        #endregion

        #region Keep-Alive Tests

#if NET9_0_OR_GREATER

        [Test]
        public async Task ALineThatWentSilentIsReportedAsALossTest()
        {
            using var client = Client(interval: TimeSpan.FromMilliseconds(200), timeout: TimeSpan.FromSeconds(1));
            Assert.That(await client.ConnectAsync(PATIENCE, CancellationToken.None), Is.True);

            await Task.Delay(TimeSpan.FromSeconds(3));
            Assert.That(m_lost.Task.IsCompleted, Is.False, "an idle line is no dead one");

            m_line.Silence();

            await m_lost.Task.WaitAsync(PATIENCE);
        }

        [Test]
        public async Task ALongUploadOverAThinLineIsNotCutTest()
        {
            m_line.UploadBytesPerSecond = 1024 * 1024;
            using var client = Client(interval: TimeSpan.FromMilliseconds(200), timeout: TimeSpan.FromSeconds(4));
            Assert.That(await client.ConnectAsync(PATIENCE, CancellationToken.None), Is.True);

            // Nothing comes back for far longer than the keep-alive timeout, but for the answers to the pings.
            const int length = 12 * 1024 * 1024;
            await client.SendBytesAsync(new byte[length]);

            Assert.That(await m_received.Task.WaitAsync(PATIENCE), Is.EqualTo(length));
            Assert.That(m_lost.Task.IsCompleted, Is.False);
        }

#endif

        [Test]
        public void TheKeepAliveIsPartOfTheOptionsTest()
        {
            var options = new WebSocketClientTransportOptions { Url = "ws://localhost/", BufferSize = 4096 };

            Assert.That(options.KeepAliveInterval, Is.EqualTo(TimeSpan.FromSeconds(30)));
            Assert.That(options.KeepAliveTimeout, Is.EqualTo(TimeSpan.FromMinutes(2)));

            options.KeepAliveInterval = TimeSpan.FromSeconds(7);
            options.KeepAliveTimeout = TimeSpan.FromSeconds(77);
            var clone = options.Clone();

            Assert.That(clone.Is(options), Is.True);
            Assert.That(clone.KeepAliveTimeout, Is.EqualTo(TimeSpan.FromSeconds(77)));

            clone.KeepAliveTimeout = TimeSpan.FromSeconds(78);
            Assert.That(clone.Is(options), Is.False);
        }

        #endregion

        #region Send And Close Tests

        [Test]
        public async Task ASendOnAConnectionThatIsGoneFailsTest()
        {
            using var client = Client();
            Assert.ThrowsAsync<WitExceptionTransport>(() => client.SendBytesAsync([1, 2, 3]), "never connected");

            Assert.That(await client.ConnectAsync(PATIENCE, CancellationToken.None), Is.True);
            m_line.Cut();
            await m_lost.Task.WaitAsync(PATIENCE);

            Assert.ThrowsAsync<WitExceptionTransport>(() => client.SendBytesAsync([1, 2, 3]), "lost");
        }

        [Test]
        public async Task ACloseThatNobodyAnswersEndsTest()
        {
            using var client = Client();
            Assert.That(await client.ConnectAsync(PATIENCE, CancellationToken.None), Is.True);

            m_line.Silence();
            var watch = Stopwatch.StartNew();
            await client.Disconnect().WaitAsync(PATIENCE);

            Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(15)));
            Assert.That(m_lost.Task.IsCompleted, Is.True, "the end is reported");
        }

        #endregion

        #region Tools

        private ITransportClient Client(TimeSpan? interval = null, TimeSpan? timeout = null)
        {
            var options = new WebSocketClientTransportOptions { Url = $"ws://127.0.0.1:{m_line.Port}/line/", BufferSize = 4096 };
            options.KeepAliveInterval = interval ?? options.KeepAliveInterval;
            options.KeepAliveTimeout = timeout ?? options.KeepAliveTimeout;

            var client = new WebSocketClientTransport(options);
            client.Disconnected += _ => m_lost.TrySetResult();
            return client;
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        #endregion
    }
}
