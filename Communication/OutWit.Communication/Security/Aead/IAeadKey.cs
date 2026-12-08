using System;
using System.Threading.Tasks;

namespace OutWit.Communication.Security.Aead
{
    /// <summary>
    /// One AES-256-GCM key with a 96-bit nonce and a 128-bit tag. The caller owns the
    /// nonce and guarantees it is never reused under this key.
    /// </summary>
    public interface IAeadKey : IDisposable
    {
        /// <summary>
        /// Encrypts and authenticates.
        /// </summary>
        /// <param name="nonce">12 bytes.</param>
        /// <param name="aad">Associated data, authenticated but not encrypted.</param>
        /// <param name="plaintext">The data.</param>
        /// <returns>The ciphertext followed by the 16-byte tag.</returns>
        ValueTask<byte[]> SealAsync(byte[] nonce, byte[] aad, byte[] plaintext);

        /// <summary>
        /// Authenticates and decrypts.
        /// </summary>
        /// <param name="nonce">12 bytes.</param>
        /// <param name="aad">The associated data the sender bound.</param>
        /// <param name="ciphertextAndTag">The ciphertext followed by the 16-byte tag.</param>
        /// <returns>The plaintext.</returns>
        /// <exception cref="Exceptions.WitExceptionEncryption">Authentication failed.</exception>
        ValueTask<byte[]> OpenAsync(byte[] nonce, byte[] aad, byte[] ciphertextAndTag);
    }
}
