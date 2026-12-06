// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

extern alias SignalRClient;

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using SignalRClient::Microsoft.AspNet.SignalR.Client;
using Xunit;
using Client = SignalRClient::Microsoft.AspNet.SignalR.Client;
using ClientTransports = SignalRClient::Microsoft.AspNet.SignalR.Client.Transports;

namespace Microsoft.AspNet.SignalR.Tests.EndToEnd
{
    /// <summary>
    /// The existing ASP.NET SignalR .NET client (unchanged, netstandard2.0) against the .NET 10 server,
    /// over every transport it supports.
    /// </summary>
    [Collection(KestrelSignalRServerCollection.Name)]
    public class DotNetClientFacts
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

        private readonly KestrelSignalRServer _server;

        public DotNetClientFacts(KestrelSignalRServer server)
        {
            _server = server;
        }

        public static TheoryData<string> Transports => new TheoryData<string> { "longPolling", "serverSentEvents", "webSockets", "auto" };

        [Theory]
        [MemberData(nameof(Transports))]
        public async Task HubInvocationsCallbacksStateAndProgress(string transportName)
        {
            using (var connection = new Client.HubConnection(_server.Url))
            {
                var proxy = connection.CreateHubProxy("e2eHub");
                var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                proxy.On<string>("received", message => received.TrySetResult(message));

                await connection.Start(CreateTransport(transportName)).WaitAsync(Timeout);

                if (transportName != "auto")
                {
                    Assert.Equal(transportName, connection.Transport.Name);
                }
                else
                {
                    // Auto negotiation prefers WebSockets, which the ASP.NET Core host enables
                    Assert.Equal("webSockets", connection.Transport.Name);
                }

                // Results
                Assert.Equal("hello", await proxy.Invoke<string>("Echo", "hello").WaitAsync(Timeout));

                var born = new DateTime(1815, 12, 10);
                var person = await proxy.Invoke<Person>("EchoPerson", new Person { Name = "Ada", Age = 36, Born = born }).WaitAsync(Timeout);
                Assert.Equal("Ada", person.Name);
                Assert.Equal(36, person.Age);
                Assert.Equal(born, person.Born);

                // Server to client calls
                await proxy.Invoke("SendToCaller", "callback").WaitAsync(Timeout);
                Assert.Equal("callback", await received.Task.WaitAsync(Timeout));

                // State
                proxy["counter"] = 1;
                await proxy.Invoke<string>("IncrementState").WaitAsync(Timeout);
                Assert.Equal(2, (int)proxy["counter"]);

                // Progress
                var progress = new System.Collections.Concurrent.ConcurrentQueue<int>();
                Assert.Equal("done", await proxy.Invoke<string, int>("ReportProgress", progress.Enqueue, 3).WaitAsync(Timeout));

                // Progress travels over the message bus and the result over the send response, so late progress
                // can be dropped by the client (SignalR 2.x behaviour on every host). What arrives is in order.
                var reported = progress.ToArray();
                Assert.Equal(reported.OrderBy(value => value).Distinct(), reported);
                Assert.All(reported, value => Assert.InRange(value, 1, 3));

                // Hub exceptions with error data
                var ex = await Assert.ThrowsAsync<Client.HubException>(() => proxy.Invoke("ThrowHubException").WaitAsync(Timeout));
                Assert.Equal("hub failure", ex.Message);
                Assert.Equal(42, (int)((JObject)ex.ErrorData)["Code"]);

                connection.Stop();
            }
        }

        [Theory]
        [MemberData(nameof(Transports))]
        public async Task GroupsAndBroadcastsReachOtherClients(string transportName)
        {
            using (var sender = new Client.HubConnection(_server.Url))
            using (var listener = new Client.HubConnection(_server.Url))
            {
                var senderProxy = sender.CreateHubProxy("e2eHub");
                var listenerProxy = listener.CreateHubProxy("e2eHub");

                var group = "group-" + Guid.NewGuid();
                var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                listenerProxy.On<string>("received", message =>
                {
                    if (message.StartsWith(group, StringComparison.Ordinal))
                    {
                        received.TrySetResult(message);
                    }
                });

                await listener.Start(CreateTransport(transportName)).WaitAsync(Timeout);
                await sender.Start(CreateTransport(transportName)).WaitAsync(Timeout);

                await listenerProxy.Invoke("JoinGroup", group).WaitAsync(Timeout);
                await senderProxy.Invoke("SendToGroup", group, group + ": hi").WaitAsync(Timeout);

                Assert.Equal(group + ": hi", await received.Task.WaitAsync(Timeout));

                sender.Stop();
                listener.Stop();
            }
        }

        [Theory]
        [MemberData(nameof(Transports))]
        public async Task PersistentConnectionEcho(string transportName)
        {
            using (var connection = new Client.Connection(_server.Url + "/echo"))
            {
                var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                connection.Received += data => received.TrySetResult(data);

                await connection.Start(CreateTransport(transportName)).WaitAsync(Timeout);
                await connection.Send("ping over " + transportName).WaitAsync(Timeout);

                Assert.Equal("ping over " + transportName, await received.Task.WaitAsync(Timeout));

                connection.Stop();
            }
        }

        [Fact]
        public async Task ReconnectsAfterTheWebSocketDrops()
        {
            using (var connection = new Client.HubConnection(_server.Url))
            {
                var proxy = connection.CreateHubProxy("e2eHub");
                var reconnected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                connection.Reconnected += () => reconnected.TrySetResult(true);

                var transport = new ClientTransports.WebSocketTransport();
                await connection.Start(transport).WaitAsync(Timeout);
                var connectionId = connection.ConnectionId;

                // Simulate a network failure: drop the socket under the client
                transport.LostConnection(connection);

                Assert.True(await reconnected.Task.WaitAsync(Timeout));
                Assert.Equal(connectionId, connection.ConnectionId);
                Assert.Equal("still here", await proxy.Invoke<string>("Echo", "still here").WaitAsync(Timeout));

                connection.Stop();
            }
        }

        private static ClientTransports.IClientTransport CreateTransport(string name)
        {
            switch (name)
            {
                case "longPolling":
                    return new ClientTransports.LongPollingTransport();
                case "serverSentEvents":
                    return new ClientTransports.ServerSentEventsTransport();
                case "webSockets":
                    return new ClientTransports.WebSocketTransport();
                case "auto":
                    return new ClientTransports.AutoTransport(new Client.Http.DefaultHttpClient());
                default:
                    throw new ArgumentOutOfRangeException(nameof(name));
            }
        }
    }
}
