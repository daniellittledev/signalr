// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNet.SignalR.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNet.SignalR.StackExchangeRedis.Tests.Scaleout
{
    /// <summary>
    /// One web farm node: a Kestrel server with its own dependency resolver, scaled out through Redis.
    /// </summary>
    public sealed class ScaleoutServer : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private ScaleoutServer(WebApplication app, IDependencyResolver resolver, string url)
        {
            _app = app;
            Resolver = resolver;
            Url = url;
        }

        public IDependencyResolver Resolver { get; }

        public string Url { get; }

        public IHubContext HubContext => Resolver.Resolve<IConnectionManager>().GetHubContext<ScaleoutHub>();

        public static async Task<ScaleoutServer> StartAsync(string redisConnectionString, string eventKey)
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");

            var app = builder.Build();

            var resolver = new DefaultDependencyResolver().UseStackExchangeRedis(new RedisScaleoutConfiguration(redisConnectionString, eventKey));
            app.MapSignalR("/signalr", new HubConfiguration { Resolver = resolver });
            app.MapSignalR<ScaleoutConnection>("/echo", new ConnectionConfiguration { Resolver = resolver });

            await app.StartAsync();

            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses.First();
            return new ScaleoutServer(app, resolver, address);
        }

        public async ValueTask DisposeAsync()
        {
            // Stopping the host disposes the resolver, and with it the Redis message bus
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    [Hubs.HubName("scaleoutHub")]
    public class ScaleoutHub : Hub
    {
        public Task Broadcast(string message) => Clients.All.received(message);

        public Task JoinGroup(string group) => Groups.Add(Context.ConnectionId, group);

        public Task SendToGroup(string group, string message) => Clients.Group(group).received(message);

        public Task SendToConnection(string connectionId, string message) => Clients.Client(connectionId).received(message);
    }

    public class ScaleoutConnection : PersistentConnection
    {
        protected override Task OnReceived(IRequest request, string connectionId, string data) => Connection.Broadcast(data);
    }
}
