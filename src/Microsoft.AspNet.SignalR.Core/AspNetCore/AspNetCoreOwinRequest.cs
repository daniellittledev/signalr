// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Owin;

namespace Microsoft.AspNet.SignalR.AspNetCore
{
    using WebSocketAccept = Action<IDictionary<string, object> /* options */, Func<IDictionary<string, object>, Task> /* callback */>;

    /// <summary>
    /// Adapts an ASP.NET Core <see cref="HttpContext"/> to the OWIN environment the SignalR core consumes,
    /// providing the same host behaviours Katana did (WebSocket accept, capabilities, shutdown token, ...).
    /// </summary>
    internal sealed class AspNetCoreOwinRequest : IAsyncDisposable
    {
        internal const string HttpContextKey = "Microsoft.AspNetCore.Http.HttpContext";

        private readonly HttpContext _httpContext;
        private readonly Stream _originalResponseBody;
        private readonly ResponseBodyPipeStream _responseBody;

        private Func<IDictionary<string, object>, Task> _webSocketCallback;
        private string _webSocketSubProtocol;

        public AspNetCoreOwinRequest(HttpContext httpContext, CancellationToken shutdownToken, bool isDevelopment)
        {
            _httpContext = httpContext ?? throw new ArgumentNullException(nameof(httpContext));

            // SignalR writes to the response synchronously and then flushes asynchronously (as Katana allowed).
            // ASP.NET Core forbids blocking writes, so route writes into the response pipe, where a synchronous
            // write only buffers and the following FlushAsync sends it. No thread is ever blocked on the network.
            _originalResponseBody = httpContext.Response.Body;
            _responseBody = new ResponseBodyPipeStream(httpContext.Response.BodyWriter);
            httpContext.Response.Body = _responseBody;

            IDictionary<string, object> environment = new OwinEnvironment(httpContext);

            environment[HttpContextKey] = httpContext;
            environment[OwinConstants.HostOnAppDisposing] = shutdownToken;
            environment[OwinConstants.HostAppModeKey] = isDevelopment ? OwinConstants.AppModeDevelopment : "production";

            var capabilities = new Dictionary<string, object>(StringComparer.Ordinal);
            if (httpContext.Features.Get<IHttpWebSocketFeature>() != null)
            {
                capabilities[OwinConstants.WebSocketVersion] = "1.0";
            }
            environment[OwinConstants.ServerCapabilities] = capabilities;

            environment[OwinConstants.DisableResponseBuffering] = new Action(() => httpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering());

            if (httpContext.WebSockets.IsWebSocketRequest)
            {
                environment[OwinConstants.WebSocketAccept] = new WebSocketAccept(AcceptWebSocket);
            }
            else
            {
                environment.Remove(OwinConstants.WebSocketAccept);
            }

            Environment = environment;
        }

        public IDictionary<string, object> Environment { get; }

        public async Task CompleteWebSocketAsync()
        {
            if (_webSocketCallback == null)
            {
                return;
            }

            // Give the upgraded connection the real response stream back
            _httpContext.Response.Body = _originalResponseBody;

            using (WebSocket webSocket = await _httpContext.WebSockets.AcceptWebSocketAsync(_webSocketSubProtocol).ConfigureAwait(false))
            {
                var webSocketEnvironment = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    { typeof(WebSocket).FullName, webSocket },
                    { "websocket.CallCancelled", _httpContext.RequestAborted },
                    { "websocket.Version", "1.0" },
                };

                await _webSocketCallback(webSocketEnvironment).ConfigureAwait(false);
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_webSocketCallback == null)
            {
                // Push out anything SignalR wrote but did not flush (e.g. a long polling response)
                await _responseBody.FlushAsync().ConfigureAwait(false);
                _httpContext.Response.Body = _originalResponseBody;
            }
        }

        private void AcceptWebSocket(IDictionary<string, object> options, Func<IDictionary<string, object>, Task> callback)
        {
            object subProtocol = null;
            options?.TryGetValue("websocket.SubProtocol", out subProtocol);

            _webSocketSubProtocol = subProtocol as string;
            _webSocketCallback = callback ?? throw new ArgumentNullException(nameof(callback));
        }
    }
}
