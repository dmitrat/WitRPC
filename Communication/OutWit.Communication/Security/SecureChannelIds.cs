namespace OutWit.Communication.Security
{
    /// <summary>
    /// Provider ids reserved by WitRPC (PROTOCOL-4.md, section 1). A custom provider
    /// picks its own id, reverse-DNS style.
    /// </summary>
    public static class SecureChannelIds
    {
        #region Constants

        /// <summary>The hybrid post-quantum provider, WitRPC's default encryption.</summary>
        public const string PQ_HYBRID = "pq-hybrid";

        /// <summary>No protection; configured explicitly on both sides.</summary>
        public const string PLAIN = "plain";

        /// <summary>Protocol 3 accepted by a 4.x server during a migration window.</summary>
        public const string LEGACY_3 = "legacy-3";

        #endregion
    }
}
