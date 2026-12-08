using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using OutWit.Common.Json;
using OutWit.Common.MemoryPack;
using OutWit.Communication.Exceptions;
using OutWit.Communication.Interfaces;
using OutWit.Communication.Model;
using OutWit.Communication.Processors;
using OutWit.Communication.Serializers;
using OutWit.Communication.Server.Authorization;
using OutWit.Communication.Server.Callbacks;
using OutWit.Communication.Server.Discovery;
using OutWit.Communication.Security;
using OutWit.Communication.Security.Plain;
using OutWit.Communication.Security.Pq;

namespace OutWit.Communication.Server
{
    public static class WitServerBuilder
    {
        #region Constants

        private const string DEFAULT_DISCOVERY_IP = "239.255.255.250";
        private const int DEFAULT_DISCOVERY_PORT = 3702;

        #endregion

        public static WitServer Build(Action<WitServerBuilderOptions> optionsBuilder)
        {
            var options = new WitServerBuilderOptions();
            optionsBuilder(options);

            return Build(options);
        }

        public static WitServer Build(WitServerBuilderOptions options)
        {
            if (options.TransportFactory == null)
                throw new WitException("Transport cannot be empty");

            if (options.RequestProcessor == null)
                throw new WitException("Request processor cannot be empty");

            return new WitServer(options.TransportFactory, options.SecurityProviders.ToArray(), options.AllowLegacyProtocol3,
                options.TokenValidator, options.ParametersSerializer, options.MessageSerializer,
                options.RequestProcessor, options.DiscoveryServer, options.Logger, options.Timeout, options.Name, options.Description, options.MaxConcurrentRequests,
                options.HandshakeTimeout, options.CallbackDelivery);
        }

        #region Transport

        /// <summary>
        /// Uses a custom transport: any <see cref="ITransportServerFactory"/>, the
        /// same way the transport packages plug in their own (<c>WithWebSocket</c>,
        /// <c>WithTcp</c>, <c>WithNamedPipe</c>, <c>WithMemoryMappedFile</c>).
        /// </summary>
        public static WitServerBuilderOptions WithTransport(this WitServerBuilderOptions me, ITransportServerFactory transportFactory)
        {
            me.TransportFactory = transportFactory;
            return me;
        }

        #endregion

        #region Processor

        public static WitServerBuilderOptions WithRequestProcessor(this WitServerBuilderOptions me, IRequestProcessor requestProcessor)
        {
            me.RequestProcessor = requestProcessor;
            return me;
        }

        public static WitServerBuilderOptions WithService<TService>(this WitServerBuilderOptions me, TService service, bool isStrongAssemblyMatch = true)
            where TService: class
        {
            me.RequestProcessor = new RequestProcessor<TService>(service, isStrongAssemblyMatch);
            return me;
        }

        public static WitServerBuilderOptions WithService<TService>(this WitServerBuilderOptions me, bool isStrongAssemblyMatch = true)
            where TService : class, new ()
        {
            me.RequestProcessor = new RequestProcessor<TService>(new TService(), isStrongAssemblyMatch);
            return me;
        }

        public static WitServerBuilderOptions WithService<TService>(this WitServerBuilderOptions me, Func<TService> serviceBuilder, bool isStrongAssemblyMatch = true)
            where TService : class, new()
        {
            me.RequestProcessor = new RequestProcessor<TService>(serviceBuilder(), isStrongAssemblyMatch);
            return me;
        }

        #endregion

        #region Composite Services

        /// <summary>
        /// Starts building a composite service that can handle multiple service interfaces.
        /// </summary>
        /// <param name="me">The server builder options.</param>
        /// <param name="isStrongAssemblyMatch">Whether to use strong assembly matching for method resolution.</param>
        /// <returns>A composite service builder for chaining.</returns>
        public static CompositeServiceBuilder WithServices(this WitServerBuilderOptions me, bool isStrongAssemblyMatch = true)
        {
            return new CompositeServiceBuilder(me, isStrongAssemblyMatch);
        }

        #endregion

        #region Authorization

