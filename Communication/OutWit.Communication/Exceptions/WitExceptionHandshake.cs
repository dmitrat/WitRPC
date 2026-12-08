using System;

namespace OutWit.Communication.Exceptions
{
    /// <summary>
    /// A secure-channel handshake could not be completed: a malformed or oversized
    /// frame, a value that fails validation, a refusal, or a peer that did not prove
    /// what the configuration requires. The connection is not usable afterwards.
    /// </summary>
    public sealed class WitExceptionHandshake : WitException
    {
        #region Constructors

        /// <summary>
        /// Creates the exception with a message.
        /// </summary>
        /// <param name="message">What went wrong, without secret material.</param>
        public WitExceptionHandshake(string message)
            : this(message, null)
        {
        }

        /// <summary>
        /// Creates the exception with a message and the exception that caused it.
        /// </summary>
        /// <param name="message">What went wrong, without secret material.</param>
        /// <param name="innerException">The cause.</param>
        public WitExceptionHandshake(string? message, Exception? innerException)
            : base(message, innerException)
        {
        }

        #endregion
    }
}
