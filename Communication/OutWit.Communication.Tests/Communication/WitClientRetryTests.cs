using OutWit.Communication.Responses;
using OutWit.Communication.Security;
using OutWit.Communication.Security.Aead;
using OutWit.Communication.Security.Plain;
using OutWit.Communication.Security.Pq;
using System.Collections.Concurrent;
using OutWit.Communication.Client;
using OutWit.Communication.Client.Authorization;
using OutWit.Communication.Client.Reconnection;
using OutWit.Communication.Interfaces;
using OutWit.Communication.Messages;
using OutWit.Communication.Model;
using OutWit.Communication.Requests;
using OutWit.Communication.Resilience;
using OutWit.Communication.Serializers;

namespace OutWit.Communication.Tests.Communication
{
    /// <summary>
    /// Retry semantics of 3.0: a client-local timeout is a
    /// <see cref="CommunicationStatus.Timeout"/> (not a server fault), retry is
    /// restricted to methods the consumer declared idempotent, and every retry
    /// attempt of one call carries the same <see cref="WitRequest.InvocationId"/>.
    /// </summary>
    [TestFixture]
    public sealed class WitClientRetryTests
    {
        #region Tests

        [Test]
        public async Task UnmarkedMethodIsNotRetriedTest()
        {
            var transport = new SilentTransport();
            using var client = await CreateClientAsync(transport, options =>
            {
                options.Enabled = true;
                options.MaxRetries = 2;
                options.InitialDelay = TimeSpan.FromMilliseconds(10);
            });

            var response = await client.SendRequest(new WitRequest { MethodName = "DoWork" });

            Assert.That(response.Status, Is.EqualTo(CommunicationStatus.Timeout));
            Assert.That(transport.SentFrames.Count, Is.EqualTo(1));
        }

        [Test]
        public async Task IdempotentMethodIsRetriedWithSameInvocationIdTest()
        {
            var transport = new SilentTransport();
            using var client = await CreateClientAsync(transport, options =>
            {
                options.Enabled = true;
                options.MaxRetries = 2;
                options.InitialDelay = TimeSpan.FromMilliseconds(10);
                options.MarkIdempotent("DoWork");
            });

            var response = await client.SendRequest(new WitRequest { MethodName = "DoWork" });

            Assert.That(response.Status, Is.EqualTo(CommunicationStatus.Timeout));
            Assert.That(transport.SentFrames.Count, Is.EqualTo(3), "one attempt plus two retries");

            var serializer = new MessageSerializerMemoryPack();
            var invocationIds = transport.SentFrames
                .Select(frame => serializer.Deserialize<WitMessage>(frame))
                .Select(message => serializer.Deserialize<WitRequest>(message!.Data!)!.InvocationId)
                .Distinct()
                .ToArray();

            Assert.That(invocationIds, Has.Length.EqualTo(1));
            Assert.That(invocationIds[0], Is.Not.EqualTo(Guid.Empty));
        }

        [Test]
        public async Task RetryAllMethodsOverridesDeclarationsTest()
        {
            var transport = new SilentTransport();
            using var client = await CreateClientAsync(transport, options =>
            {
                options.Enabled = true;
                options.MaxRetries = 1;
                options.InitialDelay = TimeSpan.FromMilliseconds(10);
                options.RetryAllMethods = true;
            });

            var response = await client.SendRequest(new WitRequest { MethodName = "UndeclaredCommand" });

            Assert.That(response.Status, Is.EqualTo(CommunicationStatus.Timeout));
            Assert.That(transport.SentFrames.Count, Is.EqualTo(2));
        }

        [Test]
        public async Task DisconnectFaultsInFlightRequestTest()
        {
            var transport = new SilentTransport();

            // No client timeout: without the disconnect faulting the in-flight
            // request, this call would wait forever.
            using var client = await CreateClientAsync(transport, _ => { }, timeout: System.Threading.Timeout.InfiniteTimeSpan);

            var task = client.SendRequest(new WitRequest { MethodName = "DoWork" });

            Assert.That(SpinWait.SpinUntil(() => transport.SentFrames.Count == 1, TimeSpan.FromSeconds(5)), Is.True);

            transport.RaiseDisconnected();

            var response = await task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(response.Status, Is.EqualTo(CommunicationStatus.TransportError));
        }

        #endregion

        #region Helpers

        /// <summary>
        /// A connected client: since 4.0 nothing but the handshake leaves before the secure
        /// session exists, so the silent transport answers the plain handshake and the
        /// authorization, and stays silent for everything after.
        /// </summary>
        private static async Task<WitClient> CreateClientAsync(SilentTransport transport, Action<RetryOptions> configureRetry, TimeSpan? timeout = null)
        {
            var retryOptions = new RetryOptions();
            configureRetry(retryOptions);

            var client = new WitClient(
                transport,
                new SecureChannelClientPlain(),
                new AccessTokenProviderStatic(string.Empty),
                new MessageSerializerJson(),
                new MessageSerializerMemoryPack(),
                new ReconnectionOptions(),
                retryOptions,
                logger: null,
                timeout: timeout ?? TimeSpan.FromMilliseconds(150));

            Assert.That(await client.ConnectAsync(TimeSpan.FromSeconds(5), CancellationToken.None), Is.True, "connect");
            return client;
        }

        /// <summary>A transport that completes the handshake, then records every request and never answers.</summary>
        private sealed class SilentTransport : ITransportClient
        {
            public event TransportDataEventHandler Callback = delegate { };

            public event TransportEventHandler Disconnected = delegate { };

            public Guid Id { get; } = Guid.NewGuid();

            public string? Address => "test://silent";

            public ConcurrentQueue<byte[]> SentFrames { get; } = new();

            public Task<bool> ConnectAsync(TimeSpan timeout, CancellationToken cancellationToken)
            {
                return Task.FromResult(true);
            }

            public Task<bool> ConnectAsync(CancellationToken cancellationToken)
            {
                return Task.FromResult(true);
            }

            public Task Disconnect()
            {
                return Task.CompletedTask;
            }

            public Task SendBytesAsync(byte[] data)
            {
                var message = SERIALIZER.Deserialize<WitMessage>(data)!;

                switch (message.Type)
                {
                    case WitMessageType.Initialization:
                        Reply(message, new HandshakeFrame(HandshakeFrameKind.Continue, SecureChannelIds.PLAIN, Array.Empty<byte>()).Encode());
                        break;
                    case WitMessageType.Authorization:
                        Reply(message, SERIALIZER.Serialize(new WitResponseAuthorization { IsAuthorized = true }));
                        break;
                    default:
                        SentFrames.Enqueue(data);
                        break;
                }

                return Task.CompletedTask;
            }

            private void Reply(WitMessage request, byte[] data)
            {
                var reply = SERIALIZER.Serialize(new WitMessage { Id = request.Id, Type = request.Type, Data = data });
                Task.Run(() => Callback(Id, reply));
            }

            private static readonly MessageSerializerMemoryPack SERIALIZER = new();

            public void RaiseDisconnected()
            {
                Disconnected(Id);
            }

            public void Dispose()
            {
            }
        }

        #endregion
    }
}
