using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OutWit.Communication.Exceptions;
using OutWit.Communication.Interfaces;
using OutWit.Communication.Messages;
using OutWit.Communication.Responses;
using OutWit.Communication.Security;

namespace OutWit.Communication.Client.Security
{
    /// <summary>
    /// Drives a client handshake over the client's own messages (PROTOCOL-4.md, section 2.2):
    /// it frames each step of the provider, sends it, matches the server's reply, and stops
    /// at the first refusal, malformed reply or failed step. It never retries with another
    /// provider or protocol: a failure is the end of the connection attempt.
    /// </summary>
    internal static class ClientHandshakeRunner
    {
        #region Functions

        /// <summary>
        /// Runs one handshake.
        /// </summary>
        /// <param name="provider">The client's provider.</param>
        /// <param name="exchange">Sends a message and returns the reply with the same id.</param>
        /// <param name="post">Sends a message that expects no reply.</param>
        /// <param name="serializer">The message serializer, to read a protocol-3 refusal.</param>
        /// <param name="timeout">How long to wait for each reply.</param>
        /// <param name="logger">The logger, or null.</param>
        /// <returns>The session, or null when the handshake failed (the reason is logged).</returns>
        public static async Task<ISecureSession?> RunAsync(ISecureChannelClient provider,
            Func<WitMessage, TimeSpan?, Task<WitMessage?>> exchange, Func<WitMessage, Task> post,
            IMessageSerializer serializer, TimeSpan? timeout, ILogger? logger)
        {
            using var handshake = provider.CreateHandshake();

            var step = handshake.Start();
            var kind = HandshakeFrameKind.Hello;

            while (true)
            {
                if (step.Failure != null)
                {
                    logger?.LogError("Secure-channel handshake ({Provider}) failed: {Reason}", provider.ProviderId, step.Failure);
                    return null;
                }

                if (step.Send != null)
                {
                    var message = new WitMessage
                    {
                        Id = Guid.NewGuid(),
                        Type = WitMessageType.Initialization,
                        Data = new HandshakeFrame(kind, provider.ProviderId, step.Send).Encode()
                    };

                    kind = HandshakeFrameKind.Continue;

                    if (step.Session == null && step.ExpectsReply)
                    {
                        var reply = await exchange(message, timeout).ConfigureAwait(false);

                        byte[]? body = ReadReply(reply, provider.ProviderId, serializer, logger);
                        if (body == null)
                            return null;

                        step = await handshake.ProcessAsync(body, CancellationToken.None).ConfigureAwait(false);
                        continue;
                    }

                    await post(message).ConfigureAwait(false);
                }

                if (step.Session != null)
                    return step.Session;

                logger?.LogError("Secure-channel provider {Provider} stopped without a session", provider.ProviderId);
                return null;
            }
        }

        #endregion

        #region Tools

        private static byte[]? ReadReply(WitMessage? reply, string provider, IMessageSerializer serializer, ILogger? logger)
        {
            byte[]? data = reply?.Data;
            if (data == null || data.Length == 0)
            {
                logger?.LogError("The server sent no handshake reply");
                return null;
            }

            if (!HandshakeFrame.HasMagic(data))
            {
                ReportProtocol3(data, serializer, logger);
                return null;
            }

            HandshakeFrame frame;
            try
            {
                frame = HandshakeFrame.Decode(data);
            }
            catch (WitExceptionHandshake e)
            {
                logger?.LogError("The server's handshake reply is malformed: {Reason}", e.Message);
                return null;
            }

            if (frame.Kind == HandshakeFrameKind.Refusal)
            {
                string reason;
                try
                {
                    reason = HandshakeRefusal.Decode(frame.Body).ToString();
                }
                catch (WitExceptionHandshake)
                {
                    reason = "no readable reason";
                }

                logger?.LogError("The server refused the secure channel: {Reason}", reason);
                return null;
            }

            if (frame.Kind != HandshakeFrameKind.Continue || frame.Provider != provider)
            {
                logger?.LogError("The server answered with an unexpected handshake frame");
                return null;
            }

            return frame.Body;
        }

        private static void ReportProtocol3(byte[] data, IMessageSerializer serializer, ILogger? logger)
        {
            string? reason = null;
            try
            {
                reason = serializer.Deserialize<WitResponseInitialization>(data)?.ErrorMessage;
            }
            catch (Exception)
            {
                // Not even a readable protocol-3 refusal.
            }

            logger?.LogError(
                "The server speaks WitRPC protocol 3 and cannot serve a 4.x client; update the server{Reason}",
                reason == null ? "" : $" (it said: {reason})");
        }

        #endregion
    }
}
