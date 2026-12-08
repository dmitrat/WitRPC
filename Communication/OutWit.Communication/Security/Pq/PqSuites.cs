using System;

namespace OutWit.Communication.Security.Pq
{
    /// <summary>
    /// Sizes and names of the <see cref="PqSuite"/> values.
    /// </summary>
    internal static class PqSuites
    {
        #region Constants

        public const int P384_POINT = 97;

        public const int P384_SECRET = 48;

        public const int X25519_KEY = 32;

        public const int MLKEM768_EK = 1184;

        public const int MLKEM768_CT = 1088;

        public const int MLKEM1024_EK = 1568;

        public const int MLKEM1024_CT = 1568;

        public const int MLKEM_SECRET = 32;

        #endregion

        #region Functions

        public static bool IsKnown(PqSuite suite)
        {
            return suite is PqSuite.SecP384r1MLKEM1024 or PqSuite.X25519MLKEM768;
        }

        public static int ClientShareLength(PqSuite suite)
        {
            return suite switch
            {
                PqSuite.SecP384r1MLKEM1024 => P384_POINT + MLKEM1024_EK,
                PqSuite.X25519MLKEM768 => MLKEM768_EK + X25519_KEY,
                _ => throw new ArgumentOutOfRangeException(nameof(suite))
            };
        }

        public static int ServerShareLength(PqSuite suite)
        {
            return suite switch
            {
                PqSuite.SecP384r1MLKEM1024 => P384_POINT + MLKEM1024_CT,
                PqSuite.X25519MLKEM768 => MLKEM768_CT + X25519_KEY,
                _ => throw new ArgumentOutOfRangeException(nameof(suite))
            };
        }

        #endregion
    }
}
