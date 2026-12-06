// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Microsoft.AspNet.SignalR.Tests.EndToEnd
{
    /// <summary>
    /// Pins the ASP.NET SignalR 2.x wire protocol as produced by the .NET 10 / ASP.NET Core host, using raw HTTP and
    /// WebSocket requests exactly as the jQuery and .NET clients send them. Payloads are compared byte for byte
    /// where the format is fixed, so any change visible to existing clients fails here.
    /// </summary>
    [Collection(KestrelSignalRServerCollection.Name)]
    public class WireProtocolFacts
    {
        private const string ConnectionData = "[{\"name\":\"e2ehub\"}]";
        private const string StartedPayload = "{ \"Response\": \"started\" }";

        private readonly KestrelSignalRServer _server;

        public WireProtocolFacts(KestrelSignalRServer server)
        {
            _server = server;
        }

        [Fact]
        public async Task NegotiateResponseHasTheSameShapeAndDefaults()
        {
            using (var client = _server.CreateHttpClient())
            {
                var response = await client.GetAsync("signalr/negotiate?clientProtocol=1.5&connectionData=" + Uri.EscapeDataString(ConnectionData));

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal("application/json; charset=UTF-8", response.Content.Headers.ContentType.ToString());
                Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());

                var body = await response.Content.ReadAsStringAsync();

                // Exact property order, number formatting and defaults of SignalR 2.x
                Assert.Matches(new Regex(
                    "^\\{\"Url\":\"/signalr\"," +
                    "\"ConnectionToken\":\"[A-Za-z0-9+/=]+\"," +
                    "\"ConnectionId\":\"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\"," +
                    "\"KeepAliveTimeout\":20\\.0," +
                    "\"DisconnectTimeout\":30\\.0," +
                    "\"ConnectionTimeout\":110\\.0," +
                    "\"TryWebSockets\":true," +
                    "\"ProtocolVersion\":\"1\\.5\"," +
                    "\"TransportConnectTimeout\":5\\.0," +
                    "\"LongPollDelay\":0\\.0\\}$"), body);
            }
        }

        [Theory]
        [InlineData("1.2", "1.2")]
        [InlineData("1.3", "1.3")]
        [InlineData("1.4", "1.4")]
        [InlineData("1.5", "1.5")]
        [InlineData("1.0", "1.2")]
        [InlineData("2.1", "2.0")]
        public async Task NegotiateResolvesTheProtocolVersionLikeBefore(string clientProtocol, string expected)
        {
            using (var client = _server.CreateHttpClient())
            {
                var negotiate = JObject.Parse(await client.GetStringAsync("signalr/negotiate?clientProtocol=" + clientProtocol));
                Assert.Equal(expected, (string)negotiate["ProtocolVersion"]);
            }
        }

        [Fact]
        public async Task PingReturnsPong()
        {
            using (var client = _server.CreateHttpClient())
            {
                var response = await client.GetAsync("signalr/ping");
                Assert.Equal("{ \"Response\": \"pong\" }", await response.Content.ReadAsStringAsync());
                Assert.Equal("application/json; charset=UTF-8", response.Content.Headers.ContentType.ToString());
            }
        }

        [Fact]
        public async Task LongPollingRoundTrip()
        {
            using (var client = _server.CreateHttpClient())
            {
                var token = await NegotiateAsync(client);
                var query = Query("longPolling", token);

                // connect: initialization message
                var connect = await client.GetStringAsync("signalr/connect" + query);
                var init = JObject.Parse(connect);
                Assert.Matches("^\\{\"C\":\"[^\"]+\",\"S\":1,\"M\":\\[\\]\\}$", connect);

                // start
                Assert.Equal(StartedPayload, await client.GetStringAsync("signalr/start" + query));

                // send: a hub invocation and its result
                var result = await SendAsync(client, query, "{\"H\":\"e2ehub\",\"M\":\"Echo\",\"A\":[\"hello\"],\"I\":0}");
                Assert.Equal("{\"R\":\"hello\",\"I\":\"0\"}", result);

                // send: client callback is delivered through the next poll
                Assert.Equal("{\"I\":\"1\"}", await SendAsync(client, query, "{\"H\":\"e2ehub\",\"M\":\"SendToCaller\",\"A\":[\"to you\"],\"I\":1}"));

                var poll = await client.GetStringAsync("signalr/poll" + query + "&messageId=" + Uri.EscapeDataString((string)init["C"]));
                Assert.Matches("^\\{\"C\":\"[^\"]+\",\"M\":\\[\\{\"H\":\"e2eHub\",\"M\":\"received\",\"A\":\\[\"to you\"\\]\\}\\]\\}$", poll);

                // abort
                var abort = await client.PostAsync("signalr/abort" + query, new StringContent(String.Empty));
                Assert.Equal(HttpStatusCode.OK, abort.StatusCode);
            }
        }

        [Fact]
        public async Task HubResultsStateProgressAndErrorsKeepTheirShape()
        {
            using (var client = _server.CreateHttpClient())
            {
                var token = await NegotiateAsync(client);
                var query = Query("longPolling", token);
                await client.GetStringAsync("signalr/connect" + query);
                await client.GetStringAsync("signalr/start" + query);

                // Complex objects: Newtonsoft defaults (PascalCase, ISO dates)
                Assert.Equal(
                    "{\"R\":{\"Name\":\"Ada\",\"Age\":36,\"Born\":\"1815-12-10T00:00:00\"},\"I\":\"0\"}",
                    await SendAsync(client, query, "{\"H\":\"e2ehub\",\"M\":\"EchoPerson\",\"A\":[{\"Name\":\"Ada\",\"Age\":36,\"Born\":\"1815-12-10T00:00:00\"}],\"I\":0}"));

                // Caller state round trip
                Assert.Equal(
                    "{\"S\":{\"counter\":42},\"R\":\"state updated\",\"I\":\"1\"}",
                    await SendAsync(client, query, "{\"H\":\"e2ehub\",\"M\":\"IncrementState\",\"A\":[],\"I\":1,\"S\":{\"counter\":41}}"));

                // HubException
                Assert.Equal(
                    "{\"I\":\"2\",\"H\":true,\"E\":\"hub failure\",\"D\":{\"Code\":42}}",
                    await SendAsync(client, query, "{\"H\":\"e2ehub\",\"M\":\"ThrowHubException\",\"A\":[],\"I\":2}"));

                // Failures are not detailed unless EnableDetailedErrors is set
                Assert.Equal(
                    "{\"I\":\"3\",\"E\":\"There was an error invoking Hub method 'e2ehub.DoesNotExist'.\"}",
                    await SendAsync(client, query, "{\"H\":\"e2ehub\",\"M\":\"DoesNotExist\",\"A\":[],\"I\":3}"));
            }
        }

        [Fact]
        public async Task ServerSentEventsFraming()
        {
            using (var client = _server.CreateHttpClient())
            {
                var token = await NegotiateAsync(client);
                var query = Query("serverSentEvents", token);

                using (var request = new HttpRequestMessage(HttpMethod.Get, "signalr/connect" + query))
                using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead))
                using (var reader = new StreamReader(await response.Content.ReadAsStreamAsync()))
                {
                    Assert.Equal("text/event-stream", response.Content.Headers.ContentType.ToString());

                    Assert.Equal("data: initialized", await ReadLineAsync(reader));
                    Assert.Equal(String.Empty, await ReadLineAsync(reader));
                    Assert.Matches("^data: \\{\"C\":\"[^\"]+\",\"S\":1,\"M\":\\[\\]\\}$", await ReadLineAsync(reader));
                    Assert.Equal(String.Empty, await ReadLineAsync(reader));

                    Assert.Equal(StartedPayload, await client.GetStringAsync("signalr/start" + query));
                    Assert.Equal("{\"I\":\"0\"}", await SendAsync(client, query, "{\"H\":\"e2ehub\",\"M\":\"SendToCaller\",\"A\":[\"over sse\"],\"I\":0}"));

                    // Skip keep alives ("data: {}") until the message arrives
                    string line;
                    do
                    {
                        line = await ReadLineAsync(reader);
                    }
                    while (line == "data: {}" || line == String.Empty);

                    Assert.Matches("^data: \\{\"C\":\"[^\"]+\",\"M\":\\[\\{\"H\":\"e2eHub\",\"M\":\"received\",\"A\":\\[\"over sse\"\\]\\}\\]\\}$", line);
                }
            }
        }

        [Fact]
        public async Task ForeverFrameFraming()
        {
            using (var client = _server.CreateHttpClient())
            {
                var token = await NegotiateAsync(client);
                var query = Query("foreverFrame", token) + "&frameId=7";

                using (var request = new HttpRequestMessage(HttpMethod.Get, "signalr/connect" + query))
                using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead))
                using (var stream = await response.Content.ReadAsStreamAsync())
                {
                    Assert.Equal("text/html; charset=UTF-8", response.Content.Headers.ContentType.ToString());

                    var text = await ReadUntilAsync(stream, "</script>", occurrences: 2);
                    Assert.StartsWith(
                        "<!DOCTYPE html><html><head><title>SignalR Forever Frame Transport Stream</title>\r\n" +
                        "<script>\r\n" +
                        "    var $ = window.parent.jQuery,\r\n" +
                        "        ff = $ ? $.signalR.transports.foreverFrame : null,\r\n" +
                        "        c =  ff ? ff.getConnection('7') : null,\r\n" +
                        "        r = ff ? ff.receive : function() {};\r\n" +
                        "    ff ? ff.started(c) : '';</script></head><body>\r\n", text);
                    Assert.Matches("<body>\r\n<script>r\\(c, \\{\"C\":\"[^\"]+\",\"S\":1,\"M\":\\[\\]\\}\\);</script>\r\n$", text);
                }
            }
        }

        [Fact]
        public async Task WebSocketsRoundTrip()
        {
            using (var client = _server.CreateHttpClient())
            using (var webSocket = new ClientWebSocket())
            using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
            {
                var token = await NegotiateAsync(client);
                var query = Query("webSockets", token);

                await webSocket.ConnectAsync(new Uri("ws://" + _server.BaseAddress.Authority + "/signalr/connect" + query), cts.Token);

                Assert.Matches("^\\{\"C\":\"[^\"]+\",\"S\":1,\"M\":\\[\\]\\}$", await ReceiveTextAsync(webSocket, cts.Token));
                Assert.Equal(StartedPayload, await client.GetStringAsync("signalr/start" + query));

                await SendTextAsync(webSocket, "{\"H\":\"e2ehub\",\"M\":\"Echo\",\"A\":[\"over ws\"],\"I\":0}", cts.Token);
                Assert.Equal("{\"R\":\"over ws\",\"I\":\"0\"}", await ReceiveNonKeepAliveAsync(webSocket, cts.Token));

                await SendTextAsync(webSocket, "{\"H\":\"e2ehub\",\"M\":\"ReportProgress\",\"A\":[2],\"I\":1}", cts.Token);

                // Progress is published through the message bus, so it arrives wrapped in a persistent response.
                // Results are written straight back, so (as in SignalR 2.x on any host) the two are not ordered.
                var progress = new List<string>();
                string message;
                while ((message = await ReceiveNonKeepAliveAsync(webSocket, cts.Token)) != "{\"R\":\"done\",\"I\":\"1\"}")
                {
                    progress.Add(message);
                }

                Assert.InRange(progress.Count, 1, 2);
                Assert.All(progress.Select((p, i) => (p, i)), item => Assert.Matches(
                    "^\\{\"C\":\"[^\"]+\",\"M\":\\[\\{\"I\":\"P\\|1\",\"P\":\\{\"I\":\"1\",\"D\":" + (item.i + 1) + "\\}\\}\\]\\}$", item.p));

                await webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, String.Empty, cts.Token);
            }
        }

        [Fact]
        public async Task WebSocketTransportRejectsNonUpgradeRequests()
        {
            using (var client = _server.CreateHttpClient())
            {
                var token = await NegotiateAsync(client);
                var response = await client.GetAsync("signalr/connect" + Query("webSockets", token));

                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                Assert.Equal("Not a valid web socket request.", await response.Content.ReadAsStringAsync());
            }
        }

        [Fact]
        public async Task InvalidConnectionTokenIsRejected()
        {
            using (var client = _server.CreateHttpClient())
            {
                var response = await client.GetAsync("signalr/connect" + Query("longPolling", "not-a-token"));

                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                Assert.Equal("The ConnectionId is in the incorrect format.", await response.Content.ReadAsStringAsync());
            }
        }

        [Fact]
        public async Task JsonpIsRejectedUnlessEnabled()
        {
            using (var client = _server.CreateHttpClient())
            {
                var rejected = await client.GetAsync("signalr/negotiate?clientProtocol=1.5&callback=cb");
                Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
                Assert.Equal("Forbidden: JSONP is disabled.", rejected.ReasonPhrase);

                var allowed = await client.GetAsync("jsonp/negotiate?clientProtocol=1.5&callback=cb");
                Assert.Equal("application/javascript; charset=UTF-8", allowed.Content.Headers.ContentType.ToString());
                Assert.Matches("^cb\\(\\{\"Url\":\"/jsonp\",.*\\}\\);$", await allowed.Content.ReadAsStringAsync());
            }
        }

        [Fact]
        public async Task UnauthorizedRequestsGet401()
        {
            using (var client = _server.CreateHttpClient())
            {
                var response = await client.GetAsync("authorized/negotiate?clientProtocol=1.5");
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            }
        }

        [Fact]
        public async Task HubsProxyIsServed()
        {
            using (var client = _server.CreateHttpClient())
            {
                var response = await client.GetAsync("signalr/hubs");
                var script = await response.Content.ReadAsStringAsync();

                Assert.Equal("application/javascript; charset=UTF-8", response.Content.Headers.ContentType.ToString());
                Assert.Contains("signalR.hub = $.hubConnection(\"/signalr\", { useDefaultPath: false });", script);
                Assert.Contains("proxies['e2eHub'] = this.createHubProxy('e2eHub');", script);
                Assert.Contains("echo: function (message) {", script);
                Assert.Contains("return proxies['e2eHub'].invoke.apply(proxies['e2eHub'], $.merge([\"Echo\"], $.makeArray(arguments)));", script);
            }
        }

        [Fact]
        public async Task PersistentConnectionEchoesOverLongPolling()
        {
            using (var client = _server.CreateHttpClient())
            {
                var negotiate = JObject.Parse(await client.GetStringAsync("echo/negotiate?clientProtocol=1.5"));
                Assert.Equal("/echo", (string)negotiate["Url"]);

                var query = "?transport=longPolling&clientProtocol=1.5&connectionToken=" + Uri.EscapeDataString((string)negotiate["ConnectionToken"]);
                var init = JObject.Parse(await client.GetStringAsync("echo/connect" + query));
                Assert.Equal(StartedPayload, await client.GetStringAsync("echo/start" + query));

                var send = await client.PostAsync("echo/send" + query, new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("data", "raw text") }));
                Assert.Equal(String.Empty, await send.Content.ReadAsStringAsync());

                var poll = await client.GetStringAsync("echo/poll" + query + "&messageId=" + Uri.EscapeDataString((string)init["C"]));
                Assert.Matches("^\\{\"C\":\"[^\"]+\",\"M\":\\[\"raw text\"\\]\\}$", poll);
            }
        }

        [Fact]
        public async Task QueryStringAndHttpContextAreAvailableToHubs()
        {
            using (var client = _server.CreateHttpClient())
            {
                var token = await NegotiateAsync(client);
                var query = Query("longPolling", token) + "&custom=a%20b%2Bc";
                await client.GetStringAsync("signalr/connect" + query);
                await client.GetStringAsync("signalr/start" + query);

                Assert.Equal("{\"R\":\"a b+c\",\"I\":\"0\"}", await SendAsync(client, query, "{\"H\":\"e2ehub\",\"M\":\"GetQueryString\",\"A\":[\"custom\"],\"I\":0}"));
                Assert.Equal("{\"R\":\"/send\",\"I\":\"1\"}", await SendAsync(client, query, "{\"H\":\"e2ehub\",\"M\":\"GetHttpContextPath\",\"A\":[],\"I\":1}"));
            }
        }

        private static async Task<string> NegotiateAsync(HttpClient client)
        {
            var negotiate = JObject.Parse(await client.GetStringAsync("signalr/negotiate?clientProtocol=1.5&connectionData=" + Uri.EscapeDataString(ConnectionData)));
            return (string)negotiate["ConnectionToken"];
        }

        private static string Query(string transport, string connectionToken)
        {
            return "?transport=" + transport +
                   "&clientProtocol=1.5" +
                   "&connectionToken=" + Uri.EscapeDataString(connectionToken) +
                   "&connectionData=" + Uri.EscapeDataString(ConnectionData);
        }

        private static async Task<string> SendAsync(HttpClient client, string query, string data)
        {
            var transport = Regex.Match(query, "transport=([A-Za-z]+)").Groups[1].Value;
            var sendQuery = Regex.Replace(query, "transport=[A-Za-z]+", "transport=" + (transport == "webSockets" ? "longPolling" : transport));

            var response = await client.PostAsync("signalr/send" + sendQuery, new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("data", data) }));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/json; charset=UTF-8", response.Content.Headers.ContentType.ToString());
            return await response.Content.ReadAsStringAsync();
        }

        private static async Task<string> ReadLineAsync(StreamReader reader)
        {
            using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
            {
                return await reader.ReadLineAsync(cts.Token);
            }
        }

        private static async Task<string> ReadUntilAsync(Stream stream, string marker, int occurrences)
        {
            var builder = new StringBuilder();
            var buffer = new byte[4096];
            using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
            {
                while (Regex.Matches(builder.ToString(), Regex.Escape(marker)).Count < occurrences)
                {
                    int read = await stream.ReadAsync(buffer, 0, buffer.Length, cts.Token);
                    Assert.NotEqual(0, read);
                    builder.Append(Encoding.UTF8.GetString(buffer, 0, read));
                }
            }

            return builder.ToString();
        }

        private static Task SendTextAsync(WebSocket webSocket, string text, CancellationToken cancellationToken)
        {
            return webSocket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(text)), WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
        }

        private static async Task<string> ReceiveNonKeepAliveAsync(WebSocket webSocket, CancellationToken cancellationToken)
        {
            string message;
            do
            {
                message = await ReceiveTextAsync(webSocket, cancellationToken);
            }
            while (message == "{}");

            return message;
        }

        private static async Task<string> ReceiveTextAsync(WebSocket webSocket, CancellationToken cancellationToken)
        {
            var buffer = new byte[4096];
            using (var ms = new MemoryStream())
            {
                WebSocketReceiveResult result;
                do
                {
                    result = await webSocket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
                    ms.Write(buffer, 0, result.Count);
                }
                while (!result.EndOfMessage);

                Assert.Equal(WebSocketMessageType.Text, result.MessageType);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }
    }
}
