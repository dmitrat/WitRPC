using System;
using System.Threading;
using System.Threading.Tasks;
using OutWit.Communication.Messages;
using OutWit.Communication.Security.Aead;

namespace OutWit.Communication.Security.Pq
{
    /// <summary>
    /// An established <c>pq-hybrid</c> session: one record protector per direction.
    /// </summary>
    internal sealed class SecureSessionPq : ISecureSession
    {
        #region Fields

        private readonly PqRecordProtector m_send;

        private readonly PqRecordProtector m_receive;

        #endregion

        #region Constructors

        public SecureSessionPq(IAeadBackend backend, PqTrafficKeys keys, bool isClient, SessionSecurityInfo info)
        {
            var clientToServer = new PqRecordProtector(backend.CreateKey(keys.ClientKey), keys.ClientIv,
                PqRecordProtector.DIRECTION_CLIENT_TO_SERVER);
            var serverToClient = new PqRecordProtector(backend.CreateKey(keys.ServerKey), keys.ServerIv,
                PqRecordProtector.DIRECTION_SERVER_TO_CLIENT);

            m_send = isClient ? clientToServer : serverToClient;
            m_receive = isClient ? serverToClient : clientToServer;

            keys.Clear();
            Info = info;
        }

        #endregion

        #region ISecureSession

        /// <inheritdoc/>
        public async ValueTask<byte[]?> SealAsync(WitMessageType type, Guid id, byte[]? data, CancellationToken cancellationToken)
        {
            return await m_send.SealAsync(type, id, data).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public ValueTask<byte[]?> OpenAsync(WitMessageType type, Guid id, byte[]? record, CancellationToken cancellationToken)
        {
            return m_receive.OpenAsync(type, id, record);
        }

        /// <inheritdoc/>
        public SessionSecurityInfo Info { get; }

        #endregion

        #region IDisposable

        /// <inheritdoc/>
        public void Dispose()
        {
            m_send.Dispose();
            m_receive.Dispose();
        }

        #endregion
    }
}
