using System.Security.Cryptography;

namespace OutWit.Communication.Security.Aead
{
    /// <summary>
    /// AES-256-GCM through <see cref="AesGcm"/>: the platform's implementation on Windows,
    /// Linux and macOS. Not available in a browser; <see cref="AeadBackends.Default"/>
    /// falls back to <see cref="AeadBackendManaged"/> there.
    /// </summary>
    public sealed class AeadBackendDotNet : IAeadBackend
    {
        #region Constants

        /// <summary>The shared instance; the backend has no state.</summary>
        public static readonly AeadBackendDotNet INSTANCE = new();

        #endregion

        #region IAeadBackend

        /// <inheritdoc/>
        public IAeadKey CreateKey(byte[] key)
        {
            return new AeadKeyDotNet(key);
        }

        /// <inheritdoc/>
        public string Name => "AesGcm";

        #endregion

        #region Properties

        /// <summary>Whether <see cref="AesGcm"/> works on this platform.</summary>
        public static bool IsSupported => AesGcm.IsSupported;

        #endregion
    }
}
