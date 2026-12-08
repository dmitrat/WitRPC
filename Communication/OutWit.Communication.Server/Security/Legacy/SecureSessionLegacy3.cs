using System;
using System.Threading;
using System.Threading.Tasks;
using OutWit.Communication.Messages;
using OutWit.Communication.Model;
using OutWit.Communication.Security;

namespace OutWit.Communication.Server.Security.Legacy
{
    /// <summary>
    /// A protocol-3 session accepted by a 4.x server: the 3.x record format (AES-256-GCM with
    /// the protocol-3 associated data, or no protection for a 3.x client configured without
    /// encryption). As in 3.x, a message with null data travels as it is.
    /// </summary>
    internal sealed class SecureSessionLegacy3 : ISecureSession
    {
        #region Fields

        private readonly LegacyAeadCipher? m_send;

        private readonly LegacyAeadCipher? m_receive;

        #endregion

        #region Constructors

        private SecureSessionLegacy3(LegacyAeadCipher? send, LegacyAeadCipher? receive)
        {
            m_send = send;
            m_receive = receive;

            Info = new SessionSecurityInfo
            {
                ProviderId = SecureChannelIds.LEGACY_3,
                Suite = send == null ? "" : "RSA-2048-OAEP+AES-256-GCM",
                ProtocolVersion = WitProtocol.LEGACY_VERSION,
                IsEncrypted = send != null,
                IsLegacy = true
            };
        }

        #endregion

        #region Functions

        public static SecureSessionLegacy3 Encrypted(byte[] masterKey, byte[] salt)
        {
            var (clientToServer, serverToClient) = LegacyAeadCipher.DeriveKeys(masterKey, salt);

            return new SecureSessionLegacy3(
                new LegacyAeadCipher(serverToClient, LegacyAeadCipher.DIRECTION_SERVER_TO_CLIENT),
                new LegacyAeadCipher(clientToServer, LegacyAeadCipher.DIRECTION_CLIENT_TO_SERVER));
        }

        public static SecureSessionLegacy3 Plain()
        {
            return new SecureSessionLegacy3(null, null);
        }

        #endregion

        #region ISecureSession

        public ValueTask<byte[]?> SealAsync(WitMessageType type, Guid id, byte[]? data, CancellationToken cancellationToken)
        {
            if (data == null || m_send == null)
                return new ValueTask<byte[]?>(data);

            return new ValueTask<byte[]?>(m_send.Seal(data));
        }

        public ValueTask<byte[]?> OpenAsync(WitMessageType type, Guid id, byte[]? record, CancellationToken cancellationToken)
        {
            if (record == null || m_receive == null)
                return new ValueTask<byte[]?>(record);

            return new ValueTask<byte[]?>(m_receive.Open(record));
        }

        public SessionSecurityInfo Info { get; }

        #endregion

        #region IDisposable

        public void Dispose()
        {
            m_send?.Dispose();
            m_receive?.Dispose();
        }

        #endregion
    }
}
