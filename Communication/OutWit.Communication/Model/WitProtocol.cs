namespace OutWit.Communication.Model
{
    /// <summary>
    /// The wire protocol version this build speaks. Exchanged during
    /// initialization: the client states its version, and a server that speaks a
    /// different one refuses the handshake with a readable error instead of a
    /// decode failure. Bump only with a coordinated release of both ends.
    /// </summary>
    public static class WitProtocol
    {
        public const int VERSION = 4;

        /// <summary>
        /// The protocol a 4.x server can still accept, only when legacy acceptance is
        /// enabled explicitly (PROTOCOL-4.md, section 5).
        /// </summary>
        public const int LEGACY_VERSION = 3;
    }
}
