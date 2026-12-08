using System;
using System.Threading;
using System.Threading.Tasks;

namespace OutWit.Communication.Security.Plain
{
    /// <summary>
    /// The client handshake of <c>plain</c>: an empty Hello, an empty reply, done.
    /// </summary>
    public sealed class ClientHandshakePlain : IClientHandshake
    {
        #region IClientHandshake

        /// <inheritdoc/>
        public HandshakeStep Start()
        {
            return HandshakeStep.Reply(Array.Empty<byte>());
        }

        /// <inheritdoc/>
        public ValueTask<HandshakeStep> ProcessAsync(byte[] body, CancellationToken cancellationToken)
        {
            return new ValueTask<HandshakeStep>(body.Length == 0
                ? HandshakeStep.Complete(new SecureSessionPlain())
                : HandshakeStep.Fail("Unexpected body in the plain handshake reply"));
        }

        #endregion

        #region IDisposable

        /// <inheritdoc/>
        public void Dispose()
        {
        }

        #endregion
    }
}
