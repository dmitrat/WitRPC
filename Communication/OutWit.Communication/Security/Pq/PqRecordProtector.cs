using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using OutWit.Communication.Exceptions;
using OutWit.Communication.Messages;
using OutWit.Communication.Security.Aead;

namespace OutWit.Communication.Security.Pq
{
    /// <summary>
    /// One direction of a <c>pq-hybrid</c> session (PROTOCOL-4.md, section 3.6): AES-256-GCM
    /// under that direction's key, a counter-derived nonce, the envelope's type and id bound
    /// as associated data, and usage limits. Any failure is terminal: the protector refuses
    /// every later call, and the connection is expected to close.
    /// </summary>
    internal sealed class PqRecordProtector : IDisposable
    {
        #region Constants

        public const byte DIRECTION_CLIENT_TO_SERVER = 1;

        public const byte DIRECTION_SERVER_TO_CLIENT = 2;

        public const int COUNTER_SIZE = 8;

        public const int TAG_SIZE = 16;

        public const ulong MAX_RECORDS = 1UL << 32;

        public const long MAX_BYTES = 1L << 36;

        private const byte FLAG_DATA = 0x01;

        private static readonly byte[] MAGIC = { 0x57, 0x49, 0x54, 0x34 };

        #endregion

        #region Fields

        private readonly object m_lock = new();

        private readonly IAeadKey m_key;

        private readonly byte[] m_iv;

        private readonly byte m_direction;

        private readonly ulong m_maxRecords;

        private readonly long m_maxBytes;

        private ulong m_counter;

        private long m_bytes;

        private bool m_failed;

        #endregion

        #region Constructors

        public PqRecordProtector(IAeadKey key, byte[] iv, byte direction)
            : this(key, iv, direction, MAX_RECORDS, MAX_BYTES)
        {
        }

        /// <summary>
        /// Lets tests reach the usage limits without sealing 2^32 records.
        /// </summary>
        internal PqRecordProtector(IAeadKey key, byte[] iv, byte direction, ulong maxRecords, long maxBytes)
        {
            m_key = key;
            m_iv = iv;
            m_direction = direction;
            m_maxRecords = maxRecords;
            m_maxBytes = maxBytes;
        }

        #endregion

        #region Functions

        public async ValueTask<byte[]> SealAsync(WitMessageType type, Guid id, byte[]? data)
        {
            var plaintext = new byte[1 + (data?.Length ?? 0)];
            if (data != null)
            {
                plaintext[0] = FLAG_DATA;
                Buffer.BlockCopy(data, 0, plaintext, 1, data.Length);
            }

            ulong counter;
            lock (m_lock)
            {
                if (m_failed)
                    throw new WitExceptionEncryption("The secure session has failed");

                if (m_counter >= m_maxRecords || m_bytes + plaintext.Length > m_maxBytes)
                {
                    m_failed = true;
                    throw new WitExceptionEncryption("The session key reached its usage limit; reconnect for a fresh one");
                }

                // The counter is consumed here, before the seal: a record that fails or may
                // not have been delivered is never re-sealed under the same nonce.
                counter = m_counter++;
                m_bytes += plaintext.Length;
            }

            byte[] sealedData;
            try
            {
                sealedData = await m_key.SealAsync(Nonce(counter), Aad(type, id), plaintext).ConfigureAwait(false);
            }
            catch
            {
                lock (m_lock)
                    m_failed = true;
                throw;
            }

            int cipherLength = sealedData.Length - TAG_SIZE;
            var record = new byte[COUNTER_SIZE + TAG_SIZE + cipherLength];
            WriteCounter(record, counter);
            Buffer.BlockCopy(sealedData, cipherLength, record, COUNTER_SIZE, TAG_SIZE);
            Buffer.BlockCopy(sealedData, 0, record, COUNTER_SIZE + TAG_SIZE, cipherLength);
            return record;
        }

        public async ValueTask<byte[]?> OpenAsync(WitMessageType type, Guid id, byte[]? record)
        {
            ulong expected;
            lock (m_lock)
            {
                if (m_failed)
                    throw new WitExceptionEncryption("The secure session has failed");

                expected = m_counter;
            }

            if (record == null || record.Length < COUNTER_SIZE + TAG_SIZE + 1)
                Fail("A message arrived without a valid record");

            ulong counter = ReadCounter(record!);
            if (counter != expected || counter >= m_maxRecords)
                Fail($"Out-of-order record: expected {expected}, received {counter}");

            int cipherLength = record!.Length - COUNTER_SIZE - TAG_SIZE;
            var cipherAndTag = new byte[cipherLength + TAG_SIZE];
            Buffer.BlockCopy(record, COUNTER_SIZE + TAG_SIZE, cipherAndTag, 0, cipherLength);
            Buffer.BlockCopy(record, COUNTER_SIZE, cipherAndTag, cipherLength, TAG_SIZE);

            byte[] plaintext;
            try
            {
                plaintext = await m_key.OpenAsync(Nonce(counter), Aad(type, id), cipherAndTag).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                lock (m_lock)
                    m_failed = true;

                throw e as WitExceptionEncryption ?? new WitExceptionEncryption("Record failed authentication", e);
            }

            lock (m_lock)
                m_counter++;

            if (plaintext.Length == 0 || (plaintext[0] & ~FLAG_DATA) != 0)
                Fail("Malformed record payload");

            if ((plaintext[0] & FLAG_DATA) == 0)
            {
                if (plaintext.Length != 1)
                    Fail("Malformed record payload");

                return null;
            }

            var data = new byte[plaintext.Length - 1];
            Buffer.BlockCopy(plaintext, 1, data, 0, data.Length);
            return data;
        }

        /// <summary>
        /// The 16 bytes of a GUID in RFC 9562 order (the textual order), independent of
        /// <see cref="Guid.ToByteArray"/>'s mixed endianness.
        /// </summary>
        public static byte[] GuidBytes(Guid id)
        {
            byte[] b = id.ToByteArray();
            return new[]
            {
                b[3], b[2], b[1], b[0],
                b[5], b[4],
                b[7], b[6],
                b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15]
            };
        }

        #endregion

        #region Tools

        private byte[] Nonce(ulong counter)
        {
            var nonce = (byte[])m_iv.Clone();
            for (int i = 0; i < 8; i++)
                nonce[4 + i] ^= (byte)(counter >> (56 - 8 * i));

            return nonce;
        }

        private byte[] Aad(WitMessageType type, Guid id)
        {
            var aad = new byte[MAGIC.Length + 2 + 16];
            Buffer.BlockCopy(MAGIC, 0, aad, 0, MAGIC.Length);
            aad[4] = m_direction;
            aad[5] = (byte)type;
            Buffer.BlockCopy(GuidBytes(id), 0, aad, 6, 16);
            return aad;
        }

        private static void WriteCounter(byte[] record, ulong counter)
        {
            for (int i = 0; i < COUNTER_SIZE; i++)
                record[i] = (byte)(counter >> (56 - 8 * i));
        }

        private static ulong ReadCounter(byte[] record)
        {
            ulong counter = 0;
            for (int i = 0; i < COUNTER_SIZE; i++)
                counter = (counter << 8) | record[i];

            return counter;
        }

        [DoesNotReturn]
        private void Fail(string reason)
        {
            lock (m_lock)
                m_failed = true;

            throw new WitExceptionEncryption(reason);
        }

        #endregion

        #region IDisposable

        public void Dispose()
        {
            m_key.Dispose();
        }

        #endregion
    }
}
