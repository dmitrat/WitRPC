namespace OutWit.Communication.Security.Aead
{
    /// <summary>
    /// Picks an AES-256-GCM backend for the current runtime.
    /// </summary>
    public static class AeadBackends
    {
        #region Properties

        /// <summary>
        /// <see cref="AeadBackendDotNet"/> where the platform supports <c>AesGcm</c>,
        /// <see cref="AeadBackendManaged"/> elsewhere. The Blazor package replaces this with
        /// Web Crypto in the browser.
        /// </summary>
        public static IAeadBackend Default => AeadBackendDotNet.IsSupported
            ? AeadBackendDotNet.INSTANCE
            : AeadBackendManaged.INSTANCE;

        #endregion
    }
}
