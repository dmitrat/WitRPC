using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OutWit.Common.Utils;
using OutWit.Communication.Exceptions;
using OutWit.Communication.Interfaces;
using OutWit.Communication.Messages;
using OutWit.Communication.Model;
using OutWit.Communication.Requests;
using OutWit.Communication.Responses;
using OutWit.Communication.Server.Authorization;
using OutWit.Communication.Server.Callbacks;
using OutWit.Communication.Server.Connections;
using OutWit.Communication.Server.Security;
using OutWit.Communication.Security;
using OutWit.Communication.Utils;

namespace OutWit.Communication.Server
{
    public class WitServer : IDisposable
    {
        #region Fields

        private readonly ConcurrentDictionary<Guid, ConnectionInfo> m_connections = new ();

        private readonly SemaphoreSlim m_processingLimit;

        private readonly CallbackDeliveryOptions m_callbackDelivery;

        private readonly ServerSecurityGate m_securityGate;

        private bool m_isDisposed;

        #endregion

        #region Constructors

        public WitServer(ITransportServerFactory transportFactory, IReadOnlyList<ISecureChannelServer> securityProviders,
            IAccessTokenValidator tokenValidator, IMessageSerializer parametersSerializer, IMessageSerializer messageSerializer,
            IRequestProcessor requestProcessor, IDiscoveryServer? discoveryServer,
            ILogger? logger, TimeSpan? timeout, string? name, string? description, int maxConcurrentRequests = int.MaxValue,
            TimeSpan? handshakeTimeout = null)
            : this(transportFactory, securityProviders, false, tokenValidator, parametersSerializer, messageSerializer, requestProcessor,
                discoveryServer, logger, timeout, name, description, maxConcurrentRequests, handshakeTimeout, null)
        {
        }

        /// <param name="callbackDelivery">How callbacks are delivered (targeting mode, per-connection
        /// bounds, overflow policy); null for the defaults, which reproduce the pre-3.2 behaviour.</param>
        public WitServer(ITransportServerFactory transportFactory, IReadOnlyList<ISecureChannelServer> securityProviders,
            IAccessTokenValidator tokenValidator, IMessageSerializer parametersSerializer, IMessageSerializer messageSerializer,
            IRequestProcessor requestProcessor, IDiscoveryServer? discoveryServer,
            ILogger? logger, TimeSpan? timeout, string? name, string? description, int maxConcurrentRequests,
            TimeSpan? handshakeTimeout, CallbackDeliveryOptions? callbackDelivery)
            : this(transportFactory, securityProviders, false, tokenValidator, parametersSerializer, messageSerializer, requestProcessor,
                discoveryServer, logger, timeout, name, description, maxConcurrentRequests, handshakeTimeout, callbackDelivery)
        {
        }

        /// <param name="transportFactory">Accepts the connections.</param>
        /// <param name="securityProviders">The secure-channel providers the server accepts, routed by id.</param>
        /// <param name="allowLegacyProtocol3">Whether 3.x clients are still accepted (PROTOCOL-4.md, section 5).</param>
        /// <param name="tokenValidator">Validates the clients' tokens.</param>
        /// <param name="parametersSerializer">Serializes call parameters.</param>
        /// <param name="messageSerializer">Serializes messages.</param>
        /// <param name="requestProcessor">Dispatches requests to the service.</param>
        /// <param name="discoveryServer">Announces the server, or null.</param>
        /// <param name="logger">The logger, or null.</param>
        /// <param name="timeout">The send timeout, or null.</param>
        /// <param name="name">The server's name, or null.</param>
        /// <param name="description">The server's description, or null.</param>
        /// <param name="maxConcurrentRequests">The most service methods run at once.</param>
        /// <param name="handshakeTimeout">How long a client has to finish the handshake.</param>
        /// <param name="callbackDelivery">How callbacks are delivered (targeting mode, per-connection
        /// bounds, overflow policy); null for the defaults, which reproduce the pre-3.2 behaviour.</param>
        public WitServer(ITransportServerFactory transportFactory, IReadOnlyList<ISecureChannelServer> securityProviders,
            bool allowLegacyProtocol3,
            IAccessTokenValidator tokenValidator, IMessageSerializer parametersSerializer, IMessageSerializer messageSerializer,
            IRequestProcessor requestProcessor, IDiscoveryServer? discoveryServer,
            ILogger? logger, TimeSpan? timeout, string? name, string? description, int maxConcurrentRequests,
            TimeSpan? handshakeTimeout, CallbackDeliveryOptions? callbackDelivery)
        {
            m_callbackDelivery = callbackDelivery ?? new CallbackDeliveryOptions();
            m_callbackDelivery.Validate();

            m_securityGate = new ServerSecurityGate(securityProviders, allowLegacyProtocol3, messageSerializer, logger);

            TransportFactory = transportFactory;
            ParametersSerializer = parametersSerializer;
            MessageSerializer = messageSerializer;
            TokenValidator = tokenValidator;
            RequestProcessor = requestProcessor;
            DiscoveryServer = discoveryServer;
            Logger = logger;
            Timeout = timeout;
            Name = name;
            Description = description;

            RequestProcessor.ResetSerializer(ParametersSerializer);

            HandshakeTimeout = handshakeTimeout;

            Id = Guid.NewGuid();
            m_processingLimit = new SemaphoreSlim(Math.Max(1, maxConcurrentRequests));

            InitEvents();
        }

