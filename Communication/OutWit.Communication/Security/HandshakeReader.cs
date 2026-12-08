using System;
using System.Text;
using OutWit.Communication.Exceptions;

namespace OutWit.Communication.Security
{
    /// <summary>
    /// Reads the encoding <see cref="HandshakeWriter"/> produces. Every read checks the
    /// remaining length first, and a short or malformed input throws
    /// <see cref="WitExceptionHandshake"/>: handshake input comes from a peer that has
    /// not proven anything yet and is parsed as hostile.
    /// </summary>
    public sealed class HandshakeReader
    {
        #region Fields

        private readonly byte[] m_data;

        private readonly int m_end;

        private int m_position;

        #endregion

        #region Constructors

        /// <summary>
        /// Reads the whole array.
        /// </summary>
        /// <param name="data">The input.</param>
        public HandshakeReader(byte[] data)
            : this(data, 0, data.Length)
        {
        }

        /// <summary>
        /// Reads a slice of the array.
        /// </summary>
        /// <param name="data">The input.</param>
        /// <param name="offset">Where the slice starts.</param>
        /// <param name="count">How long it is.</param>
        public HandshakeReader(byte[] data, int offset, int count)
        {
            m_data = data;
            m_position = offset;
            m_end = offset + count;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Reads one byte.
        /// </summary>
        /// <returns>The byte.</returns>
        /// <exception cref="WitExceptionHandshake">The input ended.</exception>
        public byte ReadU8()
        {
            Require(1);
            return m_data[m_position++];
        }

        /// <summary>
        /// Reads a big-endian 16-bit unsigned integer.
        /// </summary>
        /// <returns>The value.</returns>
        /// <exception cref="WitExceptionHandshake">The input ended.</exception>
        public ushort ReadU16()
        {
            Require(2);
            var value = (ushort)((m_data[m_position] << 8) | m_data[m_position + 1]);
            m_position += 2;
            return value;
        }

        /// <summary>
        /// Reads a big-endian 32-bit unsigned integer.
        /// </summary>
        /// <returns>The value.</returns>
        /// <exception cref="WitExceptionHandshake">The input ended.</exception>
        public uint ReadU32()
        {
            Require(4);
            var value = ((uint)m_data[m_position] << 24) | ((uint)m_data[m_position + 1] << 16) |
                        ((uint)m_data[m_position + 2] << 8) | m_data[m_position + 3];
            m_position += 4;
            return value;
        }

        /// <summary>
        /// Reads a fixed number of bytes.
        /// </summary>
        /// <param name="count">How many.</param>
        /// <returns>A copy of the bytes.</returns>
        /// <exception cref="WitExceptionHandshake">The input ended.</exception>
        public byte[] ReadBytes(int count)
        {
            if (count < 0)
                throw new WitExceptionHandshake("Negative length in a handshake field");

            Require(count);
            var value = new byte[count];
            Buffer.BlockCopy(m_data, m_position, value, 0, count);
            m_position += count;
            return value;
        }

        /// <summary>
        /// Reads bytes with a one-byte length prefix.
        /// </summary>
        /// <returns>The bytes.</returns>
        public byte[] ReadVec8()
        {
            return ReadBytes(ReadU8());
        }

        /// <summary>
        /// Reads bytes with a two-byte length prefix.
        /// </summary>
        /// <returns>The bytes.</returns>
        public byte[] ReadVec16()
        {
            return ReadBytes(ReadU16());
        }

        /// <summary>
        /// Reads bytes with a four-byte length prefix, refusing anything longer than a limit
        /// before allocating.
        /// </summary>
        /// <param name="maxLength">The largest length accepted.</param>
        /// <returns>The bytes.</returns>
        /// <exception cref="WitExceptionHandshake">The declared length exceeds the limit or the input.</exception>
        public byte[] ReadVec32(int maxLength)
        {
            uint length = ReadU32();
            if (length > (uint)maxLength)
                throw new WitExceptionHandshake($"Handshake field of {length} bytes exceeds the limit of {maxLength}");

            return ReadBytes((int)length);
        }

        /// <summary>
        /// Reads an ASCII string with a one-byte length prefix.
        /// </summary>
        /// <returns>The string.</returns>
        public string ReadAscii8()
        {
            return Encoding.ASCII.GetString(ReadVec8());
        }

        /// <summary>
        /// Throws unless every byte has been read: trailing bytes are a malformed input,
        /// not something to ignore.
        /// </summary>
        /// <exception cref="WitExceptionHandshake">Bytes remain.</exception>
        public void EnsureEnd()
        {
            if (m_position != m_end)
                throw new WitExceptionHandshake($"{m_end - m_position} unexpected trailing bytes in a handshake field");
        }

        #endregion

        #region Tools

        private void Require(int count)
        {
            if (count > m_end - m_position)
                throw new WitExceptionHandshake("Handshake input ended early");
        }

        #endregion

        #region Properties

        /// <summary>
        /// How many bytes are left.
        /// </summary>
        public int Remaining => m_end - m_position;

        /// <summary>
        /// The offset of the next byte in the underlying array.
        /// </summary>
        public int Position => m_position;

        #endregion
    }
}
