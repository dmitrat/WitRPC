using System;
using System.Collections.Concurrent;
using System.Threading.Channels;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OutWit.Common.Utils;
using OutWit.Communication.Client.Reconnection;
using OutWit.Communication.Client.Security;
using OutWit.Communication.Exceptions;
using OutWit.Communication.Interfaces;
using OutWit.Communication.Messages;
using OutWit.Communication.Model;
using OutWit.Communication.Requests;
using OutWit.Communication.Resilience;
using OutWit.Communication.Security;
using OutWit.Communication.Responses;
using OutWit.Communication.Utils;

namespace OutWit.Communication.Client
{
    public class WitClient : IClient, IDisposable
    {
        #region Events

        public event ClientEventHandler CallbackReceived = delegate { };

        public event TransportEventHandler Disconnected = delegate { };

        /// <summary>
        /// Raised when a reconnection attempt is starting.
        /// </summary>
        public event ReconnectingEventHandler Reconnecting = delegate { };

        /// <summary>
        /// Raised when reconnection succeeds.
        /// </summary>
        public event ReconnectedEventHandler Reconnected = delegate { };

        /// <summary>
        /// Raised when all reconnection attempts have failed.
        /// </summary>
        public event ReconnectionFailedEventHandler ReconnectionFailed = delegate { };

        #endregion

        #region Fields

        private bool m_isDisposed;

        private ISecureSession? m_session;

        private readonly object m_stateLock = new();

        // Set when the transport reports a loss, cleared when it is asked for a connection: a loss that
        // comes while the handshake ends must not be followed by the state "Connected".
        private bool m_isLost;

        // Set by Disconnect, cleared by ConnectAsync: the end of a connection that was closed on purpose is
        // no loss to come back from.
        private bool m_isClosing;

        // The number of the connection attempt that was begun last.
        private int m_attempt;

        // What the transport brought, in order. A null stands where a connection was lost: what came before
        // it is read first, because a server that refuses says so and closes at once.
        private readonly Channel<byte[]?> m_inbound = Channel.CreateUnbounded<byte[]?>(
            new UnboundedChannelOptions { SingleReader = true });

        // The lost connections whose place in the queue above is not reached yet, the oldest first.
        private readonly ConcurrentQueue<LostConnection> m_lost = new();

        #endregion

        #region Constructors

        public WitClient(ITransportClient transport, ISecureChannelClient security, IAccessTokenProvider tokenProvider,
            IMessageSerializer parametersSerializer, IMessageSerializer messageSerializer, ILogger? logger, TimeSpan? timeout)
            : this(transport, security, tokenProvider, parametersSerializer, messageSerializer, 
                new ReconnectionOptions(), new RetryOptions(), logger, timeout)
        {
        }

        public WitClient(ITransportClient transport, ISecureChannelClient security, IAccessTokenProvider tokenProvider,
            IMessageSerializer parametersSerializer, IMessageSerializer messageSerializer, 
            ReconnectionOptions reconnectionOptions, ILogger? logger, TimeSpan? timeout)
            : this(transport, security, tokenProvider, parametersSerializer, messageSerializer, 
                reconnectionOptions, new RetryOptions(), logger, timeout)
        {
        }

        public WitClient(ITransportClient transport, ISecureChannelClient security, IAccessTokenProvider tokenProvider,
            IMessageSerializer parametersSerializer, IMessageSerializer messageSerializer, 
            ReconnectionOptions reconnectionOptions, RetryOptions retryOptions, ILogger? logger, TimeSpan? timeout)
        {
            Transport = transport;
            ParametersSerializer = parametersSerializer;
            MessageSerializer = messageSerializer;
            Security = security;
            TokenProvider = tokenProvider;
            ReconnectionOptions = reconnectionOptions;
            RetryOptions = retryOptions;
            Logger = logger;

            Timeout = timeout;

            SendLock = new SemaphoreSlim(1, 1);
            ReconnectionCts = new CancellationTokenSource();
            RetryPolicy = new RetryPolicy(retryOptions, logger);

            IsInitialized = false;
            IsAuthorized = false;
            ConnectionState = ReconnectionState.Disconnected;
            
            InitDefaults();
            InitEvents();

            _ = Task.Run(ProcessInboundAsync);
        }

