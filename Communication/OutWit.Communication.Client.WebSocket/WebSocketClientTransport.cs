using System;
using System.IO;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using OutWit.Communication.Exceptions;
using OutWit.Communication.Interfaces;

namespace OutWit.Communication.Client.WebSocket
{
    public class WebSocketClientTransport : ITransportClient
    {
        #region Constants

        // A peer that is there answers a close in one round trip; one that is gone never does.
        private static readonly TimeSpan CLOSE_LIMIT = TimeSpan.FromSeconds(5);

        #endregion

        #region Events

        public event TransportDataEventHandler Callback = delegate { };

        public event TransportEventHandler Disconnected = delegate { };

        #endregion

        #region Constructors

        public WebSocketClientTransport(WebSocketClientTransportOptions options)
        {
            if (string.IsNullOrEmpty(options.Url))
                throw new WitException($"Url cannot be null");

            if (options.BufferSize < 1024)
                throw new WitException($"Buffer size must be grater or equals 1024 bytes");

            Options = options;
            Address = $"{options.Url}";
        }

        #endregion

        #region ITransport

        public async Task<bool> ConnectAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            var client = new ClientWebSocket();
            KeepAlive(client);
            Client = client;

            try
            {
                if (string.IsNullOrEmpty(Options.Url))
                    return false;

                if(timeout == TimeSpan.Zero || timeout == TimeSpan.MaxValue)
                    await Client.ConnectAsync(new Uri(Options.Url),  cancellationToken);
                else 
                {
                    using var timeoutToken = new CancellationTokenSource(timeout);
                    await Client.ConnectAsync(new Uri(Options.Url), timeoutToken.Token);
                }

                // A new connection: its loss is reported once, whatever became of the one before.
                Interlocked.Exchange(ref m_disposed, 0);
                IsListening = true;

                _ = Task.Run(() => ListenForIncomingData(client));

                return true;
            }
            catch(Exception)
            {
                // After a loss Dispose has nothing left to do, so the failed socket goes here.
                client.Dispose();
                Dispose();
                return false;
            }
        }

        public async Task<bool> ConnectAsync(CancellationToken cancellationToken)
        {
            return await ConnectAsync(TimeSpan.Zero, cancellationToken);
        }

        public async Task SendBytesAsync(byte[] data)
        {
            // Said, not swallowed: a caller that is not told waits its whole timeout for an answer to
            // something that never left.
            if (Client == null || Client.State != WebSocketState.Open)
                throw new WitExceptionTransport("The WebSocket connection is not open");

            try
            {
                int chunkSize = Options.BufferSize;
                int offset = 0;

                while (offset < data.Length)
                {
                    int size = Math.Min(chunkSize, data.Length - offset);
                    bool isEndOfMessage = (offset + size) == data.Length;

                    await Client.SendAsync(
                        new ArraySegment<byte>(data, offset, size),
                        WebSocketMessageType.Binary,
                        isEndOfMessage, 
                        CancellationToken.None
                    );

                    offset += size;
                }
            }
            catch (IOException)
            {
                Dispose();
            }
        }

        public async Task Disconnect()
        {
            try
            {
                if (Client != null && Client.State == WebSocketState.Open)
                {
                    // The token cuts the connection when it runs out, so this ends on a dead line too.
                    using var limit = new CancellationTokenSource(CLOSE_LIMIT);
                    await Client.CloseAsync(WebSocketCloseStatus.NormalClosure, "Client disconnecting", limit.Token);
                }
            }
            catch (Exception)
            {
                // The peer may already be closing the socket — a clean close then
                // races and throws. Disposing below is all that is left to do.
            }

            Dispose();
        }

        #endregion

        #region Functions

        private void KeepAlive(ClientWebSocket client)
        {
            if (OperatingSystem.IsBrowser())
                return;

            client.Options.KeepAliveInterval = Options.KeepAliveInterval;
#if NET9_0_OR_GREATER
            client.Options.KeepAliveTimeout = Options.KeepAliveTimeout;
#endif
        }

        private async Task ListenForIncomingData(ClientWebSocket client)
        {
            var buffer = new byte[Options.BufferSize];
            using var memoryStream = new MemoryStream();

            try
            {
                while (IsListening && client.State == WebSocketState.Open)
                {
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await client.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);

                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            OnLost(client);
                            return;
                        }

                        memoryStream.Write(buffer, 0, result.Count);

                        if (memoryStream.Length > Options.MaxMessageSize)
                            throw new WitExceptionTransport($"Incoming message exceeds the {Options.MaxMessageSize} byte limit");

                    } while (!result.EndOfMessage);

                    byte[] data = memoryStream.ToArray();
                    memoryStream.SetLength(0);

                    if (data.Length == 0)
                        continue;

                    // Frames must reach the subscriber in read order -- the AEAD
                    // counter (and event ordering in general) depends on it. The
                    // subscriber only enqueues, so the read loop is not held up.
                    Callback(Id, data);
                }
            }
            catch (Exception)
            {
                OnLost(client);
            }
        }

        private void OnLost(ClientWebSocket client)
        {
            // A read loop that ends late must not take down the connection made after it.
            if (ReferenceEquals(Client, client))
                Dispose();
        }

        #endregion

        #region IDisposable

        private int m_disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref m_disposed, 1) != 0)
                return;

            IsListening = false;

            Client?.Dispose();

            Disconnected(Id);
        }

        #endregion

        #region Properties

        public Guid Id { get; }

        public string? Address { get; }

        private WebSocketClientTransportOptions Options { get; }

        private ClientWebSocket? Client { get; set; }

        private bool IsListening { get; set; }

        #endregion
    }
}
