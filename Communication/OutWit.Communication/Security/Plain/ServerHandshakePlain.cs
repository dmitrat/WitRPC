using System;
using System.Threading;
using System.Threading.Tasks;

namespace OutWit.Communication.Security.Plain
{
    /// <summary>
    /// The server handshake of <c>plain</c>: answers an empty Hello with an empty body.
    /// </summary>
    public sealed class ServerHandshakePlain : IServerHandshake
    {
        #region IServerHandshake

        /// <inheritdoc/>
        public ValueTask<HandshakeStep> ProcessAsync(byte[] body, CancellationToken cancellationToken)
        {
            return new ValueTask<HandshakeStep>(body.Length == 0
                ? HandshakeStep.Complete(new SecureSessionPlain(), Array.Empty<byte>())
                : HandshakeStep.Fail("Unexpected body in the plain Hello"));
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
