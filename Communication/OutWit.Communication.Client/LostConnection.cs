using System.Threading.Tasks;
using OutWit.Communication.Exceptions;
using OutWit.Communication.Security;
using OutWit.Communication.Messages;

namespace OutWit.Communication.Client
{
    /// <summary>
    /// A connection that was lost while some of what it brought still waits to be read: the session that opens
    /// it, and the calls that fail when it is read and has no answer to them.
    /// </summary>
    internal sealed class LostConnection
    {
        #region Constructors

        public LostConnection(ISecureSession? session)
        {
            Session = session;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Everything the connection brought was read: the calls without an answer fail.
        /// </summary>
        public void End()
        {
            foreach (var pending in Pending)
                pending.TrySetException(new WitExceptionTransport("Connection was lost before a response arrived"));

            Session?.Dispose();
        }

        #endregion

        #region Properties

        public ISecureSession? Session { get; }

        public TaskCompletionSource<WitMessage?>[] Pending { get; set; } = [];

        #endregion
    }
}
