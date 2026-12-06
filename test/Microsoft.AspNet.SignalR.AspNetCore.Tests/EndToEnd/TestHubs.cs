// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

using System;
using System.Threading.Tasks;
using Microsoft.AspNet.SignalR.Hubs;

namespace Microsoft.AspNet.SignalR.Tests.EndToEnd
{
    public class Person
    {
        public string Name { get; set; }

        public int Age { get; set; }

        public DateTime Born { get; set; }
    }

    [HubName("e2eHub")]
    public class EndToEndHub : Hub
    {
        public string Echo(string message) => message;

        public Person EchoPerson(Person person) => person;

        public void SendToCaller(string message) => Clients.Caller.received(message);

        public Task SendToAll(string message) => Clients.All.received(message);

        public async Task JoinGroup(string group) => await Groups.Add(Context.ConnectionId, group);

        public Task SendToGroup(string group, string message) => Clients.Group(group).received(message);

        // Round trips caller state ("S" on the wire)
        public string IncrementState()
        {
            // State values are Json.NET tokens, which only support explicit conversions through dynamic
            int counter = Clients.Caller.counter == null ? 0 : (int)Clients.Caller.counter;
            Clients.Caller.counter = counter + 1;
            return "state updated";
        }

        // Progress messages ("P" on the wire)
        public async Task<string> ReportProgress(int steps, IProgress<int> progress)
        {
            for (int i = 1; i <= steps; i++)
            {
                progress.Report(i);
                await Task.Delay(50);
            }

            return "done";
        }

        public void ThrowHubException() => throw new HubException("hub failure", new { Code = 42 });

        public string GetQueryString(string key) => Context.QueryString[key];

        public string GetHttpContextPath() => Context.Request.GetHttpContext()?.Request.Path.Value;
    }

    public class EchoConnection : PersistentConnection
    {
        protected override Task OnReceived(IRequest request, string connectionId, string data)
        {
            return Connection.Send(connectionId, data);
        }
    }

    public class AuthorizedConnection : PersistentConnection
    {
        protected override bool AuthorizeRequest(IRequest request) => request.User?.Identity?.IsAuthenticated == true;
    }
}
