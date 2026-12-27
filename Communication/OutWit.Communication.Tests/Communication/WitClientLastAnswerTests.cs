using System.Diagnostics;
using OutWit.Communication.Client;
using OutWit.Communication.Client.Authorization;
using OutWit.Communication.Client.Reconnection;
using OutWit.Communication.Security.Pq;
using OutWit.Communication.Messages;
using OutWit.Communication.Server;
using OutWit.Communication.Tests.Mock;

namespace OutWit.Communication.Tests.Communication
{
    /// <summary>
    /// The connection ends while an answer that arrived before the end is not read yet. A server that refuses a
    /// token does just that: it says no and closes.
    /// </summary>
    [TestFixture]
    public sealed class WitClientLastAnswerTests
    {
        #region Constants

        private const string TOKEN = "token";

        private static readonly TimeSpan PATIENCE = TimeSpan.FromSeconds(15);

        #endregion

        #region Fields

        private WitServer m_server = null!;
        private MockMessageSerializerActing m_serializer = null!;
        private MockLoggerCapturing m_log = null!;
        private SemaphoreSlim m_lost = null!;
        private string m_name = null!;

        #endregion

        #region Setup

        [SetUp]
        public void SetUp()
        {
            m_name = $"{TestContext.CurrentContext.Test.MethodName}_{Guid.NewGuid():N}";
            m_serializer = new MockMessageSerializerActing();
            m_log = new MockLoggerCapturing();
            m_lost = new SemaphoreSlim(0);
            Serve();
        }

        [TearDown]
        public void TearDown()
        {
            m_server.StopWaitingForConnection();
            m_server.Dispose();
            m_lost.Dispose();
        }

        #endregion

        #region Tests

        [Test]
        public async Task ARefusalIsReadThoughTheConnectionEndedBehindItTest()
        {
            using var client = Client("another token");
            m_serializer.Act = type => WaitForTheEnd(type, WitMessageType.Authorization);

            var isConnected = await client.ConnectAsync(PATIENCE, CancellationToken.None);

            Assert.That(isConnected, Is.False);
            Assert.That(m_log.Entries, Has.Some.EqualTo("Error: Failed to authorize, Forbidden"));
            Assert.That(m_log.Entries, Has.None.Contains("Authorization request failed"));
        }

        [Test]
        public async Task ACallGetsTheAnswerThatCameBeforeTheEndTest()
        {
            using var client = Client(TOKEN);
            Assert.That(await client.ConnectAsync(PATIENCE, CancellationToken.None), Is.True);
            m_serializer.Act = type =>
            {
                if (type != WitMessageType.Request)
                    return;

                Drop();
                WaitForTheEnd(type, WitMessageType.Request);
            };

            Assert.That(Shared.GetServiceDynamic(client).RequestData("here"), Is.EqualTo("here"));
            Assert.That(client.ConnectionState, Is.EqualTo(ReconnectionState.Disconnected));
        }

        [Test]
        public async Task ACallWithoutAnAnswerFailsAtTheEndTest()
        {
            using var client = Client(TOKEN);
            Assert.That(await client.ConnectAsync(PATIENCE, CancellationToken.None), Is.True);
            m_serializer.Act = type =>
            {
                m_serializer.Act = _ => { };
                Drop();
                WaitForTheEnd(type, type);
                throw new InvalidOperationException("the answer is not readable");
            };

            var watch = Stopwatch.StartNew();
            var response = await Task.Run(() => Fails(() => Shared.GetServiceDynamic(client).RequestData("here")));

            Assert.That(response, Does.Contain("Failed to receive response"));
            Assert.That(watch.Elapsed, Is.LessThan(PATIENCE));
        }

        [Test]
        public async Task AnAuthorizationThatIsReadAfterTheEndIsNotKeptTest()
        {
            using var client = Client(TOKEN);
            m_serializer.Act = type =>
            {
                if (type != WitMessageType.Authorization)
                    return;

                Drop();
                WaitForTheEnd(type, WitMessageType.Authorization);
            };

            Assert.That(await client.ConnectAsync(PATIENCE, CancellationToken.None), Is.False);
            Assert.That(client.IsAuthorized, Is.False);
            Assert.That(client.IsInitialized, Is.False);

            m_serializer.Act = _ => { };
            Assert.That(await client.ConnectAsync(PATIENCE, CancellationToken.None), Is.True, "the next connection is made from the start");
            Assert.That(Shared.GetServiceDynamic(client).RequestData("here"), Is.EqualTo("here"));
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

        private void WaitForTheEnd(WitMessageType type, WitMessageType awaited)
        {
            if (type == awaited)
                Assert.That(m_lost.Wait(PATIENCE), Is.True, "the client sees the loss");
        }

        private WitClient Client(string token)
        {
            var client = new WitClient(Shared.GetClientTransport(TransportType.Pipes, m_name),
                new SecureChannelClientPq(),
                new AccessTokenProviderStatic(token),
                Shared.GetSerializer(SerializerType.Json),
                m_serializer,
                m_log, null);
            client.Disconnected += _ => m_lost.Release();
            return client;
        }

        private static string Fails(Action call)
        {
            try
            {
                call();
                return "nothing failed";
            }
            catch (Exception e)
            {
                return e.ToString();
            }
        }

        #endregion
    }
}
