using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using OutWit.Communication.Interfaces;
using OutWit.Communication.Server.Tcp;

namespace OutWit.Communication.Tests.Transports
{
    [TestFixture]
    public sealed class TcpServerTransportFactoryTests
    {
        #region Constants

        private const int WORKERS = 8;

        private const int ROUNDS = 40;

        private static readonly TimeSpan PATIENCE = TimeSpan.FromSeconds(5);

        #endregion

        #region Tests

        /// <summary>
        /// The listener stops while the system is taking a client: the client is either handed over,
        /// and then its owner closes it, or it is closed. The socket used to go before the accept
        /// loop had ended, and a client taken in between belonged to nobody. Several at once, because
        /// the moment is met only on a busy machine.
        /// </summary>
        [Test]
        public async Task ClientTakenWhileTheListenerStopsIsHandedOverOrClosedTest()
        {
            var ends = new ConcurrentBag<ClientEnd>();

            await Task.WhenAll(Enumerable.Range(0, WORKERS).Select(worker => Task.Run(async () =>
            {
                for (int round = 0; round < ROUNDS; round++)
                    ends.Add(await ConnectAndStopAsync());
            })));

            Assert.That(ends.Count(end => end != ClientEnd.NotConnected), Is.GreaterThan(0));
            Assert.That(ends.Count(end => end == ClientEnd.Left), Is.Zero, $"of {ends.Count} clients");
        }

        #endregion

        #region Tools

        private static async Task<ClientEnd> ConnectAndStopAsync()
        {
            int port = FreePort();
            var factory = new TcpServerTransportFactory(new TcpServerTransportOptions { Port = port, MaxNumberOfClients = 1 });
            var taken = new ConcurrentBag<ITransportServer>();
            factory.NewClientConnected += taken.Add;

            try
            {
                factory.StartWaitingForConnection(null);
            }
            catch (SocketException)
            {
                // Another program took the port in the moment between asking for it and using it.
                return ClientEnd.NotConnected;
            }

            using var client = new TcpClient();
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port);
            }
            catch (SocketException)
            {
                factory.Dispose();
                return ClientEnd.NotConnected;
            }

            factory.StopWaitingForConnection();
            foreach (var transport in taken)
                transport.Dispose();
            factory.Dispose();

            return await IsClosedAsync(client) ? ClientEnd.Closed : ClientEnd.Left;
        }

        private static async Task<bool> IsClosedAsync(TcpClient client)
        {
            using var patience = new CancellationTokenSource(PATIENCE);

            try
            {
                return await client.GetStream().ReadAsync(new byte[1], patience.Token) == 0;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception e) when (e is IOException or SocketException or InvalidOperationException)
            {
                return true;
            }
        }

        private static int FreePort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        #endregion

        #region Classes

        private enum ClientEnd
        {
            NotConnected,
            Closed,
            Left
        }

        #endregion
    }
}
