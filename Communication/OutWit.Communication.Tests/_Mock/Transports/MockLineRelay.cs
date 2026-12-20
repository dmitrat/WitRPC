using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace OutWit.Communication.Tests.Mock
{
    /// <summary>
    /// The line between a WebSocket client and its server, in the test's hands: a TCP relay on the
    /// loopback that cuts its connections, lets them go silent or makes them slow. A silent connection
    /// stays open on both sides and carries nothing any more, which is what a machine that slept, or a
    /// router that forgot the connection, leaves behind.
    /// </summary>
    public sealed class MockLineRelay : IDisposable
    {
        #region Constants

        private const int BUFFER_SIZE = 64 * 1024;

        #endregion

        #region Fields

        private readonly object m_lock = new();

        private readonly List<TcpClient> m_ends = new();

        private readonly TcpListener m_listener;

        private readonly int m_targetPort;

        private volatile bool m_isSilent;

        #endregion

        #region Constructors

        public MockLineRelay(int targetPort)
        {
            m_targetPort = targetPort;
            m_listener = new TcpListener(IPAddress.Loopback, 0);

            // Inherited by the accepted sockets: what a slow line has not carried yet is to wait at the sender.
            m_listener.Server.ReceiveBufferSize = BUFFER_SIZE;
            m_listener.Start();
            Port = ((IPEndPoint)m_listener.LocalEndpoint).Port;

            _ = Task.Run(AcceptAsync);
        }

        #endregion

        #region Functions

        /// <summary>Every connection carries nothing any more, without a word to either end.</summary>
        public void Silence()
        {
            m_isSilent = true;
        }

        /// <summary>Closes every open connection.</summary>
        public void Cut()
        {
            lock (m_lock)
            {
                foreach (var end in m_ends)
                    end.Close();

                m_ends.Clear();
            }
        }

        #endregion

        #region Tools

        private async Task AcceptAsync()
        {
            try
            {
                while (true)
                {
                    var client = await m_listener.AcceptTcpClientAsync();
                    _ = Task.Run(() => ServeAsync(client));
                }
            }
            catch (Exception)
            {
                // The relay is closed.
            }
        }

        private async Task ServeAsync(TcpClient client)
        {
            var server = new TcpClient();
            lock (m_lock)
            {
                m_ends.Add(client);
                m_ends.Add(server);
            }

            try
            {
                await server.ConnectAsync(IPAddress.Loopback, m_targetPort);

                // The first bytes are the upgrade request; the host is to read its own address there.
                var buffer = new byte[BUFFER_SIZE];
                int count = await client.GetStream().ReadAsync(buffer);
                string request = Encoding.Latin1.GetString(buffer, 0, count).Replace($":{Port}", $":{m_targetPort}");
                await server.GetStream().WriteAsync(Encoding.Latin1.GetBytes(request));

                await Task.WhenAll(PumpAsync(client, server, isFromClient: true), PumpAsync(server, client, isFromClient: false));
            }
            catch (Exception)
            {
                client.Close();
                server.Close();
            }
        }

        private async Task PumpAsync(TcpClient from, TcpClient to, bool isFromClient)
        {
            try
            {
                var buffer = new byte[BUFFER_SIZE];
                while (true)
                {
                    int count = await from.GetStream().ReadAsync(buffer);
                    if (count == 0)
                        break;

                    if (isFromClient && UploadBytesPerSecond > 0)
                        await Task.Delay(TimeSpan.FromSeconds((double)count / UploadBytesPerSecond));

                    if (!m_isSilent)
                        await to.GetStream().WriteAsync(buffer.AsMemory(0, count));
                }
            }
            catch (Exception)
            {
                // One end is gone; the other one follows below, unless the line is silent.
            }

            if (!m_isSilent)
                to.Close();
        }

        #endregion

        #region IDisposable

        public void Dispose()
        {
            m_listener.Stop();
            Cut();
        }

        #endregion

        #region Properties

        public int Port { get; }

        /// <summary>How much the line carries to the server in a second; as much as comes when zero.</summary>
        public int UploadBytesPerSecond { get; set; }

        #endregion
    }
}
