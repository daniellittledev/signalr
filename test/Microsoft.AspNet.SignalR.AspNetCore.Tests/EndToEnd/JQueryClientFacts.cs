// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

namespace Microsoft.AspNet.SignalR.Tests.EndToEnd
{
    /// <summary>
    /// The existing, unmodified jQuery client running in headless Chromium against the .NET 10 server.
    /// Needs Node.js with the "playwright" package (and its Chromium) resolvable; skipped otherwise.
    /// </summary>
    [Collection(KestrelSignalRServerCollection.Name)]
    public class JQueryClientFacts
    {
        private readonly KestrelSignalRServer _server;
        private readonly ITestOutputHelper _output;

        public JQueryClientFacts(KestrelSignalRServer server, ITestOutputHelper output)
        {
            _server = server;
            _output = output;
        }

        [PlaywrightTheory]
        [InlineData("webSockets")]
        [InlineData("serverSentEvents")]
        [InlineData("foreverFrame")]
        [InlineData("longPolling")]
        [InlineData("auto")]
        public async Task JQueryClientWorksOverTransport(string transport)
        {
            var script = Path.Combine(KestrelSignalRServer.BrowserTestDirectory, "run-jquery-client.js");
            var (exitCode, output) = await NodeRunner.RunAsync(script, _server.Url, transport);

            _output.WriteLine(output);
            Assert.True(exitCode == 0, "jQuery client scenario failed:" + Environment.NewLine + output);
        }
    }

    public sealed class PlaywrightTheoryAttribute : TheoryAttribute
    {
        public PlaywrightTheoryAttribute()
        {
            if (!NodeRunner.IsPlaywrightAvailable.Value)
            {
                Skip = "Node.js with the 'playwright' package is not available.";
            }
        }
    }

    internal static class NodeRunner
    {
        public static readonly Lazy<bool> IsPlaywrightAvailable = new Lazy<bool>(() =>
        {
            try
            {
                return RunAsync("-e", "require.resolve('playwright')").GetAwaiter().GetResult().ExitCode == 0;
            }
            catch (Exception)
            {
                return false;
            }
        });

        public static async Task<(int ExitCode, string Output)> RunAsync(params string[] arguments)
        {
            var startInfo = new ProcessStartInfo("node")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };

            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            using (var process = Process.Start(startInfo))
            {
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();

                if (!process.WaitForExit(120_000))
                {
                    process.Kill(entireProcessTree: true);
                    return (-1, "Timed out." + Environment.NewLine + await stdout + await stderr);
                }

                return (process.ExitCode, await stdout + await stderr);
            }
        }
    }
}
