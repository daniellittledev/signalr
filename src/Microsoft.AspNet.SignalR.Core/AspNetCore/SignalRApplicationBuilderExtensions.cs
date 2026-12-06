// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNet.SignalR;
using Microsoft.AspNet.SignalR.AspNetCore;
using Microsoft.AspNet.SignalR.Hosting;
using Microsoft.AspNet.SignalR.Hubs;
using Microsoft.AspNet.SignalR.Infrastructure;
using Microsoft.AspNet.SignalR.Json;
using Microsoft.AspNet.SignalR.Owin.Compat;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Microsoft.AspNetCore.Builder
{
    /// <summary>
    /// Hosts ASP.NET SignalR on ASP.NET Core. These are the ASP.NET Core equivalents of the
    /// <c>IAppBuilder.MapSignalR</c>/<c>RunSignalR</c> OWIN extensions and speak the exact same protocol,
    /// so existing ASP.NET SignalR clients (jQuery and .NET) keep working unchanged.
    /// </summary>
    public static class SignalRApplicationBuilderExtensions
    {
        /// <summary>
        /// Maps SignalR hubs to the application pipeline at "/signalr".
        /// </summary>
        /// <param name="builder">The application builder</param>
        public static IApplicationBuilder MapSignalR(this IApplicationBuilder builder)
        {
            return builder.MapSignalR(new HubConfiguration());
        }

        /// <summary>
        /// Maps SignalR hubs to the application pipeline at "/signalr".
        /// </summary>
        /// <param name="builder">The application builder</param>
        /// <param name="configuration">The <see cref="HubConfiguration"/> to use</param>
        public static IApplicationBuilder MapSignalR(this IApplicationBuilder builder, HubConfiguration configuration)
        {
            return builder.MapSignalR("/signalr", configuration);
        }

        /// <summary>
        /// Maps SignalR hubs to the application pipeline at the specified path.
        /// </summary>
        /// <param name="builder">The application builder</param>
        /// <param name="path">The path to map signalr hubs</param>
        /// <param name="configuration">The <see cref="HubConfiguration"/> to use</param>
        public static IApplicationBuilder MapSignalR(this IApplicationBuilder builder, string path, HubConfiguration configuration)
        {
            if (configuration == null)
            {
                throw new ArgumentNullException(nameof(configuration));
            }

            return builder.Map(path, subApp => subApp.RunSignalR(configuration));
        }

        /// <summary>
        /// Adds SignalR hubs to the application pipeline.
        /// </summary>
        /// <param name="builder">The application builder</param>
        public static void RunSignalR(this IApplicationBuilder builder)
        {
            builder.RunSignalR(new HubConfiguration());
        }

        /// <summary>
        /// Adds SignalR hubs to the application pipeline.
        /// </summary>
        /// <param name="builder">The application builder</param>
        /// <param name="configuration">The <see cref="HubConfiguration"/> to use</param>
        public static void RunSignalR(this IApplicationBuilder builder, HubConfiguration configuration)
        {
            builder.RunSignalRCore(configuration, environment =>
            {
                var dispatcher = new HubDispatcher(configuration);
                dispatcher.Initialize(configuration.Resolver);
                return dispatcher.ProcessRequest(environment);
            });
        }

        /// <summary>
        /// Maps the specified SignalR <see cref="PersistentConnection"/> to the application pipeline at
        /// the specified path.
        /// </summary>
        /// <typeparam name="TConnection">The type of <see cref="PersistentConnection"/></typeparam>
        /// <param name="builder">The application builder</param>
        /// <param name="path">The path to map the <see cref="PersistentConnection"/></param>
        [SuppressMessage("Microsoft.Design", "CA1004:GenericMethodsShouldProvideTypeParameter", Justification = "The type parameter is syntactic sugar")]
        public static IApplicationBuilder MapSignalR<TConnection>(this IApplicationBuilder builder, string path) where TConnection : PersistentConnection
        {
            return builder.MapSignalR(path, typeof(TConnection), new ConnectionConfiguration());
        }

        /// <summary>
        /// Maps the specified SignalR <see cref="PersistentConnection"/> to the application pipeline at
        /// the specified path.
        /// </summary>
        /// <typeparam name="TConnection">The type of <see cref="PersistentConnection"/></typeparam>
        /// <param name="builder">The application builder</param>
        /// <param name="path">The path to map the persistent connection</param>
        /// <param name="configuration">The <see cref="ConnectionConfiguration"/> to use</param>
        [SuppressMessage("Microsoft.Design", "CA1004:GenericMethodsShouldProvideTypeParameter", Justification = "The type parameter is syntactic sugar")]
        public static IApplicationBuilder MapSignalR<TConnection>(this IApplicationBuilder builder, string path, ConnectionConfiguration configuration) where TConnection : PersistentConnection
        {
            return builder.MapSignalR(path, typeof(TConnection), configuration);
        }

        /// <summary>
        /// Maps the specified SignalR <see cref="PersistentConnection"/> to the application pipeline at
        /// the specified path.
        /// </summary>
        /// <param name="builder">The application builder</param>
        /// <param name="path">The path to map the persistent connection</param>
        /// <param name="connectionType">The type of <see cref="PersistentConnection"/></param>
        /// <param name="configuration">The <see cref="ConnectionConfiguration"/> to use</param>
        public static IApplicationBuilder MapSignalR(this IApplicationBuilder builder, string path, Type connectionType, ConnectionConfiguration configuration)
        {
            if (configuration == null)
            {
                throw new ArgumentNullException(nameof(configuration));
            }

            return builder.Map(path, subApp => subApp.RunSignalR(connectionType, configuration));
        }

        /// <summary>
        /// Adds the specified SignalR <see cref="PersistentConnection"/> to the application pipeline.
        /// </summary>
        /// <typeparam name="TConnection">The type of <see cref="PersistentConnection"/></typeparam>
        /// <param name="builder">The application builder</param>
        [SuppressMessage("Microsoft.Design", "CA1004:GenericMethodsShouldProvideTypeParameter", Justification = "The type parameter is syntactic sugar")]
        public static void RunSignalR<TConnection>(this IApplicationBuilder builder) where TConnection : PersistentConnection
        {
            builder.RunSignalR<TConnection>(new ConnectionConfiguration());
        }

        /// <summary>
        /// Adds the specified SignalR <see cref="PersistentConnection"/> to the application pipeline.
        /// </summary>
        /// <typeparam name="TConnection">The type of <see cref="PersistentConnection"/></typeparam>
        /// <param name="builder">The application builder</param>
        /// <param name="configuration">The <see cref="ConnectionConfiguration"/> to use</param>
        [SuppressMessage("Microsoft.Design", "CA1004:GenericMethodsShouldProvideTypeParameter", Justification = "The type parameter is syntactic sugar")]
        public static void RunSignalR<TConnection>(this IApplicationBuilder builder, ConnectionConfiguration configuration) where TConnection : PersistentConnection
        {
            builder.RunSignalR(typeof(TConnection), configuration);
        }

        /// <summary>
        /// Adds the specified SignalR <see cref="PersistentConnection"/> to the application pipeline.
        /// </summary>
        /// <param name="builder">The application builder</param>
        /// <param name="connectionType">The type of <see cref="PersistentConnection"/></param>
        /// <param name="configuration">The <see cref="ConnectionConfiguration"/> to use</param>
        public static void RunSignalR(this IApplicationBuilder builder, Type connectionType, ConnectionConfiguration configuration)
        {
            if (connectionType == null)
            {
                throw new ArgumentNullException(nameof(connectionType));
            }

            builder.RunSignalRCore(configuration, environment =>
            {
                var connectionFactory = new PersistentConnectionFactory(configuration.Resolver);
                PersistentConnection connection = connectionFactory.CreateInstance(connectionType);
                connection.Initialize(configuration.Resolver);
                return connection.ProcessRequest(environment);
            });
        }

        [SuppressMessage("Microsoft.Maintainability", "CA1506:AvoidExcessiveClassCoupling", Justification = "This class wires up new dependencies from the host")]
        private static void RunSignalRCore(this IApplicationBuilder builder,
                                           ConnectionConfiguration configuration,
                                           Func<System.Collections.Generic.IDictionary<string, object>, Task> processRequest)
        {
            if (builder == null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (configuration == null)
            {
                throw new ArgumentException(Resources.Error_NoConfiguration);
            }

            var resolver = configuration.Resolver;

            if (resolver == null)
            {
                throw new ArgumentException(Resources.Error_NoDependencyResolver);
            }

            var services = builder.ApplicationServices;
            var lifetime = services.GetService<IHostApplicationLifetime>();
            CancellationToken shutdownToken = lifetime?.ApplicationStopping ?? default(CancellationToken);
            bool isDevelopment = services.GetService<IHostEnvironment>()?.IsDevelopment() ?? false;

            // Matches the Katana host: performance counter instance name, falling back to a random one
            string instanceName = services.GetService<IHostEnvironment>()?.ApplicationName;
            if (String.IsNullOrEmpty(instanceName))
            {
                instanceName = Guid.NewGuid().ToString();
            }

            // Use the application's data protection (so connection tokens survive restarts and work across a
            // farm when the key ring is shared, like machineKey did), falling back to DPAPI / an in-memory key.
            var dataProtectionProvider = services.GetService<IDataProtectionProvider>();
            IProtectedData protectedData = dataProtectionProvider != null
                ? new DataProtectionProviderProtectedData(dataProtectionProvider)
                : new DefaultProtectedData();

            resolver.Register(typeof(IProtectedData), () => protectedData);
            resolver.InitializeHost(instanceName, shutdownToken);

            // Katana hosts supported WebSockets out of the box. The jQuery client tries WebSockets first,
            // so enable them for the SignalR branch to keep negotiation behaving the same.
            builder.UseWebSockets();

            builder.Run(async httpContext =>
            {
                var request = new AspNetCoreOwinRequest(httpContext, shutdownToken, isDevelopment);

                try
                {
                    var environment = request.Environment;

                    if (JsonUtility.TryRejectJSONPRequest(configuration, new OwinContext(environment)))
                    {
                        return;
                    }

                    await processRequest(environment).ConfigureAwait(false);

                    // OWIN semantics: an accepted WebSocket is upgraded once the application delegate completes
                    await request.CompleteWebSocketAsync().ConfigureAwait(false);
                }
                finally
                {
                    await request.DisposeAsync().ConfigureAwait(false);
                }
            });
        }
    }
}
