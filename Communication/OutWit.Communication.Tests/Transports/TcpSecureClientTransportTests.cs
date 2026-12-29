using System.Net;
using OutWit.Communication.Client.Tcp;
using OutWit.Communication.Server;

namespace OutWit.Communication.Tests.Transports
{
    /// <summary>
    /// Who decides about the server's certificate: the callback when there is one, the system when
    /// there is none. The test certificate is signed by nobody the system trusts.
    /// </summary>
    [TestFixture]
    public sealed class TcpSecureClientTransportTests
    {
        #region Constants

        private static readonly TimeSpan PATIENCE = TimeSpan.FromSeconds(15);

        #endregion

        #region Tests

        [TestCase(true)]
        [TestCase(false)]
        public async Task ValidationCallbackDecidesAboutTheCertificateTest(bool isAccepted)
        {
            var name = $"{nameof(ValidationCallbackDecidesAboutTheCertificateTest)}_{isAccepted}";
            using var server = StartServer(name);

            bool isAsked = false;
            using var transport = new TcpSecureClientTransport(new TcpSecureClientTransportOptions
            {
                Host = IPAddress.Loopback.ToString(),
                Port = Shared.PortFor($"TcpSecure:{name}"),
                TargetHost = "localhost",
                SslValidationCallback = (_, _, _, _) =>
                {
                    isAsked = true;
                    return isAccepted;
                }
            });

            Assert.That(await transport.ConnectAsync(PATIENCE, CancellationToken.None), Is.EqualTo(isAccepted));
            Assert.That(isAsked, Is.True);
        }

        [Test]
        public async Task CertificateNobodyTrustsIsRefusedWithoutACallbackTest()
        {
            var name = nameof(CertificateNobodyTrustsIsRefusedWithoutACallbackTest);
            using var server = StartServer(name);

            using var transport = new TcpSecureClientTransport(new TcpSecureClientTransportOptions
            {
                Host = IPAddress.Loopback.ToString(),
                Port = Shared.PortFor($"TcpSecure:{name}"),
                TargetHost = "localhost"
            });

            Assert.That(await transport.ConnectAsync(PATIENCE, CancellationToken.None), Is.False);
        }

        #endregion

        #region Tools

        private static WitServer StartServer(string name)
        {
            var server = Shared.GetServerBasic(TransportType.TcpSecure, SerializerType.Json, 2, name);
            server.StartWaitingForConnection();
            return server;
        }

        #endregion
    }
}
