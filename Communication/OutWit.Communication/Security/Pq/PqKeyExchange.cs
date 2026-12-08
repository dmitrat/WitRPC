using System;
using Org.BouncyCastle.Asn1.X9;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Agreement;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Kems;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math.EC;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Utilities;
using OutWit.Communication.Exceptions;

namespace OutWit.Communication.Security.Pq
{
    /// <summary>
    /// The primitives behind the hybrid suites, all from BouncyCastle so that every runtime,
    /// the browser included, computes the same bytes. Inputs from the peer are validated
    /// here; a failure throws <see cref="WitExceptionHandshake"/>.
    /// </summary>
    internal static class PqKeyExchange
    {
        #region Constants

        private const int MLKEM_Q = 3329;

        private static readonly X9ECParameters P384 = ECNamedCurveTable.GetByName("secp384r1");

        private static readonly ECDomainParameters P384_DOMAIN = new(P384);

        #endregion

        #region Server

        /// <summary>
        /// The server's half: validates the client's share for <paramref name="suite"/>,
        /// answers it with a fresh share, and returns the shared secret in RFC 10024 order.
        /// </summary>
        public static byte[] Respond(PqSuite suite, byte[] clientShare, SecureRandom random, out byte[] serverShare)
        {
            if (clientShare.Length != PqSuites.ClientShareLength(suite))
                throw new WitExceptionHandshake("Client key share has the wrong length");

            switch (suite)
            {
                case PqSuite.SecP384r1MLKEM1024:
                {
                    byte[] clientPoint = PqClientKeyShare.Slice(clientShare, 0, PqSuites.P384_POINT);
                    byte[] ek = PqClientKeyShare.Slice(clientShare, PqSuites.P384_POINT, PqSuites.MLKEM1024_EK);

                    var ec = GenerateP384(random);
                    byte[] ecdh = AgreeP384(ec.Private, clientPoint);
                    byte[] kem = Encapsulate(MLKemParameters.ml_kem_1024, ek, random, out byte[] ct);

                    serverShare = PqClientKeyShare.Concat(EncodeP384(ec.Public), ct);
                    return PqClientKeyShare.Concat(ecdh, kem);
                }
                case PqSuite.X25519MLKEM768:
                {
                    byte[] ek = PqClientKeyShare.Slice(clientShare, 0, PqSuites.MLKEM768_EK);
                    byte[] clientX = PqClientKeyShare.Slice(clientShare, PqSuites.MLKEM768_EK, PqSuites.X25519_KEY);

                    var x = GenerateX25519(random);
                    byte[] kem = Encapsulate(MLKemParameters.ml_kem_768, ek, random, out byte[] ct);
                    byte[] shared = AgreeX25519(x.Private, clientX);

                    serverShare = PqClientKeyShare.Concat(ct, ((X25519PublicKeyParameters)x.Public).GetEncoded());
                    return PqClientKeyShare.Concat(kem, shared);
                }
                default:
                    throw new WitExceptionHandshake("Unknown suite");
            }
        }

        #endregion

        #region P-384

        public static AsymmetricCipherKeyPair GenerateP384(SecureRandom random)
        {
            var generator = new ECKeyPairGenerator();
            generator.Init(new ECKeyGenerationParameters(P384_DOMAIN, random));
            return generator.GenerateKeyPair();
        }

        public static byte[] EncodeP384(AsymmetricKeyParameter publicKey)
        {
            return ((ECPublicKeyParameters)publicKey).Q.GetEncoded(false);
        }

        public static byte[] AgreeP384(AsymmetricKeyParameter privateKey, byte[] peerPoint)
        {
            if (peerPoint.Length != PqSuites.P384_POINT || peerPoint[0] != 0x04)
                throw new WitExceptionHandshake("P-384 share must be an uncompressed point");

            ECPoint point;
            try
            {
                point = P384.Curve.DecodePoint(peerPoint);
            }
            catch (Exception e)
            {
                throw new WitExceptionHandshake("P-384 share is not a valid point", e);
            }

            if (point.IsInfinity || !point.IsValid())
                throw new WitExceptionHandshake("P-384 share is not a valid point");

            try
            {
                var agreement = new ECDHBasicAgreement();
                agreement.Init(privateKey);
                var secret = agreement.CalculateAgreement(new ECPublicKeyParameters(point, P384_DOMAIN));
                return BigIntegers.AsUnsignedByteArray(PqSuites.P384_SECRET, secret);
            }
            catch (Exception e) when (e is not WitExceptionHandshake)
            {
                throw new WitExceptionHandshake("P-384 agreement failed", e);
            }
        }