        #endregion

        #region Initialization

        private void InitEvents()
        {
            TransportFactory.NewClientConnected += OnNewClientConnected;
            RequestProcessor.Callback += OnCallback;

            if(DiscoveryServer != null)
                DiscoveryServer.DiscoveryMessageRequested += OnDiscoveryMessageRequested;
        }

        private bool TryGetConnection(Guid client, out ConnectionInfo? connection)
        {
            if (m_connections.TryGetValue(client, out connection))
                return true;

            Logger?.LogWarning("Ignoring message for disconnected or unknown client {ClientId}", client);
            return false;
        }

        #endregion

        #region Functions

        public void StartWaitingForConnection()
        {
            TransportFactory.StartWaitingForConnection(Logger);
            if(DiscoveryServer == null)
                return;

            DiscoveryServer.Start();
            SendDiscoveryMessage(DiscoveryMessageType.Hello);

        }

        public void StopWaitingForConnection()
        {
            TransportFactory.StopWaitingForConnection();
            if (DiscoveryServer == null)
                return;

            SendDiscoveryMessage(DiscoveryMessageType.Goodbye);
            DiscoveryServer.Stop();
        }

        #endregion

        #region Handshake

        private WitMessage ProcessAuthorization(ConnectionInfo connection, WitMessage message)
        {
            if (message.Data == null)
                return message.With(x => x.Data = null);

            WitRequestAuthorization? request =
                MessageSerializer.Deserialize<WitRequestAuthorization>(message.Data);

            if (request == null || request.Token == null)
                return message.With(x => x.Data = null);

            try
            {
                // A validator that can name the principal does so once, here; the
                // connection keeps it for ConnectionContext.Principal. Any other
                // validator is used exactly as before.
                bool authorized;
                System.Security.Claims.ClaimsPrincipal? principal = null;

                if (TokenValidator is IConnectionAuthenticator authenticator)
                    authorized = authenticator.TryAuthenticate(request.Token, out principal);
                else
                    authorized = TokenValidator.IsAuthorizationTokenValid(request.Token);

                if (authorized)
                {
                    connection.Principal = principal;
                    connection.AuthorizedAtUtc = DateTimeOffset.UtcNow;
                    connection.State = ConnectionState.Authorized;
                }

                var response = new WitResponseAuthorization
                {
                    IsAuthorized = authorized,
                    Message = authorized ? "Authorized" : "Forbidden"
                };

                byte[] responseBytes = MessageSerializer.Serialize(response);

                return message.With(x => x.Data = responseBytes);
            }
            catch (Exception e)
            {
                Logger?.LogError(e, $"Error during authorization");
                return message.With(x => x.Data = null);
            }
        }

        #endregion

        #region Processing

        /// <summary>
        /// The snapshot a service sees as <see cref="ConnectionContext.Current"/> while it
        /// handles a request of <paramref name="connection"/>.
        /// </summary>
        private ConnectionContext CreateContext(ConnectionInfo connection)
        {
            return new ConnectionContext(connection.Id, Id, Name, TransportFactory.Options.Transport,
                connection.Principal, connection.AuthorizedAtUtc, connection.Security);
        }

