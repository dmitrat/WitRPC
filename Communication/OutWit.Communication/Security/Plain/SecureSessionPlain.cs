using System;
using System.Threading;
using System.Threading.Tasks;
using OutWit.Communication.Messages;
using OutWit.Communication.Model;

namespace OutWit.Communication.Security.Plain
{
    /// <summary>
    /// The session of the <c>plain</c> provider: data travels as it is. For trusted local
    /// IPC and tests, where both sides chose no protection on purpose.
    /// </summary>
    public sealed class SecureSessionPlain : ISecureSession
    {
        #region Constants

        private static readonly SessionSecurityInfo INFO = new()
        {
            ProviderId = SecureChannelIds.PLAIN,
            ProtocolVersion = WitProtocol.VERSION,
            IsEncrypted = false
        };

        #endregion

        #region ISecureSession

        /// <inheritdoc/>
        public ValueTask<byte[]?> SealAsync(WitMessageType type, Guid id, byte[]? data, CancellationToken cancellationToken)
        {
            return new ValueTask<byte[]?>(data);
        }

        /// <inheritdoc/>
        public ValueTask<byte[]?> OpenAsync(WitMessageType type, Guid id, byte[]? record, CancellationToken cancellationToken)
        {
            return new ValueTask<byte[]?>(record);
        }

        /// <inheritdoc/>
        public SessionSecurityInfo Info => INFO;

        #endregion

        #region IDisposable

        /// <inheritdoc/>
        public void Dispose()
        {
        }

        #endregion
    }
}