        #endregion

        #region Initialization

        private void InitDefaults()
        {
            
        }

        private void InitEvents()
        {
            Transport.Callback += OnDataReceived;
            Transport.Disconnected += OnServerDisconnected;
        }

        private async Task<bool> ProcessInitialization(TimeSpan timeout, CancellationToken cancellationToken)
        {
            if (IsInitialized)
                return true;

            Logger?.LogDebug("Starting the {Provider} handshake", Security.ProviderId);

            ISecureSession? session;
            try
            {
                session = await ClientHandshakeRunner.RunAsync(Security,
                    (message, wait) => SendMessageAsync(message, wait, cancellationToken), PostMessageAsync,
                    MessageSerializer, timeout, Logger).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                Logger?.LogError(e, "Secure-channel handshake failed");
                return false;
            }

            if (session == null)
                return false;

            // The last answer of the handshake may be read after the connection was lost.
            if (!TryKeep(() => { ResetSession(session); IsInitialized = true; }))
            {
                session.Dispose();
                Logger?.LogError("The connection was lost at the end of the secure-channel handshake");
                return false;
            }

            Logger?.LogDebug("Secure channel established: {Security}", session.Info);
            return true;
        }

        private async Task<bool> ProcessAuthorization(TimeSpan timeout, CancellationToken cancellationToken)
        {
            if (IsAuthorized)
                return true;

            Logger?.LogDebug("Starting authorization");

            WitMessage requestMessage = new()
            {
                Id = Guid.NewGuid(),
                Type = WitMessageType.Authorization,
                Data = MessageSerializer.Serialize(new WitRequestAuthorization
                {
                    Token = await TokenProvider.GetToken().WaitAsync(cancellationToken)
                })
            };

            WitMessage? responseMessage;
            try
            {
                responseMessage = await SendMessageAsync(requestMessage, timeout, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                Logger?.LogError(e, "Authorization request failed");
                return false;
            }

            if (responseMessage == null || responseMessage.Data == null)
            {
                Logger?.LogError("Failed to authorize");
                return false;
            }

            WitResponseAuthorization? response =
                MessageSerializer.Deserialize<WitResponseAuthorization>(responseMessage.Data);

            if (response == null)
            {
                Logger?.LogError("Failed to authorize");
                return false;
            }

            if (!response.IsAuthorized)
            {
                Logger?.LogError($"Failed to authorize, {response.Message}");
                return false;
            }

            if (!TryKeep(() => IsAuthorized = true))
            {
                Logger?.LogError("The connection was lost at the end of the authorization");
                return false;
            }

            Logger?.LogDebug($"Authorization completed");
            return true;
        }

        #endregion

        #region Functions

        public override string ToString()
        {
            return $"IsInitialized: {IsInitialized}, IsAuthorized: {IsAuthorized}, State: {ConnectionState}";
        }

        /// <summary>
        /// Connects to the server: the connection itself, the handshake and the authorization.
        /// </summary>
        /// <param name="timeout">How long to wait for the connection, and for each answer of the server after it.</param>
        /// <param name="cancellationToken">Ends the attempt at any of its steps and closes the connection.</param>
        /// <returns>True when the client is connected; false when it is not, a cancelled attempt included.</returns>
        public async Task<bool> ConnectAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            ConnectionTimeout = timeout;

            lock (m_stateLock)
                m_isClosing = false;

            return await TryConnectAsync(timeout, cancellationToken) && TryBeConnected();
        }

        private async Task<bool> TryConnectAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            int attempt;
            lock (m_stateLock)
            {
                m_isLost = false;
                attempt = ++m_attempt;
            }

            bool isReady;
            try
            {
                isReady = await Transport.ConnectAsync(timeout, cancellationToken)
                          && await ProcessInitialization(timeout, cancellationToken)
                          && await ProcessAuthorization(timeout, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                isReady = false;
            }

            if (!cancellationToken.IsCancellationRequested)
                return isReady;

            Logger?.LogDebug("The connection attempt was cancelled");

            // Cut, not closed: a close waits for the server's answer, and nobody waits for this connection.
            // The transport may hold the connection of a later attempt already, which is not this one's to cut.
            bool isLatest;
            lock (m_stateLock)
                isLatest = attempt == m_attempt;

            if (isLatest)
                Transport.Dispose();

            return false;
        }

