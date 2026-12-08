using System;

namespace OutWit.Communication.Security.Pq
{
    /// <summary>
    /// The output of the key schedule: one key and IV per direction, and the session id.
    /// </summary>
    internal sealed class PqTrafficKeys
    {
        #region Constructors

        public PqTrafficKeys(byte[] clientKey, byte[] clientIv, byte[] serverKey, byte[] serverIv, byte[] sessionId)
        {
            ClientKey = clientKey;
            ClientIv = clientIv;
            ServerKey = serverKey;
            ServerIv = serverIv;
            SessionId = sessionId;
        }

        #endregion

        #region Functions

        public void Clear()
        {
            Array.Clear(ClientKey, 0, ClientKey.Length);
            Array.Clear(ServerKey, 0, ServerKey.Length);
        }

        #endregion

        #region Properties

        public byte[] ClientKey { get; }

        public byte[] ClientIv { get; }

        public byte[] ServerKey { get; }

        public byte[] ServerIv { get; }

        public byte[] SessionId { get; }

        #endregion
    }
}