        private async Task<WitMessage> ProcessMessage(ConnectionInfo connection, WitMessage message)
        {
            // Visible to the token validator, the processor and the service method
            // (and whatever they await or start); gone when this method completes.
            using var contextScope = ConnectionContext.BeginScope(CreateContext(connection));

            var request = message.Data.GetRequest(MessageSerializer);

            if (request != null && request.InvocationId != Guid.Empty &&
                connection.TryGetCachedResponse(request.InvocationId, out byte[]? cachedResponse))
            {
                // A retry of an invocation this connection already executed:
                // answer with the recorded result instead of running it again.
                Logger?.LogDebug("Answering duplicate invocation {InvocationId} from cache", request.InvocationId);
                return message.With(x => x.Data = cachedResponse);
            }

            WitResponse? response;
            if (request == null)
            {
                Logger?.LogError($"Request is empty");
                response = WitResponse.BadRequest("Request is empty");
            }

            else if (!TokenValidator.IsRequestTokenValid(request.Token))
            {
                Logger?.LogError($"Token is not valid");
                response = WitResponse.UnauthorizedRequest("Token is not valid");
            }
            else
            {
                await m_processingLimit.WaitAsync().ConfigureAwait(false);
                try
                {
                    response = await RequestProcessor.Process(request).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    // A service method that throws is a fault of that one call, not
                    // of the connection. Turn it into an error response so the caller
                    // gets an answer and the connection stays open for the next
                    // request, instead of the exception unwinding to the connection
                    // loop and closing it.
                    Logger?.LogError(e, "Request processor threw for method {MethodName}", request.MethodName);
                    response = WitResponse.InternalServerError($"Request processing failed: {e.Message}", e);
                }
                finally
                {
                    m_processingLimit.Release();
                }
            }

            byte[] responseBytes = MessageSerializer.Serialize(response!);

            if (request != null && request.InvocationId != Guid.Empty)
                connection.CacheResponse(request.InvocationId, responseBytes);

            return message.With(x => x.Data = responseBytes);
        }

        /// <summary>
        /// Seals an outgoing message with the connection's session. Handshake messages travel
        /// as they are; everything else needs an established session.
        /// </summary>
        private async Task<WitMessage> Encrypt(ConnectionInfo connection, WitMessage message)
        {
            if (message.Type == WitMessageType.Initialization)
                return message;

            var session = connection.Session
                          ?? throw new WitExceptionEncryption("No secure session to send this message with");

            var data = await session.SealAsync(message.Type, message.Id, message.Data, CancellationToken.None).ConfigureAwait(false);

            return message.With(x => x.Data = data);
        }

        /// <summary>
        /// Opens an incoming message with the connection's session; throws when it fails, and
        /// the caller closes the connection.
        /// </summary>
        private async Task<WitMessage> Decrypt(ConnectionInfo connection, WitMessage message)
        {
            var session = connection.Session
                          ?? throw new WitExceptionEncryption("A message arrived before the secure session");

            var data = await session.OpenAsync(message.Type, message.Id, message.Data, CancellationToken.None).ConfigureAwait(false);

            return message.With(x => x.Data = data);
        }

        #endregion

        #region Send

        /// <summary>
        /// Queues a response or a handshake reply on the connection's outbound queue and
        /// waits until the writer has put it on the wire (or failed to). Order on the wire
        /// is the order of enqueueing; callbacks share the same queue.
        /// </summary>
        private async Task SendMessageAsync(ConnectionInfo connection, WitMessage message)
        {
            var outbox = connection.Outbox;
            if (outbox == null)
            {
                await WriteMessageAsync(connection, message).ConfigureAwait(false);
                return;
            }

            await outbox.EnqueueResponse(message).ConfigureAwait(false);
        }

