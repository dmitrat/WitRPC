using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OutWit.Communication.Client;
using OutWit.Communication.Interfaces;
using OutWit.Communication.Security;

namespace OutWit.Communication.Client.DependencyInjection
{
    /// <summary>
    /// Extension methods for configuring <see cref="WitClientBuilderContext"/> with services resolved from <see cref="IServiceProvider"/>.
    /// </summary>
    public static class WitClientBuilderContextExtensions
    {
        #region Logger

        /// <summary>
        /// Configures the logger by resolving <typeparamref name="TLogger"/> from the service provider.
        /// </summary>
        /// <typeparam name="TLogger">The logger type to resolve, e.g. <c>ILogger&lt;MyApp&gt;</c>.</typeparam>
        /// <param name="context">The client builder context.</param>
        /// <returns>The client builder context for chaining.</returns>
        public static WitClientBuilderContext WithLogger<TLogger>(this WitClientBuilderContext context)
            where TLogger : ILogger
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));

            context.Logger = context.ServiceProvider.GetRequiredService<TLogger>();
            return context;
        }

        /// <summary>
        /// Configures the logger by resolving <see cref="ILoggerFactory"/> from the service provider
        /// and creating a logger with the specified category name.
        /// </summary>
        /// <param name="context">The client builder context.</param>
        /// <param name="categoryName">The category name for the logger.</param>
        /// <returns>The client builder context for chaining.</returns>
        public static WitClientBuilderContext WithLogger(this WitClientBuilderContext context, string categoryName)
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));
            if (categoryName == null)
                throw new ArgumentNullException(nameof(categoryName));

            var loggerFactory = context.ServiceProvider.GetRequiredService<ILoggerFactory>();
            context.Logger = loggerFactory.CreateLogger(categoryName);
            return context;
        }

        #endregion

        #region Authorization

        /// <summary>
        /// Configures the access token provider by resolving <typeparamref name="TProvider"/> from the service provider.
        /// </summary>
        /// <typeparam name="TProvider">The access token provider type to resolve.</typeparam>
        /// <param name="context">The client builder context.</param>
        /// <returns>The client builder context for chaining.</returns>
        public static WitClientBuilderContext WithAccessTokenProvider<TProvider>(this WitClientBuilderContext context)
            where TProvider : IAccessTokenProvider
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));

            context.TokenProvider = context.ServiceProvider.GetRequiredService<TProvider>();
            return context;
        }

        #endregion

        #region Encryption

        /// <summary>
        /// Uses the secure-channel provider <typeparamref name="TProvider"/> resolved from the
        /// service provider, e.g. a custom one.
        /// </summary>
        /// <typeparam name="TProvider">The provider type to resolve.</typeparam>
        /// <param name="context">The client builder context.</param>
        /// <returns>The client builder context for chaining.</returns>
        public static WitClientBuilderContext WithSecurity<TProvider>(this WitClientBuilderContext context)
            where TProvider : ISecureChannelClient
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));

            context.Security = context.ServiceProvider.GetRequiredService<TProvider>();
            return context;
        }

        #endregion

        #region Transport

        /// <summary>
        /// Uses the <typeparamref name="TTransport"/> registered in the container as the transport.
        /// </summary>
        public static WitClientBuilderContext WithTransport<TTransport>(this WitClientBuilderContext context)
            where TTransport : ITransportClient
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));

            context.Transport = context.ServiceProvider.GetRequiredService<TTransport>();
            return context;
        }

        #endregion
    }
}
