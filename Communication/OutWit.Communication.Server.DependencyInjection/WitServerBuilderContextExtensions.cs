using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OutWit.Communication.Interfaces;
using OutWit.Communication.Security;
using OutWit.Communication.Server;

namespace OutWit.Communication.Server.DependencyInjection
{
    /// <summary>
    /// Extension methods for configuring <see cref="WitServerBuilderContext"/> with services resolved from <see cref="IServiceProvider"/>.
    /// </summary>
    public static class WitServerBuilderContextExtensions
    {
        #region Logger

        /// <summary>
        /// Configures the logger by resolving <typeparamref name="TLogger"/> from the service provider.
        /// </summary>
        /// <typeparam name="TLogger">The logger type to resolve, e.g. <c>ILogger&lt;MyServer&gt;</c>.</typeparam>
        /// <param name="context">The server builder context.</param>
        /// <returns>The server builder context for chaining.</returns>
        public static WitServerBuilderContext WithLogger<TLogger>(this WitServerBuilderContext context)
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
        /// <param name="context">The server builder context.</param>
        /// <param name="categoryName">The category name for the logger.</param>
        /// <returns>The server builder context for chaining.</returns>
        public static WitServerBuilderContext WithLogger(this WitServerBuilderContext context, string categoryName)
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
        /// Configures the access token validator by resolving <typeparamref name="TValidator"/> from the service provider.
        /// </summary>
        /// <typeparam name="TValidator">The access token validator type to resolve.</typeparam>
        /// <param name="context">The server builder context.</param>
        /// <returns>The server builder context for chaining.</returns>
        public static WitServerBuilderContext WithAccessTokenValidator<TValidator>(this WitServerBuilderContext context)
            where TValidator : IAccessTokenValidator
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));

            context.TokenValidator = context.ServiceProvider.GetRequiredService<TValidator>();
            return context;
        }

        #endregion

        #region Encryption

        /// <summary>
        /// Accepts exactly the secure-channel provider <typeparamref name="TProvider"/> resolved
        /// from the service provider, e.g. a custom one.
        /// </summary>
        /// <typeparam name="TProvider">The provider type to resolve.</typeparam>
        /// <param name="context">The server builder context.</param>
        /// <returns>The server builder context for chaining.</returns>
        public static WitServerBuilderContext WithSecurity<TProvider>(this WitServerBuilderContext context)
            where TProvider : ISecureChannelServer
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));

            context.SecurityProviders.Clear();
            context.SecurityProviders.Add(context.ServiceProvider.GetRequiredService<TProvider>());
            return context;
        }

        #endregion

        #region Service

        /// <summary>
        /// Configures the request processor by resolving <typeparamref name="TService"/> from the service provider.
        /// </summary>
        /// <typeparam name="TService">The service interface type to resolve.</typeparam>
        /// <param name="context">The server builder context.</param>
        /// <param name="isStrongAssemblyMatch">Whether to use strong assembly matching.</param>
        /// <returns>The server builder context for chaining.</returns>
        public static WitServerBuilderContext WithService<TService>(this WitServerBuilderContext context, bool isStrongAssemblyMatch = true)
            where TService : class
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));

            var service = context.ServiceProvider.GetRequiredService<TService>();
            context.WithService(service, isStrongAssemblyMatch);
            return context;
        }

        #endregion

        #region Processor

        /// <summary>
        /// Uses the <typeparamref name="TProcessor"/> registered in the container as the request processor.
        /// </summary>
        public static WitServerBuilderContext WithRequestProcessor<TProcessor>(this WitServerBuilderContext context)
            where TProcessor : IRequestProcessor
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));

            context.RequestProcessor = context.ServiceProvider.GetRequiredService<TProcessor>();
            return context;
        }

        #endregion

        #region Transport

        /// <summary>
        /// Uses the <typeparamref name="TFactory"/> registered in the container as the transport.
        /// </summary>
        public static WitServerBuilderContext WithTransport<TFactory>(this WitServerBuilderContext context)
            where TFactory : ITransportServerFactory
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));

            context.TransportFactory = context.ServiceProvider.GetRequiredService<TFactory>();
            return context;
        }

        #endregion
    }
}