        /// <summary>
        /// The one place a frame is encrypted, serialized and written: called by the
        /// connection's outbound writer, one frame at a time, so the AEAD counter advances
        /// in wire order. A failure is the writer's to report; the exception propagates.
        /// </summary>
        private async Task WriteMessageAsync(ConnectionInfo connection, WitMessage message)
        {
            await connection.SendLock.WaitAsync().ConfigureAwait(false);
            try
            {
                var encryptedMessage = await Encrypt(connection, message).ConfigureAwait(false);
                var data = MessageSerializer.Serialize(encryptedMessage);
                await connection.Transport.SendBytesAsync(data).ConfigureAwait(false);
            }
            finally
            {
                connection.SendLock.Release();
            }
        }

        private void SendDiscoveryMessage(DiscoveryMessageType type)
        {
            DiscoveryServer?.SendDiscoveryMessage(ParametersSerializer.Serialize(GetMessage(type), Logger));
        }

        private DiscoveryMessage GetMessage(DiscoveryMessageType type)
        {
            return new DiscoveryMessage
            {
                ServiceId = Id,
                Timestamp = DateTimeOffset.UtcNow,
                Type = type,
                ServiceName = Name,
                ServiceDescription = Description,
                Transport = TransportFactory.Options.Transport,
                Data = TransportFactory.Options.Data
            };
        }

        private void CloseConnection(ConnectionInfo connection)
        {
            // Disposing the transport raises Disconnected, which removes and
            // disposes the connection. Stop taking inbound frames first.
            connection.CompleteInbound();
            connection.Transport.Dispose();
        }

        private void CloseConnection(ConnectionInfo connection, string reason)
        {
            Logger?.LogWarning("Closing the connection of client {ClientId}: {Reason}", connection.Id, reason);
            CloseConnection(connection);
        }

        #endregion

        #region Connection Loop

        private async Task ProcessConnectionAsync(ConnectionInfo connection)
        {
            try
            {
                while (await connection.Inbound.Reader.WaitToReadAsync().ConfigureAwait(false))
                {
                    while (connection.Inbound.Reader.TryRead(out byte[]? data))
                    {
                        if (!await ProcessFrameAsync(connection, data).ConfigureAwait(false))
                            return;
                    }
                }
            }
            catch (Exception e)
            {
                Logger?.LogError(e, "Connection loop failed for client {ClientId}", connection.Id);
                CloseConnection(connection);
            }
        }

        /// <summary>
        /// Handles one inbound frame in the connection's order. Returns
        /// <c>false</c> when the connection must stop being processed (it was
        /// closed for an out-of-order or rejected message).
        /// </summary>
        private async Task<bool> ProcessFrameAsync(ConnectionInfo connection, byte[] data)
        {
            WitMessage? message;
            try
            {
                message = MessageSerializer.Deserialize<WitMessage>(data);
            }
            catch (Exception e)
            {
                Logger?.LogWarning(e, "Failed to deserialize a frame from client {ClientId}", connection.Id);
                return true;
            }

            if (message == null || message.Type == WitMessageType.Unknown)
                return true;

            if (message.Type == WitMessageType.Initialization)
            {
                var (reply, close) = await m_securityGate.HandleAsync(connection, message).ConfigureAwait(false);

                if (reply != null)
                    await SendMessageAsync(connection, reply).ConfigureAwait(false);

                if (!close)
                    return true;

                CloseConnection(connection);
                return false;
            }

            if (!connection.IsInitialized)
            {
                CloseConnection(connection, $"{message.Type} before the secure session was established");
                return false;
            }

            WitMessage decrypted;
            try
            {
                decrypted = await Decrypt(connection, message).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                CloseConnection(connection, $"a record failed to open: {e.Message}");
                return false;
            }

            switch (message.Type)
            {
                case WitMessageType.Authorization:
                    if (connection.State != ConnectionState.Initialized)
                    {
                        Logger?.LogWarning("Out-of-order authorization from client {ClientId}; closing", connection.Id);
                        CloseConnection(connection);
                        return false;
                    }

                    WitMessage authorizationReply;
                    using (ConnectionContext.BeginScope(CreateContext(connection)))
                        authorizationReply = ProcessAuthorization(connection, decrypted);

                    await SendMessageAsync(connection, authorizationReply);

                    if (!connection.IsAuthorized)
                    {
                        Logger?.LogWarning("Authorization failed for client {ClientId}; closing", connection.Id);
                        CloseConnection(connection);
                        return false;
                    }

                    return true;

                case WitMessageType.Request:
                    if (!connection.IsAuthorized)
                    {
                        Logger?.LogWarning("Request before authorization from client {ClientId}; closing", connection.Id);
                        CloseConnection(connection);
                        return false;
                    }

                    var responseMessage = await ProcessMessage(connection, decrypted);
                    await SendMessageAsync(connection, responseMessage);
                    return true;

                default:
                    // Clients do not send callbacks; ignore anything else.
                    return true;
            }
        }

