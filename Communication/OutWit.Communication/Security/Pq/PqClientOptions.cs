using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Communication.Security.Aead;

namespace OutWit.Communication.Security.Pq
{
    /// <summary>
    /// Client settings of <c>pq-hybrid</c>: which suites to offer, which server identities to
    /// accept, and which AES-GCM implementation to use.
    /// </summary>
    public sealed class PqClientOptions
    {
        #region Functions

        /// <summary>
        /// Sets the suites to offer, most preferred first (at most four). Each offered suite
        /// costs a key share in the Hello. The default is <see cref="PqSuite.SecP384r1MLKEM1024"/>.
        /// </summary>
        /// <param name="suites">The suites.</param>
        /// <returns>The options, for chaining.</returns>
        public PqClientOptions WithSuite(params PqSuite[] suites)
        {
            Suites.Clear();
            Suites.AddRange(suites);
            return this;
        }

        /// <summary>
        /// Requires the server to prove an identity whose pin is one of
        /// <paramref name="pins"/>. Several pins allow a key to be rotated.
        /// </summary>
        /// <param name="pins">Pins as produced by <see cref="ServerIdentity.Pin"/>.</param>
        /// <returns>The options, for chaining.</returns>
        /// <exception cref="ArgumentException">A pin is malformed.</exception>
        public PqClientOptions RequireServerIdentity(params string[] pins)
        {
            foreach (string pin in pins)
            {
                if (!ServerIdentity.IsValidPin(pin))
                    throw new ArgumentException($"'{pin}' is not an ML-DSA-65 pin", nameof(pins));

                if (!ServerPins.Contains(pin))
                    ServerPins.Add(pin);
            }

            return this;
        }

        /// <summary>
        /// Sets the AES-256-GCM implementation for records.
        /// </summary>
        /// <param name="backend">The backend.</param>
        /// <returns>The options, for chaining.</returns>
        public PqClientOptions WithAeadBackend(IAeadBackend backend)
        {
            AeadBackend = backend ?? throw new ArgumentNullException(nameof(backend));
            return this;
        }

        /// <summary>
        /// Checks the options before they are used.
        /// </summary>
        /// <exception cref="InvalidOperationException">No suite, too many, an unknown one, or a duplicate.</exception>
        public void Validate()
        {
            if (Suites.Count is < 1 or > PqClientHello.MAX_OFFERS)
                throw new InvalidOperationException($"pq-hybrid needs 1 to {PqClientHello.MAX_OFFERS} suites");

            if (Suites.Any(suite => !PqSuites.IsKnown(suite)))
                throw new InvalidOperationException("pq-hybrid was given an unknown suite");

            if (Suites.Distinct().Count() != Suites.Count)
                throw new InvalidOperationException("pq-hybrid was given a suite twice");
        }

        #endregion

        #region Properties

        /// <summary>The suites to offer, most preferred first.</summary>
        public List<PqSuite> Suites { get; } = new() { PqSuite.SecP384r1MLKEM1024 };

        /// <summary>Accepted server identity pins; empty means the server is not authenticated here.</summary>
        public List<string> ServerPins { get; } = new();

        /// <summary>The AES-256-GCM implementation.</summary>
        public IAeadBackend AeadBackend { get; set; } = AeadBackends.Default;

        #endregion
    }
}
