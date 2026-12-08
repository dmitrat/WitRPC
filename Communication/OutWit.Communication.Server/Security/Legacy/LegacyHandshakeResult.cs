using OutWit.Communication.Security;

namespace OutWit.Communication.Server.Security.Legacy
{
    /// <summary>
    /// What the server answers a protocol-3 initialization with, and the session when it was
    /// accepted. A null session means the client was refused and the connection closes once
    /// the reply is sent.
    /// </summary>
    internal sealed class LegacyHandshakeResult
    {
        #region Constructors

        public LegacyHandshakeResult(byte[] reply, ISecureSession? session, string? refusal)
        {
            Reply = reply;
            Session = session;
            Refusal = refusal;
        }

        #endregion

        #region Properties

        public byte[] Reply { get; }

        public ISecureSession? Session { get; }

        public string? Refusal { get; }

        #endregion
    }
}
