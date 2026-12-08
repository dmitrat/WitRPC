namespace OutWit.Communication.Security
{
    /// <summary>
    /// The client side of a secure-channel provider: one per client configuration. It makes
    /// a fresh <see cref="IClientHandshake"/> for every connection attempt, so no ephemeral
    /// key or counter ever crosses from one connection to the next.
    /// </summary>
    public interface ISecureChannelClient
    {
        /// <summary>
        /// Creates the handshake state for one connection attempt.
        /// </summary>
        /// <returns>A new handshake; the caller disposes it.</returns>
        IClientHandshake CreateHandshake();

        /// <summary>
        /// The provider id sent in the Hello frame (see <see cref="SecureChannelIds"/>).
        /// </summary>
        string ProviderId { get; }
    }
}
