// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

extern alias SignalRClient;

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SignalRClient::Microsoft.AspNet.SignalR.Client;
using StackExchange.Redis;
using Xunit;
using Client = SignalRClient::Microsoft.AspNet.SignalR.Client;
using ClientTransports = SignalRClient::Microsoft.AspNet.SignalR.Client.Transports;

namespace Microsoft.AspNet.SignalR.StackExchangeRedis.Tests.Scaleout
{
    /// <summary>
    /// Two .NET 10 servers sharing a real Redis: a message sent through either one reaches clients on both.
    /// </summary>
    public class RedisScaleoutFacts : IAsyncLifetime
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

        private readonly RedisServer _redis = new RedisServer();
        private readonly string _eventKey = "SignalR.Tests." + Guid.NewGuid().ToString("N");
        private ScaleoutServer _first;
        private ScaleoutServer _second;

        public async Task InitializeAsync()
        {
            if (!RedisServer.IsAvailable)
            {
                return;
            }

            await _redis.InitializeAsync();
            _first = await ScaleoutServer.StartAsync(_redis.ConnectionString, _eventKey);
            _second = await ScaleoutServer.StartAsync(_redis.ConnectionString, _eventKey);
        }

        public async Task DisposeAsync()
        {
            if (_first != null)
            {
                await _first.DisposeAsync();
            }

            if (_second != null)
            {
                await _second.DisposeAsync();
            }

            await _redis.DisposeAsync();
        }

        public static TheoryData<string> Transports => new TheoryData<string> { "webSockets", "serverSentEvents", "longPolling" };

        [RedisTheory]
        [MemberData(nameof(Transports))]
        public async Task HubBroadcastReachesClientsOnBothServers(string transport)
        {
            using (var onFirst = new HubClient(_first.Url))
            using (var onSecond = new HubClient(_second.Url))
            {
                await onFirst.StartAsync(transport);
                await onSecond.StartAsync(transport);
                await WaitForScaleoutAsync(onFirst, _second);
                await WaitForScaleoutAsync(onSecond, _first);

                await onSecond.Proxy.Invoke("Broadcast", "from the second server").WaitAsync(Timeout);

                await onFirst.WaitForAsync("from the second server");
                await onSecond.WaitForAsync("from the second server");
            }
        }

        [RedisFact]
        public async Task GroupsAndConnectionsWorkAcrossServers()
        {
            using (var member = new HubClient(_first.Url))
            using (var sender = new HubClient(_second.Url))
            using (var bystander = new HubClient(_second.Url))
            {
                await member.StartAsync("webSockets");
                await sender.StartAsync("webSockets");
                await bystander.StartAsync("webSockets");
                await WaitForScaleoutAsync(member, _second);

                // Group membership added on the first server, message sent on the second
                await member.Proxy.Invoke("JoinGroup", "farm").WaitAsync(Timeout);
                await sender.Proxy.Invoke("SendToGroup", "farm", "to the group").WaitAsync(Timeout);
                await member.WaitForAsync("to the group");

                // A connection id from the first server addressed from the second
                await sender.Proxy.Invoke("SendToConnection", member.Connection.ConnectionId, "to you").WaitAsync(Timeout);
                await member.WaitForAsync("to you");

                Assert.DoesNotContain("to the group", bystander.Received);
                Assert.DoesNotContain("to you", bystander.Received);
            }
        }

        [RedisFact]
        public async Task HubContextOnOneServerReachesClientsOnTheOther()
        {
            using (var client = new HubClient(_first.Url))
            {
                await client.StartAsync("webSockets");
                await WaitForScaleoutAsync(client, _second);

                await _second.HubContext.Clients.All.received("from a background job");

                await client.WaitForAsync("from a background job");
            }
        }

        [RedisFact]
        public async Task PersistentConnectionBroadcastReachesClientsOnBothServers()
        {
            using (var onFirst = new Client.Connection(_first.Url + "/echo"))
            using (var onSecond = new Client.Connection(_second.Url + "/echo"))
            {
                var received = new ConcurrentQueue<string>();
                onFirst.Received += received.Enqueue;

                await onFirst.Start(new ClientTransports.WebSocketTransport()).WaitAsync(Timeout);
                await onSecond.Start(new ClientTransports.WebSocketTransport()).WaitAsync(Timeout);

                // Keep sending until the second server's bus is subscribed, then every message must arrive
                await RetryUntilAsync(() => onSecond.Send("probe"), () => received.Contains("probe"));

                await onSecond.Send("hello farm").WaitAsync(Timeout);
                await WaitUntilAsync(() => received.Contains("hello farm"));
            }
        }

