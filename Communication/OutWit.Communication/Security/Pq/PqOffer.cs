namespace OutWit.Communication.Security.Pq
{
    /// <summary>
    /// One suite the client offers, with its key share. The suite stays a raw number: a
    /// newer client may offer a suite this build does not know, and the server skips it.
    /// </summary>
    internal sealed class PqOffer
    {
        #region Constructors

        public PqOffer(ushort suite, byte[] share)
        {
            Suite = suite;
            Share = share;
        }

        #endregion

        #region Properties

        public ushort Suite { get; }

        public byte[] Share { get; }

        #endregion
    }
}