        #endregion

        #region Callbacks

        /// <summary>
        /// Delivers an event the service raised. The raise reaches this method on the
        /// raising thread, so the <see cref="CallbackScope"/> the service opened (if any)
        /// is still current: its target decides which connections get the callback,
        /// and it collects what happened to each. Without a scope the callback goes to
        /// every authorized connection, unless the server is
        /// <see cref="CallbackDeliveryMode.TargetedOnly"/>.
        /// </summary>
        private void OnCallback(WitRequest? request)
        {
            if (request == null || m_isDisposed)
                return;

            var scope = CallbackScope.CurrentScope;
            var target = scope?.Recipients ?? CallbackTarget.Broadcast;
            scope?.RecordRaise();

            if (target.IsBroadcast && m_callbackDelivery.Mode == CallbackDeliveryMode.TargetedOnly)
            {
                Logger?.LogError("Event {EventName} was raised without a target on a targeted-only server; not delivered", request.MethodName);
                scope?.Record(Id, Guid.Empty, CallbackDeliveryStatus.Refused, null);
                return;
            }

            byte[] callback;
            try
            {
                callback = MessageSerializer.Serialize(request);
            }
            catch (Exception e)
            {
                Logger?.LogError(e, "Failed to serialize callback");
                return;
            }

            if (target.IsBroadcast)
            {
                foreach (var connection in m_connections.Values)
                {
                    // Only clients that finished the handshake receive events.
                    if (connection.IsAuthorized)
                        DispatchCallback(connection, callback, scope);
                }

                return;
            }

            foreach (var connectionId in target.ConnectionIds)
            {
                if (!m_connections.TryGetValue(connectionId, out var connection))
                {
                    scope?.Record(Id, connectionId, CallbackDeliveryStatus.UnknownConnection, null);
                    continue;
                }

                if (!connection.IsAuthorized)
                {
                    scope?.Record(Id, connectionId, CallbackDeliveryStatus.NotAuthorized, null);
                    continue;
                }

                DispatchCallback(connection, callback, scope);
            }
        }

        private void DispatchCallback(ConnectionInfo connection, byte[] callback, CallbackScope? scope)
        {
            var message = new WitMessage
            {
                Id = connection.Id,
                Type = WitMessageType.Callback,
                Data = callback
            };

            var outbox = connection.Outbox;
            if (outbox == null)
            {
                scope?.Record(Id, connection.Id, CallbackDeliveryStatus.SendFailed, null);
                return;
            }

            // The queue enforces the per-connection bounds and the overflow policy;
            // the writer reports the send's outcome through the completion task.
            if (outbox.TryEnqueueCallback(message, out var completion, out var refusal))
                scope?.Record(Id, connection.Id, CallbackDeliveryStatus.Queued, completion);
            else
                scope?.Record(Id, connection.Id, refusal, null);
        }

        #endregion

        #region Event Handlers

        private void OnDataReceived(Guid sender, byte[] data)
        {
            if (!TryGetConnection(sender, out ConnectionInfo? connection) || connection == null)
                return;

            connection.Inbound.Writer.TryWrite(data);
        }

        private void OnDiscoveryMessageRequested(IDiscoveryServer sender)
        {
            SendDiscoveryMessage(DiscoveryMessageType.Heartbeat);
        }

