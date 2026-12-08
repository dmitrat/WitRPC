using System;
using OutWit.Common.Abstract;
using OutWit.Common.Collections;
using OutWit.Common.Values;
using OutWit.Communication.Exceptions;

namespace OutWit.Communication.Security
{
    /// <summary>
    /// One handshake frame: the <c>Data</c> of every <c>Initialization</c> message in
    /// protocol 4 (PROTOCOL-4.md, section 2.1). The frame carries the provider id, so a
    /// server can route a client to the provider it asked for and refuse the rest.
    /// </summary>
    public sealed class HandshakeFrame : ModelBase
    {
        #region Constants

        /// <summary>The largest provider body accepted, in bytes.</summary>
        public const int MAX_BODY_LENGTH = 65536;

        /// <summary>The longest provider id accepted, in characters.</summary>
        public const int MAX_PROVIDER_LENGTH = 64;

        private static readonly byte[] MAGIC = { 0x57, 0x49, 0x54, 0x34 };

        #endregion

        #region Constructors

        /// <summary>
        /// Creates a frame.
        /// </summary>
        /// <param name="kind">The frame's role.</param>
        /// <param name="provider">The provider id.</param>
        /// <param name="body">The provider-defined body.</param>
        public HandshakeFrame(HandshakeFrameKind kind, string provider, byte[] body)
        {
            Kind = kind;
            Provider = provider;
            Body = body;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Encodes the frame. A provider that hashes its own frames into a transcript calls
        /// this too, so both ends hash the bytes that travel.
        /// </summary>
        /// <returns>The frame bytes.</returns>
        /// <exception cref="WitExceptionHandshake">The provider id or the body is out of bounds.</exception>
        public byte[] Encode()
        {
            if (!IsValidProvider(Provider))
                throw new WitExceptionHandshake($"Invalid provider id '{Provider}'");

            if (Body.Length > MAX_BODY_LENGTH)
                throw new WitExceptionHandshake($"Handshake body of {Body.Length} bytes exceeds {MAX_BODY_LENGTH}");

            return new HandshakeWriter()
                .WriteBytes(MAGIC)
                .WriteU8((byte)Kind)
                .WriteAscii8(Provider)
                .WriteVec32(Body)
                .ToArray();
        }

        /// <summary>
        /// Decodes a frame, rejecting anything malformed: a wrong magic, an unknown kind, an
        /// invalid provider id, an oversized body or trailing bytes.
        /// </summary>
        /// <param name="data">The <c>Data</c> of an <c>Initialization</c> message.</param>
        /// <returns>The frame.</returns>
        /// <exception cref="WitExceptionHandshake">The input is not a valid frame.</exception>
        public static HandshakeFrame Decode(byte[]? data)
        {
            if (!HasMagic(data))
                throw new WitExceptionHandshake("Not a protocol-4 handshake frame");

            var reader = new HandshakeReader(data!, MAGIC.Length, data!.Length - MAGIC.Length);

            var kind = (HandshakeFrameKind)reader.ReadU8();
            if (kind is not (HandshakeFrameKind.Hello or HandshakeFrameKind.Continue or HandshakeFrameKind.Refusal))
                throw new WitExceptionHandshake($"Unknown handshake frame kind {(byte)kind}");

            string provider = reader.ReadAscii8();
            if (!IsValidProvider(provider))
                throw new WitExceptionHandshake("Invalid provider id in a handshake frame");

            byte[] body = reader.ReadVec32(MAX_BODY_LENGTH);
            reader.EnsureEnd();

            return new HandshakeFrame(kind, provider, body);
        }

        /// <summary>
        /// Whether the payload starts with the protocol-4 magic. A protocol-3 payload never
        /// does, which is how a server tells the two apart.
        /// </summary>
        /// <param name="data">The payload.</param>
        /// <returns><c>true</c> for a protocol-4 frame.</returns>
        public static bool HasMagic(byte[]? data)
        {
            if (data == null || data.Length < MAGIC.Length)
                return false;

            for (int i = 0; i < MAGIC.Length; i++)
            {
                if (data[i] != MAGIC[i])
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Whether an id is acceptable: 1 to 64 characters from <c>[a-z0-9.-]</c>.
        /// </summary>
        /// <param name="provider">The id.</param>
        /// <returns><c>true</c> when valid.</returns>
        public static bool IsValidProvider(string? provider)
        {
            if (string.IsNullOrEmpty(provider) || provider!.Length > MAX_PROVIDER_LENGTH)
                return false;

            foreach (char c in provider)
            {
                bool valid = c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-';
                if (!valid)
                    return false;
            }

            return true;
        }

        #endregion

        #region ModelBase

        /// <inheritdoc/>
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            if (modelBase is not HandshakeFrame frame)
                return false;

            return Kind == frame.Kind &&
                   Provider.Is(frame.Provider) &&
                   Body.Is(frame.Body);
        }

        /// <inheritdoc/>
        public override HandshakeFrame Clone()
        {
            return new HandshakeFrame(Kind, Provider, (byte[])Body.Clone());
        }

        #endregion

        #region Properties

        /// <summary>The frame's role.</summary>
        public HandshakeFrameKind Kind { get; }

        /// <summary>The provider id.</summary>
        public string Provider { get; }

        /// <summary>The provider-defined body.</summary>
        public byte[] Body { get; }

        #endregion
    }
}
