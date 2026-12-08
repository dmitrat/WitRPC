namespace OutWit.Communication.Security.Plain
{
    /// <summary>
    /// The client side of <c>plain</c>. Chosen with <c>WithoutEncryption()</c>; the server
    /// must be configured the same way, or it refuses.
    /// </summary>
    public sealed class SecureChannelClientPlain : ISecureChannelClient
    {
        #region ISecureChannelClient

        /// <inheritdoc/>
        public IClientHandshake CreateHandshake()
        {
            return new ClientHandshakePlain();
        }

        /// <inheritdoc/>
        public string ProviderId => SecureChannelIds.PLAIN;

        #endregion
    }
}