        #endregion

        #region X25519

        public static AsymmetricCipherKeyPair GenerateX25519(SecureRandom random)
        {
            var generator = new X25519KeyPairGenerator();
            generator.Init(new X25519KeyGenerationParameters(random));
            return generator.GenerateKeyPair();
        }

        public static byte[] AgreeX25519(AsymmetricKeyParameter privateKey, byte[] peerKey)
        {
            if (peerKey.Length != PqSuites.X25519_KEY)
                throw new WitExceptionHandshake("X25519 share has the wrong length");

            var secret = new byte[PqSuites.X25519_KEY];
            try
            {
                var agreement = new X25519Agreement();
                agreement.Init(privateKey);
                agreement.CalculateAgreement(new X25519PublicKeyParameters(peerKey), secret, 0);
            }
            catch (Exception e)
            {
                throw new WitExceptionHandshake("X25519 agreement failed", e);
            }

            // RFC 7748 section 6.1: an all-zero result means a low-order point.
            if (Arrays.AreAllZeroes(secret, 0, secret.Length))
                throw new WitExceptionHandshake("X25519 agreement produced the all-zero value");

            return secret;
        }

        #endregion

        #region ML-KEM

        public static AsymmetricCipherKeyPair GenerateMlKem(MLKemParameters parameters, SecureRandom random)
        {
            var generator = new MLKemKeyPairGenerator();
            generator.Init(new MLKemKeyGenerationParameters(random, parameters));
            return generator.GenerateKeyPair();
        }

        public static byte[] Encapsulate(MLKemParameters parameters, byte[] encapsulationKey, SecureRandom random, out byte[] ciphertext)
        {
            CheckEncapsulationKey(encapsulationKey);

            try
            {
                var encapsulator = new MLKemEncapsulator(parameters);
                encapsulator.Init(new ParametersWithRandom(
                    MLKemPublicKeyParameters.FromEncoding(parameters, encapsulationKey), random));

                ciphertext = new byte[encapsulator.EncapsulationLength];
                var secret = new byte[encapsulator.SecretLength];
                encapsulator.Encapsulate(ciphertext, 0, ciphertext.Length, secret, 0, secret.Length);
                return secret;
            }
            catch (Exception e)
            {
                throw new WitExceptionHandshake("ML-KEM encapsulation failed", e);
            }
        }

        public static byte[] Decapsulate(MLKemPrivateKeyParameters privateKey, MLKemParameters parameters, byte[] ciphertext)
        {
            var decapsulator = new MLKemDecapsulator(parameters);
            decapsulator.Init(privateKey);

            if (ciphertext.Length != decapsulator.EncapsulationLength)
                throw new WitExceptionHandshake("ML-KEM ciphertext has the wrong length");

            // Decapsulation never signals a bad ciphertext (FIPS 203 implicit rejection);
            // a wrong one yields a different secret, which the Finished check catches.
            var secret = new byte[decapsulator.SecretLength];
            decapsulator.Decapsulate(ciphertext, 0, ciphertext.Length, secret, 0, secret.Length);
            return secret;
        }

        /// <summary>
        /// FIPS 203 section 7.2, the modulus check: every 12-bit coefficient of the encoded
        /// vector must be below q, so the key re-encodes to the same bytes.
        /// </summary>
        public static void CheckEncapsulationKey(byte[] encapsulationKey)
        {
            int encodedLength = encapsulationKey.Length - 32;
            if (encodedLength <= 0 || encodedLength % 384 != 0)
                throw new WitExceptionHandshake("ML-KEM encapsulation key has the wrong length");

            for (int i = 0; i < encodedLength; i += 3)
            {
                int b0 = encapsulationKey[i];
                int b1 = encapsulationKey[i + 1];
                int b2 = encapsulationKey[i + 2];

                int d1 = b0 | ((b1 & 0x0F) << 8);
                int d2 = (b1 >> 4) | (b2 << 4);

                if (d1 >= MLKEM_Q || d2 >= MLKEM_Q)
                    throw new WitExceptionHandshake("ML-KEM encapsulation key fails the modulus check");
            }
        }

        #endregion
    }
}
