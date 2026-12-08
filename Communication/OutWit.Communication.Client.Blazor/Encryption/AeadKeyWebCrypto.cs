using Microsoft.JSInterop;
using OutWit.Communication.Exceptions;
using OutWit.Communication.Security.Aead;

namespace OutWit.Communication.Client.Blazor.Encryption
{
    /// <summary>
    /// One key of <see cref="AeadBackendWebCrypto"/>. The JavaScript side is stateless: the
    /// key travels with every call, so several connections never share browser state.
    /// </summary>
    public sealed class AeadKeyWebCrypto : IAeadKey
    {
        #region Fields

        private readonly AeadBackendWebCrypto m_backend;

        private string? m_key;

        #endregion

        #region Constructors

        internal AeadKeyWebCrypto(AeadBackendWebCrypto backend, byte[] key)
        {
            if (key.Length != 32)
                throw new WitExceptionEncryption("AES-256-GCM needs a 32-byte key");

            m_backend = backend;
            m_key = Convert.ToBase64String(key);
        }

        #endregion

        #region IAeadKey

        /// <inheritdoc/>
        public async ValueTask<byte[]> SealAsync(byte[] nonce, byte[] aad, byte[] plaintext)
        {
            string key = m_key ?? throw new ObjectDisposedException(nameof(AeadKeyWebCrypto));
            await m_backend.EnsureInteropAsync();

            try
            {
                var result = await m_backend.Runtime.InvokeAsync<string>("cryptoInterop.encryptAesGcm",
                    key, Convert.ToBase64String(nonce), Convert.ToBase64String(aad), Convert.ToBase64String(plaintext));

                return FromBase64(result);
            }
            catch (JSException e)
            {
                throw new WitExceptionEncryption("Web Crypto could not seal the record", e);
            }
        }

        /// <inheritdoc/>
        public async ValueTask<byte[]> OpenAsync(byte[] nonce, byte[] aad, byte[] ciphertextAndTag)
        {
            string key = m_key ?? throw new ObjectDisposedException(nameof(AeadKeyWebCrypto));
            await m_backend.EnsureInteropAsync();

            try
            {
                var result = await m_backend.Runtime.InvokeAsync<string>("cryptoInterop.decryptAesGcm",
                    key, Convert.ToBase64String(nonce), Convert.ToBase64String(aad), Convert.ToBase64String(ciphertextAndTag));

                return FromBase64(result);
            }
            catch (JSException e)
            {
                // Web Crypto reports a failed tag check as an OperationError.
                throw new WitExceptionEncryption("Encrypted record failed authentication", e);
            }
        }

        #endregion

        #region Tools

        private static byte[] FromBase64(string value)
        {
            string standard = value.Replace('-', '+').Replace('_', '/');
            switch (standard.Length % 4)
            {
                case 2: standard += "=="; break;
                case 3: standard += "="; break;
            }

            return Convert.FromBase64String(standard);
        }

        #endregion

        #region IDisposable

        /// <inheritdoc/>
        public void Dispose()
        {
            m_key = null;
        }

        #endregion
    }
}