        private void OnNewClientConnected(ITransportServer transport)
        {
            // Keep this fast and subscribe promptly: the transport is already
            // reading, and any work done before the Callback subscription is a
            // window in which a fast client's first frame is delivered to nobody.
            // The session is only built by the handshake, on the processing loop.
            var connection = new ConnectionInfo(transport);
            connection.AttachOutbox(new ConnectionOutbox(
                connection.Id,
                message => WriteMessageAsync(connection, message),
                m_callbackDelivery,
                Timeout,
                Logger,
                reason => CloseConnection(connection, reason)));

            if (!m_connections.TryAdd(transport.Id, connection))
            {
                connection.Dispose();
                return;
            }

            transport.Callback += OnDataReceived;
            transport.Disconnected += OnClientDisconnected;

            _ = ProcessConnectionAsync(connection);
            _ = EnforceHandshakeTimeoutAsync(connection);
        }

        private async Task EnforceHandshakeTimeoutAsync(ConnectionInfo connection)
        {
            if (HandshakeTimeout == null || HandshakeTimeout == TimeSpan.Zero)
                return;

            try
            {
                await Task.Delay(HandshakeTimeout.Value).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return;
            }

            if (m_isDisposed || connection.IsAuthorized)
                return;

            // Still connected but never authorized within the window: close it so
            // it cannot hold a slot open indefinitely.
            if (m_connections.TryGetValue(connection.Id, out var current) && ReferenceEquals(current, connection))
            {
                Logger?.LogWarning("Client {ClientId} did not finish the handshake in time; closing", connection.Id);
                CloseConnection(connection);
            }
        }

        private void OnClientDisconnected(Guid sender)
        {
            if (m_connections.TryRemove(sender, out ConnectionInfo? info) && info != null)
                info.Dispose();
        }

        #endregion

        #region IDisposable

        public void Dispose()
        {
            if (m_isDisposed)
                return;

            m_isDisposed = true;

            RequestProcessor.Callback -= OnCallback;

            if (DiscoveryServer != null)
                DiscoveryServer.DiscoveryMessageRequested -= OnDiscoveryMessageRequested;

            // The listener goes first and the subscription after it: a client accepted while the
            // listener stops still has to be known here, or nobody would ever close it.
            StopWaitingForConnection();
            TransportFactory.NewClientConnected -= OnNewClientConnected;

            foreach (var info in m_connections.Values)
            {
                info.Transport.Dispose();
                info.Dispose();
            }

            m_connections.Clear();

            TransportFactory.Dispose();

            if (DiscoveryServer != null)
            {
                DiscoveryServer.Dispose();
            }

            m_processingLimit.Dispose();
        }

        #endregion

        #region Services

        private IRequestProcessor RequestProcessor { get; }

        private ITransportServerFactory TransportFactory { get; }

        private IMessageSerializer ParametersSerializer { get; }

        private IMessageSerializer MessageSerializer { get; }

        private IAccessTokenValidator TokenValidator { get; }

        private IDiscoveryServer? DiscoveryServer { get; }

        private ILogger? Logger { get; }

        private TimeSpan? Timeout { get; }

        private TimeSpan? HandshakeTimeout { get; }

        public string? Name { get; }

        public string? Description { get; }

        public Guid Id { get; }

        public IServerOptions Options => TransportFactory.Options;

        /// <summary>
        /// The secure-channel providers this server accepts.
        /// </summary>
        public IReadOnlyList<ISecureChannelServer> SecurityProviders => m_securityGate.Providers;

        /// <summary>
        /// How this server delivers callbacks (see <see cref="CallbackDeliveryOptions"/>).
        /// </summary>
        public CallbackDeliveryOptions CallbackDelivery => m_callbackDelivery;

        /// <summary>
        /// Callbacks waiting in one connection's outbound queue; 0 for an unknown connection.
        /// For diagnostics and tests.
        /// </summary>
        /// <param name="connectionId">The connection.</param>
        /// <returns>The number of queued callbacks.</returns>
        public long GetPendingCallbacks(Guid connectionId)
        {
            return m_connections.TryGetValue(connectionId, out var connection) ? connection.PendingCallbacks : 0;
        }

        /// <summary>
        /// Connections that finished the handshake, for diagnostics and tests.
        /// </summary>
        public int AuthorizedConnectionCount
        {
            get
            {
                var count = 0;
                foreach (var connection in m_connections.Values)
                {
                    if (connection.IsAuthorized)
                        count++;
                }

                return count;
            }
        }

        #endregion
    }
}
