using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using OutWit.Communication.Exceptions;
using OutWit.Communication.Interfaces;
using OutWit.Communication.Utils;

namespace OutWit.Communication.Client.Tcp
{
    public abstract class TcpClientTransportBase<TOptions> : ITransportClient
        where TOptions : TcpClientTransportOptions
    {
        #region Events

        public event TransportDataEventHandler Callback = delegate { };

        public event TransportEventHandler Disconnected = delegate { };

        #endregion

        #region Constructors

        protected TcpClientTransportBase(TOptions options)
        {
            Options = options;
            Address = $"{options.Host}:{options.Port}";
            Id = Guid.NewGuid();
        }

        #endregion

        #region ITransport

        protected abstract Stream CreateStream();

        public async Task<bool> ConnectAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            // Latency over throughput: RPC frames are small and must not wait
            // for the Nagle timer or the peer's delayed ACK.
            var client = new TcpClient { NoDelay = true };
            Client = client;

            try
            {
                if (string.IsNullOrEmpty(Options.Host) || Options.Port == null)
                    return false;

                await client.ConnectAsync(Options.Host, Options.Port.Value, cancellationToken);

                // A TLS handshake knows no token; the closed socket ends it.
                Stream stream;
                using (cancellationToken.Register(client.Dispose))
                    stream = CreateStream();

                cancellationToken.ThrowIfCancellationRequested();
                Stream = stream;

                // A new connection: its loss is reported once, whatever became of the one before.
                Interlocked.Exchange(ref m_disposed, 0);
                IsListening = true;

                _ = Task.Run(() => ListenForIncomingData(client, stream));
                return true;
            }
            catch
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
            if (Stream == null)
                return;

            try
            {
                // One write per frame: a separate write for the four-byte prefix
                // and another for the payload is the write-write-read pattern
                // Nagle and delayed ACK punish with a ~200 ms stall per message.
                var frame = new byte[sizeof(int) + data.Length];
                BitConverter.TryWriteBytes(frame, data.Length);
                data.CopyTo(frame, sizeof(int));

                await Stream.WriteAsync(frame);
            }
            catch (IOException)
            {
                Dispose();
            }
        }

        public async Task Disconnect()
        {
            Dispose();
        }

        #endregion

        #region Functions

        private async Task ListenForIncomingData(TcpClient client, Stream stream)
        {
            var lengthBuffer = new byte[sizeof(int)];

            try
            {
                while (IsListening && client.Connected)
                {
                    byte[]? dataBuffer = await StreamFrameReader.ReadFrameAsync(stream, lengthBuffer, Options.MaxMessageSize);
                    if (dataBuffer == null)
                        throw new WitExceptionTransport($"Server disconnected");

                    // Frames must reach the subscriber in read order -- the AEAD
                    // counter (and event ordering in general) depends on it. The
                    // subscriber only enqueues, so the read loop is not held up.
                    Callback(Id, dataBuffer);
                }
            }
            catch (Exception)
            {
                OnLost(client);
            }
        }

        private void OnLost(TcpClient client)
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

            Stream?.Dispose();
            Client?.Close();

            Disconnected(Id);
        }

        #endregion

        #region Properties

        public Guid Id { get; }

        public string? Address { get; }

        protected TOptions Options { get; }

        protected TcpClient? Client { get; set; }

        private Stream? Stream { get; set; }

        private bool IsListening { get; set; }

        #endregion
    }
}
