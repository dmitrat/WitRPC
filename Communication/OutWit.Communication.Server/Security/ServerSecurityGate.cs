using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OutWit.Common.Utils;
using OutWit.Communication.Exceptions;
using OutWit.Communication.Interfaces;
using OutWit.Communication.Messages;
using OutWit.Communication.Security;
using OutWit.Communication.Server.Connections;
using OutWit.Communication.Server.Security.Legacy;

namespace OutWit.Communication.Server.Security
{
    /// <summary>
    /// Everything the server does with <c>Initialization</c> messages (PROTOCOL-4.md,
    /// section 2): it routes a Hello to the provider it names, drives that provider's
    /// handshake, refuses what it does not accept, hands protocol-3 clients to
    /// <c>legacy-3</c> when that is enabled, and installs the session on the connection.
    /// </summary>
    internal sealed class ServerSecurityGate
    {
        #region Constants

        private const int MAX_HANDSHAKE_FRAMES = 8;

        #endregion

        #region Fields

        private readonly IReadOnlyList<ISecureChannelServer> m_providers;

        private readonly bool m_allowLegacyProtocol3;

        private readonly IMessageSerializer m_serializer;

        private readonly ILogger? m_logger;

        #endregion

        #region Constructors

        public ServerSecurityGate(IReadOnlyList<ISecureChannelServer> providers, bool allowLegacyProtocol3,
            IMessageSerializer serializer, ILogger? logger)
        {
            if (providers.Count == 0)
                throw new ArgumentException("A server needs at least one secure-channel provider", nameof(providers));

            foreach (var provider in providers)
            {
                if (!HandshakeFrame.IsValidProvider(provider.ProviderId) ||
                    provider.ProviderId.StartsWith("legacy-", StringComparison.Ordinal))
                    throw new ArgumentException($"'{provider.ProviderId}' is not a usable provider id", nameof(providers));
            }

            if (providers.Select(provider => provider.ProviderId).Distinct().Count() != providers.Count)
                throw new ArgumentException("Two providers share an id", nameof(providers));

            m_providers = providers;
            m_allowLegacyProtocol3 = allowLegacyProtocol3;
            m_serializer = serializer;
            m_logger = logger;

            AcceptsEncrypted = providers.Any(provider => provider.IsEncrypted);
            AcceptsPlain = providers.Any(provider => !provider.IsEncrypted);
        }

        #endregion

        #region Functions

        /// <summary>
        /// Handles one <c>Initialization</c> message of <paramref name="connection"/>.
        /// </summary>
        /// <returns>The reply to send (or null), and whether to close the connection after it.</returns>
        public async Task<(WitMessage? Reply, bool Close)> HandleAsync(ConnectionInfo connection, WitMessage message)
        {
            if (connection.IsInitialized)
            {
                if (!connection.CanReinitialize)
                    return Close(connection, "initialization after the session was established");

                // A new epoch: nothing of the old session survives into the new one.
                connection.Reinitialize();
            }

            byte[]? data = message.Data;
            if (data == null || data.Length == 0)
                return Close(connection, "empty initialization");

            if (!HandshakeFrame.HasMagic(data))
                return HandleProtocol3(connection, message, data);

            HandshakeFrame frame;
            try
            {
                frame = HandshakeFrame.Decode(data);
            }
            catch (WitExceptionHandshake e)
            {
                return Close(connection, e.Message);
            }

            if (++connection.HandshakeFrames > MAX_HANDSHAKE_FRAMES)
                return Close(connection, "too many handshake frames");

            if (connection.State == ConnectionState.Connected)
            {
                if (frame.Kind != HandshakeFrameKind.Hello)
                    return Close(connection, "the handshake did not start with a Hello");

                var provider = m_providers.FirstOrDefault(candidate => candidate.ProviderId == frame.Provider);
                if (provider == null)
                    return Refuse(connection, message, frame.Provider, $"Provider '{frame.Provider}' is not accepted");

                connection.BeginHandshake(provider.ProviderId, provider.CreateHandshake());
            }
            else if (frame.Kind != HandshakeFrameKind.Continue || frame.Provider != connection.HandshakeProvider)
                return Close(connection, "unexpected handshake frame");

            HandshakeStep step;
            try
            {
                step = await connection.Handshake!.ProcessAsync(frame.Body, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                m_logger?.LogWarning(e, "Handshake provider {Provider} threw for client {ClientId}", frame.Provider, connection.Id);
                step = HandshakeStep.Fail("Handshake failed");
            }

            if (step.Failure != null)
                return Refuse(connection, message, frame.Provider, step.Failure);

            WitMessage? reply = step.Send == null
                ? null
                : message.With(x => x.Data = new HandshakeFrame(HandshakeFrameKind.Continue, frame.Provider, step.Send).Encode());

            if (step.Session != null)
            {
                connection.Establish(step.Session);
                m_logger?.LogDebug("Client {ClientId} established a secure session: {Security}", connection.Id, step.Session.Info);
            }

            return (reply, false);
        }

        #endregion

        #region Tools

        private (WitMessage? Reply, bool Close) HandleProtocol3(ConnectionInfo connection, WitMessage message, byte[] data)
        {
            if (connection.State != ConnectionState.Connected)
                return Close(connection, "a protocol-3 initialization in the middle of a handshake");

            var result = m_allowLegacyProtocol3
                ? LegacyProtocol3Handshake.Accept(data, m_serializer, AcceptsEncrypted, AcceptsPlain)
                : LegacyProtocol3Handshake.RefuseUpgrade(data, m_serializer);

            var reply = message.With(x => x.Data = result.Reply);

            if (result.Session == null)
            {
                m_logger?.LogWarning("Refusing protocol-3 client {ClientId}: {Reason}", connection.Id, result.Refusal);
                return (reply, true);
            }

            connection.Establish(result.Session);
            m_logger?.LogInformation("Client {ClientId} connected with legacy protocol 3", connection.Id);

            return (reply, false);
        }

        private (WitMessage? Reply, bool Close) Refuse(ConnectionInfo connection, WitMessage message, string provider, string reason)
        {
            m_logger?.LogWarning("Refusing the handshake of client {ClientId}: {Reason}", connection.Id, reason);

            var refusal = new HandshakeRefusal(reason, m_providers.Select(candidate => candidate.ProviderId).ToList());
            var frame = new HandshakeFrame(HandshakeFrameKind.Refusal, provider, refusal.Encode());

            return (message.With(x => x.Data = frame.Encode()), true);
        }

        private (WitMessage? Reply, bool Close) Close(ConnectionInfo connection, string reason)
        {
            m_logger?.LogWarning("Closing client {ClientId} during the handshake: {Reason}", connection.Id, reason);
            return (null, true);
        }

        #endregion

        #region Properties

        /// <summary>Whether any accepted provider encrypts.</summary>
        public bool AcceptsEncrypted { get; }

        /// <summary>Whether any accepted provider leaves traffic unprotected.</summary>
        public bool AcceptsPlain { get; }

        /// <summary>The providers this server accepts.</summary>
        public IReadOnlyList<ISecureChannelServer> Providers => m_providers;

        #endregion
    }
}
