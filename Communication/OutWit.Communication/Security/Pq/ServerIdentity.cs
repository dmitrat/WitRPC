using System;
using System.Text;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using OutWit.Communication.Exceptions;

namespace OutWit.Communication.Security.Pq
{
    /// <summary>
    /// A server's long-term identity for <c>pq-hybrid</c>: an ML-DSA-65 key pair (FIPS 204).
    /// The server signs every handshake with it; a client that pins the key's fingerprint
    /// (<see cref="Pin"/>) refuses any server that cannot (PROTOCOL-4.md, section 3.7).
    /// </summary>
    public sealed class ServerIdentity
    {
        #region Constants

        /// <summary>The prefix of every ML-DSA-65 pin.</summary>
        public const string PIN_PREFIX = "mldsa65:";

        /// <summary>The length of an exported private key (the FIPS 204 seed), in bytes.</summary>
        public const int SEED_LENGTH = 32;

        private static readonly byte[] CONTEXT = Encoding.ASCII.GetBytes("witrpc4 server identity");

        #endregion

        #region Fields

        private readonly MLDsaPrivateKeyParameters m_privateKey;

        #endregion

        #region Constructors

        private ServerIdentity(MLDsaPrivateKeyParameters privateKey)
        {
            m_privateKey = privateKey;
            PublicKey = privateKey.GetPublicKey().GetEncoded();
            Pin = ComputePin(PublicKey);
        }

        #endregion

        #region Functions

        /// <summary>
        /// Generates a new identity.
        /// </summary>
        /// <returns>The identity. Store <see cref="ExportPrivateKey"/> as a secret.</returns>
        public static ServerIdentity Generate()
        {
            var generator = new MLDsaKeyPairGenerator();
            generator.Init(new MLDsaKeyGenerationParameters(new SecureRandom(), MLDsaParameters.ml_dsa_65));
            return new ServerIdentity((MLDsaPrivateKeyParameters)generator.GenerateKeyPair().Private);
        }

        /// <summary>
        /// Restores an identity from its exported private key.
        /// </summary>
        /// <param name="privateKey">The 32-byte seed from <see cref="ExportPrivateKey"/>.</param>
        /// <returns>The identity.</returns>
        /// <exception cref="ArgumentException">The key is not a 32-byte seed.</exception>
        public static ServerIdentity Import(byte[] privateKey)
        {
            if (privateKey.Length != SEED_LENGTH)
                throw new ArgumentException($"An ML-DSA-65 identity is a {SEED_LENGTH}-byte seed", nameof(privateKey));

            return new ServerIdentity(MLDsaPrivateKeyParameters.FromSeed(MLDsaParameters.ml_dsa_65, privateKey));
        }

        /// <summary>
        /// Restores an identity from its exported private key in Base64.
        /// </summary>
        /// <param name="privateKeyBase64">The seed in Base64, as stored in configuration.</param>
        /// <returns>The identity.</returns>
        public static ServerIdentity Import(string privateKeyBase64)
        {
            return Import(Convert.FromBase64String(privateKeyBase64.Trim()));
        }

        /// <summary>
        /// The private key as a 32-byte seed. Treat it as a secret.
        /// </summary>
        /// <returns>The seed.</returns>
        public byte[] ExportPrivateKey()
        {
            return m_privateKey.GetSeed();
        }

        /// <summary>
        /// The pin of a public key: <c>"mldsa65:"</c> and the unpadded base64url of its SHA-384.
        /// </summary>
        /// <param name="publicKey">An encoded ML-DSA-65 public key.</param>
        /// <returns>The pin.</returns>
        public static string ComputePin(byte[] publicKey)
        {
            string hash = Convert.ToBase64String(PqKeySchedule.Hash(publicKey))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');

            return PIN_PREFIX + hash;
        }

        /// <summary>
        /// Whether a string has the shape of a pin.
        /// </summary>
        /// <param name="pin">The candidate.</param>
        /// <returns><c>true</c> when it is an ML-DSA-65 pin.</returns>
        public static bool IsValidPin(string? pin)
        {
            return pin != null && pin.StartsWith(PIN_PREFIX, StringComparison.Ordinal) &&
                   pin.Length == PIN_PREFIX.Length + 64;
        }

        internal byte[] Sign(byte[] message)
        {
            var signer = new MLDsaSigner(MLDsaParameters.ml_dsa_65, deterministic: false);
            signer.Init(true, new ParametersWithContext(new ParametersWithRandom(m_privateKey, new SecureRandom()), CONTEXT));
            signer.BlockUpdate(message, 0, message.Length);
            return signer.GenerateSignature();
        }

        internal static bool Verify(byte[] publicKey, byte[] message, byte[] signature)
        {
            try
            {
                var verifier = new MLDsaSigner(MLDsaParameters.ml_dsa_65, deterministic: false);
                verifier.Init(false, new ParametersWithContext(
                    MLDsaPublicKeyParameters.FromEncoding(MLDsaParameters.ml_dsa_65, publicKey), CONTEXT));
                verifier.BlockUpdate(message, 0, message.Length);
                return verifier.VerifySignature(signature);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or WitException)
            {
                return false;
            }
        }

        #endregion

        #region Properties

        /// <summary>The encoded public key (1952 bytes).</summary>
        public byte[] PublicKey { get; }

        /// <summary>The fingerprint clients pin.</summary>
        public string Pin { get; }

        #endregion
    }
}
