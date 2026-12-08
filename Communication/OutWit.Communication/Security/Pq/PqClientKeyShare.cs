using System;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;

namespace OutWit.Communication.Security.Pq
{
    /// <summary>
    /// The client's ephemeral key material for one offered suite: the share it sends and the
    /// private keys it keeps until the server answers. Used once, then dropped.
    /// </summary>
    internal sealed class PqClientKeyShare
    {
        #region Fields

        private AsymmetricKeyParameter? m_classicalPrivate;

        private MLKemPrivateKeyParameters? m_kemPrivate;

        #endregion

        #region Constructors

        public PqClientKeyShare(PqSuite suite, SecureRandom random)
        {
            Suite = suite;

            switch (suite)
            {
                case PqSuite.SecP384r1MLKEM1024:
                {
                    var ec = PqKeyExchange.GenerateP384(random);
                    var kem = PqKeyExchange.GenerateMlKem(MLKemParameters.ml_kem_1024, random);
                    m_classicalPrivate = ec.Private;
                    m_kemPrivate = (MLKemPrivateKeyParameters)kem.Private;
                    Share = Concat(PqKeyExchange.EncodeP384(ec.Public), ((MLKemPublicKeyParameters)kem.Public).GetEncoded());
                    break;
                }
                case PqSuite.X25519MLKEM768:
                {
                    var x = PqKeyExchange.GenerateX25519(random);
                    var kem = PqKeyExchange.GenerateMlKem(MLKemParameters.ml_kem_768, random);
                    m_classicalPrivate = x.Private;
                    m_kemPrivate = (MLKemPrivateKeyParameters)kem.Private;
                    Share = Concat(((MLKemPublicKeyParameters)kem.Public).GetEncoded(), ((X25519PublicKeyParameters)x.Public).GetEncoded());
                    break;
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(suite));
            }
        }

        #endregion

        #region Functions

        /// <summary>
        /// Computes the shared secret from the server's share (RFC 10024 order) and forgets
        /// the private keys.
        /// </summary>
        public byte[] Complete(byte[] serverShare)
        {
            if (m_classicalPrivate == null || m_kemPrivate == null)
                throw new InvalidOperationException("The key share was already used");

            try
            {
                switch (Suite)
                {
                    case PqSuite.SecP384r1MLKEM1024:
                    {
                        byte[] ecdh = PqKeyExchange.AgreeP384(m_classicalPrivate, Slice(serverShare, 0, PqSuites.P384_POINT));
                        byte[] kem = PqKeyExchange.Decapsulate(m_kemPrivate, MLKemParameters.ml_kem_1024,
                            Slice(serverShare, PqSuites.P384_POINT, PqSuites.MLKEM1024_CT));
                        return Concat(ecdh, kem);
                    }
                    case PqSuite.X25519MLKEM768:
                    {
                        byte[] kem = PqKeyExchange.Decapsulate(m_kemPrivate, MLKemParameters.ml_kem_768,
                            Slice(serverShare, 0, PqSuites.MLKEM768_CT));
                        byte[] x = PqKeyExchange.AgreeX25519(m_classicalPrivate, Slice(serverShare, PqSuites.MLKEM768_CT, PqSuites.X25519_KEY));
                        return Concat(kem, x);
                    }
                    default:
                        throw new ArgumentOutOfRangeException(nameof(Suite));
                }
            }
            finally
            {
                m_classicalPrivate = null;
                m_kemPrivate = null;
            }
        }

        public static byte[] Concat(byte[] a, byte[] b)
        {
            var result = new byte[a.Length + b.Length];
            Buffer.BlockCopy(a, 0, result, 0, a.Length);
            Buffer.BlockCopy(b, 0, result, a.Length, b.Length);
            return result;
        }

        public static byte[] Slice(byte[] source, int offset, int count)
        {
            var result = new byte[count];
            Buffer.BlockCopy(source, offset, result, 0, count);
            return result;
        }

        #endregion

        #region Properties

        public PqSuite Suite { get; }

        public byte[] Share { get; }

        #endregion
    }
}
