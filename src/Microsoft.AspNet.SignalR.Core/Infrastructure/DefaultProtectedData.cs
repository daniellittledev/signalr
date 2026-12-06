// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

using System;
using System.Security.Cryptography;
using System.Text;

namespace Microsoft.AspNet.SignalR.Infrastructure
{
    public class DefaultProtectedData : IProtectedData
    {
        private static readonly UTF8Encoding _encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

#if NETCOREAPP
        // DPAPI only exists on Windows. Elsewhere fall back to an in-memory ASP.NET Core data protection key ring,
        // which (like DPAPI's CurrentUser scope) is private to this process. Hosts normally register the
        // application's IDataProtectionProvider instead, see SignalRApplicationBuilderExtensions.
        private static readonly Lazy<IProtectedData> _nonWindowsFallback = new Lazy<IProtectedData>(
            () => new DataProtectionProviderProtectedData(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider()));
#endif

        public string Protect(string data, string purpose)
        {
#if NETCOREAPP
            if (!OperatingSystem.IsWindows())
            {
                return _nonWindowsFallback.Value.Protect(data, purpose);
            }
#endif
            byte[] purposeBytes = _encoding.GetBytes(purpose);

            byte[] unprotectedBytes = _encoding.GetBytes(data);

            byte[] protectedBytes = ProtectedData.Protect(unprotectedBytes, purposeBytes, DataProtectionScope.CurrentUser);

            return Convert.ToBase64String(protectedBytes);
        }

        public string Unprotect(string protectedValue, string purpose)
        {
#if NETCOREAPP
            if (!OperatingSystem.IsWindows())
            {
                return _nonWindowsFallback.Value.Unprotect(protectedValue, purpose);
            }
#endif
            byte[] purposeBytes = _encoding.GetBytes(purpose);

            byte[] protectedBytes = Convert.FromBase64String(protectedValue);

            byte[] unprotectedBytes = ProtectedData.Unprotect(protectedBytes, purposeBytes, DataProtectionScope.CurrentUser);

            return _encoding.GetString(unprotectedBytes);
        }
    }
}