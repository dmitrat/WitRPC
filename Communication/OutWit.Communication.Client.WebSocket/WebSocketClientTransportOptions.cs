using System;
using OutWit.Common.Abstract;
using OutWit.Common.Values;
using OutWit.Communication.Utils;

namespace OutWit.Communication.Client.WebSocket
{
    public class WebSocketClientTransportOptions : ModelBase
    {
        #region Constants

        private static readonly TimeSpan DEFAULT_KEEP_ALIVE_INTERVAL = TimeSpan.FromSeconds(30);

        private static readonly TimeSpan DEFAULT_KEEP_ALIVE_TIMEOUT = TimeSpan.FromMinutes(2);

        #endregion

        #region Functions

        public override string ToString()
        {
            return $"Url: {Url}, BufferSize: {BufferSize}";
        }

        #endregion

        #region Model Base

        public override bool Is(ModelBase modelBase, double tolerance = 1E-07)
        {
            if (!(modelBase is WebSocketClientTransportOptions options))
                return false;

            return Url.Is(options.Url) &&
                   BufferSize.Is(options.BufferSize) &&
                   KeepAliveInterval.Is(options.KeepAliveInterval) &&
                   KeepAliveTimeout.Is(options.KeepAliveTimeout);
        }

        public override WebSocketClientTransportOptions Clone()
        {
            return new WebSocketClientTransportOptions
            {
                MaxMessageSize = MaxMessageSize,
                Url = Url,
                BufferSize = BufferSize,
                KeepAliveInterval = KeepAliveInterval,
                KeepAliveTimeout = KeepAliveTimeout
            };
        }

        #endregion

        #region Properties

        /// <summary>The largest frame accepted from the peer, in bytes. Larger frames close the connection instead of being allocated.</summary>
        public long MaxMessageSize { get; set; } = StreamFrameReader.DEFAULT_MAX_MESSAGE_SIZE;

        public string? Url { get; set; }

        public int BufferSize { get; set; }

        /// <summary>
        /// How long a connection may bring nothing before the client asks the server for a sign of life
        /// (a WebSocket ping). Zero or <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> turns it off.
        /// Not used in a browser, which keeps its connections itself.
        /// </summary>
        public TimeSpan KeepAliveInterval { get; set; } = DEFAULT_KEEP_ALIVE_INTERVAL;

        /// <summary>
        /// How long the client waits for the answer to its ping before it gives the connection up and
        /// reports the loss. Without it a connection that died without a word - a machine that slept, a
        /// router that forgot it - is noticed only when the system gives the socket up, which takes a
        /// quarter of an hour or more. <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> turns it off.
        /// <para>
        /// The ping waits behind everything that was sent before it and is not through yet. Two minutes let
        /// a full send buffer of 4 MB drain over a line of half a megabit a second and leave as much time
        /// again, so a large upload over a thin line is not taken for a dead one. Needs .NET 9 or later.
        /// </para>
        /// </summary>
        public TimeSpan KeepAliveTimeout { get; set; } = DEFAULT_KEEP_ALIVE_TIMEOUT;

        #endregion
    }
}
