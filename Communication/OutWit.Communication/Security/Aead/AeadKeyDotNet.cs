using System;
using System.Security.Cryptography;
using System.Threading.Tasks;
using OutWit.Communication.Exceptions;

namespace OutWit.Communication.Security.Aead
{
    /// <summary>
    /// One key of <see cref="AeadBackendDotNet"/>.
    /// </summary>
    public sealed class AeadKeyDotNet : IAeadKey
    {
        #region Constants

        private const int TAG_SIZE = 16;

        #endregion

        #region Fields

        private readonly AesGcm m_aes;

        private readonly object m_lock = new();

        private bool m_disposed;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates the key.
        /// </summary>
        /// <param name="key">32 bytes.</param>
        public AeadKeyDotNet(byte[] key)
        {
            if (key.Length != 32)
                throw new WitExceptionEncryption("AES-256-GCM needs a 32-byte key");

#if NET8_0_OR_GREATER
            m_aes = new AesGcm(key, TAG_SIZE);
#else
#pragma warning disable SYSLIB0053
            m_aes = new AesGcm(key);
#pragma warning restore SYSLIB0053
#endif
        }

        #endregion

        #region IAeadKey

        /// <inheritdoc/>
        public ValueTask<byte[]> SealAsync(byte[] nonce, byte[] aad, byte[] plaintext)
        {
            var output = new byte[plaintext.Length + TAG_SIZE];

            lock (m_lock)
            {
                ThrowIfDisposed();
                m_aes.Encrypt(nonce, plaintext, output.AsSpan(0, plaintext.Length), output.AsSpan(plaintext.Length), aad);
            }

            return new ValueTask<byte[]>(output);
        }

        /// <inheritdoc/>
        public ValueTask<byte[]> OpenAsync(byte[] nonce, byte[] aad, byte[] ciphertextAndTag)
        {
            if (ciphertextAndTag.Length < TAG_SIZE)
                throw new WitExceptionEncryption("Encrypted record is too short");

            int length = ciphertextAndTag.Length - TAG_SIZE;
            var output = new byte[length];

            try
            {
                lock (m_lock)
                {
                    ThrowIfDisposed();
                    m_aes.Decrypt(nonce, ciphertextAndTag.AsSpan(0, length), ciphertextAndTag.AsSpan(length), output, aad);
                }
            }
            catch (CryptographicException e)
            {
                throw new WitExceptionEncryption("Encrypted record failed authentication", e);
            }

            return new ValueTask<byte[]>(output);
        }

        #endregion

        #region Tools

        private void ThrowIfDisposed()
        {
            if (m_disposed)
                throw new ObjectDisposedException(nameof(AeadKeyDotNet));
        }

        #endregion

        #region IDisposable

        /// <inheritdoc/>
        public void Dispose()
        {
            lock (m_lock)
            {
                if (m_disposed)
                    return;

                m_disposed = true;
                m_aes.Dispose();
            }
        }

        #endregion
    }
}
