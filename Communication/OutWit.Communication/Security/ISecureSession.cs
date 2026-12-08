using System;
using System.Threading;
using System.Threading.Tasks;
using OutWit.Communication.Messages;

namespace OutWit.Communication.Security
{
    /// <summary>
    /// An established secure channel: it seals the <c>Data</c> of every message this side
    /// sends after the handshake and opens every message it receives. Calls are made in
    /// wire order, one at a time per direction; a failure to open is terminal for the
    /// connection.
    /// </summary>
    public interface ISecureSession : IDisposable
    {
        /// <summary>
        /// Protects the data of an outgoing message, binding its type and id.
        /// </summary>
        /// <param name="type">The message type.</param>
        /// <param name="id">The message id.</param>
        /// <param name="data">The data; may be null.</param>
        /// <param name="cancellationToken">Cancels the operation.</param>
        /// <returns>What goes into the message's <c>Data</c> on the wire.</returns>
        ValueTask<byte[]?> SealAsync(WitMessageType type, Guid id, byte[]? data, CancellationToken cancellationToken);

        /// <summary>
        /// Authenticates and recovers the data of an incoming message.
        /// </summary>
        /// <param name="type">The message type as received.</param>
        /// <param name="id">The message id as received.</param>
        /// <param name="record">The message's <c>Data</c> as received.</param>
        /// <param name="cancellationToken">Cancels the operation.</param>
        /// <returns>The data the peer sealed; may be null.</returns>
        /// <exception cref="Exceptions.WitExceptionEncryption">The record is missing, out of order or tampered with.</exception>
        ValueTask<byte[]?> OpenAsync(WitMessageType type, Guid id, byte[]? record, CancellationToken cancellationToken);

        /// <summary>
        /// What was negotiated, for diagnostics. Contains no secrets.
        /// </summary>
        SessionSecurityInfo Info { get; }
    }
}