        [RedisFact]
        public async Task KeepsScalingOutAfterRedisRestarts()
        {
            using (var onFirst = new HubClient(_first.Url))
            using (var onSecond = new HubClient(_second.Url))
            {
                await onFirst.StartAsync("webSockets");
                await onSecond.StartAsync("webSockets");
                await WaitForScaleoutAsync(onFirst, _second);

                // Push the message id well up so a counter that restarted from zero would be noticed
                for (int i = 0; i < 100; i++)
                {
                    await _second.HubContext.Clients.All.received("before " + i);
                }

                await onFirst.WaitForAsync("before 99");
                var lastIdBeforeRestart = await GetMessageIdAsync();

                // Redis comes back empty (no persistence): the servers reconnect and restore the message id
                await _redis.RestartAsync();

                // Without this, Redis would start counting from 1 again and the servers would drop every message
                // until the id caught up. Wait for it before probing, so the probes can't push the id up themselves.
                await WaitUntilAsync(() => GetMessageIdAsync().GetAwaiter().GetResult() >= lastIdBeforeRestart);

                await WaitForScaleoutAsync(onFirst, _second);
                await WaitForScaleoutAsync(onSecond, _first);

                for (int i = 0; i < 5; i++)
                {
                    await _second.HubContext.Clients.All.received("after " + i);
                }

                await onFirst.WaitForAsync("after 4");

                var afterRestart = onFirst.Received.Where(message => message.StartsWith("after ", StringComparison.Ordinal)).ToArray();
                Assert.Equal(Enumerable.Range(0, 5).Select(i => "after " + i), afterRestart);
            }
        }

        [RedisFact]
        public async Task PublishesTheSameRedisPayloadAsTheDotNetFrameworkBackplane()
        {
            using (var redis = await ConnectionMultiplexer.ConnectAsync(_redis.ConnectionString))
            using (var client = new HubClient(_first.Url))
            {
                await client.StartAsync("webSockets");
                await WaitForScaleoutAsync(client, _second);

                var payloads = new ConcurrentQueue<byte[]>();
                var channel = await redis.GetSubscriber().SubscribeAsync(RedisChannel.Literal(_eventKey));
                channel.OnMessage(message => payloads.Enqueue((byte[])message.Message));

                await _second.HubContext.Clients.All.received("payload check");
                await client.WaitForAsync("payload check");

                var payload = await WaitForAsync(() => payloads.FirstOrDefault(bytes => Encoding.UTF8.GetString(bytes).Contains("payload check")));

                // "<id> " + [int32 length][ScaleoutMessage], produced by the INCR/PUBLISH script on the event key
                var text = Encoding.ASCII.GetString(payload);
                var id = text.Substring(0, text.IndexOf(' '));
                Assert.True(ulong.TryParse(id, out var messageId), "Payload does not start with a message id: " + id);

                var redisMessage = RedisMessage.FromBytes(payload, new TraceSource("test"));
                Assert.Equal(messageId, redisMessage.Id);
                Assert.Contains(redisMessage.ScaleoutMessage.Messages, message => message.GetString().Contains("payload check"));

                // The event key holds the last message id (the INCR counter)
                Assert.True((ulong)await redis.GetDatabase().StringGetAsync(_eventKey) >= messageId);
            }
        }

        private async Task<ulong> GetMessageIdAsync()
        {
            using (var redis = await ConnectionMultiplexer.ConnectAsync(_redis.ConnectionString))
            {
                var value = await redis.GetDatabase().StringGetAsync(_eventKey);
                return value.IsNull ? 0 : (ulong)value;
            }
        }

        /// <summary>
        /// The backplane subscribes in the background after the server starts (and after Redis restarts), so send
        /// probes from one server until a client on the other sees one.
        /// </summary>
        private static Task WaitForScaleoutAsync(HubClient client, ScaleoutServer from)
        {
            var probe = "probe " + Guid.NewGuid();
            return RetryUntilAsync(() => from.HubContext.Clients.All.received(probe), () => client.Received.Contains(probe));
        }

        private static async Task RetryUntilAsync(Func<Task> send, Func<bool> received)
        {
            var timeout = Stopwatch.StartNew();
            while (!received())
            {
                if (timeout.Elapsed > Timeout)
                {
                    throw new TimeoutException("The message never made it through Redis");
                }

                try
                {
                    await send();
                }
                catch (Exception)
                {
                    // The bus rejects sends while it is reconnecting
                }

                await Task.Delay(200);
            }
        }

        private static Task WaitUntilAsync(Func<bool> condition) => WaitForAsync(() => condition() ? (object)true : null);

        private static async Task<T> WaitForAsync<T>(Func<T> value) where T : class
        {
            var timeout = Stopwatch.StartNew();
            T result;
            while ((result = value()) == null)
            {
                if (timeout.Elapsed > Timeout)
                {
                    throw new TimeoutException();
                }

                await Task.Delay(50);
            }

            return result;
        }

        private sealed class HubClient : IDisposable
        {
            private readonly ConcurrentQueue<string> _received = new ConcurrentQueue<string>();

            public HubClient(string url)
            {
                Connection = new Client.HubConnection(url);
                Proxy = Connection.CreateHubProxy("scaleoutHub");
                Proxy.On<string>("received", _received.Enqueue);
            }

            public Client.HubConnection Connection { get; }

            public Client.IHubProxy Proxy { get; }

            public string[] Received => _received.ToArray();

            public Task StartAsync(string transport) => Connection.Start(CreateTransport(transport)).WaitAsync(Timeout);

            public Task WaitForAsync(string message) => WaitUntilAsync(() => _received.Contains(message));

            public void Dispose()
            {
                Connection.Stop();
                Connection.Dispose();
            }

            private static ClientTransports.IClientTransport CreateTransport(string name)
            {
                switch (name)
                {
                    case "webSockets":
                        return new ClientTransports.WebSocketTransport();
                    case "serverSentEvents":
                        return new ClientTransports.ServerSentEventsTransport();
                    case "longPolling":
                        return new ClientTransports.LongPollingTransport();
                    default:
                        throw new ArgumentOutOfRangeException(nameof(name));
                }
            }
        }
    }
}
