# ASP.NET SignalR 

**IMPORTANT**: There will be no new features added to this product. We are in maintenance mode and only fixing critical issues. See [our blog post](https://devblogs.microsoft.com/aspnet/the-future-of-asp-net-signalr/) for details. 
This repository hosts code and project management for ASP.NET SignalR, for use in .NET Framework applications using System.Web or Katana. If you are looking for information on ASP.NET Core SignalR, see the https://github.com/aspnet/AspNetCore/tree/main/src/SignalR repository.

ASP.NET SignalR is a library for ASP.NET developers that makes it incredibly simple to add real-time web functionality to your applications. What is "real-time web" functionality? It's the ability to have your server-side code push content to the connected clients as it happens, in real-time.

## What can it be used for?
Pushing data from the server to the client (not just browser clients) has always been a tough problem. SignalR makes 
it dead easy and handles all the heavy lifting for you.

## Documentation
See the [documentation](https://docs.microsoft.com/aspnet/signalr/overview/getting-started/introduction-to-signalr)

## Get it on NuGet!

    Install-Package Microsoft.AspNet.SignalR

## Get a sample on NuGet, straight into your app!

    Install-Package Microsoft.AspNet.SignalR.Sample
	
## LICENSE
[Apache 2.0 License](https://github.com/SignalR/SignalR/blob/main/LICENSE.txt)

## Contributing

See the [contribution  guidelines](https://github.com/SignalR/SignalR/blob/main/CONTRIBUTING.md)

## Running on .NET 10

`Microsoft.AspNet.SignalR.Core` targets both `net45` (Katana/OWIN, unchanged) and `net10.0` (ASP.NET Core). The wire protocol, transports and JSON serialization are shared between the two, so the existing jQuery client (`jquery.signalR.js`, `/signalr/hubs`) and the .NET client keep working unchanged against a .NET 10 server.

On .NET 10, replace `app.MapSignalR()` from `Owin` with the ASP.NET Core version. It has the same overloads (`MapSignalR`, `MapSignalR<TConnection>`, `RunSignalR`, ...):

```csharp
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapSignalR(); // hubs at /signalr, just like before
app.MapSignalR<MyConnection>("/echo");

app.Run();
```

Things to know:

* Hubs, `PersistentConnection`, `GlobalHost`, `HubConfiguration` and `IHubContext` all work as before.
* WebSockets are enabled for you by `MapSignalR`.
* Connection tokens are protected with ASP.NET Core Data Protection (`IDataProtectionProvider` from DI). Behind a load balancer, set up a shared key ring (`builder.Services.AddDataProtection().PersistKeysTo...`) as you would for cookies.
* For cross-domain clients, use ASP.NET Core CORS (`app.UseCors(...)`) before `MapSignalR`.
* The underlying `HttpContext` is available from a hub with `Context.Request.GetHttpContext()`.
* Still .NET Framework only: the SQL Server, Service Bus and old Booksleeve-based Redis backplanes, SystemWeb, SelfHost and the Utils/Crank/Stress tools.

### Scaling out with Redis

`Microsoft.AspNet.SignalR.StackExchangeRedis` also targets `net10.0`, on StackExchange.Redis 3.x (the .NET Framework build stays on 2.0.513). Setup is the same call as before:

```csharp
GlobalHost.DependencyResolver.UseStackExchangeRedis(new RedisScaleoutConfiguration("redis:6379", "MyApp"));
app.MapSignalR();
```

The messages written to Redis haven't changed, so .NET Framework and .NET 10 servers using the same connection string and event key can share one backplane while you migrate. The Redis integration tests (`test/Microsoft.AspNet.SignalR.StackExchangeRedis.AspNetCore.Tests`) start their own `redis-server` and are skipped when it isn't on the PATH.

See `samples/Microsoft.AspNet.SignalR.AspNetCore.Samples` for a small chat app, and `test/Microsoft.AspNet.SignalR.AspNetCore.Tests` for the .NET 10 tests (including end-to-end wire protocol tests against Kestrel, the .NET client and the jQuery client):

```
dotnet test test/Microsoft.AspNet.SignalR.AspNetCore.Tests -p:DisableInternalAspNetCoreSdk=true
dotnet test test/Microsoft.AspNet.SignalR.StackExchangeRedis.AspNetCore.Tests -p:DisableInternalAspNetCoreSdk=true
```

## Building the source

```
git clone git@github.com:SignalR/SignalR.git (or https if you use https)
```

### Windows
After cloning the repository, run `build.cmd`.

**NOTE:** Opening the solution requires VS 2017.

## Questions?
* Ask on StackOverflow with the tag [signalr](https://stackoverflow.com/questions/tagged/signalr)
* Post an issue in the [Issue Tracker](https://github.com/SignalR/SignalR/issues)
