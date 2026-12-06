// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

using System.IO;
using Microsoft.AspNet.SignalR;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);

// Connection tokens are protected with ASP.NET Core data protection (the replacement for machineKey).
// For a web farm, persist and share the key ring, e.g. builder.Services.AddDataProtection().PersistKeysTo...
var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

// Demo only: serve the jQuery client straight from this repository. An existing frontend keeps its own
// jquery.signalR-2.x.js script; nothing changes on the client side.
var clientSources = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "..", "src", "Microsoft.AspNet.SignalR.JS"));
if (Directory.Exists(clientSources))
{
    app.UseStaticFiles(new StaticFileOptions { RequestPath = "/Scripts/signalr", FileProvider = new PhysicalFileProvider(clientSources) });
}

// Same URL ("/signalr"), the same /signalr/hubs proxy and the same protocol as IAppBuilder.MapSignalR() on OWIN.
app.MapSignalR();

// Persistent connections map the same way: app.MapSignalR<MyConnection>("/echo");

// Server code outside hubs keeps using GlobalHost
app.MapPost("/api/announce", (string message) =>
{
    GlobalHost.ConnectionManager.GetHubContext<ChatHub>().Clients.All.addNewMessageToPage("server", message);
    return "sent";
});

app.Run();

public class ChatHub : Hub
{
    public void Send(string name, string message)
    {
        Clients.All.addNewMessageToPage(name, message);
    }
}
