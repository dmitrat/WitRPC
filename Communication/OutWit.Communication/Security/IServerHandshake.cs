using System;
using System.Threading;
using System.Threading.Tasks;

namespace OutWit.Communication.Security
{
    /// <summary>
    /// One server handshake. Each body the client sends (the Hello first) goes to
    /// <see cref="ProcessAsync"/>; a step's <see cref="HandshakeStep.Send"/> is the reply,
    /// and a step with a <see cref="HandshakeStep.Session"/> ends the handshake.
    /// </summary>
    public interface IServerHandshake : IDisposable
    {
        /// <summary>
        /// Consumes one client body and produces the server's step.
        /// </summary>
        /// <param name="body">The body of the client's frame.</param>
        /// <param name="cancellationToken">Cancels the step.</param>
        /// <returns>The step.</returns>
        ValueTask<HandshakeStep> ProcessAsync(byte[] body, CancellationToken cancellationToken);
    }
}
