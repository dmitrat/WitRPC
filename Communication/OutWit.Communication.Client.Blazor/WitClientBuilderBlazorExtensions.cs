using Microsoft.JSInterop;
using OutWit.Communication.Client.Blazor.Encryption;
using OutWit.Communication.Security.Pq;

namespace OutWit.Communication.Client.Blazor
{
    /// <summary>
    /// Builder extensions for clients that run in Blazor WebAssembly.
    /// </summary>
    public static class WitClientBuilderBlazorExtensions
    {
        #region Functions

        /// <summary>
        /// Uses <c>pq-hybrid</c> in the browser: the post-quantum handshake in managed code and
        /// AES-256-GCM through Web Crypto. Use it for clients the app builds itself; the
        /// <see cref="ChannelFactory"/> applies it on its own when
        /// <see cref="ChannelFactoryOptions.UseEncryption"/> is set.
        /// </summary>
        /// <param name="me">The options.</param>
        /// <param name="jsRuntime">The app's JavaScript runtime.</param>
        /// <param name="configure">Further settings (suites, server pins), or null.</param>
        /// <returns>The options, for chaining.</returns>
        public static WitClientBuilderOptions WithBrowserEncryption(this WitClientBuilderOptions me, IJSRuntime jsRuntime,
            Action<PqClientOptions>? configure = null)
        {
            var backend = new AeadBackendWebCrypto(jsRuntime);

            return me.WithEncryption(pq =>
            {
                pq.WithAeadBackend(backend);
                configure?.Invoke(pq);
            });
        }

        #endregion
    }
}
