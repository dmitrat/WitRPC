using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using OutWit.Common.Abstract;
using OutWit.Common.Collections;
using OutWit.Common.Values;
using OutWit.Communication.Exceptions;

namespace OutWit.Communication.Security
{
    /// <summary>
    /// The body of a <see cref="HandshakeFrameKind.Refusal"/> frame: why the server ended
    /// the handshake and which providers it accepts (PROTOCOL-4.md, section 2.2). Never
    /// encrypted, never secret; a client reports it and gives up, it does not adapt to it.
    /// </summary>
    public sealed class HandshakeRefusal : ModelBase
    {
        #region Constants

        private const int MAX_REASON_BYTES = 1024;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates a refusal.
        /// </summary>
        /// <param name="reason">Diagnostic text; truncated to 1024 UTF-8 bytes on encoding.</param>
        /// <param name="accepted">The provider ids the server accepts.</param>
        public HandshakeRefusal(string reason, IReadOnlyList<string> accepted)
        {
            Reason = reason;
            Accepted = accepted;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Encodes the refusal body.
        /// </summary>
        /// <returns>The body bytes.</returns>
        public byte[] Encode()
        {
            byte[] reason = Encoding.UTF8.GetBytes(Reason);
            if (reason.Length > MAX_REASON_BYTES)
                Array.Resize(ref reason, MAX_REASON_BYTES);

            var writer = new HandshakeWriter().WriteVec16(reason);

            var accepted = Accepted.Where(HandshakeFrame.IsValidProvider).Take(byte.MaxValue).ToList();
            writer.WriteU8((byte)accepted.Count);
            foreach (string provider in accepted)
                writer.WriteAscii8(provider);

            return writer.ToArray();
        }

        /// <summary>
        /// Decodes a refusal body.
        /// </summary>
        /// <param name="body">The body of a refusal frame.</param>
        /// <returns>The refusal.</returns>
        /// <exception cref="WitExceptionHandshake">The body is malformed.</exception>
        public static HandshakeRefusal Decode(byte[] body)
        {
            var reader = new HandshakeReader(body);

            byte[] reason = reader.ReadVec16();
            if (reason.Length > MAX_REASON_BYTES)
                throw new WitExceptionHandshake("Refusal reason exceeds 1024 bytes");

            int count = reader.ReadU8();
            var accepted = new List<string>(count);
            for (int i = 0; i < count; i++)
                accepted.Add(reader.ReadAscii8());

            reader.EnsureEnd();

            return new HandshakeRefusal(Encoding.UTF8.GetString(reason), accepted);
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return Accepted.Count == 0
                ? Reason
                : $"{Reason} (the server accepts: {string.Join(", ", Accepted)})";
        }

        #endregion

        #region ModelBase

        /// <inheritdoc/>
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            if (modelBase is not HandshakeRefusal refusal)
                return false;

            return Reason.Is(refusal.Reason) &&
                   Accepted.Is(refusal.Accepted);
        }

        /// <inheritdoc/>
        public override HandshakeRefusal Clone()
        {
            return new HandshakeRefusal(Reason, Accepted.ToList());
        }

        #endregion

        #region Properties

        /// <summary>Diagnostic text.</summary>
        public string Reason { get; }

        /// <summary>The provider ids the server accepts.</summary>
        public IReadOnlyList<string> Accepted { get; }

        #endregion
    }
}
