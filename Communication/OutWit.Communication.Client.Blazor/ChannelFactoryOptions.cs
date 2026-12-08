using OutWit.Communication.Client;

namespace OutWit.Communication.Client.Blazor
{
    /// <summary>
    /// Configuration options for <see cref="ChannelFactory"/>.
    /// </summary>
    public sealed class ChannelFactoryOptions
    {
        /// <summary>
        /// Optional absolute base URL for the WitRPC server.
        /// When <c>null</c>, the URL is derived from <c>NavigationManager.BaseUri</c> (same origin).
        /// Use this to connect to an external server (e.g. <c>"https://api.example.com"</c>).
        /// Default: <c>null</c>.
        /// </summary>
        public string? BaseUrl { get; set; }

        /// <summary>
        /// WebSocket API path (relative to base URL).
        /// Leading <c>/</c> is trimmed automatically.
        /// Default: <c>"api"</c>.
        /// </summary>
        public string ApiPath { get; set; } = "api";

        /// <summary>
        /// Connection and request timeout in seconds.
        /// Default: 10 seconds.
        /// </summary>
        public int TimeoutSeconds { get; set; } = 10;

        /// <summary>
        /// Whether to use <c>pq-hybrid</c>: a hybrid post-quantum key exchange (P-384 + ML-KEM-1024
        /// by default) in managed code and AES-256-GCM through the Web Crypto API. When
        /// <c>false</c>, the client uses <c>plain</c>, and the server must accept it.
        /// Default: <c>true</c>.
        /// </summary>
        public bool UseEncryption { get; set; } = true;

        /// <summary>
        /// Further <c>pq-hybrid</c> settings when <see cref="UseEncryption"/> is set, e.g. the
        /// server identity pins to require.
        /// </summary>
        /// <example>
        /// <code>
        /// options.ConfigureEncryption = pq => pq.RequireServerIdentity("mldsa65:...");
        /// </code>
        /// </example>
        public Action<OutWit.Communication.Security.Pq.PqClientOptions>? ConfigureEncryption { get; set; }

        /// <summary>
        /// WebSocket send/receive buffer size in bytes.
        /// Larger values reduce the number of WebSocket frames for big messages.
        /// Default: 4096 bytes.
        /// </summary>
        public int BufferSize { get; set; } = 4096;

        /// <summary>
        /// Automatic reconnection policy.
        /// Set to <c>null</c> to disable auto-reconnect.
        /// </summary>
        public ChannelReconnectOptions? Reconnect { get; set; } = new();

        /// <summary>
        /// Per-call retry policy.
        /// Set to <c>null</c> to disable retries.
        /// </summary>
        public ChannelRetryOptions? Retry { get; set; } = new();

        /// <summary>
        /// Optional callback for advanced WitClient builder customization.
        /// Called <b>after</b> all typed settings (transport, encryption, reconnect, retry) have been applied,
        /// so it can override or extend any of them.
        /// </summary>
        /// <example>
        /// <code>
        /// options.ConfigureClient = builder =>
        /// {
        ///     builder.WithJson();          // switch serialization
        ///     builder.WithoutEncryption(); // disable encryption
        /// };
        /// </code>
        /// </example>
        public Action<WitClientBuilderOptions>? ConfigureClient { get; set; }
    }
}
