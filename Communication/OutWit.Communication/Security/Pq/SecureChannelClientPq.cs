using System;

namespace OutWit.Communication.Security.Pq
{
    /// <summary>
    /// The client side of <c>pq-hybrid</c>, WitRPC's default encryption: a hybrid
    /// post-quantum key exchange and AES-256-GCM records (PROTOCOL-4.md, section 3).
    /// </summary>
    public sealed class SecureChannelClientPq : ISecureChannelClient
    {
        #region Constructors

        /// <summary>
        /// Creates the provider with default options.
        /// </summary>
        public SecureChannelClientPq()
            : this(new PqClientOptions())
        {
        }

        /// <summary>
        /// Creates the provider.
        /// </summary>
        /// <param name="options">The options; validated here.</param>
        public SecureChannelClientPq(PqClientOptions options)
        {
            Options = options ?? throw new ArgumentNullException(nameof(options));
            Options.Validate();
        }

        #endregion

        #region ISecureChannelClient

        /// <inheritdoc/>
        public IClientHandshake CreateHandshake()
        {
            return new ClientHandshakePq(Options);
        }

        /// <inheritdoc/>
        public string ProviderId => SecureChannelIds.PQ_HYBRID;

        #endregion

        #region Properties

        /// <summary>The options this provider was created with.</summary>
        public PqClientOptions Options { get; }

        #endregion
    }
}
