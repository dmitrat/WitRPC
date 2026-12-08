using System.Security.Cryptography;
using Microsoft.JSInterop;
using OutWit.Communication.Client.Blazor.Encryption;
using OutWit.Communication.Exceptions;
using OutWit.Communication.Messages;
using OutWit.Communication.Security;
using OutWit.Communication.Security.Aead;
using OutWit.Communication.Security.Pq;

namespace OutWit.Communication.Client.Blazor.Tests
{
    /// <summary>
    /// The Web Crypto record backend. The JavaScript side is played by a runtime that does real
    /// AES-GCM with .NET's <see cref="AesGcm"/>, so the bytes are checked against the platform
    /// backend, and a whole pq-hybrid session runs over it against a .NET server.
    /// </summary>
    [TestFixture]
    public class AeadBackendWebCryptoTests
    {
        #region Interop Tests

        [Test]
        public async Task StaleScriptIsImportedAgainUnderAVersionedUrlTest()
        {
            var runtime = new WebCryptoRuntime { InteropCurrent = false };
            using var key = new AeadBackendWebCrypto(runtime).CreateKey(new byte[32]);

            await key.SealAsync(new byte[12], new byte[1], new byte[] { 1 });

            Assert.That(runtime.Imports, Has.Count.EqualTo(1));
            Assert.That(runtime.Imports[0], Does.Contain("_content/OutWit.Communication.Client.Blazor/js/cryptoInterop.js?v="));
        }

        [Test]
        public async Task CurrentScriptIsLeftAloneAndProbedOnceTest()
        {
            var runtime = new WebCryptoRuntime { InteropCurrent = true };
            using var key = new AeadBackendWebCrypto(runtime).CreateKey(new byte[32]);

            await key.SealAsync(new byte[12], new byte[1], new byte[] { 1 });
            await key.SealAsync(new byte[12], new byte[1], new byte[] { 2 });

            Assert.That(runtime.Imports, Is.Empty);
            Assert.That(runtime.Probes, Is.EqualTo(1));
        }

        #endregion

        #region Record Tests

        [Test]
        public async Task WebCryptoAndAesGcmProduceTheSameBytesTest()
        {
            var keyBytes = RandomNumberGenerator.GetBytes(32);
            var nonce = RandomNumberGenerator.GetBytes(12);
            var aad = RandomNumberGenerator.GetBytes(22);
            var data = RandomNumberGenerator.GetBytes(300);

            using var web = new AeadBackendWebCrypto(new WebCryptoRuntime()).CreateKey(keyBytes);
            using var platform = AeadBackendDotNet.INSTANCE.CreateKey(keyBytes);

            var fromWeb = await web.SealAsync(nonce, aad, data);

            Assert.That(fromWeb, Is.EqualTo(await platform.SealAsync(nonce, aad, data)));
            Assert.That(await web.OpenAsync(nonce, aad, fromWeb), Is.EqualTo(data));
        }

        [Test]
        public void FailedTagBecomesAnEncryptionExceptionTest()
        {
            using var key = new AeadBackendWebCrypto(new WebCryptoRuntime()).CreateKey(new byte[32]);

            Assert.That(async () => await key.OpenAsync(new byte[12], new byte[1], new byte[40]),
                Throws.TypeOf<WitExceptionEncryption>());
        }

        [Test]
        public async Task PqSessionOverWebCryptoTalksToADotNetServerTest()
        {
            var client = new SecureChannelClientPq(new PqClientOptions().WithAeadBackend(new AeadBackendWebCrypto(new WebCryptoRuntime())));
            var server = new SecureChannelServerPq();

            using var clientHandshake = client.CreateHandshake();
            using var serverHandshake = server.CreateHandshake();

            var reply = await serverHandshake.ProcessAsync(clientHandshake.Start().Send!, CancellationToken.None);
            var finish = await clientHandshake.ProcessAsync(reply.Send!, CancellationToken.None);
            var done = await serverHandshake.ProcessAsync(finish.Send!, CancellationToken.None);

            using var clientSession = finish.Session!;
            using var serverSession = done.Session!;

            var id = Guid.NewGuid();
            var request = RandomNumberGenerator.GetBytes(500);
            var record = await clientSession.SealAsync(WitMessageType.Request, id, request, CancellationToken.None);
            Assert.That(await serverSession.OpenAsync(WitMessageType.Request, id, record, CancellationToken.None), Is.EqualTo(request));

            var response = RandomNumberGenerator.GetBytes(200);
            var back = await serverSession.SealAsync(WitMessageType.Request, id, response, CancellationToken.None);
            Assert.That(await clientSession.OpenAsync(WitMessageType.Request, id, back, CancellationToken.None), Is.EqualTo(response));

            Assert.That(clientSession.Info.SessionId, Is.EqualTo(serverSession.Info.SessionId));
        }

        #endregion

        #region Mocks

        /// <summary>
        /// Plays cryptoInterop.js: AES-GCM with .NET's AesGcm, Web Crypto's output layout
        /// (ciphertext then tag), and an OperationError when a tag does not verify.
        /// </summary>
        private sealed class WebCryptoRuntime : IJSRuntime
        {
            public bool InteropCurrent { get; set; } = true;

            public int Probes { get; private set; }

            public List<string?> Imports { get; } = new();

            public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
            {
                object result = identifier switch
                {
                    "eval" => Probe(),
                    "import" => Import(args),
                    "cryptoInterop.encryptAesGcm" => Encrypt(args!),
                    "cryptoInterop.decryptAesGcm" => Decrypt(args!),
                    _ => throw new InvalidOperationException(identifier)
                };

                return new ValueTask<TValue>((TValue)result);
            }

            public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
            {
                return InvokeAsync<TValue>(identifier, args);
            }

            private object Probe()
            {
                Probes++;
                return InteropCurrent;
            }

            private object Import(object?[]? args)
            {
                Imports.Add(args?[0] as string);
                return null!;
            }

            private static string Encrypt(object?[] args)
            {
                var (key, nonce, aad, data) = Read(args);
                using var aes = new AesGcm(key, 16);

                var output = new byte[data.Length + 16];
                aes.Encrypt(nonce, data, output.AsSpan(0, data.Length), output.AsSpan(data.Length), aad);
                return Convert.ToBase64String(output);
            }

            private static string Decrypt(object?[] args)
            {
                var (key, nonce, aad, data) = Read(args);
                using var aes = new AesGcm(key, 16);

                var output = new byte[data.Length - 16];
                try
                {
                    aes.Decrypt(nonce, data.AsSpan(0, output.Length), data.AsSpan(output.Length), output, aad);
                }
                catch (CryptographicException)
                {
                    throw new JSException("OperationError");
                }

                return Convert.ToBase64String(output);
            }

            private static (byte[] Key, byte[] Nonce, byte[] Aad, byte[] Data) Read(object?[] args)
            {
                return (Convert.FromBase64String((string)args[0]!), Convert.FromBase64String((string)args[1]!),
                    Convert.FromBase64String((string)args[2]!), Convert.FromBase64String((string)args[3]!));
            }
        }

        #endregion
    }
}
