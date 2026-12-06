// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Xunit;

namespace Microsoft.AspNet.SignalR.StackExchangeRedis.Tests.Scaleout
{
    /// <summary>
    /// A throwaway redis-server process on a free local port, which the tests can restart.
    /// </summary>
    public sealed class RedisServer : IAsyncLifetime
    {
        private Process _process;

        public int Port { get; } = FreePort();

        public string ConnectionString => "127.0.0.1:" + Port + ",abortConnect=false,connectRetry=3";

        public static string Executable { get; } = FindOnPath(OperatingSystem.IsWindows() ? "redis-server.exe" : "redis-server");

        public static bool IsAvailable => Executable != null;

        public Task InitializeAsync() => IsAvailable ? StartAsync() : Task.CompletedTask;

        public async Task DisposeAsync() => await StopAsync();

        public async Task StartAsync()
        {
            // No persistence: a restart loses all keys, the worst case for the backplane's message ids
            _process = Process.Start(new ProcessStartInfo(Executable, $"--port {Port} --bind 127.0.0.1 --save \"\" --appendonly no")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });
            _process.OutputDataReceived += (_, __) => { };
            _process.ErrorDataReceived += (_, __) => { };
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();

            await WaitUntilAsync(IsAcceptingConnections, "redis-server did not start");
        }

        public async Task StopAsync()
        {
            if (_process == null)
            {
                return;
            }

            _process.Kill(entireProcessTree: true);
            await _process.WaitForExitAsync();
            _process.Dispose();
            _process = null;

            await WaitUntilAsync(() => !IsAcceptingConnections(), "redis-server did not stop");
        }

        public async Task RestartAsync()
        {
            await StopAsync();
            await StartAsync();
        }

        private bool IsAcceptingConnections()
        {
            try
            {
                using (var client = new TcpClient())
                {
                    client.Connect(IPAddress.Loopback, Port);
                    return true;
                }
            }
            catch (SocketException)
            {
                return false;
            }
        }

        private static async Task WaitUntilAsync(Func<bool> condition, string error)
        {
            var timeout = Stopwatch.StartNew();
            while (!condition())
            {
                if (timeout.Elapsed > TimeSpan.FromSeconds(10))
                {
                    throw new TimeoutException(error);
                }

                await Task.Delay(50);
            }
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            finally
            {
                listener.Stop();
            }
        }

        private static string FindOnPath(string fileName) =>
            (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Select(directory => Path.Combine(directory, fileName))
                .FirstOrDefault(File.Exists);
    }

    /// <summary>
    /// A test that needs a real redis-server, skipped when there isn't one on the PATH.
    /// </summary>
    public sealed class RedisFactAttribute : FactAttribute
    {
        public RedisFactAttribute()
        {
            if (!RedisServer.IsAvailable)
            {
                Skip = "redis-server was not found on the PATH";
            }
        }
    }

    public sealed class RedisTheoryAttribute : TheoryAttribute
    {
        public RedisTheoryAttribute()
        {
            if (!RedisServer.IsAvailable)
            {
                Skip = "redis-server was not found on the PATH";
            }
        }
    }
}
