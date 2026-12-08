using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OutWit.Communication.Client.Authorization;
using OutWit.Communication.Client.Reconnection;
using OutWit.Communication.Interfaces;
using OutWit.Communication.Resilience;
using OutWit.Communication.Security;
using OutWit.Communication.Security.Plain;
using OutWit.Communication.Serializers;

namespace OutWit.Communication.Client
{
    public class WitClientBuilderOptions : ISerializationOptions
    {
        #region Constructors

        public WitClientBuilderOptions()
        {
            ParametersSerializer = new MessageSerializerJson();
            MessageSerializer = new MessageSerializerMemoryPack();
            Security = new SecureChannelClientPlain();
            TokenProvider = new AccessTokenProviderPlain();
            ReconnectionOptions = new ReconnectionOptions();
            RetryOptions = new RetryOptions();

            Logger = null;
            Timeout = null;
        }

        #endregion

        #region Properties

        public ITransportClient? Transport { get; set; }

        public IMessageSerializer ParametersSerializer { get; set; }
        
        public IMessageSerializer MessageSerializer { get; set; }

        /// <summary>
        /// The secure-channel provider. <c>plain</c> by default, as in 3.x, so local IPC needs
        /// no configuration; set with <c>WithEncryption()</c>, <c>WithoutEncryption()</c> or
        /// <c>WithSecurity(...)</c>. The server must accept the same provider.
        /// </summary>
        public ISecureChannelClient Security { get; set; }

        public IAccessTokenProvider TokenProvider { get; set; }

        public ReconnectionOptions ReconnectionOptions { get; set; }

        public RetryOptions RetryOptions { get; set; }

        public ILogger? Logger { get; set; }

        public TimeSpan? Timeout { get; set; }

        #endregion
    }
}
