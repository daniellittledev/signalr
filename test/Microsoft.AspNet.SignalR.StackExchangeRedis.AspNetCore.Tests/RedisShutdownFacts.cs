// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Microsoft.AspNet.SignalR.Tracing;
using Xunit;

namespace Microsoft.AspNet.SignalR.StackExchangeRedis.Tests
{
    /// <summary>
    /// Host shutdown while Redis can't be reached must be clean: no exceptions and no background retry loop left behind.
    /// </summary>
    public class RedisShutdownFacts
    {
        [Fact]
        public void ClosingAConnectionThatNeverConnectedDoesNotThrow()
        {
            var connection = new RedisConnection();

            connection.Close("key", allowCommandsToComplete: false);
            connection.Close("key");
            connection.Dispose();
        }

        [Fact]
        public async Task ConnectingAfterCloseThrowsObjectDisposed()
        {
            var connection = new RedisConnection();
            connection.Close("key");

            await Assert.ThrowsAsync<ObjectDisposedException>(() => connection.ConnectAsync(UnreachableRedis(), new TraceSource("test")));
        }

        [Fact]
        public async Task DisposingTheBusStopsTheConnectRetryLoop()
        {
            var resolver = new DefaultDependencyResolver();
            resolver.Register(typeof(ITraceManager), () => new TraceManager());

            var bus = new RedisMessageBus(resolver, new RedisScaleoutConfiguration(UnreachableRedis(), "key"), new RedisConnection(), connectAutomatically: false)
            {
                ReconnectDelay = TimeSpan.FromMilliseconds(50),
            };

            var retryLoop = bus.ConnectWithRetry();

            // Let it fail to connect a few times, then shut down
            await Task.Delay(500);
            Assert.False(retryLoop.IsCompleted);

            bus.Dispose();

            await retryLoop.WaitAsync(TimeSpan.FromSeconds(10));
        }

        private static string UnreachableRedis()
        {
            // A port nothing listens on
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();

            return "127.0.0.1:" + port + ",connectTimeout=200";
        }
    }
}