        public static WitServerBuilderOptions WithAccessTokenValidator(this WitServerBuilderOptions me, IAccessTokenValidator validator)
        {
            me.TokenValidator = validator;
            return me;
        }

        public static WitServerBuilderOptions WithAccessToken(this WitServerBuilderOptions me, string accessToken)
        {
            me.TokenValidator = new AccessTokenValidatorStatic(accessToken);
            return me;
        }

        public static WitServerBuilderOptions WithoutAuthorization(this WitServerBuilderOptions me)
        {
            me.TokenValidator = new AccessTokenValidatorPlain();
            return me;
        }

        #endregion

        #region Encryption

        /// <summary>
        /// Accepts only <c>pq-hybrid</c> clients: a hybrid post-quantum key exchange and
        /// AES-256-GCM records (PROTOCOL-4.md, section 3), with the default suites.
        /// </summary>
        /// <param name="me">The options.</param>
        /// <returns>The options, for chaining.</returns>
        public static WitServerBuilderOptions WithEncryption(this WitServerBuilderOptions me)
        {
            return me.WithEncryption(_ => { });
        }

        /// <summary>
        /// Accepts only <c>pq-hybrid</c> clients, configured by <paramref name="configure"/>:
        /// suites, a server identity, the AES-GCM backend.
        /// </summary>
        /// <param name="me">The options.</param>
        /// <param name="configure">Adjusts the provider's options.</param>
        /// <returns>The options, for chaining.</returns>
        public static WitServerBuilderOptions WithEncryption(this WitServerBuilderOptions me, Action<PqServerOptions> configure)
        {
            var pq = new PqServerOptions();
            configure(pq);

            return me.WithSecurity(new SecureChannelServerPq(pq));
        }

        /// <summary>
        /// Accepts only <c>plain</c> clients: no protection, for trusted local IPC. Clients
        /// must be configured with <c>WithoutEncryption()</c> as well.
        /// </summary>
        /// <param name="me">The options.</param>
        /// <returns>The options, for chaining.</returns>
        public static WitServerBuilderOptions WithoutEncryption(this WitServerBuilderOptions me)
        {
            return me.WithSecurity(new SecureChannelServerPlain());
        }

        /// <summary>
        /// Accepts exactly these providers; each client is routed to the one its Hello names.
        /// Use it for a custom provider, or to accept several at once.
        /// </summary>
        /// <param name="me">The options.</param>
        /// <param name="providers">The providers, at least one.</param>
        /// <returns>The options, for chaining.</returns>
        /// <exception cref="ArgumentException">No provider was given.</exception>
        public static WitServerBuilderOptions WithSecurity(this WitServerBuilderOptions me, params ISecureChannelServer[] providers)
        {
            if (providers.Length == 0)
                throw new ArgumentException("At least one provider is required", nameof(providers));

            me.SecurityProviders.Clear();
            me.SecurityProviders.AddRange(providers);
            return me;
        }

        /// <summary>
        /// Also accepts WitRPC 3.x clients, over protocol 3, during a migration window
        /// (PROTOCOL-4.md, section 5). An encrypting 3.x client is accepted only when the
        /// server has an encrypting provider, a plain one only when it has <c>plain</c>.
        /// </summary>
        /// <param name="me">The options.</param>
        /// <param name="allow">Whether to accept them.</param>
        /// <returns>The options, for chaining.</returns>
        public static WitServerBuilderOptions AllowLegacyProtocol3(this WitServerBuilderOptions me, bool allow = true)
        {
            me.AllowLegacyProtocol3 = allow;
            return me;
        }

        #endregion

        #region Serialization

        public static WitServerBuilderOptions WithMessageSerializer(this WitServerBuilderOptions me, IMessageSerializer serializer)
        {
            me.MessageSerializer = serializer;
            return me;
        }

        public static WitServerBuilderOptions WithParametersSerializer(this WitServerBuilderOptions me, IMessageSerializer serializer)
        {
            me.ParametersSerializer = serializer;
            return me;
        }

        #endregion

        #region Json

        public static WitServerBuilderOptions WithJson(this WitServerBuilderOptions me)
        {
            me.ParametersSerializer = new MessageSerializerJson();
            return me;
        }

