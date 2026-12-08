using System;
using System.Text;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Macs;
using Org.BouncyCastle.Crypto.Parameters;

namespace OutWit.Communication.Security.Pq
{
    /// <summary>
    /// The transcript hashes and the HKDF-SHA384 key schedule of <c>pq-hybrid</c>
    /// (PROTOCOL-4.md, section 3.5). One instance per handshake; both sides build it from
    /// the same shared secret and the same frame bytes, so every value matches or the
    /// Finished check fails.
    /// </summary>
    internal sealed class PqKeySchedule : IDisposable
    {
        #region Constants

        public const int HASH_LENGTH = 48;

        public const int KEY_LENGTH = 32;

        public const int IV_LENGTH = 12;

        public const int SESSION_ID_LENGTH = 16;

        private const string LABEL_PREFIX = "witrpc4 ";

        private static readonly byte[] ZEROS = new byte[HASH_LENGTH];

        #endregion

        #region Fields

        private readonly byte[] m_clientHello;

        private readonly byte[] m_serverHelloCore;

        private readonly byte[] m_handshakeSecret;

        private readonly byte[] m_serverFinishedKey;

        private readonly byte[] m_clientFinishedKey;

        #endregion

        #region Constructors

        public PqKeySchedule(byte[] sharedSecret, byte[] clientHelloFrame, byte[] serverHelloCore)
        {
            m_clientHello = clientHelloFrame;
            m_serverHelloCore = serverHelloCore;

            H1 = Hash(m_clientHello, m_serverHelloCore);

            byte[] early = Extract(ZEROS, sharedSecret);
            m_handshakeSecret = ExpandLabel(early, "hs", H1, HASH_LENGTH);
            Array.Clear(early, 0, early.Length);

            m_serverFinishedKey = ExpandLabel(m_handshakeSecret, "s finished", Array.Empty<byte>(), HASH_LENGTH);
            m_clientFinishedKey = ExpandLabel(m_handshakeSecret, "c finished", Array.Empty<byte>(), HASH_LENGTH);
        }

        #endregion

        #region Functions

        /// <summary>HMAC over H2 = H(F_CH ‖ SH_core ‖ ID).</summary>
        public byte[] ServerFinished(byte[] identity)
        {
            return Hmac(m_serverFinishedKey, Hash(m_clientHello, m_serverHelloCore, identity));
        }

        /// <summary>HMAC over H3 = H(F_CH ‖ SH_core ‖ ID ‖ s_finished).</summary>
        public byte[] ClientFinished(byte[] identity, byte[] serverFinished)
        {
            return Hmac(m_clientFinishedKey, Hash(m_clientHello, m_serverHelloCore, identity, serverFinished));
        }

        /// <summary>
        /// The traffic keys and IVs of both directions (from H3) and the session id (from H4).
        /// </summary>
        public PqTrafficKeys DeriveTraffic(byte[] identity, byte[] serverFinished, byte[] clientFinished)
        {
            byte[] h3 = Hash(m_clientHello, m_serverHelloCore, identity, serverFinished);
            byte[] h4 = Hash(m_clientHello, m_serverHelloCore, identity, serverFinished, clientFinished);

            byte[] derived = ExpandLabel(m_handshakeSecret, "derived", Array.Empty<byte>(), HASH_LENGTH);
            byte[] master = Extract(derived, ZEROS);

            byte[] clientTraffic = ExpandLabel(master, "c ap traffic", h3, HASH_LENGTH);
            byte[] serverTraffic = ExpandLabel(master, "s ap traffic", h3, HASH_LENGTH);

            var keys = new PqTrafficKeys(
                ExpandLabel(clientTraffic, "key", Array.Empty<byte>(), KEY_LENGTH),
                ExpandLabel(clientTraffic, "iv", Array.Empty<byte>(), IV_LENGTH),
                ExpandLabel(serverTraffic, "key", Array.Empty<byte>(), KEY_LENGTH),
                ExpandLabel(serverTraffic, "iv", Array.Empty<byte>(), IV_LENGTH),
                ExpandLabel(master, "session id", h4, SESSION_ID_LENGTH));

            Array.Clear(derived, 0, derived.Length);
            Array.Clear(master, 0, master.Length);
            Array.Clear(clientTraffic, 0, clientTraffic.Length);
            Array.Clear(serverTraffic, 0, serverTraffic.Length);

            return keys;
        }

        #endregion

        #region Primitives

        public static byte[] Hash(params byte[][] parts)
        {
            var digest = new Sha384Digest();
            foreach (byte[] part in parts)
                digest.BlockUpdate(part, 0, part.Length);

            var output = new byte[HASH_LENGTH];
            digest.DoFinal(output, 0);
            return output;
        }

        public static byte[] Hmac(byte[] key, byte[] data)
        {
            var mac = new HMac(new Sha384Digest());
            mac.Init(new KeyParameter(key));
            mac.BlockUpdate(data, 0, data.Length);

            var output = new byte[HASH_LENGTH];
            mac.DoFinal(output, 0);
            return output;
        }

        /// <summary>RFC 5869 HKDF-Extract with SHA-384.</summary>
        public static byte[] Extract(byte[] salt, byte[] ikm)
        {
            return Hmac(salt, ikm);
        }

        /// <summary>RFC 5869 HKDF-Expand with SHA-384.</summary>
        public static byte[] Expand(byte[] prk, byte[] info, int length)
        {
            if (length > 255 * HASH_LENGTH)
                throw new ArgumentOutOfRangeException(nameof(length));

            var output = new byte[length];
            var previous = Array.Empty<byte>();
            int offset = 0;

            for (byte counter = 1; offset < length; counter++)
            {
                var input = new byte[previous.Length + info.Length + 1];
                Buffer.BlockCopy(previous, 0, input, 0, previous.Length);
                Buffer.BlockCopy(info, 0, input, previous.Length, info.Length);
                input[input.Length - 1] = counter;

                previous = Hmac(prk, input);

                int take = Math.Min(HASH_LENGTH, length - offset);
                Buffer.BlockCopy(previous, 0, output, offset, take);
                offset += take;
            }

            return output;
        }

        /// <summary>
        /// TLS 1.3 <c>HkdfLabel</c> with the prefix <c>"witrpc4 "</c>:
        /// <c>u16 length ‖ u8 len(label) ‖ label ‖ u8 len(context) ‖ context</c>.
        /// </summary>
        public static byte[] ExpandLabel(byte[] secret, string label, byte[] context, int length)
        {
            byte[] fullLabel = Encoding.ASCII.GetBytes(LABEL_PREFIX + label);

            byte[] info = new HandshakeWriter()
                .WriteU16((ushort)length)
                .WriteVec8(fullLabel)
                .WriteVec8(context)
                .ToArray();

            return Expand(secret, info, length);
        }

        #endregion

        #region IDisposable

        public void Dispose()
        {
            Array.Clear(m_handshakeSecret, 0, m_handshakeSecret.Length);
            Array.Clear(m_serverFinishedKey, 0, m_serverFinishedKey.Length);
            Array.Clear(m_clientFinishedKey, 0, m_clientFinishedKey.Length);
        }

        #endregion

        #region Properties

        /// <summary>H1 = H(F_CH ‖ SH_core): what the server identity signs.</summary>
        public byte[] H1 { get; }

        #endregion
    }
}
