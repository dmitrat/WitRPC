using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OutWit.Communication.Interfaces;

namespace OutWit.Communication.Server.Pipes
{
    public class NamedPipeServerTransportFactory : ITransportServerFactory
    {
        #region Constants

        private static readonly TimeSpan FIRST_RETRY_DELAY = TimeSpan.FromMilliseconds(10);

        private static readonly TimeSpan LONGEST_RETRY_DELAY = TimeSpan.FromSeconds(1);

        #endregion

        #region Events

        public event TransportFactoryEventHandler NewClientConnected = delegate { };

        private readonly HashSet<Guid> m_clients = new HashSet<Guid>();

        private readonly object m_syncRoot = new();

        #endregion

        #region Constructors

        public NamedPipeServerTransportFactory(NamedPipeServerTransportOptions options)
        {
            Options = options;
            WaitForConnectionSlot = new Semaphore(Options.MaxNumberOfClients, Options.MaxNumberOfClients);
        }

        #endregion

        #region Functions

        public void StartWaitingForConnection(ILogger? logger)
        {
            lock (m_syncRoot)
            {
                if (IsDisposed)
                    throw new ObjectDisposedException(nameof(NamedPipeServerTransportFactory));

                if (CancellationTokenSource != null)
                    throw new InvalidOperationException("Pipe listener is already running");

                CancellationTokenSource = new CancellationTokenSource();
                AcceptLoopTask = Task.Run(() => AcceptLoopAsync(logger, CancellationTokenSource.Token));
            }
        }

        public void StopWaitingForConnection()
        {
            CancellationTokenSource? cancellationTokenSource;
            Task? acceptLoopTask;

            lock (m_syncRoot)
            {
                cancellationTokenSource = CancellationTokenSource;
                acceptLoopTask = AcceptLoopTask;

                CancellationTokenSource = null;
                AcceptLoopTask = null;
            }

            if (cancellationTokenSource == null && acceptLoopTask == null)
                return;

            try
            {
                cancellationTokenSource?.Cancel(false);
            }
            catch (ObjectDisposedException)
            {
            }

            try
            {
                acceptLoopTask?.GetAwaiter().GetResult();
            }
            catch (Exception)
            {
            }

            cancellationTokenSource?.Dispose();
        }

        private async Task AcceptLoopAsync(ILogger? logger, CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (WaitHandle.WaitAny(new WaitHandle[] { cancellationToken.WaitHandle, WaitForConnectionSlot! }) == 0)
                    return;

                var transport = await CreateTransportAsync(logger, cancellationToken);
                if (transport == null)
                    return;

                if (await transport.InitializeConnectionAsync(cancellationToken))
                {
                    lock (m_syncRoot)
                        m_clients.Add(transport.Id);

                    transport.Disconnected += OnTransportDisconnected;
                    NewClientConnected(transport);
                }
                else
                {
                    transport.Dispose();
                    WaitForConnectionSlot?.Release();
                }
            }
        }

        /// <summary>
        /// Makes the next instance of the pipe. The system frees the instance of a client that left a
        /// moment after its handle was disposed, so with every place taken a quick reconnect finds
        /// "all pipe instances are busy" here. That ended the accept loop, and no client could connect
        /// any more; the place is ours, so it is tried again until it is there.
        /// </summary>
        /// <returns>The transport, or null when the server stops.</returns>
        private async Task<NamedPipeServerTransport?> CreateTransportAsync(ILogger? logger, CancellationToken cancellationToken)
        {
            var delay = FIRST_RETRY_DELAY;
            var isTold = false;

            while (true)
            {
                try
                {
                    return new NamedPipeServerTransport(Options);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // A place that stays taken is another program's pipe: worth one line, not one a second.
                    if (!isTold && delay >= LONGEST_RETRY_DELAY)
                    {
                        isTold = true;
                        logger?.LogWarning(e, "The pipe {PipeName} takes no further client: the system has no free instance of it. Trying again every second", Options.PipeName);
                    }
                }

                try
                {
                    await Task.Delay(delay, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return null;
                }

                delay = delay * 2 < LONGEST_RETRY_DELAY ? delay * 2 : LONGEST_RETRY_DELAY;
            }
        }

        #endregion

        #region Event Handlers

        private void OnTransportDisconnected(Guid sender)
        {
            bool removed;
            lock (m_syncRoot)
                removed = m_clients.Remove(sender);

            if (removed)
                WaitForConnectionSlot?.Release();
        }

        #endregion

        #region Properties

        IServerOptions ITransportServerFactory.Options => Options;

        private NamedPipeServerTransportOptions Options { get; }

        private Semaphore? WaitForConnectionSlot { get; }

        private CancellationTokenSource? CancellationTokenSource { get; set; }

        private Task? AcceptLoopTask { get; set; }

        private bool IsDisposed { get; set; }

        #endregion

        #region IDisposable

        public void Dispose()
        {
            if (IsDisposed)
                return;

            IsDisposed = true;
            StopWaitingForConnection();
            WaitForConnectionSlot?.Dispose();
        }

        #endregion

    }
}