        /// <summary>
        /// Notes a step of the handshake, unless the connection it was made on is lost by now: the next
        /// connection would take the step for its own.
        /// </summary>
        private bool TryKeep(Action step)
        {
            lock (m_stateLock)
            {
                if (m_isLost)
                    return false;

                step();
                return true;
            }
        }

        /// <summary>
        /// Ends a handshake that came through. The connection may be gone again by now, or closed by
        /// its owner; the transport has reported that and will not report it once more.
        /// </summary>
        private bool TryBeConnected()
        {
            lock (m_stateLock)
            {
                if (m_isLost || m_isClosing)
                    return false;

                ConnectionState = ReconnectionState.Connected;
                return true;
            }
        }

        public async Task<bool> ReconnectAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            lock (m_stateLock)
                m_isClosing = true;

            // A cancelled token does not wait for the server to answer the close.
            await using (cancellationToken.Register(() => Transport.Dispose()))
                await Disconnect();

            await Task.Delay(500, cancellationToken);

            return await ConnectAsync(timeout, cancellationToken);
        }

        public async Task Disconnect()
        {
            lock (m_stateLock)
                m_isClosing = true;

            // Cancel any ongoing reconnection
            await StopReconnectionAsync();

            await Transport.Disconnect();

            IsInitialized = false;
            IsAuthorized = false;
            ResetSession(null);
            ConnectionState = ReconnectionState.Disconnected;
        }

        /// <summary>
        /// Stops any ongoing reconnection attempts.
        /// </summary>
        public async Task StopReconnectionAsync()
        {
            if (ConnectionState == ReconnectionState.Reconnecting)
            {
                ReconnectionCts.Cancel();
                ReconnectionCts = new CancellationTokenSource();
            }
        }

        public async Task<WitResponse> SendRequest(WitRequest? request)
        {
            if (request == null)
            {
                Logger?.LogError("Failed to send request: empty request");
                return WitResponse.BadRequest($"Empty request");
            }

            // One id for the logical call: every retry attempt below carries it,
            // so the server can recognise a duplicate and answer from its cache.
            if (request.InvocationId == Guid.Empty)
                request.InvocationId = Guid.NewGuid();

            async Task<WitResponse> SendOnceAsync()
            {
                request.Token = await TokenProvider.GetToken();

                var messageRequest = new WitMessage
                {
                    Id = Guid.NewGuid(),
                    Type = WitMessageType.Request,
                    Data = MessageSerializer.Serialize(request)
                };

                WitMessage? messageResponse = null;

                try
                {
                    messageResponse = await SendMessageAsync(messageRequest);
                }
                catch (TimeoutException)
                {
                    Logger?.LogError("Request {MessageId} timed out", messageRequest.Id);
                    return WitResponse.Timeout("No response arrived within the configured timeout");
                }
                catch (Exception e)
                {
                    Logger?.LogError(e, "Failed to receive response");
                    return WitResponse.TransportError("Failed to receive response", e);
                }

                try
                {
                    return (messageResponse?.Data).GetResponse(MessageSerializer);
                }
                catch (Exception e)
                {
                    Logger?.LogError(e, "Failed to parse response");
                    return WitResponse.TransportError("Failed to parse response", e);
                }
            }

            // Retry re-executes the method, so it is reserved for methods the
            // consumer has declared idempotent (or an explicit retry-everything
            // opt-in). Anything else gets exactly one attempt.
            if (RetryOptions.Enabled &&
                (RetryOptions.RetryAllMethods || RetryOptions.IdempotentMethods.Contains(request.MethodName)))
            {
                return await RetryPolicy.ExecuteAsync(SendOnceAsync);
            }

            return await SendOnceAsync();
        }

