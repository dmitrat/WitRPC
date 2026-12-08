using System;
using OutWit.Communication.Exceptions;
using OutWit.Communication.Model;

namespace OutWit.Communication.Security.Pq
{
    /// <summary>
    /// The ServerHello body of <c>pq-hybrid</c> (PROTOCOL-4.md, section 3.2): the core (what
    /// H1 covers), the identity field and the server's Finished.
    /// </summary>
    internal sealed class PqServerHello
    {
        #region Constants

        public const byte IDENTITY_NONE = 0;

        public const byte IDENTITY_MLDSA65 = 1;

        #endregion

        #region Functions

        public static byte[] EncodeCore(byte[] random, PqSuite suite, byte[] share, byte[] extensions)
        {
            return new HandshakeWriter()
                .WriteU16(WitProtocol.VERSION)
                .WriteBytes(random)
                .WriteU16((ushort)suite)
                .WriteVec16(share)
                .WriteVec16(extensions)
                .ToArray();
        }

        public static byte[] EncodeIdentity(byte[]? publicKey, byte[]? signature)
        {
            if (publicKey == null || signature == null)
                return new[] { IDENTITY_NONE };

            return new HandshakeWriter()
                .WriteU8(IDENTITY_MLDSA65)
                .WriteVec16(publicKey)
                .WriteVec16(signature)
                .ToArray();
        }

        public static byte[] Encode(byte[] core, byte[] identity, byte[] finished)
        {
            return new HandshakeWriter()
                .WriteBytes(core)
                .WriteBytes(identity)
                .WriteBytes(finished)
                .ToArray();
        }

        public static PqServerHello Decode(byte[] body)
        {
            var reader = new HandshakeReader(body);

            if (reader.ReadU16() != WitProtocol.VERSION)
                throw new WitExceptionHandshake("ServerHello is not version 4");

            var hello = new PqServerHello
            {
                Random = reader.ReadBytes(PqClientHello.RANDOM_LENGTH),
                Suite = reader.ReadU16(),
                Share = reader.ReadVec16(),
                Extensions = reader.ReadVec16()
            };

            PqExtensions.Validate(hello.Extensions);
            int coreEnd = reader.Position;

            byte scheme = reader.ReadU8();
            if (scheme == IDENTITY_MLDSA65)
            {
                hello.IdentityPublicKey = reader.ReadVec16();
                hello.IdentitySignature = reader.ReadVec16();
            }
            else if (scheme != IDENTITY_NONE)
                throw new WitExceptionHandshake($"Unknown server identity scheme {scheme}");

            int identityEnd = reader.Position;

            hello.Finished = reader.ReadBytes(PqKeySchedule.HASH_LENGTH);
            reader.EnsureEnd();

            hello.Core = Slice(body, 0, coreEnd);
            hello.Identity = Slice(body, coreEnd, identityEnd - coreEnd);

            return hello;
        }

        private static byte[] Slice(byte[] source, int offset, int count)
        {
            var result = new byte[count];
            Buffer.BlockCopy(source, offset, result, 0, count);
            return result;
        }

        #endregion

        #region Properties

        public byte[] Random { get; private set; } = Array.Empty<byte>();

        public ushort Suite { get; private set; }

        public byte[] Share { get; private set; } = Array.Empty<byte>();

        public byte[] Extensions { get; private set; } = Array.Empty<byte>();

        public byte[]? IdentityPublicKey { get; private set; }

        public byte[]? IdentitySignature { get; private set; }

        public byte[] Finished { get; private set; } = Array.Empty<byte>();

        /// <summary>The bytes from version through extensions (SH_core).</summary>
        public byte[] Core { get; private set; } = Array.Empty<byte>();

        /// <summary>The identity field exactly as received (ID).</summary>
        public byte[] Identity { get; private set; } = Array.Empty<byte>();

        #endregion
    }
}
