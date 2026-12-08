using System;

namespace OutWit.Communication.Security.Pq
{
    /// <summary>
    /// The server side of <c>pq-hybrid</c>, WitRPC's default encryption (PROTOCOL-4.md,
    /// section 3).
    /// </summary>
    public sealed class SecureChannelServerPq : ISecureChannelServer
    {
        #region Constructors

        /// <summary>
        /// Creates the provider with default options.
        /// </summary>
        public SecureChannelServerPq()
            : this(new PqServerOptions())
        {
        }

        /// <summary>
        /// Creates the provider.
        /// </summary>
        /// <param name="options">The options; validated here.</param>
        public SecureChannelServerPq(PqServerOptions options)
        {
            Options = options ?? throw new ArgumentNullException(nameof(options));
            Options.Validate();
        }

        #endregion

        #region ISecureChannelServer

        /// <inheritdoc/>
        public IServerHandshake CreateHandshake()
        {
            return new ServerHandshakePq(Options);
        }

        /// <inheritdoc/>
        public string ProviderId => SecureChannelIds.PQ_HYBRID;

        /// <inheritdoc/>
        public bool IsEncrypted => true;

        #endregion

        #region Properties

        /// <summary>The options this provider was created with.</summary>
        public PqServerOptions Options { get; }

        #endregion
    }
}