        private async Task<WitMessage?> SendMessageAsync(WitMessage message, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        {
            timeout ??= Timeout;

            // Register the wait BEFORE sending, keyed by this message's id, so a
            // response that comes back before the send call even returns — a real
            // possibility on the in-process and MMF transports — is matched, not
            // dropped. Several requests may be in flight at once; each is matched
            // to its own response by id.
            var pending = new TaskCompletionSource<WitMessage?>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!PendingRequests.TryAdd(message.Id, pending))
            {
                Logger?.LogError("Duplicate message id {MessageId}", message.Id);
                return null;
            }

            try
            {
                // Sealing and sending stay under one lock: the AEAD counter
                // demands that messages hit the wire in the order they were
                // sealed, so encrypt-then-send must be atomic per message. The
                // response wait below is outside the lock -- requests still
                // overlap on the wire's turnaround.
                await SendLock.WaitAsync();
                try
                {
                    var encryptedMessage = await Encrypt(message);
                    byte[] data = MessageSerializer.Serialize(encryptedMessage);
                    await Transport.SendBytesAsync(data);
                }
                finally
                {
                    SendLock.Release();
                }


                if (timeout != null && timeout != TimeSpan.Zero)
                    return await pending.Task.WaitAsync(timeout.Value, cancellationToken);

                return await pending.Task.WaitAsync(cancellationToken);
            }
            finally
            {
                PendingRequests.TryRemove(message.Id, out _);
            }
        }

        /// <summary>
        /// Sends a handshake message that expects no reply, in order with everything else.
        /// </summary>
        private async Task PostMessageAsync(WitMessage message)
        {
            await SendLock.WaitAsync();
            try
            {
                var encryptedMessage = await Encrypt(message);
                await Transport.SendBytesAsync(MessageSerializer.Serialize(encryptedMessage));
            }
            finally
            {
                SendLock.Release();
            }
        }

        /// <summary>
        /// Seals an outgoing message with the session. Handshake messages travel as they are;
        /// nothing else leaves before the session exists.
        /// </summary>
        private async Task<WitMessage> Encrypt(WitMessage message)
        {
            if (message.Type == WitMessageType.Initialization)
                return message;

            var session = m_session ?? throw new WitExceptionEncryption("The secure channel is not established");

            var data = await session.SealAsync(message.Type, message.Id, message.Data, CancellationToken.None);

            return message.With(x => x.Data = data);
        }

        private async Task<WitMessage> Decrypt(WitMessage message, ISecureSession session)
        {
            var data = await session.OpenAsync(message.Type, message.Id, message.Data, CancellationToken.None);

            return message.With(x => x.Data = data);
        }

        private void ResetSession(ISecureSession? session)
        {
            var previous = Interlocked.Exchange(ref m_session, session);
            previous?.Dispose();
        }

        #endregion

        #region Reconnection

        private async Task StartReconnectionAsync()
        {
            if (!ReconnectionOptions.Enabled || !ReconnectionOptions.ReconnectOnDisconnect)
            {
                ConnectionState = ReconnectionState.Disconnected;
                return;
            }

            CancellationToken token;
            lock (m_stateLock)
            {
                if (m_isClosing || ConnectionState == ReconnectionState.Reconnecting)
                    return;

                ConnectionState = ReconnectionState.Reconnecting;
                token = ReconnectionCts.Token;
            }

            Logger?.LogInformation("Starting automatic reconnection");

            Exception? lastException = null;
            var attempt = 0;

            while (!token.IsCancellationRequested)
            {
                attempt++;

                if (ReconnectionOptions.MaxAttempts > 0 && attempt > ReconnectionOptions.MaxAttempts)
                {
                    Logger?.LogError($"Reconnection failed after {ReconnectionOptions.MaxAttempts} attempts");
                    ConnectionState = ReconnectionState.Failed;
                    ReconnectionOptions.OnReconnectionFailed?.Invoke(lastException);
                    ReconnectionFailed(this, lastException);
                    return;
                }

                var delay = ReconnectionOptions.GetDelayForAttempt(attempt);
                Logger?.LogDebug($"Reconnection attempt {attempt}, waiting {delay}");

                ReconnectionOptions.OnReconnecting?.Invoke(attempt, delay);
                Reconnecting(this, attempt, delay);

                try
                {
                    await Task.Delay(delay, token);

                    // Reset state before reconnecting: a new connection gets a new session.
                    IsInitialized = false;
                    IsAuthorized = false;
                    ResetSession(null);

                    var timeout = ConnectionTimeout ?? TimeSpan.FromSeconds(30);
                    
                    // Stopped while the attempt was under way, it is cancelled and leaves no connection.
                    if (await TryConnectAsync(timeout, token) && TryBeConnected())
                    {
                        Logger?.LogInformation($"Reconnection successful after {attempt} attempts");
                        ReconnectionOptions.OnReconnected?.Invoke();
                        Reconnected(this);
                        return;
                    }
                }
                catch (OperationCanceledException)
                {
                    Logger?.LogDebug("Reconnection cancelled");
                    ConnectionState = ReconnectionState.Disconnected;
                    return;
                }
                catch (Exception ex)
                {
                    lastException = ex;
                    Logger?.LogWarning(ex, $"Reconnection attempt {attempt} failed");
                }
            }

            ConnectionState = ReconnectionState.Disconnected;
        }

