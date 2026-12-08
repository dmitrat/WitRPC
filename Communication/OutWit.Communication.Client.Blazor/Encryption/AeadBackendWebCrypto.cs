using Microsoft.JSInterop;
using OutWit.Communication.Exceptions;
using OutWit.Communication.Security.Aead;

namespace OutWit.Communication.Client.Blazor.Encryption
{
    /// <summary>
    /// AES-256-GCM through the browser's Web Crypto API, for Blazor WebAssembly, where .NET's
    /// <c>AesGcm</c> is not available. Only the record cipher runs in JavaScript; the
    /// post-quantum handshake runs in managed code.
    /// </summary>
    public sealed class AeadBackendWebCrypto : IAeadBackend
    {
        #region Constants

        /// <summary>
        /// Tells a current interop script from a stale cached one. The script sits at a stable
        /// static-web-asset path, and a host that sends no Cache-Control for static assets lets a
        /// browser keep an old copy without the AES-GCM functions.
        /// </summary>
        private const string INTEROP_PROBE =
            "typeof window.cryptoInterop === 'object' && typeof window.cryptoInterop.encryptAesGcm === 'function'";

        /// <summary>
        /// The versioned URL a stale browser is sent to: a URL the cache has never seen.
        /// </summary>
        private static readonly string INTEROP_MODULE_URL =
            "./_content/OutWit.Communication.Client.Blazor/js/cryptoInterop.js?v=" +
            (typeof(AeadBackendWebCrypto).Assembly.GetName().Version?.ToString(3) ?? "4");

        #endregion

        #region Fields

        private readonly SemaphoreSlim m_interopGate = new(1, 1);

        private bool m_interopReady;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates the backend.
        /// </summary>
        /// <param name="jsRuntime">The JavaScript runtime of the Blazor app.</param>
        public AeadBackendWebCrypto(IJSRuntime jsRuntime)
        {
            Runtime = jsRuntime;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Makes sure the browser runs the interop script this package expects, importing it
        /// again under a versioned URL when the probe finds a stale copy.
        /// </summary>
        /// <returns>A task that completes when the interop is usable.</returns>
        public async Task EnsureInteropAsync()
        {
            if (m_interopReady)
                return;

            await m_interopGate.WaitAsync();
            try
            {
                if (m_interopReady)
                    return;

                bool current;
                try
                {
                    current = await Runtime.InvokeAsync<bool>("eval", INTEROP_PROBE);
                }
                catch (Exception)
                {
                    current = false;
                }

                if (!current)
                {
                    try
                    {
                        await Runtime.InvokeAsync<IJSObjectReference>("import", INTEROP_MODULE_URL);
                    }
                    catch (JSException e)
                    {
                        throw new WitExceptionEncryption("The WitRPC crypto interop script could not be loaded", e);
                    }
                }

                m_interopReady = true;
            }
            finally
            {
                m_interopGate.Release();
            }
        }

        #endregion

        #region IAeadBackend

        /// <inheritdoc/>
        public IAeadKey CreateKey(byte[] key)
        {
            return new AeadKeyWebCrypto(this, key);
        }

        /// <inheritdoc/>
        public string Name => "WebCrypto";

        #endregion

        #region Properties

        internal IJSRuntime Runtime { get; }

        #endregion
    }
}
