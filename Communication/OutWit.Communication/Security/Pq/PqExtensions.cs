using OutWit.Communication.Exceptions;

namespace OutWit.Communication.Security.Pq
{
    /// <summary>
    /// The extension list of the hello messages: <c>{ type u16, data vec16 }*</c>. None is
    /// defined in 4.0; the list is checked for shape, bound by the transcript and otherwise
    /// ignored, so a later version can add extensions without a new provider.
    /// </summary>
    internal static class PqExtensions
    {
        #region Functions

        public static void Validate(byte[] extensions)
        {
            var reader = new HandshakeReader(extensions);
            while (reader.Remaining > 0)
            {
                reader.ReadU16();
                reader.ReadVec16();
            }

            if (reader.Remaining != 0)
                throw new WitExceptionHandshake("Malformed extension list");
        }

        #endregion
    }
}
