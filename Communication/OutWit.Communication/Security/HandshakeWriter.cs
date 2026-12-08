using System;
using System.IO;
using System.Text;

namespace OutWit.Communication.Security
{
    /// <summary>
    /// Writes the big-endian, length-prefixed encoding PROTOCOL-4.md uses for handshake
    /// frames and provider bodies. Every encoder in the handshake goes through it, so the
    /// bytes a transcript hashes are produced in exactly one way.
    /// </summary>
    public sealed class HandshakeWriter
    {
        #region Fields

        private readonly MemoryStream m_stream = new();

        #endregion

        #region Functions

        /// <summary>
        /// Appends one byte.
        /// </summary>
        /// <param name="value">The byte.</param>
        /// <returns>The writer, for chaining.</returns>
        public HandshakeWriter WriteU8(byte value)
        {
            m_stream.WriteByte(value);
            return this;
        }

        /// <summary>
        /// Appends a 16-bit unsigned integer, big-endian.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The writer, for chaining.</returns>
        public HandshakeWriter WriteU16(ushort value)
        {
            m_stream.WriteByte((byte)(value >> 8));
            m_stream.WriteByte((byte)value);
            return this;
        }

        /// <summary>
        /// Appends a 32-bit unsigned integer, big-endian.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The writer, for chaining.</returns>
        public HandshakeWriter WriteU32(uint value)
        {
            m_stream.WriteByte((byte)(value >> 24));
            m_stream.WriteByte((byte)(value >> 16));
            m_stream.WriteByte((byte)(value >> 8));
            m_stream.WriteByte((byte)value);
            return this;
        }

        /// <summary>
        /// Appends bytes as they are, with no length prefix.
        /// </summary>
        /// <param name="value">The bytes.</param>
        /// <returns>The writer, for chaining.</returns>
        public HandshakeWriter WriteBytes(ReadOnlySpan<byte> value)
        {
            m_stream.Write(value.ToArray(), 0, value.Length);
            return this;
        }

        /// <summary>
        /// Appends bytes with a one-byte length prefix.
        /// </summary>
        /// <param name="value">At most 255 bytes.</param>
        /// <returns>The writer, for chaining.</returns>
        /// <exception cref="ArgumentException">The value is longer than 255 bytes.</exception>
        public HandshakeWriter WriteVec8(ReadOnlySpan<byte> value)
        {
            if (value.Length > byte.MaxValue)
                throw new ArgumentException("A vec8 holds at most 255 bytes", nameof(value));

            return WriteU8((byte)value.Length).WriteBytes(value);
        }

        /// <summary>
        /// Appends bytes with a two-byte length prefix.
        /// </summary>
        /// <param name="value">At most 65 535 bytes.</param>
        /// <returns>The writer, for chaining.</returns>
        /// <exception cref="ArgumentException">The value is longer than 65 535 bytes.</exception>
        public HandshakeWriter WriteVec16(ReadOnlySpan<byte> value)
        {
            if (value.Length > ushort.MaxValue)
                throw new ArgumentException("A vec16 holds at most 65535 bytes", nameof(value));

            return WriteU16((ushort)value.Length).WriteBytes(value);
        }

        /// <summary>
        /// Appends bytes with a four-byte length prefix.
        /// </summary>
        /// <param name="value">The bytes.</param>
        /// <returns>The writer, for chaining.</returns>
        public HandshakeWriter WriteVec32(ReadOnlySpan<byte> value)
        {
            return WriteU32((uint)value.Length).WriteBytes(value);
        }

        /// <summary>
        /// Appends an ASCII string with a one-byte length prefix.
        /// </summary>
        /// <param name="value">At most 255 ASCII characters.</param>
        /// <returns>The writer, for chaining.</returns>
        public HandshakeWriter WriteAscii8(string value)
        {
            return WriteVec8(Encoding.ASCII.GetBytes(value));
        }

        /// <summary>
        /// The bytes written so far.
        /// </summary>
        /// <returns>A copy of the buffer.</returns>
        public byte[] ToArray()
        {
            return m_stream.ToArray();
        }

        #endregion

        #region Properties

        /// <summary>
        /// The number of bytes written so far.
        /// </summary>
        public int Length => (int)m_stream.Length;

        #endregion
    }
}
