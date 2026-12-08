using System;
using System.Threading.Tasks;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Parameters;
using OutWit.Communication.Exceptions;

namespace OutWit.Communication.Security.Aead
{
    /// <summary>
    /// One key of <see cref="AeadBackendManaged"/>.
    /// </summary>
    public sealed class AeadKeyManaged : IAeadKey
    {
        #region Constants

        private const int TAG_BITS = 128;

        #endregion

        #region Fields

        private readonly byte[] m_key;

        private bool m_disposed;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates the key.
        /// </summary>
        /// <param name="key">32 bytes.</param>
        public AeadKeyManaged(byte[] key)
        {
            if (key.Length != 32)
                throw new WitExceptionEncryption("AES-256-GCM needs a 32-byte key");

            m_key = (byte[])key.Clone();
        }

        #endregion

        #region IAeadKey

        /// <inheritdoc/>
        public ValueTask<byte[]> SealAsync(byte[] nonce, byte[] aad, byte[] plaintext)
        {
            return new ValueTask<byte[]>(Process(true, nonce, aad, plaintext));
        }

        /// <inheritdoc/>
        public ValueTask<byte[]> OpenAsync(byte[] nonce, byte[] aad, byte[] ciphertextAndTag)
        {
            try
            {
                return new ValueTask<byte[]>(Process(false, nonce, aad, ciphertextAndTag));
            }
            catch (InvalidCipherTextException e)
            {
                throw new WitExceptionEncryption("Encrypted record failed authentication", e);
            }
        }

        #endregion

        #region Tools

        private byte[] Process(bool encrypt, byte[] nonce, byte[] aad, byte[] input)
        {
            if (m_disposed)
                throw new ObjectDisposedException(nameof(AeadKeyManaged));

            if (!encrypt && input.Length < TAG_BITS / 8)
                throw new WitExceptionEncryption("Encrypted record is too short");

            var cipher = new GcmBlockCipher(AesUtilities.CreateEngine());
            cipher.Init(encrypt, new AeadParameters(new KeyParameter(m_key), TAG_BITS, nonce, aad));

            var output = new byte[cipher.GetOutputSize(input.Length)];
            int length = cipher.ProcessBytes(input, 0, input.Length, output, 0);
            length += cipher.DoFinal(output, length);

            if (length != output.Length)
                Array.Resize(ref output, length);

            return output;
        }

        #endregion

        #region IDisposable

        /// <inheritdoc/>
        public void Dispose()
        {
            if (m_disposed)
                return;

            m_disposed = true;
            Array.Clear(m_key, 0, m_key.Length);
        }

        #endregion
    }
}
