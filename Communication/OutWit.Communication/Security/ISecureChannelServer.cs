namespace OutWit.Communication.Security
{
    /// <summary>
    /// The server side of a secure-channel provider. A server may accept several; it routes
    /// each client's Hello to the one whose <see cref="ProviderId"/> it names.
    /// </summary>
    public interface ISecureChannelServer
    {
        /// <summary>
        /// Creates the handshake state for one connection epoch.
        /// </summary>
        /// <returns>A new handshake; the caller disposes it.</returns>
        IServerHandshake CreateHandshake();

        /// <summary>
        /// The provider id this server-side provider answers to.
        /// </summary>
        string ProviderId { get; }

        /// <summary>
        /// Whether sessions of this provider protect traffic. A server that accepts only
        /// providers for which this is <c>false</c> is a plaintext server.
        /// </summary>
        bool IsEncrypted { get; }
    }
}
