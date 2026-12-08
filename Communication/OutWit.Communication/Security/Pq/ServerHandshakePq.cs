using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Utilities;
using OutWit.Communication.Exceptions;
using OutWit.Communication.Model;

namespace OutWit.Communication.Security.Pq
{
    /// <summary>
    /// The server side of a <c>pq-hybrid</c> handshake (PROTOCOL-4.md, section 3.3).
    /// </summary>
    internal sealed class ServerHandshakePq : IServerHandshake
    {
        #region Fields

        private readonly PqServerOptions m_options;

        private readonly SecureRandom m_random;

        private PqKeySchedule? m_schedule;

        private PqSuite m_suite;

        private byte[] m_identity = Array.Empty<byte>();

        private byte[] m_serverFinished = Array.Empty<byte>();

        private int m_step;

        #endregion

        #region Constructors

        public ServerHandshakePq(PqServerOptions options, SecureRandom? random = null)
        {
            m_options = options;
            m_random = random ?? new SecureRandom();
        }

        #endregion

        #region IServerHandshake

        public ValueTask<HandshakeStep> ProcessAsync(byte[] body, CancellationToken cancellationToken)
        {
            try
            {
                var step = m_step++ switch
                {
                    0 => RespondToHello(body),
                    1 => VerifyClientFinished(body),
                    _ => throw new WitExceptionHandshake("Unexpected handshake frame")
                };

                return new ValueTask<HandshakeStep>(step);
            }
            catch (WitExceptionHandshake e)
            {
                return new ValueTask<HandshakeStep>(HandshakeStep.Fail(e.Message));
            }
        }

        #endregion

        #region Tools

        private HandshakeStep RespondToHello(byte[] body)
        {
            var hello = PqClientHello.Decode(body);

            // The server's preference decides; an offer of a suite this build does not
            // know, or with a share of the wrong size, is skipped.
            PqOffer? offer = null;
            foreach (var suite in m_options.Suites)
            {
                offer = hello.Offers.FirstOrDefault(candidate =>
                    candidate.Suite == (ushort)suite && candidate.Share.Length == PqSuites.ClientShareLength(suite));

                if (offer == null)
                    continue;

                m_suite = suite;
                break;
            }

            if (offer == null)
                return HandshakeStep.Fail("No common suite");

            byte[] sharedSecret = PqKeyExchange.Respond(m_suite, offer.Share, m_random, out byte[] serverShare);

            var random = new byte[PqClientHello.RANDOM_LENGTH];
            m_random.NextBytes(random);

            byte[] core = PqServerHello.EncodeCore(random, m_suite, serverShare, Array.Empty<byte>());
            byte[] helloFrame = new HandshakeFrame(HandshakeFrameKind.Hello, SecureChannelIds.PQ_HYBRID, body).Encode();

            m_schedule = new PqKeySchedule(sharedSecret, helloFrame, core);
            Array.Clear(sharedSecret, 0, sharedSecret.Length);

            var identity = m_options.Identity;
            m_identity = identity == null
                ? PqServerHello.EncodeIdentity(null, null)
                : PqServerHello.EncodeIdentity(identity.PublicKey, identity.Sign(m_schedule.H1));

            m_serverFinished = m_schedule.ServerFinished(m_identity);

            return HandshakeStep.Reply(PqServerHello.Encode(core, m_identity, m_serverFinished));
        }

        private HandshakeStep VerifyClientFinished(byte[] body)
        {
            if (m_schedule == null)
                throw new WitExceptionHandshake("Unexpected ClientFinished");

            byte[] expected = m_schedule.ClientFinished(m_identity, m_serverFinished);
            if (body.Length != expected.Length || !Arrays.FixedTimeEquals(expected, body))
                return HandshakeStep.Fail("The client's Finished does not verify");

            var keys = m_schedule.DeriveTraffic(m_identity, m_serverFinished, body);
            m_schedule.Dispose();
            m_schedule = null;

            var info = new SessionSecurityInfo
            {
                ProviderId = SecureChannelIds.PQ_HYBRID,
                Suite = m_suite.ToString(),
                ProtocolVersion = WitProtocol.VERSION,
                IsEncrypted = true,
                SessionId = Convert.ToBase64String(keys.SessionId)
            };

            return HandshakeStep.Complete(new SecureSessionPq(m_options.AeadBackend, keys, false, info));
        }

        #endregion

        #region IDisposable

        public void Dispose()
        {
            m_schedule?.Dispose();
            m_schedule = null;
        }

        #endregion
    }
}
