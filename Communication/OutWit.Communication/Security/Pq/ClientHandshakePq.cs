using System;
using System.Collections.Generic;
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
    /// The client side of a <c>pq-hybrid</c> handshake (PROTOCOL-4.md, section 3.4).
    /// </summary>
    internal sealed class ClientHandshakePq : IClientHandshake
    {
        #region Fields

        private readonly PqClientOptions m_options;

        private readonly SecureRandom m_random;

        private List<PqClientKeyShare>? m_shares;

        private byte[]? m_helloFrame;

        private bool m_finished;

        #endregion

        #region Constructors

        public ClientHandshakePq(PqClientOptions options, SecureRandom? random = null)
        {
            m_options = options;
            m_random = random ?? new SecureRandom();
        }

        #endregion

        #region IClientHandshake

        public HandshakeStep Start()
        {
            if (m_helloFrame != null)
                return HandshakeStep.Fail("The handshake was already started");

            var random = new byte[PqClientHello.RANDOM_LENGTH];
            m_random.NextBytes(random);

            m_shares = m_options.Suites.Select(suite => new PqClientKeyShare(suite, m_random)).ToList();

            var hello = new PqClientHello(
                random,
                m_options.ServerPins.Count > 0 ? PqClientHello.FLAG_REQUIRES_IDENTITY : (byte)0,
                m_shares.Select(share => new PqOffer((ushort)share.Suite, share.Share)).ToList(),
                Array.Empty<byte>());

            byte[] body = hello.Encode();
            m_helloFrame = new HandshakeFrame(HandshakeFrameKind.Hello, SecureChannelIds.PQ_HYBRID, body).Encode();

            return HandshakeStep.Reply(body);
        }

        public ValueTask<HandshakeStep> ProcessAsync(byte[] body, CancellationToken cancellationToken)
        {
            try
            {
                return new ValueTask<HandshakeStep>(Finish(body));
            }
            catch (WitExceptionHandshake e)
            {
                return new ValueTask<HandshakeStep>(HandshakeStep.Fail(e.Message));
            }
            finally
            {
                m_shares = null;
            }
        }

        #endregion

        #region Tools

        private HandshakeStep Finish(byte[] body)
        {
            if (m_finished || m_helloFrame == null || m_shares == null)
                throw new WitExceptionHandshake("Unexpected ServerHello");

            m_finished = true;

            var hello = PqServerHello.Decode(body);

            var share = m_shares.FirstOrDefault(candidate => (ushort)candidate.Suite == hello.Suite)
                        ?? throw new WitExceptionHandshake("The server chose a suite the client did not offer");

            if (hello.Share.Length != PqSuites.ServerShareLength(share.Suite))
                throw new WitExceptionHandshake("Server key share has the wrong length");

            byte[] sharedSecret = share.Complete(hello.Share);

            using var schedule = new PqKeySchedule(sharedSecret, m_helloFrame, hello.Core);
            Array.Clear(sharedSecret, 0, sharedSecret.Length);

            string peer = VerifyIdentity(hello, schedule.H1);

            if (!Arrays.FixedTimeEquals(schedule.ServerFinished(hello.Identity), hello.Finished))
                throw new WitExceptionHandshake("The server's Finished does not verify");

            byte[] clientFinished = schedule.ClientFinished(hello.Identity, hello.Finished);
            var keys = schedule.DeriveTraffic(hello.Identity, hello.Finished, clientFinished);

            var info = new SessionSecurityInfo
            {
                ProviderId = SecureChannelIds.PQ_HYBRID,
                Suite = share.Suite.ToString(),
                ProtocolVersion = WitProtocol.VERSION,
                IsEncrypted = true,
                IsPeerAuthenticated = peer.Length > 0,
                PeerIdentity = peer,
                SessionId = Convert.ToBase64String(keys.SessionId)
            };

            return HandshakeStep.Complete(new SecureSessionPq(m_options.AeadBackend, keys, true, info), clientFinished);
        }

        private string VerifyIdentity(PqServerHello hello, byte[] signedTranscript)
        {
            if (m_options.ServerPins.Count == 0)
                return "";

            if (hello.IdentityPublicKey == null || hello.IdentitySignature == null)
                throw new WitExceptionHandshake("The server did not prove its identity, and the client requires it");

            string pin = ServerIdentity.ComputePin(hello.IdentityPublicKey);
            if (!m_options.ServerPins.Contains(pin))
                throw new WitExceptionHandshake($"The server's identity {pin} matches no configured pin");

            if (!ServerIdentity.Verify(hello.IdentityPublicKey, signedTranscript, hello.IdentitySignature))
                throw new WitExceptionHandshake("The server's identity signature does not verify");

            return pin;
        }

        #endregion

        #region IDisposable

        public void Dispose()
        {
            m_shares = null;
        }

        #endregion
    }
}
