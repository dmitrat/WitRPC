namespace OutWit.Communication.Security.Plain
{
    /// <summary>
    /// The server side of <c>plain</c>. Chosen with <c>WithoutEncryption()</c>; a client
    /// that asks for an encrypting provider is refused, never served in plaintext.
    /// </summary>
    public sealed class SecureChannelServerPlain : ISecureChannelServer
    {
        #region ISecureChannelServer

        /// <inheritdoc/>
        public IServerHandshake CreateHandshake()
        {
            return new ServerHandshakePlain();
        }

        /// <inheritdoc/>
        public string ProviderId => SecureChannelIds.PLAIN;

        /// <inheritdoc/>
        public bool IsEncrypted => false;

        #endregion
    }
}
