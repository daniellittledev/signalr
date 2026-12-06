// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Microsoft.AspNet.SignalR.Tests.EndToEnd
{
    /// <summary>
    /// A real Kestrel server (real sockets, so WebSockets and streaming behave exactly as in production)
    /// hosting ASP.NET SignalR through the ASP.NET Core <c>MapSignalR</c> extensions.
    /// </summary>
    public sealed class KestrelSignalRServer : IAsyncLifetime
    {
        private WebApplication _app;

        public Uri BaseAddress { get; private set; }

        public string Url => BaseAddress.ToString().TrimEnd('/');

        public HttpClient CreateHttpClient() => new HttpClient { BaseAddress = BaseAddress };

        public static string RepositoryRoot { get; } = FindRepositoryRoot();

        public static string BrowserTestDirectory => Path.Combine(RepositoryRoot, "test", "Microsoft.AspNet.SignalR.AspNetCore.Tests", "EndToEnd", "Browser");

        private static string FindRepositoryRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName, "Microsoft.AspNet.SignalR.sln")))
            {
                directory = directory.Parent;
            }

            return directory?.FullName ?? throw new InvalidOperationException("Could not find the repository root from " + AppContext.BaseDirectory);
        }

        public async Task InitializeAsync()
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");

            _app = builder.Build();

            // The unmodified jQuery client sources and the browser scenario page (see JQueryClientFacts)
            _app.UseStaticFiles(new StaticFileOptions
            {
                RequestPath = "/client",
                FileProvider = new PhysicalFileProvider(Path.Combine(RepositoryRoot, "src", "Microsoft.AspNet.SignalR.JS")),
            });
            _app.UseStaticFiles(new StaticFileOptions
            {
                RequestPath = "/browser",
                FileProvider = new PhysicalFileProvider(BrowserTestDirectory),
            });

            // Separate resolvers keep the tests independent of GlobalHost and of each other
            _app.MapSignalR("/signalr", new HubConfiguration { Resolver = new DefaultDependencyResolver() });
            _app.MapSignalR("/jsonp", new HubConfiguration { Resolver = new DefaultDependencyResolver(), EnableJSONP = true });
            _app.MapSignalR<EchoConnection>("/echo", new ConnectionConfiguration { Resolver = new DefaultDependencyResolver() });
            _app.MapSignalR<AuthorizedConnection>("/authorized", new ConnectionConfiguration { Resolver = new DefaultDependencyResolver() });

            await _app.StartAsync();

            var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses.First();
            BaseAddress = new Uri(address + "/");
        }

        public async Task DisposeAsync()
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    [CollectionDefinition(Name)]
    public class KestrelSignalRServerCollection : ICollectionFixture<KestrelSignalRServer>
    {
        public const string Name = "Kestrel SignalR server";
    }
}
