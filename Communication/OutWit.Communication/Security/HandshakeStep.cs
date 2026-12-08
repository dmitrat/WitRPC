using System;

namespace OutWit.Communication.Security
{
    /// <summary>
    /// The outcome of one handshake step: a body to send (and whether the sender waits for a
    /// reply to it), the finished session, or a failure. A step can both send a body and
    /// carry the session, as the client's last step does in <c>pq-hybrid</c>.
    /// </summary>
    public sealed class HandshakeStep
    {
        #region Constructors

        private HandshakeStep(byte[]? send, bool expectsReply, ISecureSession? session, string? failure)
        {
            Send = send;
            ExpectsReply = expectsReply;
            Session = session;
            Failure = failure;
        }

        #endregion

        #region Functions

        /// <summary>
        /// A body to send; the handshake is not finished yet.
        /// </summary>
        /// <param name="body">The body.</param>
        /// <param name="expectsReply">Whether the sender waits for a reply. Ignored on the server.</param>
        /// <returns>The step.</returns>
        public static HandshakeStep Reply(byte[] body, bool expectsReply = true)
        {
            return new HandshakeStep(body ?? throw new ArgumentNullException(nameof(body)), expectsReply, null, null);
        }

        /// <summary>
        /// The handshake is finished; optionally with a last body that expects no reply.
        /// </summary>
        /// <param name="session">The established session.</param>
        /// <param name="finalBody">A last body to send before the session is used, or null.</param>
        /// <returns>The step.</returns>
        public static HandshakeStep Complete(ISecureSession session, byte[]? finalBody = null)
        {
            return new HandshakeStep(finalBody, false, session ?? throw new ArgumentNullException(nameof(session)), null);
        }

        /// <summary>
        /// The handshake failed.
        /// </summary>
        /// <param name="reason">Diagnostic text, without secret material.</param>
        /// <returns>The step.</returns>
        public static HandshakeStep Fail(string reason)
        {
            return new HandshakeStep(null, false, null, reason);
        }

        #endregion

        #region Properties

        /// <summary>The body to send, or null.</summary>
        public byte[]? Send { get; }

        /// <summary>Whether the client waits for a reply to <see cref="Send"/>.</summary>
        public bool ExpectsReply { get; }

        /// <summary>The finished session, or null while the handshake continues.</summary>
        public ISecureSession? Session { get; }

        /// <summary>Why the handshake failed, or null.</summary>
        public string? Failure { get; }

        #endregion
    }
}
