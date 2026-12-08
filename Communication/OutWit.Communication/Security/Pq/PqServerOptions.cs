using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Communication.Security.Aead;

namespace OutWit.Communication.Security.Pq
{
    /// <summary>
    /// Server settings of <c>pq-hybrid</c>: which suites to accept and in which preference,
    /// the server's identity, and the AES-GCM implementation.
    /// </summary>
    public sealed class PqServerOptions
    {
        #region Functions

        /// <summary>
        /// Sets the accepted suites, most preferred first. The server picks the first of these
        /// that the client offered. The default accepts both suites, preferring
        /// <see cref="PqSuite.SecP384r1MLKEM1024"/>.
        /// </summary>
        /// <param name="suites">The suites.</param>
        /// <returns>The options, for chaining.</returns>
        public PqServerOptions WithSuites(params PqSuite[] suites)
        {
            Suites.Clear();
            Suites.AddRange(suites);
            return this;
        }

        /// <summary>
        /// Sets the identity the server signs every handshake with.
        /// </summary>
        /// <param name="identity">The identity.</param>
        /// <returns>The options, for chaining.</returns>
        public PqServerOptions WithIdentity(ServerIdentity identity)
        {
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            return this;
        }

        /// <summary>
        /// Sets the AES-256-GCM implementation for records.
        /// </summary>
        /// <param name="backend">The backend.</param>
        /// <returns>The options, for chaining.</returns>
        public PqServerOptions WithAeadBackend(IAeadBackend backend)
        {
            AeadBackend = backend ?? throw new ArgumentNullException(nameof(backend));
            return this;
        }

        /// <summary>
        /// Checks the options before they are used.
        /// </summary>
        /// <exception cref="InvalidOperationException">No suite, an unknown one, or a duplicate.</exception>
        public void Validate()
        {
            if (Suites.Count == 0)
                throw new InvalidOperationException("pq-hybrid needs at least one suite");

            if (Suites.Any(suite => !PqSuites.IsKnown(suite)))
                throw new InvalidOperationException("pq-hybrid was given an unknown suite");

            if (Suites.Distinct().Count() != Suites.Count)
                throw new InvalidOperationException("pq-hybrid was given a suite twice");
        }

        #endregion

        #region Properties

        /// <summary>The accepted suites, most preferred first.</summary>
        public List<PqSuite> Suites { get; } = new() { PqSuite.SecP384r1MLKEM1024, PqSuite.X25519MLKEM768 };

        /// <summary>The server's identity, or null to send none.</summary>
        public ServerIdentity? Identity { get; set; }

        /// <summary>The AES-256-GCM implementation.</summary>
        public IAeadBackend AeadBackend { get; set; } = AeadBackends.Default;

        #endregion
    }
}
