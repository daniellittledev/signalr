// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

using System;
using Microsoft.AspNet.SignalR.AspNetCore;
using Microsoft.AspNetCore.Http;

namespace Microsoft.AspNet.SignalR
{
    /// <summary>
    /// ASP.NET Core counterpart of the System.Web <c>GetHttpContext()</c> extension.
    /// </summary>
    public static class HttpContextRequestExtensions
    {
        /// <summary>
        /// Gets the ASP.NET Core <see cref="HttpContext"/> for the current request, or null when the request
        /// is not hosted by ASP.NET Core.
        /// </summary>
        /// <param name="request">The <see cref="IRequest"/>.</param>
        public static HttpContext GetHttpContext(this IRequest request)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            return request.Environment.TryGetValue(AspNetCoreOwinRequest.HttpContextKey, out var value) ? value as HttpContext : null;
        }
    }
}
