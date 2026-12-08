namespace OutWit.Communication.Security.Aead
{
    /// <summary>
    /// An AES-256-GCM implementation a session protects records with: the platform's
    /// <c>AesGcm</c>, a managed one for runtimes without it, or Web Crypto in a browser.
    /// Every backend produces the same bytes, so peers may use different ones.
    /// </summary>
    public interface IAeadBackend
    {
        /// <summary>
        /// Prepares a key for sealing and opening.
        /// </summary>
        /// <param name="key">A 32-byte AES-256 key. The backend keeps its own copy.</param>
        /// <returns>The key object; the caller disposes it.</returns>
        IAeadKey CreateKey(byte[] key);

        /// <summary>
        /// A short name for diagnostics, e.g. <c>AesGcm</c>.
        /// </summary>
        string Name { get; }
    }
}
