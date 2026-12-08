using System;
using System.Threading;
using System.Threading.Tasks;

namespace OutWit.Communication.Security
{
    /// <summary>
    /// One client handshake. <see cref="Start"/> gives the Hello body; every body the
    /// server answers with goes to <see cref="ProcessAsync"/> until a step carries the
    /// session or a failure. Only frame bodies cross this interface: the client frames
    /// them, sends them and matches the replies.
    /// </summary>
    public interface IClientHandshake : IDisposable
    {
        /// <summary>
        /// Produces the first step: the Hello body, which always expects a reply.
        /// </summary>
        /// <returns>The step to send.</returns>
        HandshakeStep Start();

        /// <summary>
        /// Consumes the body of the server's reply and produces the next step.
        /// </summary>
        /// <param name="body">The reply body.</param>
        /// <param name="cancellationToken">Cancels the step.</param>
        /// <returns>The next step.</returns>
        ValueTask<HandshakeStep> ProcessAsync(byte[] body, CancellationToken cancellationToken);
    }
}
