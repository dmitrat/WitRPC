namespace OutWit.Communication.Security.Aead
{
    /// <summary>
    /// AES-256-GCM in managed code (BouncyCastle). Works on every runtime, including a
    /// browser without JavaScript interop; slower than the platform's implementation.
    /// </summary>
    public sealed class AeadBackendManaged : IAeadBackend
    {
        #region Constants

        /// <summary>The shared instance; the backend has no state.</summary>
        public static readonly AeadBackendManaged INSTANCE = new();

        #endregion

        #region IAeadBackend

        /// <inheritdoc/>
        public IAeadKey CreateKey(byte[] key)
        {
            return new AeadKeyManaged(key);
        }

        /// <inheritdoc/>
        public string Name => "Managed";

        #endregion
    }
}
