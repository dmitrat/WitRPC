using OutWit.Common.Abstract;
using OutWit.Common.Values;

namespace OutWit.Communication.Security
{
    /// <summary>
    /// What a secure session negotiated, for logs, diagnostics and policy checks in
    /// application code. Never contains key material.
    /// </summary>
    public sealed class SessionSecurityInfo : ModelBase
    {
        #region Functions

        /// <inheritdoc/>
        public override string ToString()
        {
            string suite = string.IsNullOrEmpty(Suite) ? "" : $" {Suite}";
            string peer = IsPeerAuthenticated ? $", server {PeerIdentity}" : "";
            string legacy = IsLegacy ? ", legacy" : "";
            return $"{ProviderId}{suite}{peer}{legacy}";
        }

        #endregion

        #region ModelBase

        /// <inheritdoc/>
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            if (modelBase is not SessionSecurityInfo info)
                return false;

            return ProviderId.Is(info.ProviderId) &&
                   Suite.Is(info.Suite) &&
                   ProtocolVersion.Is(info.ProtocolVersion) &&
                   IsEncrypted.Is(info.IsEncrypted) &&
                   IsPeerAuthenticated.Is(info.IsPeerAuthenticated) &&
                   PeerIdentity.Is(info.PeerIdentity) &&
                   IsLegacy.Is(info.IsLegacy) &&
                   SessionId.Is(info.SessionId);
        }

        /// <inheritdoc/>
        public override SessionSecurityInfo Clone()
        {
            return new SessionSecurityInfo
            {
                ProviderId = ProviderId,
                Suite = Suite,
                ProtocolVersion = ProtocolVersion,
                IsEncrypted = IsEncrypted,
                IsPeerAuthenticated = IsPeerAuthenticated,
                PeerIdentity = PeerIdentity,
                IsLegacy = IsLegacy,
                SessionId = SessionId
            };
        }

        #endregion

        #region Properties

        /// <summary>The provider that established the session.</summary>
        public string ProviderId { get; init; } = "";

        /// <summary>The negotiated suite, e.g. <c>SecP384r1MLKEM1024</c>; empty when not applicable.</summary>
        public string Suite { get; init; } = "";

        /// <summary>The wire protocol version: 4, or 3 for a legacy session.</summary>
        public int ProtocolVersion { get; init; }

        /// <summary>Whether message data is encrypted and authenticated.</summary>
        public bool IsEncrypted { get; init; }

        /// <summary>
        /// Whether the client verified the server's identity against a pinned key. Always
        /// <c>false</c> on the server side, which does not authenticate clients here.
        /// </summary>
        public bool IsPeerAuthenticated { get; init; }

        /// <summary>The pin the server's identity matched, or empty.</summary>
        public string PeerIdentity { get; init; } = "";

        /// <summary>Whether this is a protocol-3 session accepted for compatibility.</summary>
        public bool IsLegacy { get; init; }

        /// <summary>A non-secret identifier of the session, the same on both sides; empty when not applicable.</summary>
        public string SessionId { get; init; } = "";

        #endregion
    }
}