        public static WitServerBuilderOptions WithJson(this WitServerBuilderOptions me, Action<JsonOptions> options)
        {
            JsonUtils.Register(options);

            return me.WithJson();
        }

        #endregion

        #region MemoryPack

        public static WitServerBuilderOptions WithMemoryPack(this WitServerBuilderOptions me)
        {
            me.ParametersSerializer = new MessageSerializerMemoryPack();
            return me;
        }

        public static WitServerBuilderOptions WithMemoryPack(this WitServerBuilderOptions me, Action<MemoryPackOptions> options)
        {
            MemoryPackUtils.Register(options);
            return me.WithMemoryPack();
        }
        
        #endregion

        #region Logger

        public static WitServerBuilderOptions WithLogger(this WitServerBuilderOptions me, ILogger logger)
        {
            me.Logger = logger;
            return me;
        }

        #endregion

        #region Discovery

        public static WitServerBuilderOptions WithName(this WitServerBuilderOptions me, string name)
        {
            me.Name = name;
            return me;
        }

        public static WitServerBuilderOptions WithDescription(this WitServerBuilderOptions me, string description)
        {
            me.Description = description;
            return me;
        }

        /// <summary>Uses a custom discovery server: any <see cref="IDiscoveryServer"/>.</summary>
        public static WitServerBuilderOptions WithDiscovery(this WitServerBuilderOptions me, IDiscoveryServer discoveryServer)
        {
            me.DiscoveryServer = discoveryServer;
            return me;
        }

        public static WitServerBuilderOptions WithDiscovery(this WitServerBuilderOptions me, DiscoveryServerOptions options)
        {
            me.DiscoveryServer = new DiscoveryServer(options);
            return me;
        }

        public static WitServerBuilderOptions WithDiscovery(this WitServerBuilderOptions me, IPAddress ipAddress, int port = DEFAULT_DISCOVERY_PORT, TimeSpan? period = null)
        {
            var mode = (period != null && period.Value != TimeSpan.Zero)
                ? DiscoveryServerMode.Continuous 
                : DiscoveryServerMode.StartStop;

            return me.WithDiscovery(new DiscoveryServerOptions
            {
                IpAddress = ipAddress,
                Port = port,
                Mode = mode,
                Period = period
            });
        }

        public static WitServerBuilderOptions WithDiscovery(this WitServerBuilderOptions me, string ipAddress, int port = DEFAULT_DISCOVERY_PORT, TimeSpan? period = null)
        {
            if(!IPAddress.TryParse(ipAddress, out var address))
                throw new WitException("Invalid IP address");

            return me.WithDiscovery(address, port, period);
        }

        public static WitServerBuilderOptions WithDiscovery(this WitServerBuilderOptions me, HostInfo hostInfo, TimeSpan? period = null)
        {
            if (hostInfo.Port == null || hostInfo.Port <= 0) 
                throw new WitException("Invalid port");

            return me.WithDiscovery(hostInfo.Host, hostInfo.Port.Value, period);
        }

        public static WitServerBuilderOptions WithDiscovery(this WitServerBuilderOptions me, TimeSpan? period = null)
        {
            return me.WithDiscovery(DEFAULT_DISCOVERY_IP, DEFAULT_DISCOVERY_PORT, period);
        }

        #endregion

        #region Timeout

        public static WitServerBuilderOptions WithTimeout(this WitServerBuilderOptions me, TimeSpan timeout)
        {
            me.Timeout = timeout;
            return me;
        }

        #endregion

        #region Concurrency

        /// <summary>
        /// Caps how many service methods the server runs at once across all
        /// connections. See <see cref="WitServerBuilderOptions.MaxConcurrentRequests"/>.
        /// </summary>
        public static WitServerBuilderOptions WithMaxConcurrentRequests(this WitServerBuilderOptions me, int maxConcurrentRequests)
        {
            me.MaxConcurrentRequests = maxConcurrentRequests;
            return me;
        }