        #endregion

        #region Event Handlers

        private async Task OnMessageReceived(WitMessage? message)
        {
            if (message == null)
            {
                Logger?.LogWarning("Ignoring empty incoming message");
                return;
            }

            if (message.Type == WitMessageType.Unknown)
                return;

            if (message.Type == WitMessageType.Initialization && IsInitialized)
            {
                Logger?.LogError("Wrong initialization request");
                throw new WitException($"Wrong initialization request");
            }

            if (message.Type == WitMessageType.Authorization && IsAuthorized)
            {
                Logger?.LogError("Wrong authorization request");
                throw new WitException($"Wrong authorization request");
            }

            WitMessage decryptedMessage;
            if (message.Type == WitMessageType.Initialization)
                decryptedMessage = message;
            else
            {
                // In this order: a loss is noted before the session is taken away. What stands in the queue
                // before a lost connection's end was sealed for that connection.
                var session = m_session;
                if (m_lost.TryPeek(out var lost))
                    session = lost.Session;

                if (session == null)
                {
                    Logger?.LogWarning("Dropping a {MessageType} message that arrived without a secure session", message.Type);
                    return;
                }

                try
                {
                    decryptedMessage = await Decrypt(message, session);
                }
                catch (Exception e)
                {
                    // A record that does not open is terminal: the session cannot be trusted
                    // any further, so the connection goes, and reconnection starts afresh.
                    Logger?.LogError(e, "A message from the server failed to open; closing the connection");
                    if (Interlocked.CompareExchange(ref m_session, null, session) != session)
                        return;

                    session.Dispose();
                    _ = Transport.Disconnect();
                    return;
                }
            }

            if (message.Type == WitMessageType.Callback)
            {
                var callbackRequest = decryptedMessage.Data.GetRequest(MessageSerializer);

                // Decryption stayed on the loop (ordered); the user's handlers
                // run off it, so an event handler that calls back into this
                // client cannot deadlock against its own inbound processing.
                _ = Task.Run(() => CallbackReceived(callbackRequest));
            }

            else if (PendingRequests.TryGetValue(decryptedMessage.Id, out var pending))
                pending.TrySetResult(decryptedMessage);

            else
                Logger?.LogWarning("Dropping a response with no waiting request: {MessageId}", decryptedMessage.Id);
        }

        private void OnDataReceived(Guid sender, byte[] data)
        {
            if (data == null || data.Length == 0)
            {
                Logger?.LogWarning("Ignoring empty incoming payload from transport {TransportId}", sender);
                return;
            }

            // Inbound frames are processed by one loop, in arrival order: the
            // AEAD counter demands it, and it is what keeps a response from
            // being decrypted before the callback sent just ahead of it.
            m_inbound.Writer.TryWrite(data);
        }

        private async Task ProcessInboundAsync()
        {
            while (await m_inbound.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                while (m_inbound.Reader.TryRead(out byte[]? data))
                {
                    if (data != null)
                        await ProcessInboundFrameAsync(data);
                    else
                        EndLostConnection();
                }
            }
        }

