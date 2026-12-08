namespace OutWit.Communication.Security.Pq
{
    /// <summary>
    /// The hybrid key-exchange suites of <c>pq-hybrid</c>. The values are the TLS 1.3
    /// NamedGroup code points of RFC 10024, and the shares and shared secrets are laid out
    /// exactly as there (PROTOCOL-4.md, section 3.1).
    /// </summary>
    public enum PqSuite : ushort
    {
        /// <summary>ECDH on P-384 together with ML-KEM-1024. The default.</summary>
        SecP384r1MLKEM1024 = 0x11ED,

        /// <summary>X25519 together with ML-KEM-768. Smaller and faster.</summary>
        X25519MLKEM768 = 0x11EC
    }
}
