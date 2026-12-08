namespace OutWit.Communication.Security
{
    /// <summary>
    /// The role of a handshake frame (PROTOCOL-4.md, section 2.1).
    /// </summary>
    public enum HandshakeFrameKind : byte
    {
        /// <summary>The client's first frame; names the provider.</summary>
        Hello = 1,

        /// <summary>Every later frame of the same provider, in either direction.</summary>
        Continue = 2,

        /// <summary>The server ends the handshake and says why.</summary>
        Refusal = 3
    }
}