        /// <summary>
        /// Takes the session away and marks in the queue where the connection ended. The calls in flight
        /// fail when the loop comes to that place, so an answer that arrived before the end is still read.
        /// </summary>
        private void MarkLostConnection()
        {
            var lost = new LostConnection(m_session);
            m_lost.Enqueue(lost);
            Interlocked.CompareExchange(ref m_session, null, lost.Session);

            // After the session: a call that could still be sealed is in the list already.
            lost.Pending = PendingRequests.Values.ToArray();

            if (!m_inbound.Writer.TryWrite(null))
                EndLostConnection();
        }

        private void EndLostConnection()
        {
            if (m_lost.TryDequeue(out var lost))
                lost.End();
        }

        private async Task ProcessInboundFrameAsync(byte[] data)
        {
            try
            {
                var message = MessageSerializer.Deserialize<WitMessage>(data);
                if (message == null)
                {
                    Logger?.LogWarning("Ignoring incoming payload that could not be deserialized into a message");
                    return;
                }

                await OnMessageReceived(message);
            }
            catch (Exception e)
            {
                Logger?.LogWarning(e, "Failed to process incoming payload");
            }
        }

        private async void OnServerDisconnected(Guid sender)
        {
            bool isToComeBack;
            lock (m_stateLock)
            {
                m_isLost = true;
                isToComeBack = ConnectionState == ReconnectionState.Connected && !m_isClosing
                               && ReconnectionOptions.Enabled && ReconnectionOptions.ReconnectOnDisconnect;
            }

            IsInitialized = false;
            IsAuthorized = false;

            // The responses to anything still in flight died with the connection, but for those that are here
            // and not read yet; the rest of the calls fail rather than wait forever.
            MarkLostConnection();

            Disconnected(sender);

            // Start reconnection if was connected and auto-reconnect is enabled
            if (isToComeBack)
            {
                await StartReconnectionAsync();
            }
            else if (ConnectionState != ReconnectionState.Reconnecting)
            {
                // A loss in the middle of a reconnection leaves the state to the reconnection, which goes
                // on: under "Disconnected" nobody could stop it.
                ConnectionState = ReconnectionState.Disconnected;
            }
        }

        #endregion

        #region IDisposable

        public void Dispose()
        {
            if (m_isDisposed)
                return;

            m_isDisposed = true;

            ReconnectionCts?.Cancel();
            ReconnectionCts?.Dispose();

            m_inbound.Writer.TryComplete();

            foreach (var pending in PendingRequests.Values)
                pending.TrySetException(new WitExceptionTransport("The client was disposed before a response arrived"));
            PendingRequests.Clear();

            SendLock?.Dispose();
            ResetSession(null);
            Transport?.Dispose();
        }

        #endregion


        #region Properties

        private TimeSpan? Timeout { get; }

        private TimeSpan? ConnectionTimeout { get; set; }

        private ConcurrentDictionary<Guid, TaskCompletionSource<WitMessage?>> PendingRequests { get; } = new();

        private SemaphoreSlim SendLock { get; }

        private CancellationTokenSource ReconnectionCts { get; set; }

        public bool IsInitialized { get; private set; }

        public bool IsAuthorized { get; private set; }

        /// <summary>
        /// Gets the current connection/reconnection state.
        /// </summary>
        public ReconnectionState ConnectionState { get; private set; }

        /// <summary>
        /// What the current secure session negotiated (provider, suite, whether the server's
        /// identity was verified); null while not connected.
        /// </summary>
        public SessionSecurityInfo? SecurityInfo => m_session?.Info;

        #endregion

        #region Services

        private ITransportClient Transport { get; }

        public IMessageSerializer ParametersSerializer { get; }
        
        public IMessageSerializer MessageSerializer { get; }

        /// <summary>
        /// The secure-channel provider this client uses.
        /// </summary>
        public ISecureChannelClient Security { get; }

        private IAccessTokenProvider TokenProvider { get; }

        private ReconnectionOptions ReconnectionOptions { get; }

        private RetryOptions RetryOptions { get; }

        private RetryPolicy RetryPolicy { get; }

        private ILogger? Logger { get; }

        #endregion
    }

    #region Delegates

    public delegate void ReconnectingEventHandler(WitClient sender, int attempt, TimeSpan delay);
    public delegate void ReconnectedEventHandler(WitClient sender);
    public delegate void ReconnectionFailedEventHandler(WitClient sender, Exception? lastException);

    #endregion
}
