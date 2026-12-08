using System.Collections.Generic;
using OutWit.Communication.Exceptions;
using OutWit.Communication.Model;

namespace OutWit.Communication.Security.Pq
{
    /// <summary>
    /// The ClientHello body of <c>pq-hybrid</c> (PROTOCOL-4.md, section 3.2).
    /// </summary>
    internal sealed class PqClientHello
    {
        #region Constants

        public const int RANDOM_LENGTH = 32;

        public const int MAX_OFFERS = 4;

        public const byte FLAG_REQUIRES_IDENTITY = 0x01;

        #endregion

        #region Constructors

        public PqClientHello(byte[] random, byte flags, IReadOnlyList<PqOffer> offers, byte[] extensions)
        {
            Random = random;
            Flags = flags;
            Offers = offers;
            Extensions = extensions;
        }

        #endregion

        #region Functions

        public byte[] Encode()
        {
            var writer = new HandshakeWriter()
                .WriteU16(WitProtocol.VERSION)
                .WriteBytes(Random)
                .WriteU8(Flags)
                .WriteU8((byte)Offers.Count);

            foreach (var offer in Offers)
                writer.WriteU16(offer.Suite).WriteVec16(offer.Share);

            return writer.WriteVec16(Extensions).ToArray();
        }

        public static PqClientHello Decode(byte[] body)
        {
            var reader = new HandshakeReader(body);

            if (reader.ReadU16() != WitProtocol.VERSION)
                throw new WitExceptionHandshake("ClientHello is not version 4");

            byte[] random = reader.ReadBytes(RANDOM_LENGTH);
            byte flags = reader.ReadU8();

            int count = reader.ReadU8();
            if (count is < 1 or > MAX_OFFERS)
                throw new WitExceptionHandshake($"ClientHello must offer 1 to {MAX_OFFERS} suites");

            var offers = new List<PqOffer>(count);
            var seen = new HashSet<ushort>();
            for (int i = 0; i < count; i++)
            {
                ushort suite = reader.ReadU16();
                if (!seen.Add(suite))
                    throw new WitExceptionHandshake("ClientHello offers a suite twice");

                offers.Add(new PqOffer(suite, reader.ReadVec16()));
            }

            byte[] extensions = reader.ReadVec16();
            PqExtensions.Validate(extensions);

            reader.EnsureEnd();

            return new PqClientHello(random, flags, offers, extensions);
        }

        #endregion

        #region Properties

        public byte[] Random { get; }

        public byte Flags { get; }

        public IReadOnlyList<PqOffer> Offers { get; }

        public byte[] Extensions { get; }

        #endregion
    }
}