        /// <summary>
        /// Sets how long a client has to finish the handshake before the server
        /// closes it. See <see cref="WitServerBuilderOptions.HandshakeTimeout"/>.
        /// </summary>
        public static WitServerBuilderOptions WithHandshakeTimeout(this WitServerBuilderOptions me, TimeSpan handshakeTimeout)
        {
            me.HandshakeTimeout = handshakeTimeout;
            return me;
        }

        #endregion

        #region Callbacks

        /// <summary>
        /// Configures how callbacks are delivered: whether an untargeted raise reaches every
        /// authorized connection, how many callbacks may wait per connection, and what happens
        /// beyond that. See <see cref="CallbackDeliveryOptions"/>; the defaults reproduce the
        /// pre-3.2 behaviour.
        /// </summary>
        /// <param name="me">The options.</param>
        /// <param name="configure">Sets the delivery options.</param>
        /// <returns>The options, for chaining.</returns>
        public static WitServerBuilderOptions WithCallbackDelivery(this WitServerBuilderOptions me, Action<CallbackDeliveryOptions> configure)
        {
            configure(me.CallbackDelivery);
            return me;
        }

        /// <summary>
        /// Uses the given callback delivery options.
        /// </summary>
        /// <param name="me">The options.</param>
        /// <param name="callbackDelivery">The delivery options.</param>
        /// <returns>The options, for chaining.</returns>
        public static WitServerBuilderOptions WithCallbackDelivery(this WitServerBuilderOptions me, CallbackDeliveryOptions callbackDelivery)
        {
            me.CallbackDelivery = callbackDelivery;
            return me;
        }

        /// <summary>
        /// Makes the server refuse an event raised outside a <see cref="CallbackScope"/>: every
        /// callback must name its target connection(s). For a server whose clients must never see
        /// each other's events.
        /// </summary>
        /// <param name="me">The options.</param>
        /// <returns>The options, for chaining.</returns>
        public static WitServerBuilderOptions WithTargetedCallbacksOnly(this WitServerBuilderOptions me)
        {
            me.CallbackDelivery.Mode = CallbackDeliveryMode.TargetedOnly;
            return me;
        }

        #endregion
    }

    /// <summary>
    /// Builder for composing multiple service interfaces into a single server.
    /// </summary>
    public class CompositeServiceBuilder
    {
        private readonly WitServerBuilderOptions _options;
        private readonly CompositeRequestProcessor _processor;

        internal CompositeServiceBuilder(WitServerBuilderOptions options, bool isStrongAssemblyMatch)
        {
            _options = options;
            _processor = new CompositeRequestProcessor(isStrongAssemblyMatch);
        }

        /// <summary>
        /// Adds a service to the composite.
        /// </summary>
        /// <typeparam name="TService">The service interface type.</typeparam>
        /// <param name="service">The service implementation.</param>
        /// <returns>This builder for chaining.</returns>
        public CompositeServiceBuilder AddService<TService>(TService service)
            where TService : class
        {
            _processor.Register(service);
            return this;
        }

        /// <summary>
        /// Adds a service to the composite using a factory function.
        /// </summary>
        /// <typeparam name="TService">The service interface type.</typeparam>
        /// <param name="serviceFactory">Factory function to create the service.</param>
        /// <returns>This builder for chaining.</returns>
        public CompositeServiceBuilder AddService<TService>(Func<TService> serviceFactory)
            where TService : class
        {
            _processor.Register(serviceFactory());
            return this;
        }

        /// <summary>
        /// Adds a service to the composite with explicit interface type.
        /// </summary>
        /// <typeparam name="TInterface">The service interface type.</typeparam>
        /// <typeparam name="TImplementation">The service implementation type.</typeparam>
        /// <param name="service">The service implementation.</param>
        /// <returns>This builder for chaining.</returns>
        public CompositeServiceBuilder AddService<TInterface, TImplementation>(TImplementation service)
            where TInterface : class
            where TImplementation : class, TInterface
        {
            _processor.Register<TInterface, TImplementation>(service);
            return this;
        }

        /// <summary>
        /// Completes the composite service configuration and returns to the main options builder.
        /// </summary>
        /// <returns>The server builder options for continued configuration.</returns>
        public WitServerBuilderOptions Build()
        {
            _options.RequestProcessor = _processor;
            return _options;
        }
    }
}
